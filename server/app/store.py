"""明文明细：账号、删除记录、设置和用量各自一行。

明细采用“云端唯一数据源”模型：
- 旧客户端仍可整包 PUT /v1/store，服务端按账号/事件/记录合并，不会因为客户端只带局部数据而覆盖丢明细；
- 新客户端只 PUT 账号/设置（snapshot 省略 usage/doubao_usage），采集到的明细通过 POST /v1/store/ingest 增量合并；
- 多端采集用 sync_store_leases 表做互斥租约，同一用户同一时间只有一个设备负责采集明细。
"""

from __future__ import annotations

import json
import math
from datetime import datetime, timedelta, timezone

from fastapi import HTTPException

from .auth import now_iso
from .db import get_conn, lock
from .settings import MAX_STORE_BODY_BYTES

DOUBAO_MAX_RECORDS = 10000
CLIENT_LITE_HISTORY_DAYS = 8
CLIENT_LITE_MAX_HISTORY_POINTS = 600


def empty_snapshot() -> dict:
    return {
        "version": 1,
        "updated_at": "",
        "device_id": "",
        "active_account_id": "",
        "active_account_updated_at": "",
        "accounts": [],
        "deleted": [],
        "settings": None,
        "usage": None,
        "doubao_usage": None,
        "doubao_accounts": None,
    }


def _lite_usage_row(item: dict, cutoff_ts: float) -> tuple[dict | None, dict | None]:
    """客户端轻量视图：只保留近期 history 与事件水位元数据，不返回全量 events/豆包记录。"""
    aid = str(item.get("account_id") or "").strip()
    if not aid:
        return None, None
    history = []
    raw_history = item.get("history")
    if isinstance(raw_history, list):
        for point in raw_history:
            if not isinstance(point, dict) or not _num(point.get("ts")):
                continue
            if float(point["ts"]) < cutoff_ts:
                continue
            history.append(point)
    events = item.get("events")
    last_ts = 0
    owner_counts: dict[str, int] = {}
    if isinstance(events, list):
        for ev in events:
            if not isinstance(ev, dict):
                continue
            ts = _int(ev.get("timestamp_ms"), 0)
            if ts > last_ts:
                last_ts = ts
            owner = str(ev.get("owning_user") or "").strip()
            if owner:
                owner_counts[owner] = owner_counts.get(owner, 0) + 1
    owner = ""
    if owner_counts:
        owner = max(owner_counts.items(), key=lambda kv: (kv[1], kv[0]))[0]
    meta = {"last_timestamp_ms": last_ts, "owning_user": owner} if last_ts > 0 or owner else None
    if len(history) > CLIENT_LITE_MAX_HISTORY_POINTS:
        last_index = len(history) - 1
        max_points = CLIENT_LITE_MAX_HISTORY_POINTS
        sampled = []
        prev_idx = -1
        for i in range(max_points):
            idx = round(i * last_index / (max_points - 1))
            if idx == prev_idx:
                continue
            sampled.append(history[idx])
            prev_idx = idx
        history = sampled
    if history:
        row = {"account_id": aid, "history": history}
    elif meta is not None:
        row = {"account_id": aid, "history": []}
    else:
        row = None
    return row, meta


