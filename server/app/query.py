"""明细入库查询：把 Gork Build / 豆包明细拆成 SQLite 表，供 Web 明细页按条件查询。

旧版把每个账号的完整明细塞在 sync_store_usage / sync_store_doubao_usage 的 JSON
payload 里，Web 每次都要拉整包快照。这里在写入时同步维护两张明细表
（sync_cursor_events / sync_doubao_records），/v1/store/query/* 直接查表、
在服务端完成筛选、排序、分页和聚合，页面只拿当前页与汇总结果。
"""

from __future__ import annotations

import hashlib
import json
import math
import re
from datetime import datetime, timedelta, timezone
from functools import cmp_to_key

from .auth import now_iso
from .db import get_conn, lock
from .store import _event_key, _int, _load_json, _num

MS_HOUR = 3_600_000
MS_DAY = 86_400_000
TZ_OFFSET_MS = 8 * MS_HOUR
DEFAULT_RATE = 7.5
HOLDING_DAYS = 30
CST = timezone(timedelta(hours=8))

KIND_LABELS = {"included": "套餐内", "free": "免费", "on_demand": "按需"}


def _js_num(value):
    """尽量贴近 JS Number(value) 的行为；无法转成有限数时返回 None（NaN）。"""
    if value is None:
        return None
    if isinstance(value, bool):
        return 1.0 if value else 0.0
    if isinstance(value, (int, float)):
        try:
            f = float(value)
        except (TypeError, ValueError):
            return None
        return f if math.isfinite(f) else None
    if isinstance(value, str):
        text = value.strip()
        if not text:
            return 0.0
        try:
            f = float(text)
        except ValueError:
            return None
        return f if math.isfinite(f) else None
    return None


def _truthy(value) -> bool:
    if value is None or value is False:
        return False
    if isinstance(value, (int, float)) and not isinstance(value, bool):
        return value != 0 and math.isfinite(value)
    if isinstance(value, str):
        return bool(value)
    return bool(value)


def _js_round(value: float) -> int:
    return int(math.floor(value + 0.5))


def _iso_from_ms(ms: int) -> str:
    dt = datetime.fromtimestamp(ms / 1000, timezone.utc)
    return dt.strftime("%Y-%m-%dT%H:%M:%S.") + f"{dt.microsecond // 1000:03d}Z"


# ---------- 时间与日期（固定东八区，对齐 report.js） ----------


def _parts8h(ts_ms) -> tuple[int, str, str, str, str]:
    ms = int(ts_ms or 0)
    dt = datetime.fromtimestamp(ms / 1000, CST)
    return dt.year, f"{dt.month:02d}", f"{dt.day:02d}", f"{dt.hour:02d}", f"{dt.minute:02d}"


def event_date(ts_ms) -> str:
    y, m, d, _, _ = _parts8h(ts_ms)
    return f"{y}-{m}-{d}"


def event_hour_key(ts_ms) -> str:
    y, m, d, h, _ = _parts8h(ts_ms)
    return f"{y}-{m}-{d} {h}:00"


