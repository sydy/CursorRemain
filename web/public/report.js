/*
 * 用量明细的纯计算逻辑（浏览器与 Node 共用）。
 * 口径对齐 core/src/events.rs 的 build_report / cny_by_id 与 usage_events_csv_full，
 * 便于原型阶段在 Web 上验证；正式接入桌面端时可整体替换成 Rust core 的 FFI 结果。
 */
(function (root, factory) {
  const api = factory();
  if (typeof module === "object" && module.exports) module.exports = api;
  else root.CRReport = api;
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";

  const MS_HOUR = 3_600_000;
  const MS_DAY = 86_400_000;
  const TZ_OFFSET_MS = 8 * MS_HOUR; // 与桌面端一致：固定按东八区「本地时间」展示
  const DEFAULT_RATE = 7.5;
  const HOLDING_DAYS = 30;

  const KIND_LABELS = { included: "套餐内", free: "免费", on_demand: "按需" };
  const CATEGORY_LABELS = { first_party: "First-party", api: "API", grok_bot: "Grok Bot" };

  function kindLabel(kind) {
    return KIND_LABELS[String(kind || "").trim().toLowerCase()] || "其他";
  }

  function isGrokBotModel(name) {
    const key = String(name || "").trim().toLowerCase();
    return key.startsWith("grok-bot-") || key.startsWith("sand-");
  }

  function isFirstPartyModel(name) {
    const key = String(name || "").trim().toLowerCase();
    if (!key || isGrokBotModel(key)) return false;
    return (
      key === "auto" ||
      key === "default" ||
      key.startsWith("cursor-") ||
      key.startsWith("composer-") ||
      key.startsWith("grok-")
    );
  }

  function modelCategory(name) {
    if (isGrokBotModel(name)) return "grok_bot";
    if (isFirstPartyModel(name)) return "first_party";
    return "api";
  }

  function categoryLabel(cat) {
    return CATEGORY_LABELS[cat] || "API";
  }

  function costCents(ev) {
    let v = 0;
    if (ev && ev.charged_cents !== null && ev.charged_cents !== undefined) v = Number(ev.charged_cents);
    else if (ev && ev.total_cents !== null && ev.total_cents !== undefined) v = Number(ev.total_cents);
    return Number.isFinite(v) && v > 0 ? v : 0;
  }

  function formatUsdCents(cents) {
    if (cents === null || cents === undefined || !Number.isFinite(Number(cents))) return "—";
    const dollars = Math.max(0, Number(cents) / 100);
    if (Math.abs(dollars - Math.round(dollars)) < 0.005) return "$" + Math.round(dollars);
    return "$" + dollars.toFixed(2);
  }

  function formatCny(yuan) {
    if (yuan === null || yuan === undefined || !Number.isFinite(Number(yuan))) return "—";
    return "¥" + Math.max(0, Number(yuan)).toFixed(2);
  }

  function formatTokenCount(count) {
    if (count === null || count === undefined || !Number.isFinite(Number(count))) return "—";
    const n = Math.max(0, Math.round(Number(count)));
    if (n >= 100000000) return (n / 100000000).toFixed(1) + "亿";
    if (n >= 10000) return (n / 10000).toFixed(1) + "万";
    return String(n);
  }

  /* ---------- 豆包消耗积分与日报聚合 ---------- */

  /*
   * 豆包 Token 参考估算口径（不是官方真实 Token 用量）：
   * - 豆包工作模型菜单的「额度消耗倍率」是相对统一 1x 基准的消耗比例；
   * - 1x 基准按官方文本模型抵扣系数 2.5 AFP/万 Token 折算：10,000 / 2.5 = 4,000 Token/积分；
   * - 各模型按菜单倍率反推：tokensPerPoint = 4,000 / 倍率（DeepSeek V4.1 Flash 0.01x → 400,000）；
   * - 倍率已体现模型本身的额度消耗差异，不再乘套餐人民币价格，也不受积分是否免费领取影响；
   * - 仅「对话」记录参与估算，图片生成、视频生成及未匹配倍率的模型不折算 Token；
   * - 使用优惠前原价积分（免费/折扣抵扣前的额度）估算，避免小额免费记录被低估。
   */
  const DOUBAO_BASE_TOKENS_PER_POINT = 10000 / 2.5;
  const DOUBAO_MODEL_MULTIPLIERS = {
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
  };
  const DOUBAO_MODEL_MULTIPLIERS_LOWER = (() => {
    const map = {};
    for (const [name, multiplier] of Object.entries(DOUBAO_MODEL_MULTIPLIERS)) map[name.toLowerCase()] = multiplier;
    return map;
  })();
  const DOUBAO_TOKEN_ESTIMATE = (() => {
    const modelRates = {};
    for (const [name, multiplier] of Object.entries(DOUBAO_MODEL_MULTIPLIERS)) {
      modelRates[name] = {
        multiplier,
        tokensPerPoint: DOUBAO_BASE_TOKENS_PER_POINT / multiplier,
      };
    }
    return {
      baselineCoefficient: 2.5,
      baseTokensPerPoint: DOUBAO_BASE_TOKENS_PER_POINT,
      planPoints: 9000,
      modelRates,
      note: "按模型额度消耗倍率反推的参考估算，非真实 Token 用量",
    };
  })();

  function doubaoModelMultiplier(model) {
    const name = String(model === null || model === undefined ? "" : model).trim();
    if (!name) return null;
    if (Object.prototype.hasOwnProperty.call(DOUBAO_MODEL_MULTIPLIERS, name)) return DOUBAO_MODEL_MULTIPLIERS[name];
    const lower = DOUBAO_MODEL_MULTIPLIERS_LOWER[name.toLowerCase()];
    return lower === undefined ? null : lower;
  }

  function doubaoModelTokensPerPoint(model) {
    const multiplier = doubaoModelMultiplier(model);
    if (!multiplier || multiplier <= 0) return 0;
    return DOUBAO_BASE_TOKENS_PER_POINT / multiplier;
  }

  function estimateDoubaoChatTokens(points, model) {
    const n = Number(points);
    if (!Number.isFinite(n) || n <= 0) return 0;
    const rate = doubaoModelTokensPerPoint(model);
    if (!rate) return 0;
    return Math.round(n * rate);
  }

  /* 豆包明细的 cost_text 可能是 "29.09"、"12 积分" 这样的数值文本，也可能是 "免费" */
  function parsePointsValue(value) {
    if (typeof value === "number") return Number.isFinite(value) && value > 0 ? value : 0;
    const m = /^\s*(\d+(?:\.\d+)?)\s*(?:积分|点)?\s*$/.exec(String(value === null || value === undefined ? "" : value));
    if (!m) return 0;
    const n = Number(m[1]);
    return Number.isFinite(n) && n > 0 ? n : 0;
  }

  function isFreeCostText(value) {
    return /免费/.test(String(value === null || value === undefined ? "" : value));
  }

  /* 单条豆包明细：consumed=实际消耗积分，list=原价积分，saved=免费/抵扣掉的积分 */
  function doubaoCost(rec) {
    rec = rec || {};
    const raw = String(rec.cost_text === null || rec.cost_text === undefined ? "" : rec.cost_text).trim();
    const free = isFreeCostText(raw);
    const consumed = free ? 0 : parsePointsValue(raw);
    const original = parsePointsValue(rec.original_cost_text);
    const list = original > 0 ? original : consumed;
    const saved = Math.max(0, list - consumed);
    return { free, consumed, list, saved, raw };
  }

  function formatPoints(value) {
    const n = Number(value);
    if (!Number.isFinite(n)) return "—";
    const v = Math.max(0, n);
    const rounded = Math.round(v * 100) / 100;
    const hasFraction = Math.abs(rounded - Math.round(rounded)) > 1e-9;
    return rounded.toLocaleString("en-US", {
      minimumFractionDigits: hasFraction ? 2 : 0,
      maximumFractionDigits: 2,
    });
  }

  function formatPointsUnit(value) {
    const text = formatPoints(value);
    return text === "—" ? text : text + " 积分";
  }

  function normalizeDoubaoKind(value, model) {
    const k = String(value || "").trim().toLowerCase();
    if (k === "image" || k === "video" || k === "chat") return k;
    const m = String(model || "").toLowerCase();
    if (/seedream|seededit|image|图片|即梦/.test(m)) return "image";
    if (/seedance|video|视频/.test(m)) return "video";
    return "chat";
  }

  /* 豆包明细聚合：保持传入顺序无关，日报按日期升序、模型按消耗积分降序 */
  function buildDoubaoReport(records) {
    const list = Array.isArray(records) ? records : [];
    const counts = { image: 0, video: 0, chat: 0 };
    const dailyMap = new Map();
    const modelMap = new Map();
    const sourceMap = new Map();
    let totalPoints = 0;
    let chatPoints = 0;
    let chatListPoints = 0;
    let estimatedTokens = 0;
    let savedPoints = 0;
    let freeCount = 0;
    let latestMs = 0;

    for (let i = 0; i < list.length; i++) {
      const rec = list[i] || {};
      const info = doubaoCost(rec);
      const kind = normalizeDoubaoKind(rec.kind, rec.model);
      const isChat = kind === "chat";
      const ts = Number(rec.timestamp_ms) || 0;
      const model = rec.model && String(rec.model).trim() ? String(rec.model).trim() : "—";
      const source = String(rec.source_name || "").trim() || String(rec.source_code || "").trim() || "未知来源";
      const estimate = isChat ? estimateDoubaoChatTokens(info.list, model) : 0;
      totalPoints += info.consumed;
      if (isChat) {
        chatPoints += info.consumed;
        chatListPoints += info.list;
        estimatedTokens += estimate;
      }
      savedPoints += info.saved;
      if (info.free) freeCount++;
      if (ts > latestMs) latestMs = ts;
      counts[kind] += 1;

      const day = eventDate(ts);
      const drow = dailyMap.get(day) || { date: day, points: 0, chatPoints: 0, chatListPoints: 0, estimatedTokens: 0, count: 0, chatCount: 0, freeCount: 0, chatFreeCount: 0, savedPoints: 0 };
      drow.points += info.consumed;
      if (isChat) {
        drow.chatPoints += info.consumed;
        drow.chatListPoints += info.list;
        drow.estimatedTokens += estimate;
        drow.chatCount += 1;
        if (info.free) drow.chatFreeCount += 1;
      }
      drow.count += 1;
      if (info.free) drow.freeCount += 1;
      drow.savedPoints += info.saved;
      dailyMap.set(day, drow);

      const mrow = modelMap.get(model) || {
        name: model,
        points: 0,
        chatPoints: 0,
        chatListPoints: 0,
        estimatedTokens: 0,
        multiplier: doubaoModelMultiplier(model),
        tokensPerPoint: doubaoModelTokensPerPoint(model),
        count: 0,
        freeCount: 0,
        savedPoints: 0,
      };
      mrow.points += info.consumed;
      if (isChat) {
        mrow.chatPoints += info.consumed;
        mrow.chatListPoints += info.list;
        mrow.estimatedTokens += estimate;
      }
      mrow.count += 1;
      if (info.free) mrow.freeCount += 1;
      mrow.savedPoints += info.saved;
      modelMap.set(model, mrow);

      const srow = sourceMap.get(source) || { name: source, points: 0, count: 0, freeCount: 0, savedPoints: 0 };
      srow.points += info.consumed;
      srow.count += 1;
      if (info.free) srow.freeCount += 1;
      srow.savedPoints += info.saved;
      sourceMap.set(source, srow);
    }

    const models = Array.from(modelMap.values())
      .sort((a, b) => b.points - a.points || b.count - a.count || a.name.localeCompare(b.name, "zh-CN"))
      .map((row) => Object.assign({}, row, {
        share: totalPoints > 0 ? row.points / totalPoints : 0,
      }));
    const sources = Array.from(sourceMap.values()).sort((a, b) => b.count - a.count || a.name.localeCompare(b.name, "zh-CN"));
    const daily = Array.from(dailyMap.values())
      .sort((a, b) => (a.date < b.date ? -1 : a.date > b.date ? 1 : 0))
      .map((row) => Object.assign({}, row));
    return {
      eventCount: list.length,
      totalPoints,
      chatPoints,
      chatListPoints,
      estimatedTokens,
      savedPoints,
      freeCount,
      counts,
      models,
      sources,
      daily,
      latestMs,
      modelsCount: models.length,
      tokenEstimate: DOUBAO_TOKEN_ESTIMATE,
    };
  }

  /* 豆包按日 × 模型堆叠图：每日按模型汇总积分、估算 Token、次数与免费次数 */
  function buildDoubaoChart(records) {
    const list = Array.isArray(records) ? records : [];
    const dailyMap = new Map();
    const modelMap = new Map();

    for (let i = 0; i < list.length; i++) {
      const rec = list[i] || {};
      const info = doubaoCost(rec);
      const kind = normalizeDoubaoKind(rec.kind, rec.model);
      const isChat = kind === "chat";
      const ts = Number(rec.timestamp_ms) || 0;
      const day = eventDate(ts);
      const model = rec.model && String(rec.model).trim() ? String(rec.model).trim() : "—";
      const estimate = isChat ? estimateDoubaoChatTokens(info.list, model) : 0;

      const mrow = modelMap.get(model) || { name: model, points: 0, count: 0 };
      mrow.points += info.consumed;
      mrow.count += 1;
      modelMap.set(model, mrow);

      const drow = dailyMap.get(day) || {
        key: day,
        date: day,
        label: day.length >= 10 ? day.slice(5) : day,
        points: 0,
        chatPoints: 0,
        chatListPoints: 0,
        estimatedTokens: 0,
        count: 0,
        chatCount: 0,
        freeCount: 0,
        chatFreeCount: 0,
        savedPoints: 0,
        sliceMap: new Map(),
      };
      drow.points += info.consumed;
      if (isChat) {
        drow.chatPoints += info.consumed;
        drow.chatListPoints += info.list;
        drow.estimatedTokens += estimate;
      }
      drow.count += 1;
      if (isChat) drow.chatCount += 1;
      if (info.free) drow.freeCount += 1;
      if (isChat && info.free) drow.chatFreeCount += 1;
      drow.savedPoints += info.saved;

      const srow = drow.sliceMap.get(model) || {
        model,
        points: 0,
        chatPoints: 0,
        chatListPoints: 0,
        estimatedTokens: 0,
        multiplier: doubaoModelMultiplier(model),
        tokensPerPoint: doubaoModelTokensPerPoint(model),
        count: 0,
        chatCount: 0,
        freeCount: 0,
        chatFreeCount: 0,
        savedPoints: 0,
      };
      srow.points += info.consumed;
      if (isChat) {
        srow.chatPoints += info.consumed;
        srow.chatListPoints += info.list;
        srow.estimatedTokens += estimate;
      }
      srow.count += 1;
      if (isChat) srow.chatCount += 1;
      if (info.free) srow.freeCount += 1;
      if (isChat && info.free) srow.chatFreeCount += 1;
      srow.savedPoints += info.saved;
      drow.sliceMap.set(model, srow);
      dailyMap.set(day, drow);
    }

    const models = Array.from(modelMap.values())
      .sort((a, b) => b.points - a.points || b.count - a.count || a.name.localeCompare(b.name, "zh-CN"))
      .map((row) => row.name);
    const buckets = Array.from(dailyMap.values())
      .sort((a, b) => (a.key < b.key ? -1 : a.key > b.key ? 1 : 0))
      .map((row) => {
        const slices = models
          .map((name) => row.sliceMap.get(name))
          .filter(Boolean)
          .map((slice) => Object.assign({}, slice));
        return {
          key: row.key,
          date: row.date,
          label: row.label,
          points: row.points,
          chatPoints: row.chatPoints,
          chatListPoints: row.chatListPoints,
          estimatedTokens: row.estimatedTokens,
          count: row.count,
          chatCount: row.chatCount,
          freeCount: row.freeCount,
          chatFreeCount: row.chatFreeCount,
          savedPoints: row.savedPoints,
          slices,
        };
      });
    return { hourly: false, models, buckets };
  }


  /* 把有数据的日期序列补齐为连续日期（东八区），范围结束日期若晚于今天则截到今天 */
  function fillDailySeries(rows, startDate, endDate, todayDate) {
    const byDate = new Map();
    const dates = [];
    for (const row of rows || []) {
      if (!row || !row.date) continue;
      byDate.set(String(row.date), row);
      dates.push(String(row.date));
    }
    dates.sort();
    const todayText = /^\d{4}-\d{2}-\d{2}$/.test(String(todayDate || ""))
      ? String(todayDate)
      : eventDate(Date.now());
    let s = /^\d{4}-\d{2}-\d{2}$/.test(String(startDate || "")) ? String(startDate) : "";
    let e = /^\d{4}-\d{2}-\d{2}$/.test(String(endDate || "")) ? String(endDate) : "";
    if (!e) e = todayText;
    if (e > todayText) e = todayText;
    if (!s) s = dates[0] || e;
    const startMs = dateStartMs(s);
    const endMs = dateStartMs(e);
    if (startMs === null || endMs === null || startMs > endMs) return [];
    const series = [];
    for (let t = startMs, guard = 0; t <= endMs && guard < 4000; t += MS_DAY, guard++) {
      const key = eventDate(t);
      series.push(byDate.get(key) || { date: key, count: 0 });
    }
    return series;
  }

  function formatDiscount(cny, cents, rate, kind) {
    if (String(kind || "").trim().toLowerCase() === "free") return "—";
    cny = Number(cny);
    cents = Number(cents);
    rate = Number(rate);
    if (![cny, cents, rate].every(Number.isFinite)) return "—";
    const list = (cents / 100) * rate;
    if (list <= 1e-9 || cny <= 0) return "—";
    const v = Math.min(99.99, Math.max(0, (cny / list) * 10));
    return v.toFixed(2) + "折";
  }

  /* 桌面端表格里的「费用」列；CSV 用 formatCost（含「套餐内」后缀） */
  function formatDetailCost(ev) {
    if (String(ev.kind || "") === "free") return "免费";
    const cents = costCents(ev);
    return cents > 0 ? formatUsdCents(cents) : "—";
  }

  /* Cursor 会记录一些 0 Token、0 费用、无任何 token 明细的空事件，不产生消耗，展示时隐藏 */
  function isZeroUsageEvent(ev) {
    if (!ev) return false;
    const total = Number(ev.tokens) || 0;
    const parts =
      (Number(ev.input_tokens) || 0) +
      (Number(ev.output_tokens) || 0) +
      (Number(ev.cache_read_tokens) || 0) +
      (Number(ev.cache_write_tokens) || 0);
    if (total > 0 || parts > 0) return false;
    return costCents(ev) <= 0;
  }

  function formatCsvCost(ev) {
    const cents = costCents(ev);
    const kind = String(ev.kind || "");
    if (kind === "free") return "免费";
    if (kind === "included") return cents > 0 ? formatUsdCents(cents) + " 套餐内" : "套餐内";
    return cents > 0 ? formatUsdCents(cents) : "—";
  }

  /* 以 UTC+8 显示，和 Rust core 的 Display 输出一致 */
  function parts8h(timestampMs) {
    const d = new Date(Number(timestampMs || 0) + TZ_OFFSET_MS);
    const pad = (n, w) => String(n).padStart(w || 2, "0");
    return {
      year: d.getUTCFullYear(),
      month: pad(d.getUTCMonth() + 1),
      day: pad(d.getUTCDate()),
      hour: pad(d.getUTCHours()),
      minute: pad(d.getUTCMinutes()),
    };
  }

  function formatTime(timestampMs) {
    const p = parts8h(timestampMs);
    return `${p.year}-${p.month}-${p.day} ${p.hour}:${p.minute}`;
  }

  function eventDate(timestampMs) {
    const p = parts8h(timestampMs);
    return `${p.year}-${p.month}-${p.day}`;
  }

  /* "YYYY-MM-DD" → 东八区当天 00:00 的毫秒时间戳 */
  function dateStartMs(date) {
    const text = String(date || "").trim();
    const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(text);
    if (!m) return null;
    return Date.UTC(Number(m[1]), Number(m[2]) - 1, Number(m[3])) - TZ_OFFSET_MS;
  }

  /* 当前东八区自然月：[当月 1 日, 当月最后一天] */
  function currentMonthRange(nowMs) {
    const now = Number.isFinite(Number(nowMs)) ? Number(nowMs) : Date.now();
    const p = parts8h(now);
    const year = Number(p.year);
    const month = Number(p.month);
    const lastDay = new Date(Date.UTC(year, month, 0)).getUTCDate();
    return {
      start: `${p.year}-${p.month}-01`,
      end: `${p.year}-${p.month}-${String(lastDay).padStart(2, "0")}`,
    };
  }

  function normalizeRange(startDate, endDate) {
    let s = String(startDate || "").trim();
    let e = String(endDate || "").trim();
    if (!/^\d{4}-\d{2}-\d{2}$/.test(s)) s = "";
    if (!/^\d{4}-\d{2}-\d{2}$/.test(e)) e = "";
    if (s && e && s > e) return { start: e, end: s, swapped: true };
    return { start: s, end: e, swapped: false };
  }

  function clampRate(rate) {
    const n = Number(rate);
    if (!Number.isFinite(n)) return DEFAULT_RATE;
    return Math.min(100, Math.max(0.01, n));
  }

  function clampMonthly(usd) {
    const n = Number(usd);
    return Number.isFinite(n) && n > 0 ? Math.min(n, 10000) : 0;
  }

  function clampActual(amount) {
    const n = Number(amount);
    return Number.isFinite(n) && n > 0 ? Math.min(n, 1000000) : 0;
  }

  function defaultMonthlyPlanUsd(membership) {
    const key = String(membership || "").trim().toLowerCase().replace(/ /g, "").replace(/套餐$/, "");
    switch (key) {
      case "pro": return 20;
      case "pro+":
      case "pro_plus":
      case "proplus": return 60;
      case "plus": return 8;
      case "premium": return 30;
      case "super": return 100;
      case "ultra": return 200;
      default: return 0;
    }
  }

  function resolveMonthly(stored, membership) {
    const v = clampMonthly(stored);
    return v > 0 ? v : defaultMonthlyPlanUsd(membership);
  }

  function parseIsoMs(value) {
    const text = String(value || "").trim();
    if (!text) return null;
    const normalized = /(?:Z|[+-]\d{2}:?\d{2})$/i.test(text) ? text : text + "Z";
    const t = Date.parse(normalized);
    return Number.isFinite(t) ? t : null;
  }

  function tempEndMs(startAt, days, hours) {
    const start = parseIsoMs(startAt);
    if (start === null) return null;
    const d = Math.min(999, Math.max(0, Number(days) || 0));
    const h = Math.min(23, Math.max(0, Number(hours) || 0));
    if (d === 0 && h === 0) return null;
    return start + d * MS_DAY + h * MS_HOUR;
  }

  function compareWindow(account, nowMs) {
    const now = Number.isFinite(Number(nowMs)) ? Number(nowMs) : Date.now();
    const kind = String((account && account.account_kind) || "").trim().toLowerCase().replace(/-/g, "_");
    if (kind === "temporary" || kind === "temp" || kind === "short") {
      const start = parseIsoMs(account.temp_start_at);
      if (start !== null) {
        const end = tempEndMs(account.temp_start_at, account.temp_valid_days, account.temp_valid_hours);
        return { start, end: Math.min(end === null ? now : end, now), source: "validity" };
      }
    }
    const cycleStart = parseIsoMs(account && account.billing_cycle_start);
    if (cycleStart !== null) {
      const cycleEnd = parseIsoMs(account && account.billing_cycle_end);
      return { start: cycleStart, end: Math.min(cycleEnd === null ? now : cycleEnd, now), source: "cycle" };
    }
    return { start: now - 30 * MS_DAY, end: now, source: "fallback" };
  }

  function windowDays(start, end) {
    return Math.max(Math.max(0, end - start) / MS_DAY, 1 / 24);
  }

  function hasAllocationWindow(allocation) {
    if (!allocation) return false;
    if (String(allocation.billing_cycle_start || "").trim() || String(allocation.billing_cycle_end || "").trim()) return true;
    const kind = String(allocation.account_kind || "").trim().toLowerCase().replace(/-/g, "_");
    return (
      (kind === "temporary" || kind === "temp" || kind === "short") &&
      (Boolean(String(allocation.temp_start_at || "").trim()) ||
        Number(allocation.temp_valid_days) > 0 ||
        Number(allocation.temp_valid_hours) > 0)
    );
  }

  function costPool(kind, usesActual) {
    const key = String(kind || "").trim().toLowerCase();
    return key !== "free" && (usesActual || (key !== "on_demand" && key !== "free"));
  }

  function allocateEvent(ev, includedSum, includedCount, plan, rate, usesActual) {
    const kind = String(ev.kind || "");
    if (kind === "free") return 0;
    if (kind === "on_demand" && !usesActual) return (costCents(ev) / 100) * rate;
    const cents = costCents(ev);
    if (includedSum > 1e-9) return plan * (cents / includedSum);
    if (includedCount > 0 && plan > 0) return plan / includedCount;
    return 0;
  }

  /* 对齐 core cny_by_id：返回 { byId, plan, onDemand, monthly, rate, actual, usesActual, windowPlan } */
  function cnyById(events, spend, allocation, nowMs) {
    if (!spend) return { byId: {}, byRef: new Map(), plan: 0, onDemand: 0, monthly: 0, rate: 0, actual: 0, usesActual: false, windowPlan: 0 };
    const rate = clampRate(spend.usd_cny_rate === undefined ? DEFAULT_RATE : spend.usd_cny_rate);
    const monthly = resolveMonthly(spend.monthly_plan_usd, spend.membership_type);
    const actual = clampActual(spend.actual_cny);
    const usesActual = actual > 0;
    const plan = usesActual ? actual : monthly * rate;

    let startMs = null;
    let endMs = null;
    let windowPlan = plan;
    if (hasAllocationWindow(allocation)) {
      const win = compareWindow(allocation, nowMs);
      startMs = win.start;
      endMs = win.end;
      windowPlan = (plan > 0 ? plan / HOLDING_DAYS : 0) * windowDays(startMs, endMs);
      if (usesActual) windowPlan = Math.min(windowPlan, actual);
    }
    const inWindow = (ev) => startMs === null || endMs === null || (Number(ev.timestamp_ms) >= startMs && Number(ev.timestamp_ms) <= endMs);
    const pool = events.filter((ev) => inWindow(ev) && costPool(ev.kind, usesActual));
    const includedSum = pool.reduce((acc, ev) => acc + costCents(ev), 0);
    const includedCount = pool.length;

    const byId = {};
    const byRef = new Map();
    let onDemand = 0;
    for (let i = 0; i < events.length; i++) {
      const ev = events[i];
      const amount = inWindow(ev) ? allocateEvent(ev, includedSum, includedCount, windowPlan, rate, usesActual) : 0;
      const key = ev.id ? String(ev.id) : "#" + i;
      byId[key] = amount;
      byRef.set(ev, amount);
      if (ev.kind === "on_demand") onDemand += amount;
    }
    return { byId, byRef, plan, onDemand, monthly, rate, actual, usesActual, windowPlan };
  }

  /*
   * 对齐 core build_report。
   * events: 账号范围内的全部事件（跨账号时是合并后的数组，每项可带 _accountLabel/_accountId）
   * filter: { kind, category, model, headless(null|bool), search, startDate, endDate }
   * spend: { monthly_plan_usd, usd_cny_rate, actual_cny, membership_type }
   * allocation: 账号的周期/有效期信息（可为 null）
   */
  function buildReport(events, filter, spend, allocation, nowMs) {
    filter = filter || {};
    const kind = String(filter.kind || "").trim().toLowerCase();
    const category = String(filter.category || "").trim().toLowerCase();
    const model = String(filter.model || "").trim();
    const search = String(filter.search || "").trim().toLowerCase();
    const headless = filter.headless === true ? true : filter.headless === false ? false : null;
    const range = normalizeRange(filter.startDate, filter.endDate);
    const startMs = dateStartMs(range.start);
    const endStartMs = dateStartMs(range.end);
    const toMs = endStartMs === null ? null : endStartMs + MS_DAY;
    const fromMs = startMs;

    const split = cnyById(events.filter((ev) => !isZeroUsageEvent(ev)), spend, allocation, nowMs);
    const rate = split.rate;
    const matched = [];
    for (let i = 0; i < events.length; i++) {
      const ev = events[i];
      if (kind && String(ev.kind || "").toLowerCase() !== kind) continue;
      if (category && modelCategory(ev.model) !== category) continue;
      if (model && String(ev.model || "") !== model) continue;
      if (headless !== null && Boolean(ev.is_headless) !== headless) continue;
      if (search) {
        const hay = `${ev.model || ""} ${ev.user_email || ""}`.toLowerCase();
        if (!hay.includes(search)) continue;
      }
      const ts = Number(ev.timestamp_ms) || 0;
      if (fromMs !== null && ts < fromMs) continue;
      if (toMs !== null && ts >= toMs) continue;
      matched.push(ev);
    }
    const selected = [];
    let hiddenZeroCount = 0;
    for (let i = 0; i < matched.length; i++) {
      if (isZeroUsageEvent(matched[i])) hiddenZeroCount++;
      else selected.push(matched[i]);
    }
    selected.sort((a, b) => (Number(b.timestamp_ms) || 0) - (Number(a.timestamp_ms) || 0));

    let included = 0, free = 0, onDemand = 0, other = 0, headlessCount = 0;
    let firstParty = 0, api = 0, grokBot = 0;
    let totalTokens = 0, totalCents = 0, totalCny = 0, hasCost = false;
    const dailyMap = new Map();
    const modelMap = new Map();
    const outEvents = [];

    for (let i = 0; i < selected.length; i++) {
      const ev = selected[i];
      const key = ev.id ? String(ev.id) : "#" + i;
      const allocated = split.byRef.has(ev) ? split.byRef.get(ev) : 0;
      const cents = costCents(ev);
      const tokens = Number(ev.tokens) || 0;
      totalTokens += tokens;
      totalCents += cents;
      totalCny += allocated;
      if (cents > 0) hasCost = true;
      const k = String(ev.kind || "");
      if (k === "included") included++;
      else if (k === "free") free++;
      else if (k === "on_demand") onDemand++;
      else other++;
      const cat = modelCategory(ev.model);
      if (cat === "grok_bot") grokBot++;
      else if (cat === "first_party") firstParty++;
      else api++;
      if (ev.is_headless) headlessCount++;

      const day = eventDate(ev.timestamp_ms);
      const drow = dailyMap.get(day) || { date: day, tokens: 0, cents: 0, count: 0, cny: 0 };
      drow.tokens += tokens;
      drow.cents += cents;
      drow.count += 1;
      drow.cny += allocated;
      dailyMap.set(day, drow);

      const name = ev.model && String(ev.model).trim() ? String(ev.model) : "—";
      const mrow = modelMap.get(name) || { name, tokens: 0, cents: 0, count: 0, headlessCount: 0, cny: 0 };
      mrow.tokens += tokens;
      mrow.cents += cents;
      mrow.count += 1;
      if (ev.is_headless) mrow.headlessCount += 1;
      mrow.cny += allocated;
      modelMap.set(name, mrow);

      outEvents.push(Object.assign({}, ev, { allocated_cny: allocated }));
    }

    const models = Array.from(modelMap.values()).sort(
      (a, b) => b.tokens - a.tokens || b.cents - a.cents || b.count - a.count
    );
    const daily = Array.from(dailyMap.values()).sort((a, b) => (a.date < b.date ? -1 : a.date > b.date ? 1 : 0));

    return {
      eventCount: outEvents.length,
      hiddenZeroCount,
      totalTokens,
      totalCents,
      hasCost,
      includedCount: included,
      freeCount: free,
      onDemandCount: onDemand,
      otherCount: other,
      headlessCount,
      firstPartyCount: firstParty,
      apiCount: api,
      grokBotCount: grokBot,
      daily,
      models,
      events: outEvents,
      totalCny,
      planCny: split.plan,
      onDemandCny: split.onDemand,
      usdCnyRate: rate,
      monthlyPlanUsd: split.monthly,
      actualCny: split.actual,
      usesActualCny: split.usesActual,
      windowPlanCny: split.windowPlan,
      rangeSwapped: range.swapped,
    };
  }

  function formatPerMillionKpi(totalCny, totalTokens) {
    const denom = totalTokens > 0 ? totalTokens / 1000000 : 0;
    if (denom <= 1e-12) return "";
    return "≈¥" + (Math.max(0, totalCny) / denom).toFixed(2);
  }

  function formatSpendKpi(r) {
    const total = r.totalCny, plan = r.planCny, onDemand = r.onDemandCny;
    if (plan <= 0 && onDemand <= 0 && total <= 0) return "";
    const rate = Number.isFinite(r.usdCnyRate) ? r.usdCnyRate.toFixed(2) : "NaN";
    if (r.usesActualCny) {
      let text = `已分摊 ${formatCny(total)}（月成本 ${formatCny(plan)}`;
      if (r.windowPlanCny > 0 && Math.abs(r.windowPlanCny - plan) > 0.005) {
        text += `，本窗口折算 ${formatCny(r.windowPlanCny)}`;
      }
      return `${text}，按需已计入）· 汇率 ${rate}`;
    }
    return `已分摊 ${formatCny(total)}（月费 ${formatCny(plan)} + 按需 ${formatCny(onDemand)}）· 汇率 ${rate}`;
  }

  function csvCell(value) {
    const v = value === null || value === undefined ? "" : String(value);
    return /[",\r\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v;
  }

  function eventsToCsv(events, rate, includeAccount, accountLabelOf) {
    const header = ["日期(本地时间)", "用户", "类型", "模型", "Token", "费用", "实付", "折扣", "云端Agent"];
    const lines = [];
    lines.push((includeAccount ? "账号," : "") + header.join(","));
    for (const ev of events) {
      const isFree = String(ev.kind || "").toLowerCase() === "free";
      const amount = Number(ev.allocated_cny) || 0;
      const cnyText = isFree ? "—" : formatCny(amount);
      const cells = [
        Number(ev.timestamp_ms) > 0 ? formatTime(ev.timestamp_ms) : "",
        ev.user_email || "",
        kindLabel(ev.kind),
        ev.model || "",
        String(Number(ev.tokens) || 0),
        formatCsvCost(ev),
        cnyText,
        formatDiscount(amount, costCents(ev), rate, ev.kind),
        ev.is_headless ? "是" : "否",
      ].map(csvCell);
      let line = cells.join(",");
      if (includeAccount) {
        const label = accountLabelOf ? accountLabelOf(ev) : ev._accountLabel || "";
        line = csvCell(label) + "," + line;
      }
      lines.push(line);
    }
    return "\ufeff" + lines.join("\r\n") + "\r\n";
  }

  /* ---------- 账号对比（对齐 core/src/events.rs build_account_compare） ---------- */

  function sanitizeChannel(raw) {
    const key = String(raw || "").trim().toLowerCase().replace(/[-\s]/g, "");
    if (key === "self_pay" || key === "self" || key === "selfpay" || raw === "自费") return "self_pay";
    if (key === "third_party" || key === "third" || key === "thirdparty" || raw === "第三方") return "third_party";
    return "";
  }

  function channelLabel(channel) {
    const key = sanitizeChannel(channel);
    if (key === "self_pay") return "自费";
    if (key === "third_party") return "第三方";
    return "未标";
  }

  function compareWindowMeta(source) {
    if (source === "cycle") return "本周期";
    if (source === "validity") return "有效期";
    return "近30天";
  }

  function compareRowNote(row, hasToken, lastError) {
    const error = String(lastError || "").trim();
    if (error.includes("解密")) return "Token 解不开";
    if (hasToken === false) return "未配置 Token";
    if (error && (error.includes("过期") || error.includes("无效") || error.includes("未配置"))) {
      return error.includes("未配置") ? "未配置 Token" : "登录已过期";
    }
    if (Number(row.plan_cny) <= 0 && Number(row.window_plan_cny) <= 0) return "未填成本";
    return "";
  }

  function compareCategory(count, tokens, cny) {
    const denom = tokens > 0 ? tokens / 1000000 : 0;
    return {
      count,
      tokens,
      cny,
      cny_per_million: denom > 1e-12 ? Math.max(0, cny) / denom : null,
      cny_per_request: count > 0 ? Math.max(0, cny) / count : null,
    };
  }

  function buildAccountCompare(items, nowMs) {
    const now = Number.isFinite(Number(nowMs)) ? Number(nowMs) : Date.now();
    const rows = (Array.isArray(items) ? items : []).map((item) => {
      const acc = item && item.account || {};
      const spend = item && item.spend || {};
      const win = compareWindow(acc, now);
      const days = windowDays(win.start, win.end);
      const events = (Array.isArray(item && item.events) ? item.events : []).filter((ev) => {
        const ts = Number(ev && ev.timestamp_ms);
        return Number.isFinite(ts) && ts >= win.start && ts <= win.end;
      });
      const rate = clampRate(spend.usd_cny_rate === undefined ? DEFAULT_RATE : spend.usd_cny_rate);
      const monthly = resolveMonthly(spend.monthly_plan_usd, spend.membership_type || acc.membership_type);
      const actual = clampActual(spend.actual_cny === undefined ? acc.actual_cny : spend.actual_cny);
      const usesActual = actual > 0;
      const plan = usesActual ? actual : monthly * rate;
      const daily = plan > 0 ? plan / HOLDING_DAYS : 0;
      let windowPlan = daily * days;
      if (usesActual) windowPlan = Math.min(windowPlan, actual);
      const remainingRaw = acc.last_remaining;
      const hasRemaining = remainingRaw !== null && remainingRaw !== undefined && Number.isFinite(Number(remainingRaw));
      const quotaRemaining = hasRemaining ? Math.round(Math.min(100, Math.max(0, Number(remainingRaw))) * 100) / 100 : null;
      const quotaUsed = hasRemaining ? Math.round((100 - quotaRemaining) * 100) / 100 : null;
      const actualCost = hasRemaining ? Math.round(Math.max(0, plan) * quotaUsed * 100) / 10000 : null;
      const pool = events.filter((ev) => costPool(ev.kind, usesActual));
      const includedSum = pool.reduce((sum, ev) => sum + costCents(ev), 0);
      const cats = {
        first_party: { count: 0, tokens: 0, cny: 0 },
        api: { count: 0, tokens: 0, cny: 0 },
        grok_bot: { count: 0, tokens: 0, cny: 0 },
      };
      let onDemandCny = 0;
      let totalCny = 0;
      let totalTokens = 0;
      for (const ev of events) {
        const amount = allocateEvent(ev, includedSum, pool.length, windowPlan, rate, usesActual);
        totalCny += amount;
        totalTokens += Number(ev.tokens) || 0;
        if (String(ev.kind || "") === "on_demand") onDemandCny += amount;
        const bucket = modelCategory(ev.model);
        const row = cats[bucket] || (cats[bucket] = { count: 0, tokens: 0, cny: 0 });
        row.count += 1;
        row.tokens += Number(ev.tokens) || 0;
        row.cny += amount;
      }
      const category = (name) => compareCategory(cats[name].count, cats[name].tokens, cats[name].cny);
      const denom = totalTokens > 0 ? totalTokens / 1000000 : 0;
      const channel = sanitizeChannel(acc.channel);
      const labelText = String(acc.label || "").trim();
      const accountId = String(acc.id || item && item.account_id || "");
      return {
        account_id: accountId,
        label: labelText || accountId,
        channel,
        channel_label: channelLabel(channel),
        membership_type: String(acc.membership_type || ""),
        window_label: compareWindowMeta(win.source),
        window_source: win.source,
        window_days: days,
        plan_cny: plan,
        daily_holding_cny: daily,
        window_plan_cny: windowPlan,
        quota_remaining_percent: quotaRemaining,
        quota_used_percent: quotaUsed,
        actual_cost_cny: actualCost,
        on_demand_cny: onDemandCny,
        total_cny: totalCny,
        event_count: events.length,
        total_tokens: totalTokens,
        cny_per_million: denom > 1e-12 ? Math.max(0, totalCny) / denom : 0,
        cny_per_request: events.length ? Math.max(0, totalCny) / events.length : 0,
        first_party: category("first_party"),
        api: category("api"),
        grok_bot: category("grok_bot"),
        has_token: item.has_token !== false,
        last_error: item.last_error || "",
      };
    });
    const groups = [];
    for (const channel of ["self_pay", "third_party", ""]) {
      const bucket = rows.filter((row) => row.channel === channel);
      if (!bucket.length) continue;
      const sumCat = (name) => compareCategory(
        bucket.reduce((sum, row) => sum + row[name].count, 0),
        bucket.reduce((sum, row) => sum + row[name].tokens, 0),
        bucket.reduce((sum, row) => sum + row[name].cny, 0)
      );
      const actualValues = bucket.map((row) => row.actual_cost_cny).filter((value) => value !== null && value !== undefined && Number.isFinite(Number(value)));
      groups.push({
        channel,
        channel_label: channelLabel(channel),
        rows: bucket,
        daily_holding_cny: bucket.reduce((sum, row) => sum + row.daily_holding_cny, 0),
        total_cny: bucket.reduce((sum, row) => sum + row.total_cny, 0),
        actual_cost_cny: actualValues.length ? Math.round(actualValues.reduce((sum, value) => sum + Number(value), 0) * 10000) / 10000 : null,
        event_count: bucket.reduce((sum, row) => sum + row.event_count, 0),
        total_tokens: bucket.reduce((sum, row) => sum + row.total_tokens, 0),
        first_party: sumCat("first_party"),
        api: sumCat("api"),
        grok_bot: sumCat("grok_bot"),
      });
    }
    return { rows, groups, holding_days: HOLDING_DAYS };
  }

  function compareBestEligible(row) {
    return Boolean(row) && Number(row.total_tokens) > 0 && Number.isFinite(Number(row.cny_per_million)) &&
      row.cny_per_million !== null &&
      (Number(row.plan_cny) > 0 || Number(row.window_plan_cny) > 0);
  }

  function compareBestPerMillion(rows) {
    const values = (rows || []).filter(compareBestEligible).map((row) => Number(row.cny_per_million));
    return values.length ? Math.min(...values) : null;
  }

  function compareWindowsMixed(rows) {
    const sources = new Set();
    for (const row of rows || []) {
      if (compareBestEligible(row)) sources.add(String(row.window_source || ""));
    }
    return sources.size > 1;
  }

  const COMPARE_CSV_HEADER = "账号,渠道,套餐,窗口,窗口天数,日均持有,窗口实付,实际费用,请求,Token,¥/百万Token,¥/次,First-party次数,First-party Token,First-party实付,First-party ¥/百万,First-party ¥/次,API次数,API Token,API实付,API ¥/百万,API ¥/次,Grok Bot次数,Grok Bot Token,Grok Bot实付,Grok Bot ¥/百万,Grok Bot ¥/次";

  function optionalMoney4(row, key) {
    const value = row ? row[key] : null;
    return value === null || value === undefined || !Number.isFinite(Number(value)) ? "" : Number(value).toFixed(4);
  }

  function compareCategoryCells(row) {
    const cat = row || { count: 0, tokens: 0, cny: 0 };
    return [
      String(Number(cat.count) || 0),
      String(Number(cat.tokens) || 0),
      (Number(cat.cny) || 0).toFixed(4),
      optionalMoney4(cat, "cny_per_million"),
      optionalMoney4(cat, "cny_per_request"),
    ];
  }

  function compareCsvLine(row, isGroup) {
    const name = isGroup ? `${row.channel_label || ""}合计` : (row.label || "");
    const days = isGroup || Number(row.window_days) <= 0 ? "" : Number(row.window_days).toFixed(2);
    const cells = [
      csvCell(name),
      csvCell(row.channel_label || ""),
      csvCell(isGroup ? "" : row.membership_type || ""),
      csvCell(isGroup ? "" : row.window_label || ""),
      days,
      Number(row.daily_holding_cny || 0).toFixed(4),
      Number(row.total_cny || 0).toFixed(4),
      optionalMoney4(row, "actual_cost_cny"),
      String(Number(row.event_count) || 0),
      String(Number(row.total_tokens) || 0),
      isGroup ? "" : (Number.isFinite(Number(row.cny_per_million)) ? Number(row.cny_per_million).toFixed(4) : ""),
      isGroup ? "" : (Number.isFinite(Number(row.cny_per_request)) ? Number(row.cny_per_request).toFixed(4) : ""),
    ];
    for (const key of ["first_party", "api", "grok_bot"]) cells.push(...compareCategoryCells(row[key]));
    return cells.join(",");
  }

  function buildAccountCompareCsv(report, newline) {
    const nl = newline === "\n" ? "\n" : "\r\n";
    const lines = [COMPARE_CSV_HEADER];
    for (const row of (report && report.rows) || []) lines.push(compareCsvLine(row, false));
    for (const group of (report && report.groups) || []) lines.push(compareCsvLine(group, true));
    return lines.join(nl) + nl;
  }

  function formatMembershipType(raw) {
    const key = String(raw || "").trim();
    if (!key) return "未知";
    switch (key.toLowerCase()) {
      case "pro": return "Pro";
      case "pro_plus": case "pro+": return "Pro+";
      case "ultra": return "Ultra";
      case "free": case "unpaid": return "Free";
      case "hobby": return "Hobby";
      case "enterprise": case "enterprise_trial": return "Enterprise";
      case "team": case "teams": return "Team";
      case "business": return "Business";
      case "plus": case "x_plus": return "Plus";
      case "premium": case "x_premium": return "Premium";
      case "super": case "x_super": return "Super";
      case "x_ultra": case "x-ultra": return "Ultra";
      default: return key;
    }
  }

  /* ---------- 按日 / 按小时模型堆叠图（对齐 core/src/events.rs build_chart） ---------- */

  function chartModelLabel(name) {
    const text = String(name || "").trim();
    return text.startsWith("cursor-") ? text.slice(7) : text;
  }

  function hourFloor(ts) {
    return Math.floor(Math.max(0, Number(ts) || 0) / MS_HOUR) * MS_HOUR;
  }

  function dayFloor(ts) {
    const local = Math.max(0, Number(ts) || 0) + TZ_OFFSET_MS;
    return Math.floor(local / MS_DAY) * MS_DAY - TZ_OFFSET_MS;
  }

  function eventHourKey(ts) {
    const p = parts8h(ts);
    return `${eventDate(ts)} ${String(p.hour).padStart(2, "0")}:00`;
  }

  function chartCaption(hourly, keys) {
    const kind = hourly ? "按小时 Token" : "按日 Token";
    if (!keys.length) return `${kind}（本地时间）`;
    const first = keys[0];
    const last = keys[keys.length - 1];
    if (first === last) return `${kind}（本地时间 · ${first}）`;
    if (hourly && first.slice(0, 10) === last.slice(0, 10)) {
      return `${kind}（本地时间 · ${first.slice(0, 10)} ${first.slice(11)}–${last.slice(11)}）`;
    }
    return `${kind}（本地时间 · ${first} 至 ${last}）`;
  }

  function buildUsageChart(events, hourly, hiddenModels) {
    const list = Array.isArray(events) ? events : [];
    const hidden = new Set(Array.isArray(hiddenModels) ? hiddenModels : []);
    const totals = new Map();
    for (const ev of list) {
      const name = String(ev.model || "").trim() || "—";
      const row = totals.get(name) || { name, tokens: 0, cents: 0, count: 0, cny: 0 };
      row.tokens += Number(ev.tokens) || 0;
      row.cents += costCents(ev);
      row.count += 1;
      row.cny += Number(ev.allocated_cny) || 0;
      totals.set(name, row);
    }
    const models = Array.from(totals.values()).sort(
      (a, b) => b.tokens - a.tokens || b.cents - a.cents || b.count - a.count || (a.name < b.name ? -1 : a.name > b.name ? 1 : 0)
    ).map((row) => row.name);
    if (!list.length) return { hourly: Boolean(hourly), caption: chartCaption(hourly, []), models, buckets: [] };
    const visible = models.filter((name) => !hidden.has(name));
    const stamps = list.map((ev) => Number(ev.timestamp_ms) || 0);
    const minTs = Math.min(...stamps);
    const maxTs = Math.max(...stamps);
    let keys;
    if (hourly) {
      const last = hourFloor(maxTs);
      let first = hourFloor(minTs);
      if ((last - first) / MS_HOUR + 1 > 48) first = last - 47 * MS_HOUR;
      keys = [];
      for (let t = first; t <= last; t += MS_HOUR) keys.push(eventHourKey(t));
    } else {
      const last = dayFloor(maxTs);
      const first = dayFloor(minTs);
      keys = [];
      for (let t = first; t <= last; t += MS_DAY) keys.push(eventDate(t));
    }
    const keySet = new Set(keys);
    const cells = new Map();
    for (const ev of list) {
      const key = hourly ? eventHourKey(ev.timestamp_ms) : eventDate(ev.timestamp_ms);
      if (!keySet.has(key)) continue;
      const name = String(ev.model || "").trim() || "—";
      if (!visible.includes(name)) continue;
      const cellKey = key + "\u0000" + name;
      const cell = cells.get(cellKey) || { tokens: 0, cents: 0, count: 0, cny: 0 };
      cell.tokens += Number(ev.tokens) || 0;
      cell.cents += costCents(ev);
      cell.count += 1;
      cell.cny += Number(ev.allocated_cny) || 0;
      cells.set(cellKey, cell);
    }
    const multiDay = hourly && keys[0].slice(0, 10) !== keys[keys.length - 1].slice(0, 10);
    const buckets = keys.map((key) => {
      const slices = [];
      let tokens = 0, cents = 0, count = 0, cny = 0;
      for (const name of visible) {
        const cell = cells.get(key + "\u0000" + name);
        if (!cell || !(cell.tokens > 0 || cell.cents > 0 || cell.count > 0 || cell.cny > 0)) continue;
        slices.push({ model: name, tokens: cell.tokens, cents: cell.cents, count: cell.count, cny: cell.cny });
        tokens += cell.tokens;
        cents += cell.cents;
        count += cell.count;
        cny += cell.cny;
      }
      let label;
      if (!hourly) label = key.length >= 10 ? key.slice(5) : key;
      else {
        const hour = key.length >= 13 ? key.slice(11, 13) : key;
        label = multiDay ? `${key.slice(5, 10)} ${hour}` : hour;
      }
      return { key, label, tokens, cents, count, cny, slices };
    });
    return { hourly: Boolean(hourly), caption: chartCaption(hourly, keys), models, buckets };
  }

  /* 与桌面端导出文件名近似：cursor-usage-<账号>-<yyyymmdd>.csv */
  function exportFilename(label, day) {
    const slug = String(label || "all")
      .trim()
      .replace(/[\\/:*?"<>|\s]+/g, "-")
      .replace(/^-+|-+$/g, "") || "all";
    return `cursor-usage-${slug}-${day}.csv`;
  }

  return {
    MS_DAY,
    TZ_OFFSET_MS,
    kindLabel,
    modelCategory,
    categoryLabel,
    costCents,
    formatUsdCents,
    formatCny,
    formatTokenCount,
    formatDiscount,
    parsePointsValue,
    doubaoCost,
    formatPoints,
    formatPointsUnit,
    DOUBAO_TOKEN_ESTIMATE,
    DOUBAO_MODEL_MULTIPLIERS,
    doubaoModelMultiplier,
    doubaoModelTokensPerPoint,
    estimateDoubaoChatTokens,
    normalizeDoubaoKind,
    buildDoubaoReport,
    fillDailySeries,
    formatDetailCost,
    formatCsvCost,
    isZeroUsageEvent,
    formatTime,
    eventDate,
    dateStartMs,
    currentMonthRange,
    normalizeRange,
    compareWindow,
    cnyById,
    buildReport,
    formatPerMillionKpi,
    formatSpendKpi,
    eventsToCsv,
    exportFilename,
    parseIsoMs,
    sanitizeChannel,
    channelLabel,
    compareRowNote,
    buildAccountCompare,
    compareBestEligible,
    compareBestPerMillion,
    compareWindowsMixed,
    buildAccountCompareCsv,
    COMPARE_CSV_HEADER,
    formatMembershipType,
    chartModelLabel,
    buildUsageChart,
    buildDoubaoChart,
  };
});