def read_snapshot(user_id: str, lite: bool = False) -> dict:
    with lock():
        conn = get_conn()
        meta_row = conn.execute("SELECT * FROM sync_store WHERE user_id = ?", (user_id,)).fetchone()
        if meta_row is None:
            return {"revision": 0, "updated_at": "", "snapshot": empty_snapshot()}
        accounts = []
        for row in conn.execute(
            "SELECT payload FROM sync_store_accounts WHERE user_id = ? ORDER BY account_id",
            (user_id,),
        ):
            item = _load_json(row["payload"])
            if isinstance(item, dict):
                accounts.append(item)
        deleted = [
            {"id": row["account_id"], "deleted_at": row["deleted_at"]}
            for row in conn.execute(
                "SELECT account_id, deleted_at FROM sync_store_deleted WHERE user_id = ? ORDER BY account_id",
                (user_id,),
            )
        ]
        usage = []
        doubao_usage = []
        event_meta: dict[str, dict] = {}
        cutoff_ts = datetime.now(timezone.utc).timestamp() - CLIENT_LITE_HISTORY_DAYS * 86400
        for row in conn.execute(
            "SELECT payload FROM sync_store_usage WHERE user_id = ? ORDER BY account_id",
            (user_id,),
        ):
            item = _load_json(row["payload"])
            if not isinstance(item, dict):
                continue
            if lite:
                lite_row, meta = _lite_usage_row(item, cutoff_ts)
                if lite_row is not None:
                    usage.append(lite_row)
                if meta is not None:
                    aid = str(item.get("account_id") or "").strip()
                    if aid:
                        event_meta[aid] = meta
            else:
                usage.append(item)
        if not lite:
            for row in conn.execute(
                "SELECT payload FROM sync_store_doubao_usage WHERE user_id = ? ORDER BY account_id",
                (user_id,),
            ):
                item = _load_json(row["payload"])
                if isinstance(item, dict):
                    doubao_usage.append(item)
        doubao_accounts = []
        for row in conn.execute(
            "SELECT payload FROM sync_store_doubao_accounts WHERE user_id = ? ORDER BY account_id",
            (user_id,),
        ):
            item = _load_json(row["payload"])
            if isinstance(item, dict):
                doubao_accounts.append(item)
        settings = _load_json(meta_row["settings_json"]) if meta_row["settings_json"] else None
        snapshot = {
            "version": 1,
            "updated_at": meta_row["updated_at"],
            "device_id": meta_row["device_id"],
            "active_account_id": meta_row["active_account_id"],
            "active_account_updated_at": meta_row["active_account_updated_at"],
            "accounts": accounts,
            "deleted": deleted,
            "settings": settings if isinstance(settings, dict) else None,
            "usage": usage or None,
            "doubao_usage": doubao_usage or None,
            "doubao_accounts": doubao_accounts or None,
        }
        if lite:
            snapshot["event_meta"] = event_meta or None
        return {"revision": int(meta_row["revision"]), "updated_at": meta_row["updated_at"], "snapshot": snapshot}


_SNAPSHOT_JSON_CACHE: dict[tuple[str, bool], tuple[int, str, bytes]] = {}
_SNAPSHOT_JSON_CACHE_LIMIT = 12


def _cache_snapshot_json(user_id: str, lite: bool, revision: int, updated_at: str, raw: bytes) -> None:
    key = (user_id, lite)
    if key not in _SNAPSHOT_JSON_CACHE and len(_SNAPSHOT_JSON_CACHE) >= _SNAPSHOT_JSON_CACHE_LIMIT:
        _SNAPSHOT_JSON_CACHE.pop(next(iter(_SNAPSHOT_JSON_CACHE)))
    _SNAPSHOT_JSON_CACHE[key] = (revision, updated_at, raw)


def read_snapshot_json(user_id: str, lite: bool = False) -> bytes:
    """返回已序列化的快照 JSON，跳过 FastAPI 的递归 jsonable_encoder；按 revision 缓存。"""
    key = (user_id, lite)
    with lock():
        conn = get_conn()
        meta = conn.execute("SELECT revision, updated_at FROM sync_store WHERE user_id = ?", (user_id,)).fetchone()
        if meta is not None:
            cached = _SNAPSHOT_JSON_CACHE.get(key)
            if cached and cached[0] == int(meta["revision"]) and cached[1] == str(meta["updated_at"] or ""):
                return cached[2]
    data = read_snapshot(user_id, lite=lite)
    raw = json.dumps(data, ensure_ascii=False, allow_nan=False, separators=(",", ":")).encode("utf-8")
    with lock():
        _cache_snapshot_json(user_id, lite, int(data.get("revision") or 0), str(data.get("updated_at") or ""), raw)
    return raw