def hour_floor(ts_ms) -> int:
    return (max(0, int(ts_ms or 0)) // MS_HOUR) * MS_HOUR


def day_floor(ts_ms) -> int:
    local = max(0, int(ts_ms or 0)) + TZ_OFFSET_MS
    return (local // MS_DAY) * MS_DAY - TZ_OFFSET_MS


def date_start_ms(date_text) -> int | None:
    m = re.fullmatch(r"(\d{4})-(\d{2})-(\d{2})", str(date_text or "").strip())
    if not m:
        return None
    dt = datetime(int(m.group(1)), int(m.group(2)), int(m.group(3)), tzinfo=CST)
    return int(dt.timestamp() * 1000)


def normalize_range(start_date, end_date) -> tuple[str, str, bool]:
    s = str(start_date or "").strip()
    e = str(end_date or "").strip()
    if not re.fullmatch(r"\d{4}-\d{2}-\d{2}", s):
        s = ""
    if not re.fullmatch(r"\d{4}-\d{2}-\d{2}", e):
        e = ""
    if s and e and s > e:
        return e, s, True
    return s, e, False


def parse_iso_ms(value) -> int | None:
    text = str(value or "").strip()
    if not text:
        return None
    norm = text if re.search(r"(?:Z|[+-]\d{2}:?\d{2})$", text, re.I) else text + "Z"
    norm = re.sub(r"([+-]\d{2})(\d{2})$", r"\1:\2", norm)
    try:
        dt = datetime.fromisoformat(norm.replace("Z", "+00:00"))
    except ValueError:
        # 只处理到日期的情况，按 UTC 零点（JS Date.parse 行为）
        try:
            dt = datetime.strptime(text[:10], "%Y-%m-%d").replace(tzinfo=timezone.utc)
        except ValueError:
            return None
    if dt.tzinfo is None:
        dt = dt.replace(tzinfo=timezone.utc)
    return int(round(dt.timestamp() * 1000))


# ---------- 模型分类与金额计算（对齐 report.js） ----------


def kind_label(kind) -> str:
    return KIND_LABELS.get(str(kind or "").strip().lower(), "其他")


def is_grok_bot_model(name) -> bool:
    key = str(name or "").strip().lower()
    return key.startswith("grok-bot-") or key.startswith("sand-")


def is_first_party_model(name) -> bool:
    key = str(name or "").strip().lower()
    if not key or is_grok_bot_model(key):
        return False
    return key in ("auto", "default") or key.startswith("cursor-") or key.startswith("composer-") or key.startswith("grok-")


def model_category(name) -> str:
    if is_grok_bot_model(name):
        return "grok_bot"
    if is_first_party_model(name):
        return "first_party"
    return "api"


def cost_cents(ev) -> float:
    if not isinstance(ev, dict):
        return 0.0
    value = 0.0
    if "charged_cents" in ev and ev.get("charged_cents") is not None:
        n = _js_num(ev.get("charged_cents"))
        value = n if n is not None else 0.0
    elif "total_cents" in ev and ev.get("total_cents") is not None:
        n = _js_num(ev.get("total_cents"))
        value = n if n is not None else 0.0
    return value if value > 0 else 0.0


def is_zero_usage_event(ev) -> bool:
    if not isinstance(ev, dict):
        return False
    total = _js_num(ev.get("tokens")) or 0.0
    parts = (
        (_js_num(ev.get("input_tokens")) or 0.0)
        + (_js_num(ev.get("output_tokens")) or 0.0)
        + (_js_num(ev.get("cache_read_tokens")) or 0.0)
        + (_js_num(ev.get("cache_write_tokens")) or 0.0)
    )
    if total > 0 or parts > 0:
        return False
    return cost_cents(ev) <= 0


def clamp_rate(rate) -> float:
    n = _js_num(rate)
    if n is None or not math.isfinite(n):
        return DEFAULT_RATE
    return min(100.0, max(0.01, n))


def clamp_monthly(usd) -> float:
    n = _js_num(usd)
    return min(n, 10000.0) if n is not None and n > 0 else 0.0


def clamp_actual(amount) -> float:
    n = _js_num(amount)
    return min(n, 1000000.0) if n is not None and n > 0 else 0.0


def default_monthly_plan_usd(membership) -> float:
    key = str(membership or "").strip().lower().replace(" ", "")
    if key.endswith("套餐"):
        key = key[:-2]
    return {
        "pro": 20.0,
        "pro+": 60.0,
        "pro_plus": 60.0,
        "proplus": 60.0,
        "plus": 8.0,
        "premium": 30.0,
        "super": 100.0,
        "ultra": 200.0,
    }.get(key, 0.0)


def resolve_monthly(stored, membership) -> float:
    v = clamp_monthly(stored)
    return v if v > 0 else default_monthly_plan_usd(membership)


def _temp_end_ms(start_at, days, hours):
    start = parse_iso_ms(start_at)
    if start is None:
        return None
    d = min(999.0, max(0.0, _js_num(days) or 0.0))
    h = min(23.0, max(0.0, _js_num(hours) or 0.0))
    if d == 0 and h == 0:
        return None
    return int(start + d * MS_DAY + h * MS_HOUR)


def compare_window(account, now_ms) -> dict:
    now = int(now_ms if now_ms is not None else datetime.now(timezone.utc).timestamp() * 1000)
    kind = str((account or {}).get("account_kind") or "").strip().lower().replace("-", "_")
    if kind in ("temporary", "temp", "short"):
        start = parse_iso_ms((account or {}).get("temp_start_at"))
        if start is not None:
            end = _temp_end_ms(
                (account or {}).get("temp_start_at"),
                (account or {}).get("temp_valid_days"),
                (account or {}).get("temp_valid_hours"),
            )
            return {"start": start, "end": min(end if end is not None else now, now), "source": "validity"}
    cycle_start = parse_iso_ms((account or {}).get("billing_cycle_start"))
    if cycle_start is not None:
        cycle_end = parse_iso_ms((account or {}).get("billing_cycle_end"))
        return {"start": cycle_start, "end": min(cycle_end if cycle_end is not None else now, now), "source": "cycle"}
    return {"start": now - 30 * MS_DAY, "end": now, "source": "fallback"}


def window_days(start, end) -> float:
    return max(max(0.0, float(end) - float(start)) / MS_DAY, 1.0 / 24.0)


def has_allocation_window(allocation) -> bool:
    if not allocation:
        return False
    if str(allocation.get("billing_cycle_start") or "").strip() or str(allocation.get("billing_cycle_end") or "").strip():
        return True
    kind = str(allocation.get("account_kind") or "").strip().lower().replace("-", "_")
    return kind in ("temporary", "temp", "short") and (
        bool(str(allocation.get("temp_start_at") or "").strip())
        or (_js_num(allocation.get("temp_valid_days")) or 0) > 0
        or (_js_num(allocation.get("temp_valid_hours")) or 0) > 0
    )


def cost_pool(kind, uses_actual: bool) -> bool:
    key = str(kind or "").strip().lower()
    return key != "free" and (uses_actual or (key != "on_demand" and key != "free"))


def allocate_event(ev, included_sum, included_count, plan, rate, uses_actual):
    kind = str(ev.get("kind") or "")
    if kind == "free":
        return 0.0
    if kind == "on_demand" and not uses_actual:
        return (cost_cents(ev) / 100.0) * rate
    cents = cost_cents(ev)
    if included_sum > 1e-9:
        return plan * (cents / included_sum)
    if included_count > 0 and plan > 0:
        return plan / included_count
    return 0.0


def cny_by_id(events, spend, allocation, now_ms) -> dict:
    if not spend:
        return {"byRef": {}, "plan": 0.0, "onDemand": 0.0, "monthly": 0.0, "rate": 0.0, "actual": 0.0, "usesActual": False, "windowPlan": 0.0}
    rate_in = spend.get("usd_cny_rate") if "usd_cny_rate" in spend else DEFAULT_RATE
    rate = clamp_rate(rate_in)
    monthly = resolve_monthly(spend.get("monthly_plan_usd"), spend.get("membership_type"))
    actual = clamp_actual(spend.get("actual_cny"))
    uses_actual = actual > 0
    plan = actual if uses_actual else monthly * rate
    start_ms = None
    end_ms = None
    window_plan = plan
    if has_allocation_window(allocation):
        win = compare_window(allocation, now_ms)
        start_ms = win["start"]
        end_ms = win["end"]
        window_plan = ((plan / HOLDING_DAYS) if plan > 0 else 0.0) * window_days(start_ms, end_ms)
        if uses_actual:
            window_plan = min(window_plan, actual)

    def in_window(ev) -> bool:
        if start_ms is None or end_ms is None:
            return True
        ts = _js_num(ev.get("timestamp_ms")) or 0.0
        return start_ms <= ts <= end_ms

    pool = [ev for ev in events if in_window(ev) and cost_pool(ev.get("kind"), uses_actual)]
    included_sum = sum(cost_cents(ev) for ev in pool)
    included_count = len(pool)
    by_ref = {}
    on_demand = 0.0
    for ev in events:
        amount = allocate_event(ev, included_sum, included_count, window_plan, rate, uses_actual) if in_window(ev) else 0.0
        by_ref[id(ev)] = amount
        if ev.get("kind") == "on_demand":
            on_demand += amount
    return {
        "byRef": by_ref,
        "plan": plan,
        "onDemand": on_demand,
        "monthly": monthly,
        "rate": rate,
        "actual": actual,
        "usesActual": uses_actual,
        "windowPlan": window_plan,
    }


def build_report(events, flt, spend, allocation, now_ms) -> dict:
    flt = flt or {}
    kind = str(flt.get("kind") or "").strip().lower()
    category = str(flt.get("category") or "").strip().lower()
    model = str(flt.get("model") or "").strip()
    search = str(flt.get("search") or "").strip().lower()
    headless = flt.get("headless") if flt.get("headless") in (True, False) else None
    start_date, end_date, swapped = normalize_range(flt.get("startDate"), flt.get("endDate"))
    start_ms = date_start_ms(start_date)
    end_start_ms = date_start_ms(end_date)
    to_ms = end_start_ms + MS_DAY if end_start_ms is not None else None
    from_ms = start_ms

    non_zero = [ev for ev in events if not is_zero_usage_event(ev)]
    split = cny_by_id(non_zero, spend, allocation, now_ms)
    rate = split["rate"]

    matched = []
    for ev in events:
        if kind and str(ev.get("kind") or "").lower() != kind:
            continue
        if category and model_category(ev.get("model")) != category:
            continue
        if model and str(ev.get("model") or "") != model:
            continue
        if headless is not None and bool(ev.get("is_headless")) != headless:
            continue
        if search:
            hay = f"{ev.get('model') or ''} {ev.get('user_email') or ''}".lower()
            if search not in hay:
                continue
        ts = _js_num(ev.get("timestamp_ms")) or 0.0
        if from_ms is not None and ts < from_ms:
            continue
        if to_ms is not None and ts >= to_ms:
            continue
        matched.append(ev)

    selected = []
    hidden_zero = 0
    for ev in matched:
        if is_zero_usage_event(ev):
            hidden_zero += 1
        else:
            selected.append(ev)
    selected.sort(key=lambda ev: -(_js_num(ev.get("timestamp_ms")) or 0.0))

    included = free = on_demand = other = headless_count = 0
    first_party = api = grok_bot = 0
    total_tokens = 0.0
    total_cents = 0.0
    total_cny = 0.0
    has_cost = False
    daily_map: dict[str, dict] = {}
    model_map: dict[str, dict] = {}
    out_events = []

    for ev in selected:
        allocated = split["byRef"].get(id(ev), 0.0)
        cents = cost_cents(ev)
        tokens = _js_num(ev.get("tokens")) or 0.0
        total_tokens += tokens
        total_cents += cents
        total_cny += allocated
        if cents > 0:
            has_cost = True
        k = str(ev.get("kind") or "")
        if k == "included":
            included += 1
        elif k == "free":
            free += 1
        elif k == "on_demand":
            on_demand += 1
        else:
            other += 1
        cat = model_category(ev.get("model"))
        if cat == "grok_bot":
            grok_bot += 1
        elif cat == "first_party":
            first_party += 1
        else:
            api += 1
        if _truthy(ev.get("is_headless")):
            headless_count += 1

        day = event_date(ev.get("timestamp_ms"))
        drow = daily_map.get(day) or {"date": day, "tokens": 0.0, "cents": 0.0, "count": 0, "cny": 0.0}
        drow["tokens"] += tokens
        drow["cents"] += cents
        drow["count"] += 1
        drow["cny"] += allocated
        daily_map[day] = drow

        name = str(ev.get("model")).strip() if ev.get("model") and str(ev.get("model")).strip() else "—"
        mrow = model_map.get(name) or {"name": name, "tokens": 0.0, "cents": 0.0, "count": 0, "headlessCount": 0, "cny": 0.0}
        mrow["tokens"] += tokens
        mrow["cents"] += cents
        mrow["count"] += 1
        if _truthy(ev.get("is_headless")):
            mrow["headlessCount"] += 1
        mrow["cny"] += allocated
        model_map[name] = mrow

        copy = dict(ev)
        copy["allocated_cny"] = allocated
        out_events.append(copy)

    models = sorted(model_map.values(), key=lambda row: (-row["tokens"], -row["cents"], -row["count"]))
    daily = sorted(daily_map.values(), key=lambda row: row["date"])

    return {
        "eventCount": len(out_events),
        "hiddenZeroCount": hidden_zero,
        "totalTokens": total_tokens,
        "totalCents": total_cents,
        "hasCost": has_cost,
        "includedCount": included,
        "freeCount": free,
        "onDemandCount": on_demand,
        "otherCount": other,
        "headlessCount": headless_count,
        "firstPartyCount": first_party,
        "apiCount": api,
        "grokBotCount": grok_bot,
        "daily": daily,
        "models": models,
        "events": out_events,
        "totalCny": total_cny,
        "planCny": split["plan"],
        "onDemandCny": split["onDemand"],
        "usdCnyRate": rate,
        "monthlyPlanUsd": split["monthly"],
        "actualCny": split["actual"],
        "usesActualCny": split["usesActual"],
        "windowPlanCny": split["windowPlan"],
        "rangeSwapped": swapped,
    }


# ---------- 豆包 ----------

# 豆包工作模型菜单展示的「额度消耗倍率」。倍率是相对统一 1x 基准的额度消耗比例，
# 不是额外叠加在模型基础系数上的折扣；1x 基准按官方文本模型抵扣系数 2.5 AFP/万 Token
# 折算为 10,000 / 2.5 = 4,000 Token/积分。DeepSeek V4.1 Flash 0.01x 即 400,000 Token/积分。
DOUBAO_BASE_TOKENS_PER_POINT = 10_000.0 / 2.5
DOUBAO_MODEL_MULTIPLIERS = {
    "豆包 2.2 Turbo": 0.05,
    "豆包 2.1 Lite": 0.01,
    "豆包 2.1 Pro": 0.65,
    "DeepSeek V4.1 Flash": 0.01,
    "DeepSeek V4 Pro": 0.46,
    "Kimi K3.2 Flash": 0.08,
    "Kimi K3.1 Pro 高速": 1.44,
    "Kimi K3.1 Pro": 0.95,
    "Kimi K3": 1.48,
    "Qwen 4 Max": 0.47,
    "Qwen 3.8 Max": 0.74,
    "Qwen 3.8 Flash": 0.05,
    "GLM 5.4": 0.80,
    "GLM 5.3": 0.80,
    "GLM 5.3 Flash": 0.08,
    "MiniMax M4": 0.38,
    "MiniMax M4 高速": 0.76,
    "MiMo V2.6 Pro": 0.07,
    "MiMo V2.6 Flash": 0.03,
    "Step 5": 0.38,
}
DOUBAO_MODEL_MULTIPLIERS_LOWER = {k.lower(): v for k, v in DOUBAO_MODEL_MULTIPLIERS.items()}

DOUBAO_TOKEN_ESTIMATE = {
    "baselineCoefficient": 2.5,
    "baseTokensPerPoint": DOUBAO_BASE_TOKENS_PER_POINT,
    "planPoints": 9000,
    "modelRates": {
        name: {
            "multiplier": multiplier,
            "tokensPerPoint": DOUBAO_BASE_TOKENS_PER_POINT / multiplier,
        }
        for name, multiplier in DOUBAO_MODEL_MULTIPLIERS.items()
    },
    "note": "按模型额度消耗倍率反推的参考估算，非真实 Token 用量",
}


def doubao_model_multiplier(model):
    name = str(model or "").strip()
    if not name:
        return None
    if name in DOUBAO_MODEL_MULTIPLIERS:
        return DOUBAO_MODEL_MULTIPLIERS[name]
    return DOUBAO_MODEL_MULTIPLIERS_LOWER.get(name.lower())


def doubao_model_tokens_per_point(model) -> float:
    multiplier = doubao_model_multiplier(model)
    if not multiplier or multiplier <= 0:
        return 0.0
    return DOUBAO_BASE_TOKENS_PER_POINT / multiplier


def estimate_doubao_chat_tokens(points, model=None) -> int:
    n = _js_num(points)
    if n is None or n <= 0:
        return 0
    rate = doubao_model_tokens_per_point(model)
    if rate <= 0:
        return 0
    return _js_round(n * rate)


def parse_points_value(value) -> float:
    if isinstance(value, (int, float)) and not isinstance(value, bool):
        return float(value) if math.isfinite(value) and value > 0 else 0.0
    m = re.match(r"^\s*(\d+(?:\.\d+)?)\s*(?:积分|点)?\s*$", str(value if value is not None else ""))
    if not m:
        return 0.0
    n = float(m.group(1))
    return n if math.isfinite(n) and n > 0 else 0.0


def is_free_cost_text(value) -> bool:
    return "免费" in str(value if value is not None else "")


def doubao_cost(rec) -> dict:
    rec = rec or {}
    raw_value = rec.get("cost_text")
    raw = str(raw_value if raw_value is not None else "").strip()
    free = is_free_cost_text(raw)
    consumed = 0.0 if free else parse_points_value(raw)
    original = parse_points_value(rec.get("original_cost_text"))
    list_points = original if original > 0 else consumed
    saved = max(0.0, list_points - consumed)
    return {"free": free, "consumed": consumed, "list": list_points, "saved": saved, "raw": raw}


def normalize_doubao_kind(value, model) -> str:
    k = str(value or "").strip().lower()
    if k in ("image", "video", "chat"):
        return k
    m = str(model or "").lower()
    if re.search(r"seedream|seededit|image|图片|即梦", m):
        return "image"
    if re.search(r"seedance|video|视频", m):
        return "video"
    return "chat"


def _doubao_kind_label(kind) -> str:
    k = normalize_doubao_kind(kind, "")
    if k == "image":
        return "图片生成"
    if k == "video":
        return "视频生成"
    return "对话"


def build_doubao_report(records) -> dict:
    records = records if isinstance(records, list) else []
    counts = {"image": 0, "video": 0, "chat": 0}
    daily_map: dict[str, dict] = {}
    model_map: dict[str, dict] = {}
    source_map: dict[str, dict] = {}
    total_points = chat_points = chat_list_points = saved_points = 0.0
    estimated_tokens = 0
    free_count = 0
    latest_ms = 0

    for rec in records:
        rec = rec or {}
        info = doubao_cost(rec)
        kind = normalize_doubao_kind(rec.get("kind"), rec.get("model"))
        is_chat = kind == "chat"
        ts = _js_num(rec.get("timestamp_ms")) or 0.0
        model = str(rec.get("model")).strip() if rec.get("model") and str(rec.get("model")).strip() else "—"
        source = str(rec.get("source_name") or "").strip() or str(rec.get("source_code") or "").strip() or "未知来源"
        estimate = estimate_doubao_chat_tokens(info["list"], model) if is_chat else 0
        total_points += info["consumed"]
        if is_chat:
            chat_points += info["consumed"]
            chat_list_points += info["list"]
            estimated_tokens += estimate
        saved_points += info["saved"]
        if info["free"]:
            free_count += 1
        if ts > latest_ms:
            latest_ms = int(ts)
        counts[kind] += 1

        day = event_date(ts)
        drow = daily_map.get(day) or {
            "date": day, "points": 0.0, "chatPoints": 0.0, "chatListPoints": 0.0, "estimatedTokens": 0, "count": 0,
            "chatCount": 0, "freeCount": 0, "chatFreeCount": 0, "savedPoints": 0.0,
        }
        drow["points"] += info["consumed"]
        if is_chat:
            drow["chatPoints"] += info["consumed"]
            drow["chatListPoints"] += info["list"]
            drow["estimatedTokens"] += estimate
            drow["chatCount"] += 1
            if info["free"]:
                drow["chatFreeCount"] += 1
        drow["count"] += 1
        if info["free"]:
            drow["freeCount"] += 1
        drow["savedPoints"] += info["saved"]
        daily_map[day] = drow

        multiplier = doubao_model_multiplier(model)
        tokens_per_point = doubao_model_tokens_per_point(model)
        mrow = model_map.get(model) or {
            "name": model, "points": 0.0, "chatPoints": 0.0, "chatListPoints": 0.0, "estimatedTokens": 0,
            "multiplier": multiplier, "tokensPerPoint": tokens_per_point, "count": 0, "freeCount": 0, "savedPoints": 0.0,
        }
        mrow["points"] += info["consumed"]
        if is_chat:
            mrow["chatPoints"] += info["consumed"]
            mrow["chatListPoints"] += info["list"]
            mrow["estimatedTokens"] += estimate
        mrow["count"] += 1
        if info["free"]:
            mrow["freeCount"] += 1
        mrow["savedPoints"] += info["saved"]
        model_map[model] = mrow

        srow = source_map.get(source) or {"name": source, "points": 0.0, "count": 0, "freeCount": 0, "savedPoints": 0.0}
        srow["points"] += info["consumed"]
        srow["count"] += 1
        if info["free"]:
            srow["freeCount"] += 1
        srow["savedPoints"] += info["saved"]
        source_map[source] = srow

    models = []
    for row in sorted(model_map.values(), key=lambda r: (-r["points"], -r["count"], r["name"])):
        item = dict(row)
        item["share"] = (row["points"] / total_points) if total_points > 0 else 0.0
        models.append(item)
    sources = sorted(source_map.values(), key=lambda r: (-r["count"], r["name"]))
    daily = []
    for row in sorted(daily_map.values(), key=lambda r: r["date"]):
        daily.append(dict(row))
    return {
        "eventCount": len(records),
        "totalPoints": total_points,
        "chatPoints": chat_points,
        "chatListPoints": chat_list_points,
        "estimatedTokens": estimated_tokens,
        "savedPoints": saved_points,
        "freeCount": free_count,
        "counts": counts,
        "models": models,
        "sources": sources,
        "daily": daily,
        "latestMs": latest_ms,
        "modelsCount": len(models),
        "tokenEstimate": DOUBAO_TOKEN_ESTIMATE,
    }


def build_doubao_chart(records) -> dict:
    records = records if isinstance(records, list) else []
    daily_map: dict[str, dict] = {}
    model_totals: dict[str, dict] = {}

    for rec in records:
        rec = rec or {}
        info = doubao_cost(rec)
        kind = normalize_doubao_kind(rec.get("kind"), rec.get("model"))
        is_chat = kind == "chat"
        ts = _js_num(rec.get("timestamp_ms")) or 0.0
        day = event_date(ts)
        model = str(rec.get("model")).strip() if rec.get("model") and str(rec.get("model")).strip() else "—"
        estimate = estimate_doubao_chat_tokens(info["list"], model) if is_chat else 0

        mrow = model_totals.get(model) or {"name": model, "points": 0.0, "count": 0}
        mrow["points"] += info["consumed"]
        mrow["count"] += 1
        model_totals[model] = mrow

        drow = daily_map.get(day) or {
            "key": day,
            "points": 0.0,
            "chatPoints": 0.0,
            "chatListPoints": 0.0,
            "estimatedTokens": 0,
            "count": 0,
            "chatCount": 0,
            "freeCount": 0,
            "chatFreeCount": 0,
            "savedPoints": 0.0,
            "slices": {},
        }
        drow["points"] += info["consumed"]
        if is_chat:
            drow["chatPoints"] += info["consumed"]
            drow["chatListPoints"] += info["list"]
            drow["estimatedTokens"] += estimate
        drow["count"] += 1
        if is_chat:
            drow["chatCount"] += 1
        if info["free"]:
            drow["freeCount"] += 1
        if is_chat and info["free"]:
            drow["chatFreeCount"] += 1
        drow["savedPoints"] += info["saved"]

        cell = drow["slices"].get(model) or {
            "model": model,
            "points": 0.0,
            "chatPoints": 0.0,
            "chatListPoints": 0.0,
            "estimatedTokens": 0,
            "multiplier": doubao_model_multiplier(model),
            "tokensPerPoint": doubao_model_tokens_per_point(model),
            "count": 0,
            "chatCount": 0,
            "freeCount": 0,
            "chatFreeCount": 0,
            "savedPoints": 0.0,
        }
        cell["points"] += info["consumed"]
        if is_chat:
            cell["chatPoints"] += info["consumed"]
            cell["chatListPoints"] += info["list"]
            cell["estimatedTokens"] += estimate
        cell["count"] += 1
        if is_chat:
            cell["chatCount"] += 1
        if info["free"]:
            cell["freeCount"] += 1
        if is_chat and info["free"]:
            cell["chatFreeCount"] += 1
        cell["savedPoints"] += info["saved"]
        drow["slices"][model] = cell
        daily_map[day] = drow

    models = [
        row["name"] for row in sorted(
            model_totals.values(), key=lambda r: (-r["points"], -r["count"], r["name"])
        )
    ]
    buckets = []
    for day in sorted(daily_map.keys()):
        drow = daily_map[day]
        slices = []
        for name in models:
            cell = drow["slices"].get(name)
            if not cell:
                continue
            slices.append(dict(cell))
        buckets.append({
            "key": day,
            "date": day,
            "label": day[5:] if len(day) >= 10 else day,
            "points": drow["points"],
            "chatPoints": drow["chatPoints"],
            "chatListPoints": drow["chatListPoints"],
            "estimatedTokens": drow["estimatedTokens"],
            "count": drow["count"],
            "chatCount": drow["chatCount"],
            "freeCount": drow["freeCount"],
            "chatFreeCount": drow["chatFreeCount"],
            "savedPoints": drow["savedPoints"],
            "slices": slices,
        })
    return {"hourly": False, "models": models, "buckets": buckets}


# ---------- 图表与账号对比（对齐 report.js） ----------


def chart_caption(hourly: bool, keys) -> str:
    kind = "按小时 Token" if hourly else "按日 Token"
    if not keys:
        return f"{kind}（本地时间）"
    first, last = keys[0], keys[-1]
    if first == last:
        return f"{kind}（本地时间 · {first}）"
    if hourly and first[:10] == last[:10]:
        return f"{kind}（本地时间 · {first[:10]} {first[11:]}–{last[11:]}）"
    return f"{kind}（本地时间 · {first} 至 {last}）"


def build_usage_chart(events, hourly: bool, hidden_models=None) -> dict:
    events = events if isinstance(events, list) else []
    hidden = set(hidden_models or [])
    totals: dict[str, dict] = {}
    for ev in events:
        name = str(ev.get("model") or "").strip() or "—"
        row = totals.get(name) or {"name": name, "tokens": 0.0, "cents": 0.0, "count": 0, "cny": 0.0}
        row["tokens"] += _js_num(ev.get("tokens")) or 0.0
        row["cents"] += cost_cents(ev)
        row["count"] += 1
        row["cny"] += _js_num(ev.get("allocated_cny")) or 0.0
        totals[name] = row
    models = [
        row["name"] for row in sorted(
            totals.values(), key=lambda r: (-r["tokens"], -r["cents"], -r["count"], r["name"])
        )
    ]
    if not events:
        return {"hourly": bool(hourly), "caption": chart_caption(hourly, []), "models": models, "buckets": []}
    visible = [name for name in models if name not in hidden]
    stamps = [int(_js_num(ev.get("timestamp_ms")) or 0) for ev in events]
    min_ts, max_ts = min(stamps), max(stamps)
    if hourly:
        last = hour_floor(max_ts)
        first = hour_floor(min_ts)
        if (last - first) / MS_HOUR + 1 > 48:
            first = last - 47 * MS_HOUR
        keys = []
        t = first
        while t <= last:
            keys.append(event_hour_key(t))
            t += MS_HOUR
    else:
        last = day_floor(max_ts)
        first = day_floor(min_ts)
        keys = []
        t = first
        while t <= last:
            keys.append(event_date(t))
            t += MS_DAY
    key_set = set(keys)
    cells: dict[tuple[str, str], dict] = {}
    visible_set = set(visible)
    for ev in events:
        key = event_hour_key(ev.get("timestamp_ms")) if hourly else event_date(ev.get("timestamp_ms"))
        if key not in key_set:
            continue
        name = str(ev.get("model") or "").strip() or "—"
        if name not in visible_set:
            continue
        cell = cells.get((key, name)) or {"tokens": 0.0, "cents": 0.0, "count": 0, "cny": 0.0}
        cell["tokens"] += _js_num(ev.get("tokens")) or 0.0
        cell["cents"] += cost_cents(ev)
        cell["count"] += 1
        cell["cny"] += _js_num(ev.get("allocated_cny")) or 0.0
        cells[(key, name)] = cell
    multi_day = hourly and keys[0][:10] != keys[-1][:10]
    buckets = []
    for key in keys:
        slices = []
        tokens = cents = cny = 0.0
        count = 0
        for name in visible:
            cell = cells.get((key, name))
            if not cell or not (cell["tokens"] > 0 or cell["cents"] > 0 or cell["count"] > 0 or cell["cny"] > 0):
                continue
            slices.append({
                "model": name,
                "tokens": cell["tokens"],
                "cents": cell["cents"],
                "count": cell["count"],
                "cny": cell["cny"],
            })
            tokens += cell["tokens"]
            cents += cell["cents"]
            count += cell["count"]
            cny += cell["cny"]
        if not hourly:
            label = key[5:] if len(key) >= 10 else key
        else:
            hour = key[11:13] if len(key) >= 13 else key
            label = f"{key[5:10]} {hour}" if multi_day else hour
        buckets.append({"key": key, "label": label, "tokens": tokens, "cents": cents, "count": count, "cny": cny, "slices": slices})
    return {"hourly": bool(hourly), "caption": chart_caption(hourly, keys), "models": models, "buckets": buckets}


def sanitize_channel(raw) -> str:
    text = str(raw or "")
    key = text.strip().lower()
    key = re.sub(r"[-\s]", "", key)
    if key in ("self_pay", "self", "selfpay") or raw == "自费":
        return "self_pay"
    if key in ("third_party", "third", "thirdparty") or raw == "第三方":
        return "third_party"
    return ""


def channel_label(channel) -> str:
    key = sanitize_channel(channel)
    if key == "self_pay":
        return "自费"
    if key == "third_party":
        return "第三方"
    return "未标"


def compare_window_meta(source) -> str:
    if source == "cycle":
        return "本周期"
    if source == "validity":
        return "有效期"
    return "近30天"


def compare_category(count, tokens, cny) -> dict:
    denom = tokens / 1_000_000.0 if tokens > 0 else 0.0
    return {
        "count": count,
        "tokens": tokens,
        "cny": cny,
        "cny_per_million": (max(0.0, cny) / denom) if denom > 1e-12 else None,
        "cny_per_request": (max(0.0, cny) / count) if count > 0 else None,
    }


def build_account_compare(items, now_ms) -> dict:
    now = int(now_ms if now_ms is not None else datetime.now(timezone.utc).timestamp() * 1000)
    rows = []
    for item in items or []:
        acc = (item or {}).get("account") or {}
        spend = (item or {}).get("spend") or {}
        win = compare_window(acc, now)
        days = window_days(win["start"], win["end"])
        events = []
        for ev in (item or {}).get("events") or []:
            ts = _js_num(ev.get("timestamp_ms"))
            if ts is not None and win["start"] <= ts <= win["end"]:
                events.append(ev)
        rate_in = spend.get("usd_cny_rate") if "usd_cny_rate" in spend else DEFAULT_RATE
        rate = clamp_rate(rate_in)
        monthly = resolve_monthly(spend.get("monthly_plan_usd"), spend.get("membership_type") or acc.get("membership_type"))
        actual_in = spend.get("actual_cny") if "actual_cny" in spend else acc.get("actual_cny")
        actual = clamp_actual(actual_in)
        uses_actual = actual > 0
        plan = actual if uses_actual else monthly * rate
        daily = plan / HOLDING_DAYS if plan > 0 else 0.0
        window_plan = daily * days
        if uses_actual:
            window_plan = min(window_plan, actual)
        remaining_raw = _js_num(acc.get("last_remaining"))
        quota_remaining = quota_used = actual_cost = None
        if remaining_raw is not None:
            quota_remaining = round(min(100.0, max(0.0, remaining_raw)), 2)
            quota_used = round(100.0 - quota_remaining, 2)
            actual_cost = round(max(0.0, plan) * quota_used / 100.0, 4)
        pool = [ev for ev in events if cost_pool(ev.get("kind"), uses_actual)]
        included_sum = sum(cost_cents(ev) for ev in pool)
        cats = {
            "first_party": {"count": 0, "tokens": 0.0, "cny": 0.0},
            "api": {"count": 0, "tokens": 0.0, "cny": 0.0},
            "grok_bot": {"count": 0, "tokens": 0.0, "cny": 0.0},
        }
        on_demand_cny = total_cny = total_tokens = 0.0
        for ev in events:
            amount = allocate_event(ev, included_sum, len(pool), window_plan, rate, uses_actual)
            total_cny += amount
            tokens = _js_num(ev.get("tokens")) or 0.0
            total_tokens += tokens
            if str(ev.get("kind") or "") == "on_demand":
                on_demand_cny += amount
            bucket = model_category(ev.get("model"))
            row = cats.get(bucket) or {"count": 0, "tokens": 0.0, "cny": 0.0}
            row["count"] += 1
            row["tokens"] += tokens
            row["cny"] += amount
            cats[bucket] = row
        category = lambda name: compare_category(cats[name]["count"], cats[name]["tokens"], cats[name]["cny"])
        denom = total_tokens / 1_000_000.0 if total_tokens > 0 else 0.0
        channel = sanitize_channel(acc.get("channel"))
        label_text = str(acc.get("label") or "").strip()
        account_id = str(acc.get("id") or (item or {}).get("account_id") or "")
        rows.append({
            "account_id": account_id,
            "label": label_text or account_id,
            "channel": channel,
            "channel_label": channel_label(channel),
            "membership_type": str(acc.get("membership_type") or ""),
            "window_label": compare_window_meta(win["source"]),
            "window_source": win["source"],
            "window_days": days,
            "plan_cny": plan,
            "daily_holding_cny": daily,
            "window_plan_cny": window_plan,
            "quota_remaining_percent": quota_remaining,
            "quota_used_percent": quota_used,
            "actual_cost_cny": actual_cost,
            "on_demand_cny": on_demand_cny,
            "total_cny": total_cny,
            "event_count": len(events),
            "total_tokens": total_tokens,
            "cny_per_million": (max(0.0, total_cny) / denom) if denom > 1e-12 else 0.0,
            "cny_per_request": (max(0.0, total_cny) / len(events)) if events else 0.0,
            "first_party": category("first_party"),
            "api": category("api"),
            "grok_bot": category("grok_bot"),
            "has_token": (item or {}).get("has_token") is not False,
            "last_error": (item or {}).get("last_error") or "",
        })
    groups = []
    for channel in ("self_pay", "third_party", ""):
        bucket = [row for row in rows if row["channel"] == channel]
        if not bucket:
            continue
        def sum_cat(name):
            return compare_category(
                sum(row[name]["count"] for row in bucket),
                sum(row[name]["tokens"] for row in bucket),
                sum(row[name]["cny"] for row in bucket),
            )
        actual_values = [row["actual_cost_cny"] for row in bucket if row["actual_cost_cny"] is not None]
        groups.append({
            "channel": channel,
            "channel_label": channel_label(channel),
            "rows": bucket,
            "daily_holding_cny": sum(row["daily_holding_cny"] for row in bucket),
            "total_cny": sum(row["total_cny"] for row in bucket),
            "actual_cost_cny": round(sum(actual_values), 4) if actual_values else None,
            "event_count": sum(row["event_count"] for row in bucket),
            "total_tokens": sum(row["total_tokens"] for row in bucket),
            "first_party": sum_cat("first_party"),
            "api": sum_cat("api"),
            "grok_bot": sum_cat("grok_bot"),
        })
    return {"rows": rows, "groups": groups, "holding_days": HOLDING_DAYS}


# ---------- 明细入库（写路径与查询前自动重建） ----------


def _num_or_none(value):
    if isinstance(value, bool) or value is None:
        return None
    if isinstance(value, (int, float)) and math.isfinite(value):
        return float(value)
    return None


def rebuild_detail_index_locked(conn, user_id: str, revision: int) -> None:
    """按账号 JSON payload 全量重建两张明细表；调用方持有 lock 并负责 commit。"""
    conn.execute("DELETE FROM sync_cursor_events WHERE user_id = ?", (user_id,))
    conn.execute("DELETE FROM sync_doubao_records WHERE user_id = ?", (user_id,))
    event_rows = []
    for row in conn.execute("SELECT account_id, payload FROM sync_store_usage WHERE user_id = ?", (user_id,)):
        body = _load_json(row["payload"])
        if not isinstance(body, dict):
            continue
        account_id = str(row["account_id"])
        for scope, field in (("mine", "events"), ("team", "team_events")):
            events = body.get(field)
            if not isinstance(events, list):
                continue
            for ev in events:
                if not isinstance(ev, dict):
                    continue
                key = _event_key(ev)
                if not key:
                    continue
                ts = _int(ev.get("timestamp_ms"), 0)
                event_rows.append((
                    user_id, account_id, scope, key, ts,
                    str(ev.get("model") or ""), str(ev.get("kind") or ""), str(ev.get("user_email") or ""),
                    _int(ev.get("tokens"), 0), _int(ev.get("input_tokens"), 0), _int(ev.get("output_tokens"), 0),
                    _int(ev.get("cache_write_tokens"), 0), _int(ev.get("cache_read_tokens"), 0),
                    _num_or_none(ev.get("charged_cents")), _num_or_none(ev.get("total_cents")),
                    1 if _truthy(ev.get("is_headless")) else 0,
                    1 if _truthy(ev.get("is_chargeable")) else 0,
                    json.dumps(ev, ensure_ascii=False, separators=(",", ":")),
                ))
    if event_rows:
        conn.executemany(
            "INSERT OR REPLACE INTO sync_cursor_events "
            "(user_id, account_id, scope, event_key, ts, model, kind, user_email, tokens, input_tokens, output_tokens, "
            "cache_write_tokens, cache_read_tokens, charged_cents, total_cents, is_headless, is_chargeable, payload) "
            "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
            event_rows,
        )
    doubao_rows = []
    for row in conn.execute("SELECT account_id, payload FROM sync_store_doubao_usage WHERE user_id = ?", (user_id,)):
        body = _load_json(row["payload"])
        if not isinstance(body, dict):
            continue
        account_id = str(row["account_id"])
        records = body.get("records")
        if not isinstance(records, list):
            continue
        for rec in records:
            if not isinstance(rec, dict):
                continue
            rid = str(rec.get("id") or "")
            ts = _int(rec.get("timestamp_ms"), 0)
            if not rid or ts <= 0:
                continue
            doubao_rows.append((
                user_id, account_id, rid, ts,
                str(rec.get("model") or ""), str(rec.get("kind") or ""), str(rec.get("title") or ""),
                json.dumps(rec, ensure_ascii=False, separators=(",", ":")),
            ))
    if doubao_rows:
        conn.executemany(
            "INSERT OR REPLACE INTO sync_doubao_records "
            "(user_id, account_id, record_key, ts, model, kind, title, payload) VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
            doubao_rows,
        )
    conn.execute(
        "INSERT INTO sync_detail_index (user_id, revision, indexed_at) VALUES (?, ?, ?) "
        "ON CONFLICT(user_id) DO UPDATE SET revision = excluded.revision, indexed_at = excluded.indexed_at",
        (user_id, int(revision), now_iso()),
    )


def ensure_detail_index(user_id: str) -> None:
    with lock():
        conn = get_conn()
        meta = conn.execute("SELECT revision FROM sync_store WHERE user_id = ?", (user_id,)).fetchone()
        revision = int(meta["revision"]) if meta else 0
        state = conn.execute("SELECT revision FROM sync_detail_index WHERE user_id = ?", (user_id,)).fetchone()
        if state is not None and int(state["revision"]) == revision:
            return
        rebuild_detail_index_locked(conn, user_id, revision)
        conn.commit()


# ---------- 元数据 / 下拉选项 ----------


def _read_meta(conn, user_id: str) -> dict:
    meta_row = conn.execute("SELECT * FROM sync_store WHERE user_id = ?", (user_id,)).fetchone()
    if meta_row is None:
        return {
            "revision": 0, "updated_at": "", "active_account_id": "", "active_account_updated_at": "",
            "device_id": "", "settings": {}, "accounts": [], "deleted": [], "doubao_accounts": [],
        }
    accounts = []
    for row in conn.execute("SELECT payload FROM sync_store_accounts WHERE user_id = ? ORDER BY account_id", (user_id,)):
        item = _load_json(row["payload"])
        if isinstance(item, dict):
            accounts.append(item)
    deleted = [
        {"id": row["account_id"], "deleted_at": row["deleted_at"]}
        for row in conn.execute(
            "SELECT account_id, deleted_at FROM sync_store_deleted WHERE user_id = ? ORDER BY account_id", (user_id,)
        )
    ]
    doubao_accounts = []
    for row in conn.execute("SELECT payload FROM sync_store_doubao_accounts WHERE user_id = ? ORDER BY account_id", (user_id,)):
        item = _load_json(row["payload"])
        if isinstance(item, dict):
            doubao_accounts.append(item)
    settings = _load_json(meta_row["settings_json"]) if meta_row["settings_json"] else None
    return {
        "revision": int(meta_row["revision"]),
        "updated_at": str(meta_row["updated_at"] or ""),
        "active_account_id": str(meta_row["active_account_id"] or ""),
        "active_account_updated_at": str(meta_row["active_account_updated_at"] or ""),
        "device_id": str(meta_row["device_id"] or ""),
        "settings": settings if isinstance(settings, dict) else {},
        "accounts": accounts,
        "deleted": deleted,
        "doubao_accounts": doubao_accounts,
    }


def _team_available(conn, user_id: str, accounts) -> bool:
    for acc in accounts:
        m = str((acc or {}).get("membership_type") or "").strip().lower()
        if m in ("team", "teams", "business", "enterprise", "enterprise_trial"):
            return True
    row = conn.execute(
        "SELECT 1 FROM sync_cursor_events WHERE user_id = ? AND scope = 'team' LIMIT 1", (user_id,)
    ).fetchone()
    return row is not None


def _cursor_model_options(conn, user_id: str) -> dict:
    scope_totals = {"mine": {}, "team": {}}
    by_account = {"mine": {}, "team": {}}
    for row in conn.execute(
        "SELECT account_id, scope, model, SUM(tokens) AS tokens FROM sync_cursor_events "
        "WHERE user_id = ? AND TRIM(model) <> '' GROUP BY account_id, scope, model",
        (user_id,),
    ):
        scope = row["scope"] if row["scope"] in ("mine", "team") else "mine"
        name = str(row["model"])
        tokens = float(row["tokens"] or 0)
        scope_totals[scope][name] = scope_totals[scope].get(name, 0.0) + tokens
        acc_map = by_account[scope].setdefault(str(row["account_id"]), {})
        acc_map[name] = acc_map.get(name, 0.0) + tokens
    out = {}
    for scope in ("mine", "team"):
        def ordered(mapping):
            return [name for name, _ in sorted(mapping.items(), key=lambda kv: (-kv[1], kv[0]))]
        out[scope] = {
            "all": ordered(scope_totals[scope]),
            "by_account": {aid: ordered(mapping) for aid, mapping in by_account[scope].items()},
        }
    return out


def _doubao_usage_accounts(conn, user_id: str) -> list[dict]:
    out = []
    seen = set()
    for row in conn.execute("SELECT account_id, payload FROM sync_store_doubao_usage WHERE user_id = ? ORDER BY account_id", (user_id,)):
        body = _load_json(row["payload"])
        aid = str(row["account_id"])
        if aid in seen:
            continue
        seen.add(aid)
        label = str((body or {}).get("label") or aid) if isinstance(body, dict) else aid
        out.append({"account_id": aid, "label": label})
    return out


def _doubao_model_options(conn, user_id: str) -> dict:
    all_counts: dict[str, int] = {}
    by_account: dict[str, dict[str, int]] = {}
    for row in conn.execute(
        "SELECT account_id, model FROM sync_doubao_records WHERE user_id = ? AND TRIM(model) <> ''", (user_id,)
    ):
        name = str(row["model"]).strip()
        if not name:
            continue
        account_id = str(row["account_id"])
        all_counts[name] = all_counts.get(name, 0) + 1
        acc_map = by_account.setdefault(account_id, {})
        acc_map[name] = acc_map.get(name, 0) + 1
    def ordered(mapping):
        return [name for name, _ in sorted(mapping.items(), key=lambda kv: (-kv[1], kv[0]))]
    return {"all": ordered(all_counts), "by_account": {aid: ordered(mapping) for aid, mapping in by_account.items()}}


def _doubao_monthly_by_account(conn, user_id: str, now_ms: int) -> list[dict]:
    # 东八区当前自然月
    y, m, _, _, _ = _parts8h(now_ms)
    month_start = int(datetime(int(y), int(m), 1, tzinfo=CST).timestamp() * 1000)
    next_year, next_month = (int(y) + 1, 1) if int(m) == 12 else (int(y), int(m) + 1)
    month_end = int(datetime(next_year, next_month, 1, tzinfo=CST).timestamp() * 1000)
    out: dict[str, dict] = {}
    for row in conn.execute(
        "SELECT account_id, payload FROM sync_doubao_records WHERE user_id = ? AND ts >= ? AND ts < ?",
        (user_id, month_start, month_end),
    ):
        rec = _load_json(row["payload"])
        if not isinstance(rec, dict):
            continue
        aid = str(row["account_id"])
        item = out.setdefault(aid, {"account_id": aid, "count": 0, "points": 0.0})
        item["count"] += 1
        item["points"] += doubao_cost(rec)["consumed"]
    return sorted(out.values(), key=lambda r: r["account_id"])


def query_bootstrap(user_id: str) -> dict:
    ensure_detail_index(user_id)
    with lock():
        conn = get_conn()
        meta = _read_meta(conn, user_id)
        settings = meta["settings"] or {}
        cursor_event_count = conn.execute(
            "SELECT COUNT(*) AS c, MIN(ts) AS min_ts, MAX(ts) AS max_ts FROM sync_cursor_events WHERE user_id = ? AND scope = 'mine'",
            (user_id,),
        ).fetchone()
        doubao_count = conn.execute(
            "SELECT COUNT(*) AS c, MIN(ts) AS min_ts, MAX(ts) AS max_ts FROM sync_doubao_records WHERE user_id = ?",
            (user_id,),
        ).fetchone()
        query_meta = {
            "cursor": {
                "team_available": _team_available(conn, user_id, meta["accounts"]),
                "event_count": int(cursor_event_count["c"] or 0),
                "min_ts": int(cursor_event_count["min_ts"] or 0),
                "max_ts": int(cursor_event_count["max_ts"] or 0),
                "model_options": _cursor_model_options(conn, user_id),
            },
            "doubao": {
                "accounts": _doubao_usage_accounts(conn, user_id),
                "record_count": int(doubao_count["c"] or 0),
                "min_ts": int(doubao_count["min_ts"] or 0),
                "max_ts": int(doubao_count["max_ts"] or 0),
                "model_options": _doubao_model_options(conn, user_id),
                "monthly_by_account": _doubao_monthly_by_account(conn, user_id, int(datetime.now(timezone.utc).timestamp() * 1000)),
            },
        }
    snapshot = {
        "version": 1,
        "updated_at": meta["updated_at"],
        "device_id": meta["device_id"],
        "active_account_id": meta["active_account_id"],
        "active_account_updated_at": meta["active_account_updated_at"],
        "accounts": meta["accounts"],
        "deleted": meta["deleted"],
        "settings": settings,
        "usage": None,
        "doubao_usage": None,
        "doubao_accounts": meta["doubao_accounts"],
    }
    return {
        "revision": meta["revision"],
        "updated_at": meta["updated_at"],
        "snapshot": snapshot,
        "query_meta": query_meta,
    }


# ---------- 明细查询 ----------


def _int_param(params: dict, key: str, default: int) -> int:
    try:
        return int(str(params.get(key, default)).strip())
    except (TypeError, ValueError):
        return default


def _page_params(params: dict, total: int) -> tuple[int, int, int]:
    """返回 (page, page_size, total_pages)；page_size=0 表示导出全部。"""
    raw_size = _int_param(params, "page_size", 50)
    if raw_size == 0:
        return 1, 0, 1
    page_size = min(max(raw_size, 1), 500)
    total_pages = max(1, math.ceil(total / page_size)) if total > 0 else 1
    page = min(max(_int_param(params, "page", 1), 1), total_pages)
    return page, page_size, total_pages


def _sort_dir(params: dict) -> int:
    return 1 if str(params.get("dir") or "desc").lower() == "asc" else -1


def _compare_value(a, b) -> int:
    if isinstance(a, str) or isinstance(b, str):
        sa, sb = str(a or ""), str(b or "")
        la, lb = sa.lower(), sb.lower()
        if la != lb:
            return -1 if la < lb else 1
        if sa != sb:
            return -1 if sa < sb else 1
        return 0
    if a == b:
        return 0
    return -1 if a < b else 1


def _sorted_events(events, sort_key: str, dir_sign: int, value_of):
    def cmp(a, b):
        va, vb = value_of(a), value_of(b)
        c = _compare_value(va, vb)
        if c != 0:
            return c * dir_sign
        ta = _js_num(a.get("timestamp_ms")) or 0.0
        tb = _js_num(b.get("timestamp_ms")) or 0.0
        if tb > ta:
            return 1
        if tb < ta:
            return -1
        return 0
    return sorted(events, key=cmp_to_key(cmp))


def _event_out(row, account_label: str, user_id: str, scope: str) -> dict:
    ev = _load_json(row["payload"])
    if not isinstance(ev, dict):
        ev = {}
    ev.pop("owning_user", None)
    account_id = str(row["account_id"])
    key_src = f"{user_id}|{account_id}|{scope}|{row['event_key']}"
    ev["id"] = hashlib.sha1(key_src.encode("utf-8")).hexdigest()[:16]
    ev["_accountId"] = account_id
    ev["_accountLabel"] = account_label or account_id
    return ev


def _scope_account(accounts, active_account_id: str, account_filter: str):
    if account_filter and account_filter != "all":
        for acc in accounts:
            if str(acc.get("id") or "") == account_filter:
                return acc
        return None
    for acc in accounts:
        if str(acc.get("id") or "") == active_account_id:
            return acc
    return accounts[0] if accounts else None


def _spend_and_allocation(account, settings) -> tuple[dict, dict | None]:
    settings = settings or {}
    account = account or {}
    if "actual_cny" in account and account.get("actual_cny") is not None:
        actual = account.get("actual_cny")
    else:
        actual = settings.get("actual_cny")
    spend = {
        "monthly_plan_usd": settings.get("monthly_plan_usd"),
        "usd_cny_rate": settings.get("usd_cny_rate"),
        "actual_cny": actual,
        "membership_type": account.get("membership_type") or "",
    }
    allocation = {
        "account_kind": account.get("account_kind"),
        "temp_start_at": account.get("temp_start_at"),
        "temp_valid_days": account.get("temp_valid_days"),
        "temp_valid_hours": account.get("temp_valid_hours"),
        "billing_cycle_start": account.get("billing_cycle_start"),
        "billing_cycle_end": account.get("billing_cycle_end"),
    } if account else None
    return spend, allocation


def query_cursor(user_id: str, params: dict) -> dict:
    ensure_detail_index(user_id)
    now_ms = int(datetime.now(timezone.utc).timestamp() * 1000)
    account_filter = str(params.get("account_id") or "all").strip() or "all"
    with lock():
        conn = get_conn()
        meta = _read_meta(conn, user_id)
        accounts = meta["accounts"]
        settings = meta["settings"] or {}
        team_available = _team_available(conn, user_id, accounts)
        scope = "team" if (team_available and str(params.get("scope") or "mine") == "team") else "mine"
        account = _scope_account(accounts, meta["active_account_id"], account_filter)
        spend, allocation = _spend_and_allocation(account, settings)

        label_by_id = {str(acc.get("id") or ""): str(acc.get("label") or acc.get("id") or "") for acc in accounts}
        start_date, end_date, _ = normalize_range(params.get("start"), params.get("end"))
        start_ms = date_start_ms(start_date)
        end_ms = date_start_ms(end_date)
        end_excl = end_ms + MS_DAY if end_ms is not None else None
        kind = str(params.get("kind") or "").strip().lower()
        model = str(params.get("model") or "").strip()
        cloud = str(params.get("cloud") or "").strip().lower()

        sql = (
            "SELECT account_id, scope, event_key, ts, payload FROM sync_cursor_events "
            "WHERE user_id = ? AND scope = ?"
        )
        args: list = [user_id, scope]
        if account_filter != "all":
            sql += " AND account_id = ?"
            args.append(account_filter)
        if kind:
            sql += " AND LOWER(kind) = ?"
            args.append(kind)
        if model:
            sql += " AND model = ?"
            args.append(model)
        if cloud == "local":
            sql += " AND is_headless = 0"
        elif cloud == "cloud":
            sql += " AND is_headless = 1"
        if start_ms is not None:
            sql += " AND ts >= ?"
            args.append(start_ms)
        if end_excl is not None:
            sql += " AND ts < ?"
            args.append(end_excl)
        sql += " ORDER BY ts DESC"
        rows = conn.execute(sql, args).fetchall()
        events = [
            _event_out(row, label_by_id.get(str(row["account_id"]), str(row["account_id"])), user_id, scope)
            for row in rows
        ]

        # 下拉里的模型列表：按账号/范围的全量事件（不受日期、筛选影响），保持原页面行为
        has_user = scope == "team"
        if not has_user:
            sql_u = "SELECT 1 FROM sync_cursor_events WHERE user_id = ? AND scope = ? AND TRIM(user_email) <> ''"
            args_u: list = [user_id, scope]
            if account_filter != "all":
                sql_u += " AND account_id = ?"
                args_u.append(account_filter)
            sql_u += " LIMIT 1"
            has_user = conn.execute(sql_u, args_u).fetchone() is not None

        model_options_all = _cursor_model_options(conn, user_id)[scope]
        if account_filter == "all":
            model_names = model_options_all["all"]
        else:
            model_names = model_options_all["by_account"].get(account_filter, [])
        revision = meta["revision"]
        updated_at = meta["updated_at"]

    flt = {
        "kind": params.get("kind") or "",
        "category": params.get("category") or "",
        "model": params.get("model") or "",
        "headless": False if cloud == "local" else True if cloud == "cloud" else None,
        "search": params.get("search") or "",
        "startDate": start_date,
        "endDate": end_date,
    }
    report = build_report(events, flt, spend, allocation, now_ms)
    selected = report.pop("events")
    sort_key = str(params.get("sort") or "date")
    dir_sign = _sort_dir(params)

    def value_of(ev):
        if sort_key == "account":
            return str(ev.get("_accountLabel") or "")
        if sort_key == "user":
            return str(ev.get("user_email") or "")
        if sort_key == "kind":
            return kind_label(ev.get("kind"))
        if sort_key == "model":
            return str(ev.get("model") or "")
        if sort_key == "tokens":
            return _js_num(ev.get("tokens")) or 0.0
        if sort_key == "cost":
            return cost_cents(ev)
        if sort_key == "cny":
            return _js_num(ev.get("allocated_cny")) or 0.0
        if sort_key == "cloud":
            return 1 if _truthy(ev.get("is_headless")) else 0
        return _js_num(ev.get("timestamp_ms")) or 0.0

    ordered = _sorted_events(selected, sort_key, dir_sign, value_of)
    page, page_size, total_pages = _page_params(params, len(ordered))
    page_events = ordered if page_size == 0 else ordered[(page - 1) * page_size: page * page_size]
    usage_charts = {
        "daily": build_usage_chart(selected, False),
        "hourly": build_usage_chart(selected, True),
    }
    report["revision"] = revision
    return {
        "revision": revision,
        "updated_at": updated_at,
        "page": page,
        "page_size": page_size,
        "total_pages": total_pages,
        "total": len(ordered),
        "has_user": bool(has_user),
        "team_scope": scope == "team",
        "model_names": model_names,
        "report": report,
        "events": page_events,
        "usage_charts": usage_charts,
    }


def query_doubao(user_id: str, params: dict) -> dict:
    ensure_detail_index(user_id)
    account_filter = str(params.get("account_id") or "all").strip() or "all"
    with lock():
        conn = get_conn()
        meta = _read_meta(conn, user_id)
        revision = meta["revision"]
        updated_at = meta["updated_at"]
        accounts_list = _doubao_usage_accounts(conn, user_id)
        label_by_id = {item["account_id"]: item["label"] for item in accounts_list}
        # 额度账号可能还没有明细，也带上 label，保持一致
        for acc in meta["doubao_accounts"]:
            aid = str(acc.get("id") or "")
            if aid and aid not in label_by_id and acc.get("label"):
                label_by_id[aid] = str(acc.get("label"))

        start_date, end_date, _ = normalize_range(params.get("start"), params.get("end"))
        start_ms = date_start_ms(start_date)
        end_ms = date_start_ms(end_date)
        end_excl = end_ms + MS_DAY if end_ms is not None else None
        sql = "SELECT account_id, record_key, ts, payload FROM sync_doubao_records WHERE user_id = ?"
        args: list = [user_id]
        if account_filter != "all":
            sql += " AND account_id = ?"
            args.append(account_filter)
        if start_ms is not None:
            sql += " AND ts >= ?"
            args.append(start_ms)
        if end_excl is not None:
            sql += " AND ts < ?"
            args.append(end_excl)
        sql += " ORDER BY ts DESC"
        rows = conn.execute(sql, args).fetchall()
        model_options = _doubao_model_options(conn, user_id)
        model_names = model_options["all"] if account_filter == "all" else model_options["by_account"].get(account_filter, [])

    records = []
    for row in rows:
        raw = _load_json(row["payload"])
        if not isinstance(raw, dict) or not raw.get("id"):
            continue
        ts = _js_num(raw.get("timestamp_ms")) or 0.0
        if ts <= 0:
            continue
        aid = str(row["account_id"])
        label = label_by_id.get(aid, aid)
        cost = doubao_cost(raw)
        model_name = str(raw.get("model") or "")
        kind = normalize_doubao_kind(raw.get("kind"), model_name)
        records.append({
            "id": str(raw.get("id")),
            "timestamp_ms": int(ts),
            "model": model_name,
            "title": str(raw.get("title") or ""),
            "kind": kind,
            "source_code": str(raw.get("source_code") or ""),
            "source_name": str(raw.get("source_name") or ""),
            "cost_text": str(raw.get("cost_text") or ""),
            "original_cost_text": str(raw.get("original_cost_text") or ""),
            "discount_text": str(raw.get("discount_text") or ""),
            "category": _int(raw.get("category"), 0),
            "points": cost["consumed"],
            "list_points": cost["list"],
            "estimated_tokens": estimate_doubao_chat_tokens(cost["list"], model_name) if kind == "chat" else 0,
            "saved_points": cost["saved"],
            "is_free": cost["free"],
            "_accountId": aid,
            "_accountLabel": label,
        })

    d_type = str(params.get("type") or "").strip().lower()
    d_model = str(params.get("model") or "").strip()
    search = str(params.get("search") or "").strip().lower()
    filtered = []
    for rec in records:
        if d_type and rec["kind"] != d_type:
            continue
        if d_model and rec["model"] != d_model:
            continue
        if search:
            hay = " ".join([
                rec["title"], rec["model"], rec["source_name"], rec["source_code"],
                rec["cost_text"], rec["original_cost_text"], rec["discount_text"], rec["_accountLabel"],
            ]).lower()
            if search not in hay:
                continue
        filtered.append(rec)

    report = build_doubao_report(filtered)
    report["revision"] = revision
    sort_key = str(params.get("sort") or "date")
    dir_sign = _sort_dir(params)

    def value_of(rec):
        if sort_key == "account":
            return rec["_accountLabel"]
        if sort_key == "type":
            return _doubao_kind_label(rec["kind"])
        if sort_key == "model":
            return rec["model"]
        if sort_key == "title":
            return rec["title"]
        if sort_key == "source":
            return rec["source_name"] or rec["source_code"] or ""
        if sort_key == "cost":
            return _js_num(rec["points"]) or 0.0
        if sort_key == "tokens":
            return _js_num(rec.get("estimated_tokens")) or 0.0
        return _js_num(rec["timestamp_ms"]) or 0.0

    ordered = _sorted_events(filtered, sort_key, dir_sign, value_of)
    page, page_size, total_pages = _page_params(params, len(ordered))
    page_records = ordered if page_size == 0 else ordered[(page - 1) * page_size: page * page_size]
    return {
        "revision": revision,
        "updated_at": updated_at,
        "page": page,
        "page_size": page_size,
        "total_pages": total_pages,
        "total": len(ordered),
        "model_names": model_names,
        "report": report,
        "records": page_records,
        "usage_charts": {
            "daily": build_doubao_chart(filtered),
        },
    }


def query_compare(user_id: str) -> dict:
    ensure_detail_index(user_id)
    now_ms = int(datetime.now(timezone.utc).timestamp() * 1000)
    with lock():
        conn = get_conn()
        meta = _read_meta(conn, user_id)
        accounts = meta["accounts"]
        settings = meta["settings"] or {}
        items = []
        for acc in accounts:
            aid = str(acc.get("id") or "")
            rows = conn.execute(
                "SELECT account_id, scope, event_key, payload FROM sync_cursor_events "
                "WHERE user_id = ? AND account_id = ? AND scope = 'mine' ORDER BY ts DESC",
                (user_id, aid),
            ).fetchall()
            events = [
                _event_out(row, str(acc.get("label") or aid), user_id, "mine")
                for row in rows
            ]
            spend, _ = _spend_and_allocation(acc, settings)
            items.append({
                "account": acc,
                "account_id": aid,
                "events": events,
                "spend": spend,
                "has_token": acc.get("has_token"),
                "last_error": acc.get("last_error") or "",
            })
        report = build_account_compare(items, now_ms)
        return {"revision": meta["revision"], "updated_at": meta["updated_at"], "report": report}