def write_snapshot(user_id: str, revision: int, snapshot: dict, lite: bool = False) -> dict:
    payload = json.dumps(snapshot, ensure_ascii=False, separators=(",", ":"))
    if len(payload.encode("utf-8")) > MAX_STORE_BODY_BYTES:
        raise HTTPException(status_code=413, detail="同步数据过大")
    accounts_present = isinstance(snapshot.get("accounts"), list)
    accounts = _accounts(snapshot.get("accounts"))
    deleted = _deleted(snapshot.get("deleted"))
    incoming_usage_present = isinstance(snapshot.get("usage"), list)
    incoming_usage = {aid: body for aid, body in _usage(snapshot.get("usage"))}
    incoming_doubao_present = isinstance(snapshot.get("doubao_usage"), list)
    incoming_doubao = {aid: body for aid, body in _doubao_usage(snapshot.get("doubao_usage"), limit=DOUBAO_MAX_RECORDS)}
    incoming_doubao_accounts = _doubao_accounts(snapshot.get("doubao_accounts"))
    settings = snapshot.get("settings") if isinstance(snapshot.get("settings"), dict) else None
    stamp = now_iso()
    with lock():
        conn = get_conn()
        row = conn.execute("SELECT revision FROM sync_store WHERE user_id = ?", (user_id,)).fetchone()
        current = int(row["revision"]) if row else 0
        if int(revision) != current:
            raise HTTPException(status_code=409, detail="同步冲突，请重试")
        existing_accounts = {
            r["account_id"] for r in conn.execute(
                "SELECT account_id FROM sync_store_accounts WHERE user_id = ?", (user_id,)
            )
        }
        existing_usage = _load_payload_map(conn, "sync_store_usage", user_id)
        existing_doubao = _load_payload_map(conn, "sync_store_doubao_usage", user_id)
        existing_doubao_accounts = {
            r["account_id"]: _load_json(r["payload"]) for r in conn.execute(
                "SELECT account_id, payload FROM sync_store_doubao_accounts WHERE user_id = ?", (user_id,)
            )
        }
        account_ids = {aid for aid, _ in accounts} if accounts_present else existing_accounts
        # 豆包概要：旧客户端不带 doubao_accounts，保留云端已有行；带了就替换（空列表也按清空处理）。
        if "doubao_accounts" in snapshot and isinstance(snapshot.get("doubao_accounts"), list):
            patched_doubao_accounts = []
            for aid, body in incoming_doubao_accounts:
                prev = existing_doubao_accounts.get(aid) or {}
                if "quota_details" not in body and isinstance(prev.get("quota_details"), list):
                    body = dict(body)
                    body["quota_details"] = _clean_quota_details(prev.get("quota_details"))
                patched_doubao_accounts.append((aid, body))
            incoming_doubao_accounts = patched_doubao_accounts
            effective_doubao_account_ids = {aid for aid, _ in incoming_doubao_accounts}
            replace_doubao_accounts = True
        else:
            effective_doubao_account_ids = set(existing_doubao_accounts.keys())
            replace_doubao_accounts = False

        merged_usage: dict[str, dict] = {}
        # 服务端合并：已有明细 + 本次提交明细；账号被删除的明细随之清理。
        candidate_ids = set(existing_usage.keys()) | set(incoming_usage.keys())
        for aid in candidate_ids:
            if aid not in account_ids:
                continue
            existing_body = existing_usage.get(aid)
            incoming_body = incoming_usage.get(aid)
            if incoming_body is None:
                if existing_body is not None:
                    merged_usage[aid] = normalize_usage_row(existing_body, aid)
                continue
            merged_usage[aid] = merge_usage_payload(existing_body, incoming_body, aid)

        merged_doubao: dict[str, dict] = {}
        doubao_candidates = set(existing_doubao.keys()) | set(incoming_doubao.keys())
        for aid in doubao_candidates:
            if effective_doubao_account_ids and aid not in effective_doubao_account_ids:
                continue
            existing_body = existing_doubao.get(aid)
            incoming_body = incoming_doubao.get(aid)
            fallback_label = str((existing_doubao_accounts.get(aid) or {}).get("label") or "")
            if incoming_body is None:
                if existing_body is not None:
                    merged_doubao[aid] = normalize_doubao_row(existing_body, aid, fallback_label)
                continue
            if not incoming_body.get("label") and not (existing_body or {}).get("label"):
                incoming_body = dict(incoming_body)
                incoming_body["label"] = fallback_label
            merged_doubao[aid] = merge_doubao_payload(existing_body, incoming_body, aid)

        next_rev = current + 1
        conn.execute("DELETE FROM sync_store_accounts WHERE user_id = ?", (user_id,))
        conn.execute("DELETE FROM sync_store_deleted WHERE user_id = ?", (user_id,))
        conn.execute("DELETE FROM sync_store_usage WHERE user_id = ?", (user_id,))
        conn.execute("DELETE FROM sync_store_doubao_usage WHERE user_id = ?", (user_id,))
        if replace_doubao_accounts:
            conn.execute("DELETE FROM sync_store_doubao_accounts WHERE user_id = ?", (user_id,))
        for account_id, body in accounts:
            conn.execute(
                "INSERT INTO sync_store_accounts (user_id, account_id, payload) VALUES (?, ?, ?)",
                (user_id, account_id, json.dumps(body, ensure_ascii=False, separators=(",", ":"))),
            )
        for account_id, deleted_at in deleted:
            conn.execute(
                "INSERT INTO sync_store_deleted (user_id, account_id, deleted_at) VALUES (?, ?, ?)",
                (user_id, account_id, deleted_at),
            )
        for account_id, body in merged_usage.items():
            conn.execute(
                "INSERT INTO sync_store_usage (user_id, account_id, payload) VALUES (?, ?, ?)",
                (user_id, account_id, json.dumps(body, ensure_ascii=False, separators=(",", ":"))),
            )
        for account_id, body in merged_doubao.items():
            conn.execute(
                "INSERT INTO sync_store_doubao_usage (user_id, account_id, payload) VALUES (?, ?, ?)",
                (user_id, account_id, json.dumps(body, ensure_ascii=False, separators=(",", ":"))),
            )
        for account_id, body in incoming_doubao_accounts:
            conn.execute(
                "INSERT INTO sync_store_doubao_accounts (user_id, account_id, payload) VALUES (?, ?, ?)",
                (user_id, account_id, json.dumps(body, ensure_ascii=False, separators=(",", ":"))),
            )
        settings_json = json.dumps(settings, ensure_ascii=False, separators=(",", ":")) if settings else ""
        values = (
            next_rev,
            stamp,
            str(snapshot.get("active_account_id") or ""),
            str(snapshot.get("active_account_updated_at") or ""),
            str(snapshot.get("device_id") or ""),
            settings_json,
            user_id,
        )
        if row is None:
            conn.execute(
                "INSERT INTO sync_store (revision, updated_at, active_account_id, active_account_updated_at, device_id, settings_json, user_id) "
                "VALUES (?, ?, ?, ?, ?, ?, ?)",
                values,
            )
        else:
            conn.execute(
                "UPDATE sync_store SET revision = ?, updated_at = ?, active_account_id = ?, active_account_updated_at = ?, "
                "device_id = ?, settings_json = ? WHERE user_id = ?",
                values,
            )
        from .query import rebuild_detail_index_locked
        rebuild_detail_index_locked(conn, user_id, next_rev)
        conn.commit()
    stored = read_snapshot(user_id, lite=lite)
    stored["revision"] = next_rev
    stored["updated_at"] = stamp
    return stored


def _load_payload_map(conn, table: str, user_id: str) -> dict[str, dict]:
    result: dict[str, dict] = {}
    for r in conn.execute(f"SELECT account_id, payload FROM {table} WHERE user_id = ?", (user_id,)):
        item = _load_json(r["payload"])
        if isinstance(item, dict):
            result[r["account_id"]] = item
    return result


def _load_json(raw: str):
    try:
        return json.loads(raw)
    except (json.JSONDecodeError, TypeError):
        return None


def _num(value) -> bool:
    return isinstance(value, (int, float)) and not isinstance(value, bool)


def _int(value, default: int = 0) -> int:
    if isinstance(value, bool):
        return default
    if isinstance(value, int):
        return value
    if isinstance(value, float):
        return int(value)
    try:
        return int(value)
    except (TypeError, ValueError):
        return default


# ---------- 明细合并规则（与 Rust core 的 merge_usage_events / merge_usage_records 对齐） ----------


def merge_history(left, right) -> list:
    best: dict[int, dict] = {}
    for src in list(left or []) + list(right or []):
        if not isinstance(src, dict):
            continue
        ts = src.get("ts")
        if not _num(ts):
            continue
        key = round(float(ts) * 1000)
        replace = key not in best
        if not replace:
            prev = best[key]
            src_has_split = src.get("auto") is not None or src.get("api") is not None
            prev_has_split = prev.get("auto") is not None or prev.get("api") is not None
            if src_has_split and not prev_has_split:
                replace = True
        if replace:
            best[key] = src
    return [best[k] for k in sorted(best.keys())]


def _synthesized_event_id(event_id: str) -> bool:
    parts = event_id.split("|")
    if not parts or not parts[0] or not parts[0].isdigit():
        return False
    if len(parts) in (3, 4):
        return True
    if len(parts) == 8:
        return all(p.isdigit() for p in parts[3:7])
    return False


def _event_key(ev: dict) -> str:
    event_id = str(ev.get("id") or "")
    if event_id and not _synthesized_event_id(event_id):
        return event_id
    ts = _int(ev.get("timestamp_ms"), 0)
    if ts <= 0:
        return ""
    return f"{ts}|{ev.get('owning_user') or ''}|{ev.get('model') or ''}"


def _event_cost(ev: dict) -> float:
    for key in ("charged_cents", "total_cents"):
        value = ev.get(key)
        if _num(value):
            return max(float(value), 0.0)
    return 0.0


def merge_events(existing, incoming) -> list:
    index: dict[str, int] = {}
    events: list[dict] = []
    for ev in list(existing or []) + list(incoming or []):
        if not isinstance(ev, dict):
            continue
        key = _event_key(ev)
        if not key:
            continue
        if key in index:
            slot = index[key]
            old = events[slot]
            new_tokens = _int(ev.get("tokens"), 0)
            old_tokens = _int(old.get("tokens"), 0)
            if new_tokens != old_tokens:
                prefer = new_tokens > old_tokens
            else:
                prefer = _event_cost(ev) > _event_cost(old)
            if prefer:
                events[slot] = ev
        else:
            index[key] = len(events)
            events.append(ev)
    events.sort(key=lambda e: -_int(e.get("timestamp_ms"), 0))
    return events


def normalize_usage_row(body, account_id: str) -> dict:
    if not isinstance(body, dict):
        body = {}
    return {
        "account_id": account_id,
        "history": list(body.get("history") or []) if isinstance(body.get("history"), list) else [],
        "events": merge_events(body.get("events") if isinstance(body.get("events"), list) else [], []),
        "team_events": merge_events(body.get("team_events") if isinstance(body.get("team_events"), list) else [], []),
    }


def merge_usage_payload(existing, incoming, account_id: str | None = None) -> dict:
    existing = existing if isinstance(existing, dict) else {}
    incoming = incoming if isinstance(incoming, dict) else {}
    aid = str(account_id or incoming.get("account_id") or existing.get("account_id") or "").strip()
    return {
        "account_id": aid,
        "history": merge_history(existing.get("history"), incoming.get("history")),
        "events": merge_events(
            existing.get("events") if isinstance(existing.get("events"), list) else [],
            incoming.get("events") if isinstance(incoming.get("events"), list) else [],
        ),
        "team_events": merge_events(
            existing.get("team_events") if isinstance(existing.get("team_events"), list) else [],
            incoming.get("team_events") if isinstance(incoming.get("team_events"), list) else [],
        ),
    }


def _clean_doubao_record(rec):
    if not isinstance(rec, dict):
        return None
    cleaned = {key: rec.get(key) for key in DOUBAO_USAGE_FIELDS if key in rec}
    if not cleaned.get("id") or not cleaned.get("timestamp_ms"):
        return None
    return cleaned


def merge_doubao_records(existing, incoming, max_records: int = DOUBAO_MAX_RECORDS) -> list:
    by_id: dict[str, dict] = {}
    for rec in list(existing or []) + list(incoming or []):
        cleaned = _clean_doubao_record(rec)
        if cleaned is None:
            continue
        rid = str(cleaned.get("id"))
        if rid in by_id:
            chosen = dict(by_id[rid])
            for key in (
                "model",
                "title",
                "kind",
                "source_code",
                "source_name",
                "cost_text",
                "original_cost_text",
                "discount_text",
            ):
                if not chosen.get(key) and cleaned.get(key):
                    chosen[key] = cleaned[key]
            if not chosen.get("category") and cleaned.get("category"):
                chosen["category"] = cleaned["category"]
            by_id[rid] = chosen
        else:
            by_id[rid] = cleaned
    out = list(by_id.values())
    out.sort(key=lambda r: (-_int(r.get("timestamp_ms"), 0), str(r.get("id") or "")))
    if max_records > 0 and len(out) > max_records:
        out = out[:max_records]
    return out


def normalize_doubao_row(body, account_id: str, fallback_label: str = "") -> dict:
    body = body if isinstance(body, dict) else {}
    label = str(body.get("label") or fallback_label or "")
    return {
        "account_id": account_id,
        "label": label,
        "records": merge_doubao_records(body.get("records") if isinstance(body.get("records"), list) else [], []),
    }


def merge_doubao_payload(existing, incoming, account_id: str | None = None) -> dict:
    existing = existing if isinstance(existing, dict) else {}
    incoming = incoming if isinstance(incoming, dict) else {}
    aid = str(account_id or incoming.get("account_id") or existing.get("account_id") or "").strip()
    label = str(incoming.get("label") or existing.get("label") or "")
    return {
        "account_id": aid,
        "label": label,
        "records": merge_doubao_records(existing.get("records"), incoming.get("records"), DOUBAO_MAX_RECORDS),
    }


# ---------- 增量上传（客户端采集明细后直接合并到云端） ----------


def _usage_counts(rows: dict[str, dict]) -> dict:
    history = events = team_events = 0
    for body in rows.values():
        if not isinstance(body, dict):
            continue
        for key, name in (("history", "history"), ("events", "events"), ("team_events", "team_events")):
            val = body.get(key)
            if isinstance(val, list):
                if name == "history":
                    history += len(val)
                elif name == "events":
                    events += len(val)
                else:
                    team_events += len(val)
    return {"history": history, "events": events, "team_events": team_events}


def _doubao_count(rows: dict[str, dict]) -> int:
    total = 0
    for body in rows.values():
        if isinstance(body, dict) and isinstance(body.get("records"), list):
            total += len(body["records"])
    return total


def ingest_details(
    user_id: str,
    device_id: str,
    device_name: str,
    usage_rows,
    doubao_rows,
) -> dict:
    """原子合并客户端增量上传的明细。返回新增数量与当前版本号。"""
    incoming_usage_rows = _usage(usage_rows)
    incoming_doubao_rows = _doubao_usage(doubao_rows, limit=DOUBAO_MAX_RECORDS)
    stamp = now_iso()
    with lock():
        conn = get_conn()
        meta = conn.execute("SELECT revision, device_id FROM sync_store WHERE user_id = ?", (user_id,)).fetchone()
        current = int(meta["revision"]) if meta else 0
        existing_accounts = {
            r["account_id"] for r in conn.execute(
                "SELECT account_id FROM sync_store_accounts WHERE user_id = ?", (user_id,)
            )
        }
        existing_doubao_accounts = {
            r["account_id"]: _load_json(r["payload"]) for r in conn.execute(
                "SELECT account_id, payload FROM sync_store_doubao_accounts WHERE user_id = ?", (user_id,)
            )
        }
        existing_usage = _load_payload_map(conn, "sync_store_usage", user_id)
        existing_doubao = _load_payload_map(conn, "sync_store_doubao_usage", user_id)
        before_usage = _usage_counts(existing_usage)
        before_doubao = _doubao_count(existing_doubao)

        merged_usage = dict(existing_usage)
        touched_usage: set[str] = set()
        for aid, body in incoming_usage_rows:
            if existing_accounts and aid not in existing_accounts:
                continue
            merged = merge_usage_payload(merged_usage.get(aid), body, aid)
            if merged != merged_usage.get(aid):
                merged_usage[aid] = merged
                touched_usage.add(aid)
        merged_doubao = dict(existing_doubao)
        touched_doubao: set[str] = set()
        for aid, body in incoming_doubao_rows:
            if existing_doubao_accounts and aid not in existing_doubao_accounts:
                continue
            if not body.get("label"):
                fallback = str((existing_doubao_accounts.get(aid) or {}).get("label") or "")
                body = dict(body)
                body["label"] = fallback
            merged = merge_doubao_payload(merged_doubao.get(aid), body, aid)
            if merged != merged_doubao.get(aid):
                merged_doubao[aid] = merged
                touched_doubao.add(aid)

        for aid in touched_usage:
            conn.execute(
                "INSERT OR REPLACE INTO sync_store_usage (user_id, account_id, payload) VALUES (?, ?, ?)",
                (user_id, aid, json.dumps(merged_usage[aid], ensure_ascii=False, separators=(",", ":"))),
            )
        for aid in touched_doubao:
            conn.execute(
                "INSERT OR REPLACE INTO sync_store_doubao_usage (user_id, account_id, payload) VALUES (?, ?, ?)",
                (user_id, aid, json.dumps(merged_doubao[aid], ensure_ascii=False, separators=(",", ":"))),
            )
        next_rev = current + 1
        if meta is None:
            conn.execute(
                "INSERT INTO sync_store (revision, updated_at, active_account_id, active_account_updated_at, device_id, settings_json, user_id) "
                "VALUES (?, ?, '', '', ?, '', ?)",
                (next_rev, stamp, device_id or "", user_id),
            )
        else:
            conn.execute(
                "UPDATE sync_store SET revision = ?, updated_at = ?, device_id = ? WHERE user_id = ?",
                (next_rev, stamp, device_id or str(meta["device_id"] or ""), user_id),
            )
        from .query import rebuild_detail_index_locked
        rebuild_detail_index_locked(conn, user_id, next_rev)
        conn.commit()
    after_usage = _usage_counts(merged_usage)
    after_doubao = _doubao_count(merged_doubao)
    return {
        "ok": True,
        "revision": next_rev,
        "updated_at": stamp,
        "added": {
            "history": after_usage["history"] - before_usage["history"],
            "events": after_usage["events"] - before_usage["events"],
            "team_events": after_usage["team_events"] - before_usage["team_events"],
            "doubao_records": after_doubao - before_doubao,
        },
        "totals": {
            "history": after_usage["history"],
            "events": after_usage["events"],
            "team_events": after_usage["team_events"],
            "doubao_records": after_doubao,
        },
    }


# ---------- 多端采集租约（同一用户同一时间只允许一个设备采集明细） ----------


def read_collector_lease(user_id: str) -> dict:
    stamp = now_iso()
    with lock():
        conn = get_conn()
        row = conn.execute("SELECT * FROM sync_store_leases WHERE user_id = ?", (user_id,)).fetchone()
        if row is None or str(row["expires_at"]) <= stamp:
            return {"active": False, "acquired": False, "server_time": stamp}
        return {
            "active": True,
            "acquired": False,
            "holder_device_id": row["device_id"],
            "holder_device_name": row["device_name"],
            "acquired_at": row["acquired_at"],
            "heartbeat_at": row["heartbeat_at"],
            "expires_at": row["expires_at"],
            "server_time": stamp,
        }


def claim_collector_lease(user_id: str, device_id: str, device_name: str, ttl_seconds: int) -> dict:
    device_id = (device_id or "").strip()
    device_name = (device_name or "").strip()[:128]
    ttl = max(15, min(int(ttl_seconds or 180), 900))
    now = datetime.now(timezone.utc)
    stamp = now_iso(now)
    expires = now_iso(now + timedelta(seconds=ttl))
    with lock():
        conn = get_conn()
        row = conn.execute("SELECT * FROM sync_store_leases WHERE user_id = ?", (user_id,)).fetchone()
        if row is not None and str(row["device_id"]) != device_id and str(row["expires_at"]) > stamp:
            return {
                "acquired": False,
                "holder_device_id": row["device_id"],
                "holder_device_name": row["device_name"],
                "acquired_at": row["acquired_at"],
                "heartbeat_at": row["heartbeat_at"],
                "expires_at": row["expires_at"],
                "ttl_seconds": 0,
                "server_time": stamp,
            }
        if row is None:
            conn.execute(
                "INSERT INTO sync_store_leases (user_id, device_id, device_name, acquired_at, heartbeat_at, expires_at) "
                "VALUES (?, ?, ?, ?, ?, ?)",
                (user_id, device_id, device_name, stamp, stamp, expires),
            )
            acquired_at = stamp
        else:
            acquired_at = str(row["acquired_at"]) if str(row["device_id"]) == device_id else stamp
            conn.execute(
                "UPDATE sync_store_leases SET device_id = ?, device_name = ?, acquired_at = ?, heartbeat_at = ?, expires_at = ? "
                "WHERE user_id = ?",
                (device_id, device_name or str(row["device_name"] or ""), acquired_at, stamp, expires, user_id),
            )
        conn.commit()
        return {
            "acquired": True,
            "holder_device_id": device_id,
            "holder_device_name": device_name,
            "acquired_at": acquired_at,
            "heartbeat_at": stamp,
            "expires_at": expires,
            "ttl_seconds": ttl,
            "server_time": stamp,
        }


def release_collector_lease(user_id: str, device_id: str) -> dict:
    device_id = (device_id or "").strip()
    with lock():
        conn = get_conn()
        row = conn.execute("SELECT device_id FROM sync_store_leases WHERE user_id = ?", (user_id,)).fetchone()
        released = False
        if row is not None and str(row["device_id"]) == device_id:
            conn.execute("DELETE FROM sync_store_leases WHERE user_id = ? AND device_id = ?", (user_id, device_id))
            conn.commit()
            released = True
        holder = conn.execute("SELECT * FROM sync_store_leases WHERE user_id = ?", (user_id,)).fetchone()
        return {
            "ok": True,
            "released": released,
            "holder_device_id": str(holder["device_id"]) if holder else "",
            "holder_device_name": str(holder["device_name"]) if holder else "",
        }


# ---------- 请求体清洗 ----------


def _accounts(raw) -> list[tuple[str, dict]]:
    rows = []
    if not isinstance(raw, list):
        return rows
    seen = set()
    for item in raw:
        if not isinstance(item, dict):
            continue
        account_id = str(item.get("id") or "").strip()
        if not account_id or account_id in seen:
            continue
        seen.add(account_id)
        rows.append((account_id, item))
    return rows


def _deleted(raw) -> list[tuple[str, str]]:
    rows = []
    if not isinstance(raw, list):
        return rows
    seen = set()
    for item in raw:
        if not isinstance(item, dict):
            continue
        account_id = str(item.get("id") or "").strip()
        deleted_at = str(item.get("deleted_at") or "").strip()
        if not account_id or not deleted_at or account_id in seen:
            continue
        seen.add(account_id)
        rows.append((account_id, deleted_at))
    return rows


def _usage(raw) -> list[tuple[str, dict]]:
    rows = []
    if not isinstance(raw, list):
        return rows
    seen = set()
    for item in raw:
        if not isinstance(item, dict):
            continue
        account_id = str(item.get("account_id") or "").strip()
        if not account_id or account_id in seen:
            continue
        seen.add(account_id)
        rows.append((account_id, item))
    return rows


DOUBAO_USAGE_FIELDS = (
    "id",
    "timestamp_ms",
    "model",
    "title",
    "kind",
    "source_code",
    "source_name",
    "cost_text",
    "original_cost_text",
    "discount_text",
    "category",
)


def _doubao_usage(raw, limit: int = DOUBAO_MAX_RECORDS) -> list[tuple[str, dict]]:
    rows = []
    if not isinstance(raw, list):
        return rows
    seen = set()
    for item in raw:
        if not isinstance(item, dict):
            continue
        account_id = str(item.get("account_id") or "").strip()
        if not account_id or account_id in seen:
            continue
        seen.add(account_id)
        records = []
        raw_records = item.get("records")
        if isinstance(raw_records, list):
            for rec in raw_records:
                cleaned = _clean_doubao_record(rec)
                if cleaned is None:
                    continue
                records.append(cleaned)
                if limit > 0 and len(records) >= limit:
                    break
        rows.append((account_id, {
            "account_id": account_id,
            "label": str(item.get("label") or ""),
            "records": records,
        }))
    return rows


DOUBAO_ACCOUNT_FIELDS = (
    "id",
    "label",
    "membership_type",
    "last_remaining",
    "available_points",
    "quota_details",
    "usage_updated_at",
    "last_error",
    "has_token",
)


def _clean_quota_details(raw) -> list[dict]:
    """清洗豆包「可用额度」积分来源明细（最多 200 条，只留展示字段）。"""
    if not isinstance(raw, list):
        return []
    def num(item: dict, key: str):
        value = item.get(key)
        if isinstance(value, bool):
            return None
        if isinstance(value, (int, float)):
            return round(float(value), 2) if math.isfinite(float(value)) and value >= 0 else None
        if isinstance(value, str):
            try:
                parsed = float(value.replace(",", "").replace("，", "").strip())
            except ValueError:
                return None
            return round(parsed, 2) if math.isfinite(parsed) and parsed >= 0 else None
        return None

    out: list[dict] = []
    for item in raw:
        if not isinstance(item, dict):
            continue
        name = str(item.get("name") or "").strip()[:120]
        if not name:
            continue
        group = str(item.get("group") or "").strip()[:60]
        total = num(item, "total")
        used = num(item, "used")
        remaining = num(item, "remaining")
        if remaining is None and total is not None and used is not None:
            remaining = round(max(0.0, total - used), 2)
        percent = num(item, "used_percent")
        if percent is not None:
            percent = round(max(0.0, min(100.0, percent)), 1)
        elif total is not None and total > 0 and used is not None:
            percent = round(max(0.0, min(100.0, used / total * 100.0)), 1)
        end_time = item.get("end_time")
        if isinstance(end_time, bool):
            end_time = None
        elif isinstance(end_time, (int, float)):
            end_time = int(end_time) if end_time > 0 else None
        elif isinstance(end_time, str):
            try:
                parsed_end = int(end_time.strip())
                end_time = parsed_end if parsed_end > 0 else None
            except ValueError:
                end_time = None
        else:
            end_time = None
        try:
            category = max(0, min(99, int(item.get("category") or 0)))
        except (TypeError, ValueError):
            category = 0
        try:
            time_type = max(0, min(99, int(item.get("time_type") or 0)))
        except (TypeError, ValueError):
            time_type = 0
        out.append({
            "category": category,
            "group": group,
            "name": name,
            "total": total,
            "used": used,
            "remaining": remaining,
            "used_percent": percent,
            "end_time": end_time,
            "time_type": time_type,
        })
        if len(out) >= 200:
            break
    return out


def _doubao_accounts(raw) -> list[tuple[str, dict]]:
    rows = []
    if not isinstance(raw, list):
        return rows
    seen = set()
    for item in raw:
        if not isinstance(item, dict):
            continue
        account_id = str(item.get("id") or "").strip()
        if not account_id or account_id in seen:
            continue
        seen.add(account_id)
        cleaned = {key: item.get(key) for key in DOUBAO_ACCOUNT_FIELDS if key in item}
        if "quota_details" in item:
            cleaned["quota_details"] = _clean_quota_details(item.get("quota_details"))
        cleaned["id"] = account_id
        rows.append((account_id, cleaned))
    return rows