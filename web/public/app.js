/* 余量计 Remain · 用量明细 Web 原型页面逻辑 */
(function () {
  "use strict";

  const R = window.CRReport;
  const $ = (sel) => document.querySelector(sel);
  // 桌面端（WKWebView / WebView2）会注入 window.CRDesktop；线上浏览器模式没有这个对象
  const bridge = window.CRDesktop && window.CRDesktop.isDesktop ? window.CRDesktop : null;
  const DESKTOP = Boolean(bridge);

  const QUERY_STORAGE_KEY = "cursorremain.usage.query.v1";
  const WINDOW_NAME_PREFIX = "cursorremain.usage.query.v1:";
  const CURSOR_KINDS = ["", "included", "free", "on_demand"];
  const CURSOR_CATEGORIES = ["", "first_party", "api", "grok_bot"];
  const CURSOR_CLOUDS = ["", "local", "cloud"];
  const DOUBAO_TYPES = ["", "image", "video", "chat"];
  const CURSOR_SORT_KEYS = new Set(["date", "account", "user", "kind", "model", "tokens", "cost", "cny", "cloud"]);
  const DOUBAO_SORT_KEYS = new Set(["date", "account", "type", "model", "title", "source", "cost"]);
  const CURSOR_TREND_KEYS = new Set(["cny", "tokens", "count"]);
  const DOUBAO_TREND_KEYS = new Set(["points", "tokens", "count"]);
  const CURSOR_KIND_LABELS = { included: "套餐内", free: "免费", on_demand: "按需" };
  const CURSOR_CATEGORY_LABELS = { first_party: "First-party", api: "API", grok_bot: "Grok Bot" };
  const CURSOR_CLOUD_LABELS = { local: "本机", cloud: "云端 Agent" };
  const DOUBAO_TYPE_LABELS = { image: "图片生成", video: "视频生成", chat: "对话" };
  const RANGE_WEEKDAYS = ["一", "二", "三", "四", "五", "六", "日"];

  function defaultCursorFilters(cycleRange) {
    const range = cycleRange && cycleRange.start && cycleRange.end
      ? R.normalizeRange(cycleRange.start, cycleRange.end)
      : R.currentMonthRange(Date.now());
    return {
      account: "all",
      startDate: range.start,
      endDate: range.end,
      rangePreset: "cycle",
      kind: "",
      category: "",
      model: "",
      cloud: "",
      scope: "mine",
    };
  }

  function defaultDoubaoFilters() {
    const range = R.currentMonthRange(Date.now());
    return { account: "all", startDate: range.start, endDate: range.end, type: "", model: "" };
  }

  function parseStoredQuery(raw) {
    if (!raw || typeof raw !== "object") return null;
    return raw;
  }

  function readPersistedQuery() {
    try {
      const saved = parseStoredQuery(JSON.parse(window.localStorage.getItem(QUERY_STORAGE_KEY)));
      if (saved) return saved;
    } catch (_) { /* 文件协议或隐私模式下 localStorage 可能不可用 */ }
    try {
      if (typeof window.name === "string" && window.name.indexOf(WINDOW_NAME_PREFIX) === 0) {
        return parseStoredQuery(JSON.parse(window.name.slice(WINDOW_NAME_PREFIX.length)));
      }
    } catch (_) { /* ignore */ }
    return null;
  }

  function readStoredDate(filters, key, fallback) {
    if (!Object.prototype.hasOwnProperty.call(filters, key)) return fallback;
    const value = String(filters[key] === null || filters[key] === undefined ? "" : filters[key]).trim();
    if (!value) return "";
    return /^\d{4}-\d{2}-\d{2}$/.test(value) ? value : fallback;
  }

  function normalizeStoredSort(raw, allowed, fallback) {
    if (!raw || typeof raw !== "object" || !allowed.has(raw.key)) return fallback;
    return { key: raw.key, dir: raw.dir === "asc" ? "asc" : "desc" };
  }

  function normalizeStoredCursor(raw, migrateLegacyRange) {
    const defaults = defaultCursorFilters();
    const src = raw && typeof raw === "object" ? raw : {};
    const hasFilters = Boolean(src.filters && typeof src.filters === "object");
    const f = hasFilters ? src.filters : {};
    const startDate = readStoredDate(f, "startDate", defaults.startDate);
    const endDate = readStoredDate(f, "endDate", defaults.endDate);
    let rangePreset = "cycle";
    if (hasFilters) {
      if (f.rangePreset === "cycle") {
        rangePreset = "cycle";
      } else if (f.rangePreset === "") {
        rangePreset = "";
      } else if (migrateLegacyRange) {
        // 旧版本默认自然月，升级后把未经用户自定义的默认月份迁移为「本额度周期」
        const oldMonth = R.currentMonthRange(Date.now());
        const legacyDefault = !Object.prototype.hasOwnProperty.call(f, "startDate") && !Object.prototype.hasOwnProperty.call(f, "endDate")
          ? true
          : startDate === oldMonth.start && endDate === oldMonth.end;
        rangePreset = legacyDefault ? "cycle" : "";
      } else {
        rangePreset = "";
      }
    }
    return {
      filters: {
        account: typeof f.account === "string" && f.account ? f.account : "all",
        startDate,
        endDate,
        rangePreset,
        kind: CURSOR_KINDS.includes(f.kind) ? f.kind : "",
        category: CURSOR_CATEGORIES.includes(f.category) ? f.category : "",
        model: typeof f.model === "string" ? f.model : "",
        cloud: CURSOR_CLOUDS.includes(f.cloud) ? f.cloud : "",
        scope: f.scope === "team" ? "team" : "mine",
      },
      search: typeof src.search === "string" ? src.search : "",
      sort: normalizeStoredSort(src.sort, CURSOR_SORT_KEYS, { key: "date", dir: "desc" }),
      trendMetric: CURSOR_TREND_KEYS.has(src.trendMetric) ? src.trendMetric : "cny",
      chartHourly: src.chartHourly === true,
      chartHiddenModels: Array.isArray(src.chartHiddenModels)
        ? src.chartHiddenModels.filter((name) => typeof name === "string" && name).slice(0, 100)
        : [],
    };
  }

  function normalizeStoredDoubao(raw) {
    const defaults = defaultDoubaoFilters();
    const src = raw && typeof raw === "object" ? raw : {};
    const f = src.filters && typeof src.filters === "object" ? src.filters : {};
    return {
      filters: {
        account: typeof f.account === "string" && f.account ? f.account : "all",
        startDate: readStoredDate(f, "startDate", defaults.startDate),
        endDate: readStoredDate(f, "endDate", defaults.endDate),
        type: DOUBAO_TYPES.includes(f.type) ? f.type : "",
        model: typeof f.model === "string" ? f.model : "",
      },
      search: typeof src.search === "string" ? src.search : "",
      sort: normalizeStoredSort(src.sort, DOUBAO_SORT_KEYS, { key: "date", dir: "desc" }),
      trendMetric: DOUBAO_TREND_KEYS.has(src.trendMetric) ? src.trendMetric : "points",
      chartHiddenModels: Array.isArray(src.chartHiddenModels)
        ? src.chartHiddenModels.filter((name) => typeof name === "string" && name).slice(0, 200)
        : [],
    };
  }

  const QUERY_STATE_VERSION = 2;
  const SAVED_QUERY = readPersistedQuery();
  const SAVED_VERSION = Number(SAVED_QUERY && SAVED_QUERY.version) || 1;
  const INITIAL_CURSOR_QUERY = normalizeStoredCursor(SAVED_QUERY && SAVED_QUERY.cursor, SAVED_VERSION < QUERY_STATE_VERSION);
  const INITIAL_DOUBAO_QUERY = normalizeStoredDoubao(SAVED_QUERY && SAVED_QUERY.doubao);

  const el = {
    loadingView: $("#loading-view"),
    loginView: $("#login-view"),
    appView: $("#app-view"),
    themeSwitch: $("#theme-switch"),
    loginForm: $("#login-form"),
    loginEmail: $("#login-email"),
    loginPassword: $("#login-password"),
    loginError: $("#login-error"),
    loginBtn: $("#login-btn"),

    brandSub: $("#brand-sub"),
    syncStamp: $("#sync-stamp"),
    userEmail: $("#user-email"),
    syncBtn: $("#sync-btn"),
    settingsBtn: $("#settings-btn"),
    logoutBtn: $("#logout-btn"),
    banner: $("#banner"),

    cursorDateTrigger: $("#cursor-date-trigger"),
    cursorDateValue: $("#cursor-date-value"),
    cursorDateDuration: $("#cursor-date-duration"),
    filterChips: $("#filter-chips"),
    fAccount: $("#f-account"),
    fKind: $("#f-kind"),
    fCategory: $("#f-category"),
    fModel: $("#f-model"),
    fCloud: $("#f-cloud"),
    fSearch: $("#f-search"),
    fReset: $("#f-reset"),
    fieldAccount: $("#field-account"),
    fieldScope: $("#field-scope"),
    fScope: $("#f-scope"),
    filterBox: $("#filter-box"),
    filterBadge: $("#filter-badge"),

    kpi: $("#kpi"),
    metaLine: $("#meta-line"),
    cursorTrendSummary: $("#cursor-trend-summary"),
    cursorTrendHint: $("#cursor-trend-hint"),
    cursorTrendMetrics: $("#cursor-trend-metrics"),
    usageChartCaption: $("#usage-chart-caption"),
    usageChartLegend: $("#usage-chart-legend"),
    usageChartGranularity: $("#usage-chart-granularity"),
    usageChart: $("#usage-chart"),

    modelsHead: $("#models-head"),
    modelsBody: $("#models-body"),
    modelsHint: $("#models-hint"),

    detailCount: $("#detail-count"),
    detailHint: $("#detail-hint"),
    exportBtn: $("#export-btn"),
    detailHead: $("#detail-head"),
    detailBody: $("#detail-body"),
    detailTable: $("#detail-table"),
    detailPager: $("#detail-pager"),
    detailPrev: $("#detail-prev"),
    detailNext: $("#detail-next"),
    detailPageInfo: $("#detail-page-info"),
    detailPageSize: $("#detail-page-size"),
    emptyState: $("#empty-state"),
    emptyText: $("#empty-text"),
    emptyReset: $("#empty-reset"),

    footNote: $("#foot-note"),
    toast: $("#toast"),

    tabCursor: $("#tab-cursor"),
    tabDoubao: $("#tab-doubao"),
    tabCompare: $("#tab-compare"),
    tabQuota: $("#tab-quota"),
    doubaoTabCount: $("#doubao-tab-count"),
    cursorView: $("#cursor-view"),
    doubaoView: $("#doubao-view"),
    compareView: $("#compare-view"),
    quotaView: $("#quota-view"),

    doubaoDateTrigger: $("#doubao-date-trigger"),
    doubaoDateValue: $("#doubao-date-value"),
    doubaoDateDuration: $("#doubao-date-duration"),
    doubaoFilterChips: $("#doubao-filter-chips"),
    dAccount: $("#d-account"),
    dType: $("#d-type"),
    dModel: $("#d-model"),
    dSearch: $("#d-search"),
    dReset: $("#d-reset"),
    doubaoFieldAccount: $("#doubao-field-account"),
    doubaoFilterBox: $("#doubao-filter-box"),
    doubaoFilterBadge: $("#doubao-filter-badge"),
    doubaoKpi: $("#doubao-kpi"),
    doubaoQuotaDetails: $("#doubao-quota-details"),
    doubaoQuotaDetailsClose: $("#doubao-quota-details-close"),
    doubaoQuotaDetailsBody: $("#doubao-quota-details-body"),
    doubaoQuotaDetailsSummary: $("#doubao-quota-details-summary"),
    doubaoMeta: $("#doubao-meta-line"),
    doubaoEstimateNote: $("#doubao-estimate-note"),
    doubaoTrendSummary: $("#doubao-trend-summary"),
    doubaoTrendHint: $("#doubao-trend-hint"),
    doubaoTrendMetrics: $("#doubao-trend-metrics"),
    doubaoUsageCaption: $("#doubao-usage-caption"),
    doubaoUsageLegend: $("#doubao-usage-legend"),
    doubaoTrend: $("#doubao-trend"),
    doubaoModelsHint: $("#doubao-models-hint"),
    doubaoModelsHead: $("#doubao-models-head"),
    doubaoModelsBody: $("#doubao-models-body"),
    doubaoCount: $("#doubao-detail-count"),
    doubaoHint: $("#doubao-detail-hint"),
    doubaoExportBtn: $("#doubao-export-btn"),
    doubaoHead: $("#doubao-detail-head"),
    doubaoBody: $("#doubao-detail-body"),
    doubaoTable: $("#doubao-detail-table"),
    doubaoEmpty: $("#doubao-empty-state"),
    doubaoEmptyText: $("#doubao-empty-text"),
    doubaoEmptyReset: $("#doubao-empty-reset"),
    doubaoPager: $("#doubao-detail-pager"),
    doubaoPrev: $("#doubao-detail-prev"),
    doubaoNext: $("#doubao-detail-next"),
    doubaoPageInfo: $("#doubao-detail-page-info"),
    doubaoPageSize: $("#doubao-detail-page-size"),

    compareHint: $("#compare-hint"),
    compareMeta: $("#compare-meta"),
    compareExportBtn: $("#compare-export-btn"),
    compareWrap: $("#compare-wrap"),

    cursorQuotaHint: $("#cursor-quota-hint"),
    cursorQuotaSummary: $("#cursor-quota-summary"),
    cursorQuotaGrid: $("#cursor-quota-grid"),
    doubaoQuotaHint: $("#doubao-quota-hint"),
    doubaoQuotaGrid: $("#doubao-quota-grid"),
    doubaoQuotaNote: $("#doubao-quota-note"),

    authExtra: $("#auth-extra"),
    authExtraTitle: $("#auth-extra-title"),
    authExtraClose: $("#auth-extra-close"),
    registerForm: $("#register-form"),
    verifyForm: $("#verify-form"),
    registerFeedback: $("#register-feedback"),
    resetRequestForm: $("#reset-request-form"),
    resetConfirmForm: $("#reset-confirm-form"),
    resetFeedback: $("#reset-feedback"),
    resendForm: $("#resend-form"),
    resendFeedback: $("#resend-feedback"),

    settingsModal: $("#settings-modal"),
    settingsClose: $("#settings-close"),
    costForm: $("#cost-form"),
    costMonthly: $("#cost-monthly"),
    costRate: $("#cost-rate"),
    costFeedback: $("#cost-feedback"),
    accountsManage: $("#accounts-manage"),
    accountsFeedback: $("#accounts-feedback"),
    cloudEmailNote: $("#cloud-email-note"),
    passwordForm: $("#password-form"),
    pwOld: $("#pw-old"),
    pwNew: $("#pw-new"),
    passwordFeedback: $("#password-feedback"),
    cloudDeleteBtn: $("#cloud-delete-btn"),
    cloudDeleteBox: $("#cloud-delete-box"),
    cloudDeletePassword: $("#cloud-delete-password"),
    cloudDeleteCancel: $("#cloud-delete-cancel"),
    cloudDeleteConfirm: $("#cloud-delete-confirm"),
    cloudDeleteFeedback: $("#cloud-delete-feedback"),
  };

  const state = {
    snap: null,
    accounts: [],
    allEvents: [],
    eventsByAccount: new Map(),
    allTeamEvents: [],
    teamEventsByAccount: new Map(),
    teamAvailable: false,
    activeAccountId: "",
    filters: Object.assign({}, INITIAL_CURSOR_QUERY.filters),
    search: INITIAL_CURSOR_QUERY.search,
    sort: Object.assign({}, INITIAL_CURSOR_QUERY.sort),
    cursorTrendMetric: INITIAL_CURSOR_QUERY.trendMetric,
    cursorUsageCharts: null,
    chartHourly: INITIAL_CURSOR_QUERY.chartHourly === true,
    chartHiddenModels: INITIAL_CURSOR_QUERY.chartHiddenModels.slice(),
    usageChart: null,
    modelNames: [],
    current: null,
    desktop: false,
    syncing: false,
    exportingCount: 0,
    view: ["cursor", "doubao", "compare", "quota"].includes(SAVED_QUERY && SAVED_QUERY.view) ? SAVED_QUERY.view : "cursor",
    doubaoAccounts: [],
    doubaoRecords: [],
    doubaoFilters: Object.assign({}, INITIAL_DOUBAO_QUERY.filters),
    doubaoSearch: INITIAL_DOUBAO_QUERY.search,
    doubaoSort: Object.assign({}, INITIAL_DOUBAO_QUERY.sort),
    doubaoTrendMetric: INITIAL_DOUBAO_QUERY.trendMetric,
    doubaoUsageChartRaw: null,
    doubaoTrendChart: null,
    doubaoChartHiddenModels: INITIAL_DOUBAO_QUERY.chartHiddenModels.slice(),
    doubaoModelNames: [],
    doubaoCurrent: { records: [] },
    compareReport: null,
    doubaoQuotaAccounts: [],
    quotaDetailsExpanded: {},
    quotaDetailsOpen: false,
    settingsOpen: false,
    // 数据库查询模式（线上 Web 使用；桌面端与本地演示仍走内存快照）
    dbMode: false,
    queryMeta: null,
    cursorPage: 1,
    cursorPageSize: 50,
    cursorQueryKey: "",
    cursorResult: null,
    cursorSeq: 0,
    cursorAbort: null,
    doubaoPage: 1,
    doubaoPageSize: 50,
    doubaoQueryKey: "",
    doubaoResult: null,
    doubaoSeq: 0,
    doubaoAbort: null,
    compareSeq: 0,
    compareRevision: null,
  };

  const rangePickers = { cursor: null, doubao: null };
  let activeRangePicker = null;
  let rangeBackdrop = null;

  function persistQueryState() {
    let payload = "";
    try {
      payload = JSON.stringify({
        version: QUERY_STATE_VERSION,
        view: state.view,
        cursor: {
          filters: state.filters,
          search: state.search,
          sort: state.sort,
          trendMetric: state.cursorTrendMetric,
          chartHourly: state.chartHourly,
          chartHiddenModels: state.chartHiddenModels,
        },
        doubao: {
          filters: state.doubaoFilters,
          search: state.doubaoSearch,
          sort: state.doubaoSort,
          trendMetric: state.doubaoTrendMetric,
          chartHiddenModels: state.doubaoChartHiddenModels,
        },
      });
    } catch (_) {
      return;
    }
    try {
      window.localStorage.setItem(QUERY_STORAGE_KEY, payload);
    } catch (_) { /* ignore */ }
    try { window.name = WINDOW_NAME_PREFIX + payload; } catch (_) { /* ignore */ }
  }

  /* ---------- 日期范围与快捷查询 ---------- */

  function pad2(n) {
    return String(n).padStart(2, "0");
  }

  function shiftDate(date, deltaDays) {
    const ms = R.dateStartMs(date);
    if (ms === null) return "";
    return R.eventDate(ms + deltaDays * R.MS_DAY);
  }

  function monthRangeFor(year, month) {
    const lastDay = new Date(Date.UTC(year, month, 0)).getUTCDate();
    return { start: `${year}-${pad2(month)}-01`, end: `${year}-${pad2(month)}-${pad2(lastDay)}` };
  }

  function shiftYearMonth(year, month, delta) {
    const total = year * 12 + (month - 1) + delta;
    return { year: Math.floor(total / 12), month: ((total % 12) + 12) % 12 + 1 };
  }

  function accountQuotaCycleRange(acc) {
    if (!acc || typeof acc !== "object") return null;
    const startMs = R.parseIsoMs(acc.billing_cycle_start);
    if (startMs !== null) {
      const endMs = R.parseIsoMs(acc.billing_cycle_end);
      const start = R.eventDate(startMs);
      let end = endMs !== null && endMs >= startMs ? R.eventDate(endMs) : start;
      if (!end || end < start) end = start;
      return { start, end };
    }
    const kind = String(acc.account_kind || "").trim().toLowerCase().replace(/-/g, "_");
    if (kind === "temporary" || kind === "temp" || kind === "short") {
      const tempStart = R.parseIsoMs(acc.temp_start_at);
      if (tempStart !== null) {
        const days = Math.min(999, Math.max(0, Number(acc.temp_valid_days) || 0));
        const hours = Math.min(23, Math.max(0, Number(acc.temp_valid_hours) || 0));
        const span = days * R.MS_DAY + hours * 3600000;
        const endMs = span > 0 ? tempStart + span : tempStart;
        return { start: R.eventDate(tempStart), end: R.eventDate(Math.max(tempStart, endMs)) };
      }
    }
    return null;
  }

  function selectedCursorCycleAccount(accountFilter) {
    if (typeof state === "undefined" || !state || !Array.isArray(state.accounts)) return null;
    const target = accountFilter === undefined
      ? (state.filters ? state.filters.account : "all")
      : String(accountFilter || "all");
    if (target !== "all") {
      return state.accounts.find((acc) => acc && acc.id === target) || null;
    }
    const active = state.accounts.find((acc) => acc && acc.id === state.activeAccountId);
    if (active && accountQuotaCycleRange(active)) return active;
    return state.accounts.find((acc) => accountQuotaCycleRange(acc)) || active || state.accounts[0] || null;
  }

  function currentQuotaCycleRange(accountFilter) {
    return accountQuotaCycleRange(selectedCursorCycleAccount(accountFilter));
  }

  function resolvedCursorDefaultFilters(accountFilter) {
    return defaultCursorFilters(currentQuotaCycleRange(accountFilter));
  }

  function applyCycleRangeToFilters() {
    if (!state.filters || state.filters.rangePreset !== "cycle") return false;
    const range = currentQuotaCycleRange() || R.currentMonthRange(Date.now());
    const normalized = R.normalizeRange(range.start, range.end);
    state.filters.startDate = normalized.start;
    state.filters.endDate = normalized.end;
    return true;
  }

  function dateRangePresets(nowMs, cycleRange) {
    const now = Number.isFinite(Number(nowMs)) ? Number(nowMs) : Date.now();
    const today = R.eventDate(now);
    const parts = today.split("-").map(Number);
    const year = parts[0];
    const month = parts[1];
    const current = R.currentMonthRange(now);
    const prev = shiftYearMonth(year, month, -1);
    const lastMonth = monthRangeFor(prev.year, prev.month);
    const yesterday = shiftDate(today, -1);
    const presets = [];
    const cycle = cycleRange ? R.normalizeRange(cycleRange.start, cycleRange.end) : null;
    if (cycle && cycle.start && cycle.end) {
      presets.push({ key: "cycle", label: "本额度周期", start: cycle.start, end: cycle.end });
    }
    return presets.concat([
      { key: "today", label: "今天", start: today, end: today },
      { key: "yesterday", label: "昨天", start: yesterday, end: yesterday },
      { key: "7d", label: "近 7 天", start: shiftDate(today, -6), end: today },
      { key: "30d", label: "近 30 天", start: shiftDate(today, -29), end: today },
      { key: "90d", label: "近 90 天", start: shiftDate(today, -89), end: today },
      { key: "thisMonth", label: "本月", start: current.start, end: current.end },
      { key: "lastMonth", label: "上月", start: lastMonth.start, end: lastMonth.end },
      { key: "thisYear", label: "今年", start: `${year}-01-01`, end: `${year}-12-31` },
      { key: "all", label: "全部时间", start: "", end: "" },
    ]);
  }

  function formatRangeText(start, end) {
    const range = R.normalizeRange(start, end);
    if (!range.start && !range.end) return "全部时间";
    if (range.start && !range.end) return `${range.start} 起`;
    if (!range.start && range.end) return `截至 ${range.end}`;
    if (range.start === range.end) return range.start;
    return `${range.start} 至 ${range.end}`;
  }

  function formatRangeDuration(start, end) {
    const range = R.normalizeRange(start, end);
    if (!range.start || !range.end) return "";
    const startMs = R.dateStartMs(range.start);
    const endMs = R.dateStartMs(range.end);
    if (startMs === null || endMs === null) return "";
    const days = Math.max(1, Math.round((endMs - startMs) / R.MS_DAY) + 1);
    return `${days} 天`;
  }

  function isCurrentMonthRange(start, end) {
    const current = R.currentMonthRange(Date.now());
    return start === current.start && end === current.end;
  }

  function ensureRangeBackdrop() {
    if (rangeBackdrop) return rangeBackdrop;
    rangeBackdrop = document.createElement("div");
    rangeBackdrop.className = "range-backdrop";
    rangeBackdrop.addEventListener("click", () => {
      if (activeRangePicker) activeRangePicker.close({ keepFocus: true });
    });
    document.body.appendChild(rangeBackdrop);
    return rangeBackdrop;
  }

  function createRangePicker(options) {
    const trigger = options.trigger;
    const valueEl = options.valueEl;
    const durationEl = options.durationEl;
    const pop = document.createElement("div");
    pop.className = "range-popover";
    pop.id = options.id;
    pop.setAttribute("role", "dialog");
    pop.setAttribute("aria-modal", "true");
    pop.setAttribute("aria-label", "选择日期范围");
    trigger.setAttribute("aria-controls", pop.id);

    const monthBlocksHtml = [0, 1].map((offset) => (
      '<div class="range-month-block" data-month-offset="' + offset + '">' +
        '<div class="range-month-title"></div>' +
        '<div class="range-weekdays" aria-hidden="true">' +
          RANGE_WEEKDAYS.map((day) => '<span>' + day + '</span>').join("") +
        '</div>' +
        '<div class="range-days"></div>' +
      '</div>'
    )).join("");

    pop.innerHTML =
      '<div class="range-layout">' +
        '<aside class="range-presets" aria-label="快捷日期">' +
          '<div class="range-presets-title">快捷选择</div>' +
          '<div class="range-preset-list"></div>' +
        '</aside>' +
        '<div class="range-main">' +
          '<div class="range-head">' +
            '<button type="button" class="range-nav" data-nav="-1" aria-label="上个月">‹</button>' +
            '<div class="range-period">' +
              '<select class="range-year" aria-label="年份"></select>' +
              '<span class="range-period-unit">年</span>' +
              '<select class="range-month" aria-label="月份"></select>' +
              '<span class="range-period-unit">月</span>' +
            '</div>' +
            '<button type="button" class="range-nav" data-nav="1" aria-label="下个月">›</button>' +
          '</div>' +
          '<div class="range-months">' + monthBlocksHtml + '</div>' +
          '<div class="range-foot">' +
            '<div class="range-selected">' +
              '<span class="range-selected-tag">已选范围</span>' +
              '<span class="range-selected-text"></span>' +
              '<span class="range-selected-note">按北京时间（UTC+8）筛选</span>' +
            '</div>' +
            '<div class="range-foot-actions">' +
              '<button type="button" class="btn ghost small" data-action="cancel">取消</button>' +
              '<button type="button" class="btn primary small" data-action="apply">应用</button>' +
            '</div>' +
          '</div>' +
        '</div>' +
      '</div>';
    document.body.appendChild(pop);

    const presetList = pop.querySelector(".range-preset-list");
    const yearSel = pop.querySelector(".range-year");
    const monthSel = pop.querySelector(".range-month");
    const selectedText = pop.querySelector(".range-selected-text");
    const applyBtn = pop.querySelector('[data-action="apply"]');
    const dayBlocks = Array.from(pop.querySelectorAll(".range-month-block"));
    const monthsWrap = pop.querySelector(".range-months");

    const todayParts = R.eventDate(Date.now()).split("-").map(Number);
    const baseYear = todayParts[0];
    for (let year = baseYear - 5; year <= baseYear + 1; year++) {
      const opt = document.createElement("option");
      opt.value = String(year);
      opt.textContent = String(year);
      yearSel.appendChild(opt);
    }
    for (let month = 1; month <= 12; month++) {
      const opt = document.createElement("option");
      opt.value = String(month);
      opt.textContent = String(month);
      monthSel.appendChild(opt);
    }

    let viewYear = baseYear;
    let viewMonth = todayParts[1];
    let pendingStart = "";
    let pendingEnd = "";
    let hoverDate = "";
    let presets = [];

    function getRange() {
      const raw = options.getRange() || {};
      return R.normalizeRange(raw.start, raw.end);
    }

    function refreshTrigger() {
      const range = getRange();
      const text = formatRangeText(range.start, range.end);
      valueEl.textContent = text;
      durationEl.textContent = formatRangeDuration(range.start, range.end);
      trigger.title = `日期范围：${text}；点击选择`;
    }

    function ensureYearOption(year) {
      const value = String(year);
      if (Array.from(yearSel.options).some((opt) => opt.value === value)) return;
      const opt = document.createElement("option");
      opt.value = value;
      opt.textContent = value;
      const after = Array.from(yearSel.options).find((item) => Number(item.value) > year);
      yearSel.insertBefore(opt, after || null);
    }

    function previewBounds() {
      if (!pendingStart) return { start: "", end: "" };
      const other = pendingEnd || hoverDate || pendingStart;
      return R.normalizeRange(pendingStart, other);
    }

    function paintSelection() {
      const bounds = previewBounds();
      const start = bounds.start;
      const end = bounds.end || start;
      const todayDate = R.eventDate(Date.now());
      pop.querySelectorAll(".range-day").forEach((btn) => {
        const date = btn.getAttribute("data-date");
        const isStart = Boolean(start) && date === start;
        const isEnd = Boolean(end) && date === end;
        const isSingle = isStart && isEnd;
        const inRange = Boolean(start && end && start < end && date > start && date < end);
        btn.classList.toggle("is-start", isStart);
        btn.classList.toggle("is-end", isEnd);
        btn.classList.toggle("is-single", isSingle);
        btn.classList.toggle("is-in-range", inRange);
        btn.classList.toggle("is-today", date === todayDate);
      });
      presetList.querySelectorAll(".range-preset").forEach((btn) => {
        const key = btn.getAttribute("data-preset");
        const preset = presets.find((item) => item.key === key);
        const active = Boolean(preset) && pendingStart === preset.start && pendingEnd === preset.end;
        btn.classList.toggle("active", active);
        btn.setAttribute("aria-pressed", String(active));
      });
    }

    function updateFooter() {
      if (!pendingStart) {
        selectedText.textContent = "请选择开始日期";
        applyBtn.disabled = true;
      } else if (!pendingEnd) {
        selectedText.textContent = `${pendingStart} · 请选择结束日期`;
        applyBtn.disabled = false;
      } else {
        const range = R.normalizeRange(pendingStart, pendingEnd);
        selectedText.textContent = `${formatRangeText(range.start, range.end)}（${formatRangeDuration(range.start, range.end)}）`;
        applyBtn.disabled = false;
      }
    }

    function currentPresets() {
      return options.getPresets ? options.getPresets(Date.now()) : dateRangePresets(Date.now());
    }

    function renderPresets() {
      presets = currentPresets();
      presetList.innerHTML = presets.map((preset) => (
        `<button type="button" class="range-preset" data-preset="${preset.key}" aria-pressed="false"` +
        (preset.start && preset.end ? ` title="${escapeHtml(`${preset.label}：${formatRangeText(preset.start, preset.end)}`)}"` : "") +
        `>${escapeHtml(preset.label)}</button>`
      )).join("");
    }

    function renderCalendar() {
      ensureYearOption(viewYear);
      ensureYearOption(shiftYearMonth(viewYear, viewMonth, 1).year);
      yearSel.value = String(viewYear);
      monthSel.value = String(viewMonth);
      dayBlocks.forEach((block) => {
        const offset = Number(block.getAttribute("data-month-offset")) || 0;
        const ym = shiftYearMonth(viewYear, viewMonth, offset);
        block.querySelector(".range-month-title").textContent = `${ym.year}年${ym.month}月`;
        const firstDow = new Date(Date.UTC(ym.year, ym.month - 1, 1)).getUTCDay();
        const lead = (firstDow + 6) % 7;
        const daysInMonth = new Date(Date.UTC(ym.year, ym.month, 0)).getUTCDate();
        const cells = [];
        for (let i = 0; i < lead; i++) cells.push('<span class="range-day-empty" aria-hidden="true"></span>');
        for (let day = 1; day <= daysInMonth; day++) {
          const date = `${ym.year}-${pad2(ym.month)}-${pad2(day)}`;
          cells.push(`<button type="button" class="range-day" data-date="${date}" aria-label="${ym.year}年${ym.month}月${day}日">${day}</button>`);
        }
        block.querySelector(".range-days").innerHTML = cells.join("");
      });
      paintSelection();
      updateFooter();
    }

    function positionPopover() {
      if (window.matchMedia && window.matchMedia("(max-width: 760px)").matches) {
        pop.style.left = "";
        pop.style.top = "";
        pop.style.width = "";
        return;
      }
      const vw = document.documentElement.clientWidth || window.innerWidth;
      const vh = window.innerHeight || document.documentElement.clientHeight;
      const rect = trigger.getBoundingClientRect();
      const width = Math.min(628, vw - 24);
      pop.style.width = `${width}px`;
      const popRect = pop.getBoundingClientRect();
      let left = rect.left;
      if (left + width > vw - 12) left = vw - width - 12;
      if (left < 12) left = 12;
      let top = rect.bottom + 8;
      if (top + popRect.height > vh - 12) {
        const above = rect.top - popRect.height - 8;
        top = above >= 12 ? above : Math.max(12, vh - popRect.height - 12);
      }
      pop.style.left = `${Math.round(left)}px`;
      pop.style.top = `${Math.round(top)}px`;
    }

    function onOutsidePointerDown(ev) {
      if (pop.contains(ev.target) || trigger.contains(ev.target)) return;
      close({ keepFocus: true });
    }

    function onViewportChange(ev) {
      if (!pop.classList.contains("open")) return;
      if (ev && ev.type === "scroll" && ev.target && pop.contains(ev.target)) return;
      positionPopover();
    }

    function onKeyDown(ev) {
      if (ev.key === "Escape") {
        ev.preventDefault();
        ev.stopPropagation();
        close();
        return;
      }
      const active = document.activeElement;
      if (!active || !active.classList || !active.classList.contains("range-day")) return;
      const deltas = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 };
      const delta = deltas[ev.key];
      if (!delta) return;
      const current = active.getAttribute("data-date");
      const next = shiftDate(current, delta);
      if (!next) return;
      ev.preventDefault();
      let target = pop.querySelector(`.range-day[data-date="${next}"]`);
      if (!target) {
        const nextParts = next.split("-").map(Number);
        viewYear = nextParts[0];
        viewMonth = nextParts[1];
        renderCalendar();
        target = pop.querySelector(`.range-day[data-date="${next}"]`);
      }
      if (target) target.focus();
    }

    function close(closeOptions) {
      if (!pop.classList.contains("open")) return;
      pop.classList.remove("open");
      trigger.setAttribute("aria-expanded", "false");
      if (rangeBackdrop) rangeBackdrop.classList.remove("open");
      document.body.classList.remove("range-open");
      document.removeEventListener("pointerdown", onOutsidePointerDown, true);
      document.removeEventListener("keydown", onKeyDown, true);
      window.removeEventListener("resize", onViewportChange);
      window.removeEventListener("scroll", onViewportChange, true);
      hoverDate = "";
      if (activeRangePicker === picker) activeRangePicker = null;
      if (!closeOptions || !closeOptions.keepFocus) {
        try { trigger.focus({ preventScroll: true }); } catch (_) { trigger.focus(); }
      }
    }

    function applyAndClose(start, end, presetKey) {
      const range = R.normalizeRange(start, end);
      close();
      options.onChange(range.start, range.end, presetKey || "");
    }

    function open() {
      if (activeRangePicker && activeRangePicker !== picker) activeRangePicker.close({ keepFocus: true });
      activeRangePicker = picker;
      const current = getRange();
      pendingStart = current.start;
      pendingEnd = current.end;
      hoverDate = "";
      const anchor = current.start || R.eventDate(Date.now());
      const anchorParts = anchor.split("-").map(Number);
      viewYear = anchorParts[0];
      viewMonth = anchorParts[1];
      renderPresets();
      renderCalendar();
      pop.classList.add("open");
      ensureRangeBackdrop().classList.add("open");
      document.body.classList.add("range-open");
      trigger.setAttribute("aria-expanded", "true");
      positionPopover();
      document.addEventListener("pointerdown", onOutsidePointerDown, true);
      document.addEventListener("keydown", onKeyDown, true);
      window.addEventListener("resize", onViewportChange);
      window.addEventListener("scroll", onViewportChange, true);
      const focusTarget = pop.querySelector(".range-day.is-start") || pop.querySelector(".range-day.is-today") || pop.querySelector(".range-nav");
      if (focusTarget) {
        try { focusTarget.focus({ preventScroll: true }); } catch (_) { /* ignore */ }
      }
    }

    trigger.addEventListener("click", () => {
      if (pop.classList.contains("open")) close();
      else open();
    });

    monthsWrap.addEventListener("pointerleave", () => {
      if (!hoverDate) return;
      hoverDate = "";
      if (pendingStart && !pendingEnd) paintSelection();
    });

    pop.addEventListener("pointerover", (ev) => {
      if (ev.pointerType === "touch") return;
      if (!pendingStart || pendingEnd) return;
      const day = ev.target && ev.target.closest ? ev.target.closest(".range-day") : null;
      if (!day) return;
      const date = day.getAttribute("data-date");
      if (!date || date === hoverDate) return;
      hoverDate = date;
      paintSelection();
    });

    yearSel.addEventListener("change", () => {
      viewYear = Number(yearSel.value) || viewYear;
      renderCalendar();
      positionPopover();
    });
    monthSel.addEventListener("change", () => {
      viewMonth = Number(monthSel.value) || viewMonth;
      renderCalendar();
      positionPopover();
    });

    pop.addEventListener("click", (ev) => {
      const target = ev.target;
      const presetBtn = target.closest("[data-preset]");
      if (presetBtn) {
        const preset = currentPresets().find((item) => item.key === presetBtn.getAttribute("data-preset"));
        if (preset) applyAndClose(preset.start, preset.end, preset.key);
        return;
      }
      const navBtn = target.closest("[data-nav]");
      if (navBtn) {
        const next = shiftYearMonth(viewYear, viewMonth, Number(navBtn.getAttribute("data-nav")) || 0);
        viewYear = next.year;
        viewMonth = next.month;
        renderCalendar();
        positionPopover();
        return;
      }
      const actionBtn = target.closest("[data-action]");
      if (actionBtn) {
        const action = actionBtn.getAttribute("data-action");
        if (action === "cancel") close();
        else if (action === "apply" && pendingStart) applyAndClose(pendingStart, pendingEnd || pendingStart);
        return;
      }
      const day = target.closest(".range-day");
      if (!day) return;
      const date = day.getAttribute("data-date");
      if (!pendingStart || pendingEnd) {
        pendingStart = date;
        pendingEnd = "";
        hoverDate = "";
        paintSelection();
        updateFooter();
        return;
      }
      const range = R.normalizeRange(pendingStart, date);
      pendingStart = range.start;
      pendingEnd = range.end;
      applyAndClose(pendingStart, pendingEnd);
    });

    const picker = {
      open,
      close,
      refresh: refreshTrigger,
    };
    refreshTrigger();
    return picker;
  }

  function syncDateTrigger(kind) {
    const picker = rangePickers[kind];
    if (picker) picker.refresh();
  }

  function initRangePickers() {
    if (el.cursorDateTrigger) {
      rangePickers.cursor = createRangePicker({
        id: "cursor-range-popover",
        trigger: el.cursorDateTrigger,
        valueEl: el.cursorDateValue,
        durationEl: el.cursorDateDuration,
        getRange: () => ({ start: state.filters.startDate, end: state.filters.endDate }),
        getPresets: () => dateRangePresets(Date.now(), currentQuotaCycleRange()),
        onChange: (start, end, presetKey) => {
          state.filters.startDate = start;
          state.filters.endDate = end;
          state.filters.rangePreset = presetKey === "cycle" ? "cycle" : "";
          persistQueryState();
          syncDateTrigger("cursor");
          render();
        },
      });
    }
    if (el.doubaoDateTrigger) {
      rangePickers.doubao = createRangePicker({
        id: "doubao-range-popover",
        trigger: el.doubaoDateTrigger,
        valueEl: el.doubaoDateValue,
        durationEl: el.doubaoDateDuration,
        getRange: () => ({ start: state.doubaoFilters.startDate, end: state.doubaoFilters.endDate }),
        onChange: (start, end) => {
          state.doubaoFilters.startDate = start;
          state.doubaoFilters.endDate = end;
          persistQueryState();
          syncDateTrigger("doubao");
          renderDoubao();
        },
      });
    }
  }

  /* ---------- 查询条件标签 ---------- */

  function filterChipHtml(key, keyLabel, value, clearable) {
    const title = `${keyLabel}：${value}`;
    return (
      `<span class="filter-chip${clearable ? "" : " is-default"}">` +
        `<span class="filter-chip-key">${escapeHtml(keyLabel)}</span>` +
        `<span class="filter-chip-val" title="${escapeHtml(title)}">${escapeHtml(value)}</span>` +
        (clearable
          ? `<button type="button" class="filter-chip-x" data-clear="${key}" aria-label="移除条件 ${escapeHtml(title)}">×</button>`
          : "") +
      "</span>"
    );
  }

  function renderCursorFilterChips() {
    if (!el.filterChips) return;
    const f = state.filters;
    const def = resolvedCursorDefaultFilters();
    const range = R.normalizeRange(f.startDate, f.endDate);
    const dateText = formatRangeText(range.start, range.end);
    const dateDefault = range.start === def.startDate && range.end === def.endDate;
    const parts = [filterChipHtml("dates", "日期", dateText, !dateDefault)];
    if (f.account !== "all") {
      const acc = state.accounts.find((item) => item.id === f.account);
      parts.push(filterChipHtml("account", "账号", acc ? acc.label || acc.id : f.account, true));
    }
    if (state.teamAvailable && f.scope === "team") parts.push(filterChipHtml("scope", "范围", "全员", true));
    if (f.kind) parts.push(filterChipHtml("kind", "类型", CURSOR_KIND_LABELS[f.kind] || f.kind, true));
    if (f.category) parts.push(filterChipHtml("category", "额度", CURSOR_CATEGORY_LABELS[f.category] || f.category, true));
    if (f.model) parts.push(filterChipHtml("model", "模型", f.model, true));
    if (f.cloud) parts.push(filterChipHtml("cloud", "来源", CURSOR_CLOUD_LABELS[f.cloud] || f.cloud, true));
    if (state.search) parts.push(filterChipHtml("search", "搜索", state.search, true));
    el.filterChips.innerHTML = '<span class="filter-chips-label">当前条件</span>' + parts.join("");
  }

  function renderDoubaoFilterChips() {
    if (!el.doubaoFilterChips) return;
    const f = state.doubaoFilters;
    const def = defaultDoubaoFilters();
    const range = R.normalizeRange(f.startDate, f.endDate);
    const dateText = formatRangeText(range.start, range.end);
    const dateDefault = range.start === def.startDate && range.end === def.endDate;
    const parts = [filterChipHtml("dates", "日期", dateText, !dateDefault)];
    if (f.account !== "all") {
      const acc = state.doubaoAccounts.find((item) => item.id === f.account);
      parts.push(filterChipHtml("account", "账号", acc ? acc.label || acc.id : f.account, true));
    }
    if (f.type) parts.push(filterChipHtml("type", "类型", DOUBAO_TYPE_LABELS[f.type] || f.type, true));
    if (f.model) parts.push(filterChipHtml("model", "模型", f.model, true));
    if (state.doubaoSearch) parts.push(filterChipHtml("search", "搜索", state.doubaoSearch, true));
    el.doubaoFilterChips.innerHTML = '<span class="filter-chips-label">当前条件</span>' + parts.join("");
  }

  function clearCursorFilter(key) {
    const f = state.filters;
    if (key === "dates") {
      const def = resolvedCursorDefaultFilters();
      f.startDate = def.startDate;
      f.endDate = def.endDate;
      f.rangePreset = "cycle";
      syncDateTrigger("cursor");
    } else if (key === "account") {
      f.account = "all";
      el.fAccount.value = "all";
      if (applyCycleRangeToFilters()) syncDateTrigger("cursor");
      rebuildModelOptions();
    } else if (key === "scope") {
      f.scope = "mine";
      if (el.fScope) el.fScope.value = "mine";
      rebuildModelOptions();
    } else if (key === "kind") {
      f.kind = "";
      el.fKind.value = "";
    } else if (key === "category") {
      f.category = "";
      el.fCategory.value = "";
    } else if (key === "model") {
      f.model = "";
      el.fModel.value = "";
    } else if (key === "cloud") {
      f.cloud = "";
      el.fCloud.value = "";
    } else if (key === "search") {
      state.search = "";
      el.fSearch.value = "";
    } else {
      return;
    }
    persistQueryState();
    render();
  }

  function clearDoubaoFilter(key) {
    const f = state.doubaoFilters;
    if (key === "dates") {
      const def = defaultDoubaoFilters();
      f.startDate = def.startDate;
      f.endDate = def.endDate;
      syncDateTrigger("doubao");
    } else if (key === "account") {
      f.account = "all";
      if (el.dAccount) el.dAccount.value = "all";
      rebuildDoubaoModelOptions();
    } else if (key === "type") {
      f.type = "";
      if (el.dType) el.dType.value = "";
    } else if (key === "model") {
      f.model = "";
      if (el.dModel) el.dModel.value = "";
    } else if (key === "search") {
      state.doubaoSearch = "";
      if (el.dSearch) el.dSearch.value = "";
    } else {
      return;
    }
    persistQueryState();
    renderDoubao();
  }

  /* ---------- 小工具 ---------- */

  function escapeHtml(value) {
    return String(value === null || value === undefined ? "" : value).replace(/[&<>"']/g, (ch) => ({
      "&": "&amp;",
      "<": "&lt;",
      ">": "&gt;",
      '"': "&quot;",
      "'": "&#39;",
    }[ch]));
  }

  let toastTimer = 0;
  function toast(message) {
    el.toast.textContent = message;
    el.toast.classList.add("show");
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.toast.classList.remove("show"), 2200);
  }

  async function api(path, options) {
    const opts = Object.assign({ credentials: "same-origin", headers: { Accept: "application/json" } }, options || {});
    const resp = await fetch(path, opts);
    if (resp.status === 304) return { __notModified: true };
    let data = null;
    try {
      data = await resp.json();
    } catch (err) {
      data = null;
    }
    if (path === "/api/snapshot" && resp.ok && data && typeof data === "object") {
      const etag = resp.headers.get("ETag");
      if (etag) data._etag = etag;
    }
    if (!resp.ok) {
      const error = new Error((data && data.detail) || "请求失败（" + resp.status + "）");
      error.status = resp.status;
      throw error;
    }
    return data;
  }

  /* ---------- 首屏快照缓存：打开页面先渲染上次云端快照，再后台校验刷新 ---------- */

  const SNAPSHOT_CACHE_DB = "cr-web-cache";
  const SNAPSHOT_CACHE_STORE = "kv";
  const SNAPSHOT_CACHE_KEY = "snapshot";
  const BOOTSTRAP_CACHE_KEY = "bootstrap";

  function openSnapshotCache() {
    return new Promise((resolve, reject) => {
      if (!window.indexedDB) {
        reject(new Error("indexedDB unavailable"));
        return;
      }
      const req = window.indexedDB.open(SNAPSHOT_CACHE_DB, 1);
      req.onupgradeneeded = () => {
        const db = req.result;
        if (!db.objectStoreNames.contains(SNAPSHOT_CACHE_STORE)) db.createObjectStore(SNAPSHOT_CACHE_STORE);
      };
      req.onsuccess = () => resolve(req.result);
      req.onerror = () => reject(req.error || new Error("open cache failed"));
      req.onblocked = () => reject(new Error("open cache blocked"));
    });
  }

  async function readCacheKey(key) {
    try {
      const db = await openSnapshotCache();
      try {
        return await new Promise((resolve) => {
          const tx = db.transaction(SNAPSHOT_CACHE_STORE, "readonly");
          const req = tx.objectStore(SNAPSHOT_CACHE_STORE).get(key);
          req.onsuccess = () => resolve(req.result || null);
          req.onerror = () => resolve(null);
        });
      } finally {
        db.close();
      }
    } catch (err) {
      return null;
    }
  }

  async function writeCacheKey(key, value) {
    if (!value || typeof value !== "object") return;
    try {
      const db = await openSnapshotCache();
      try {
        await new Promise((resolve) => {
          const tx = db.transaction(SNAPSHOT_CACHE_STORE, "readwrite");
          tx.objectStore(SNAPSHOT_CACHE_STORE).put(value, key);
          tx.oncomplete = () => resolve();
          tx.onerror = () => resolve();
          tx.onabort = () => resolve();
        });
      } finally {
        db.close();
      }
    } catch (err) {
      /* 隐私模式或空间不足时忽略缓存失败 */
    }
  }

  async function deleteCacheKeys(keys) {
    try {
      const db = await openSnapshotCache();
      try {
        await new Promise((resolve) => {
          const tx = db.transaction(SNAPSHOT_CACHE_STORE, "readwrite");
          for (const key of keys) tx.objectStore(SNAPSHOT_CACHE_STORE).delete(key);
          tx.oncomplete = () => resolve();
          tx.onerror = () => resolve();
          tx.onabort = () => resolve();
        });
      } finally {
        db.close();
      }
    } catch (err) {
      /* ignore */
    }
  }

  function readBootstrapCache() {
    return readCacheKey(BOOTSTRAP_CACHE_KEY);
  }

  function writeBootstrapCache(snap) {
    if (!snap || !snap.db) return;
    return writeCacheKey(BOOTSTRAP_CACHE_KEY, snap);
  }

  async function clearSnapshotCache() {
    await deleteCacheKeys([SNAPSHOT_CACHE_KEY, BOOTSTRAP_CACHE_KEY]);
  }

  async function clearLegacySnapshotCache() {
    await deleteCacheKeys([SNAPSHOT_CACHE_KEY]);
  }

  function kindKey(kind) {
    const k = String(kind || "").toLowerCase();
    return k === "included" || k === "free" || k === "on_demand" ? k : "other";
  }

  /* ---------- 登录 ---------- */

  function showLoginError(message) {
    el.loginError.textContent = message;
    el.loginError.classList.remove("hidden");
  }

  function hideLoginError() {
    el.loginError.classList.add("hidden");
    el.loginError.textContent = "";
  }

  function showLoading() {
    if (el.loadingView) el.loadingView.classList.remove("hidden");
    el.loginView.classList.add("hidden");
    el.appView.classList.add("hidden");
  }

  function showLogin() {
    clearSnapshotCache();
    if (el.loadingView) el.loadingView.classList.add("hidden");
    if (el.appView) el.appView.classList.add("hidden");
    if (el.loginView) el.loginView.classList.remove("hidden");
    if (el.settingsModal) el.settingsModal.classList.add("hidden");
    if (el.authExtra) el.authExtra.classList.add("hidden");
    if (el.logoutBtn) el.logoutBtn.classList.add("hidden");
    if (el.settingsBtn) el.settingsBtn.classList.add("hidden");
    if (el.syncBtn) el.syncBtn.classList.add("hidden");
    setTimeout(() => { try { el.loginEmail.focus(); } catch (err) { /* ignore */ } }, 30);
  }

  async function onLoginSubmit(ev) {
    ev.preventDefault();
    hideLoginError();
    const email = el.loginEmail.value.trim();
    const password = el.loginPassword.value;
    if (!email || !password) {
      showLoginError("请输入邮箱和密码");
      return;
    }
    el.loginBtn.disabled = true;
    el.loginBtn.textContent = "登录中…";
    try {
      await api("/api/login", {
        method: "POST",
        headers: { "Content-Type": "application/json", Accept: "application/json" },
        body: JSON.stringify({ email, password }),
      });
      el.loginPassword.value = "";
      const loaded = await loadBootstrapOrLocal();
      enterApp(loaded.snap);
    } catch (err) {
      showLoginError(err.status === 401 ? "邮箱或密码不正确（与云同步账号一致）" : err.message || "登录失败");
    } finally {
      el.loginBtn.disabled = false;
      el.loginBtn.textContent = "登录";
    }
  }

  /* ---------- 登录扩展：注册 / 验证 / 找回密码 / 重发验证 ---------- */

  const AUTH_PANEL_TITLES = { register: "注册云同步账号", reset: "忘记密码", resend: "重发验证邮件" };

  function setFeedback(node, message, kind) {
    if (!node) return;
    if (!message) {
      node.textContent = "";
      node.classList.add("hidden");
      node.classList.remove("ok", "error");
      return;
    }
    node.textContent = message;
    node.classList.remove("hidden", "ok", "error");
    if (kind) node.classList.add(kind);
  }

  function openAuthPanel(mode) {
    if (!el.authExtra || !AUTH_PANEL_TITLES[mode]) return;
    el.authExtraTitle.textContent = AUTH_PANEL_TITLES[mode];
    el.authExtra.querySelectorAll("[data-auth-panel]").forEach((panel) => {
      panel.classList.toggle("hidden", panel.getAttribute("data-auth-panel") !== mode);
    });
    setFeedback(el.registerFeedback, "");
    setFeedback(el.resetFeedback, "");
    setFeedback(el.resendFeedback, "");
    el.authExtra.classList.remove("hidden");
  }

  function closeAuthPanel() {
    if (el.authExtra) el.authExtra.classList.add("hidden");
  }

  async function submitAuthForm(form, path, payload, feedback, okMessage, onSuccess) {
    const btn = form.querySelector('button[type="submit"]');
    const oldText = btn ? btn.textContent : "";
    if (btn) { btn.disabled = true; btn.textContent = "处理中…"; }
    setFeedback(feedback, "");
    try {
      const data = await api(path, {
        method: "POST",
        headers: { "Content-Type": "application/json", Accept: "application/json" },
        body: JSON.stringify(payload),
      });
      setFeedback(feedback, (data && data.message) || okMessage, "ok");
      if (onSuccess) onSuccess(data || {});
      return true;
    } catch (err) {
      setFeedback(feedback, err.message || "操作失败", "error");
      return false;
    } finally {
      if (btn) { btn.disabled = false; btn.textContent = oldText; }
    }
  }

  async function onRegisterSubmit(ev) {
    ev.preventDefault();
    const email = $("#register-email").value.trim();
    const password = $("#register-password").value;
    if (!email || !password) {
      setFeedback(el.registerFeedback, "请输入邮箱和密码", "error");
      return;
    }
    await submitAuthForm(el.registerForm, "/api/register", { email, password }, el.registerFeedback, "验证邮件已发送，请查收邮箱验证码", () => {
      const verifyEmail = $("#verify-email");
      if (verifyEmail) verifyEmail.value = email;
      const verifyCode = $("#verify-code");
      if (verifyCode) verifyCode.focus();
    });
  }

  async function onVerifySubmit(ev) {
    ev.preventDefault();
    const email = $("#verify-email").value.trim();
    const code = $("#verify-code").value.trim();
    if (!email || !code) {
      setFeedback(el.registerFeedback, "请输入邮箱和验证码", "error");
      return;
    }
    await submitAuthForm(el.verifyForm, "/api/verify-email", { email, code }, el.registerFeedback, "邮箱验证成功，请登录", () => {
      el.loginEmail.value = email;
      const password = $("#register-password");
      if (password) el.loginPassword.value = password.value;
    });
  }

  async function onResetRequestSubmit(ev) {
    ev.preventDefault();
    const email = $("#reset-email").value.trim();
    if (!email) {
      setFeedback(el.resetFeedback, "请输入注册邮箱", "error");
      return;
    }
    await submitAuthForm(el.resetRequestForm, "/api/password-reset/request", { email }, el.resetFeedback, "如果该邮箱已注册并验证，密码重置邮件将发送到该邮箱", () => {
      const confirmEmail = $("#reset-confirm-email");
      if (confirmEmail) confirmEmail.value = email;
      const code = $("#reset-code");
      if (code) code.focus();
    });
  }

  async function onResetConfirmSubmit(ev) {
    ev.preventDefault();
    const email = $("#reset-confirm-email").value.trim();
    const code = $("#reset-code").value.trim();
    const newPassword = $("#reset-password").value;
    if (!email || !code || !newPassword) {
      setFeedback(el.resetFeedback, "请填写邮箱、验证码和新密码", "error");
      return;
    }
    await submitAuthForm(el.resetConfirmForm, "/api/password-reset/confirm", { email, code, new_password: newPassword }, el.resetFeedback, "密码已重置，请重新登录", () => {
      el.loginEmail.value = email;
      el.loginPassword.value = "";
      el.loginPassword.focus();
    });
  }

  async function onResendSubmit(ev) {
    ev.preventDefault();
    const email = $("#resend-email").value.trim();
    const password = $("#resend-password").value;
    if (!email || !password) {
      setFeedback(el.resendFeedback, "请输入邮箱和密码", "error");
      return;
    }
    await submitAuthForm(el.resendForm, "/api/resend-verification", { email, password }, el.resendFeedback, "如果账号需要验证，验证邮件将发送到该邮箱");
  }

  /* ---------- 设置弹窗：成本参数 / 账号管理 / 云账号 ---------- */

  function compactAccountId(raw) {
    const aid = String(raw || "").trim();
    if (aid.startsWith("user_") && aid.length > 18) {
      let body = aid.slice(5);
      if (body.startsWith("01")) body = body.slice(2);
      return body.slice(0, 5) + "…" + body.slice(-2);
    }
    if (aid.length > 14) return aid.slice(0, 12) + "…";
    return aid || "未命名账号";
  }

  function accountDisplayName(acc) {
    const label = String((acc && acc.label) || "").trim();
    return label || compactAccountId((acc && acc.id) || "");
  }

  function showSettingsFeedback(node, message, kind) {
    setFeedback(node, message, kind);
  }

  function renderSettingsContent() {
    if (!state.snap) return;
    const settings = state.snap.settings || {};
    if (el.costMonthly) el.costMonthly.value = settings.monthly_plan_usd === undefined || settings.monthly_plan_usd === null ? "" : String(settings.monthly_plan_usd);
    if (el.costRate) el.costRate.value = settings.usd_cny_rate === undefined || settings.usd_cny_rate === null ? "" : String(settings.usd_cny_rate);
    if (el.cloudEmailNote) {
      el.cloudEmailNote.textContent = state.desktop
        ? "桌面端通过原生设置管理云账号。"
        : state.snap.storage === "local"
          ? "本地演示模式，不连接云账号；成本参数和账号管理仅在本进程内生效。"
          : `已登录云同步账号：${state.snap.email || "—"}`;
    }
    if (el.accountsManage) {
      if (!state.accounts.length) {
        el.accountsManage.innerHTML = '<div class="quota-empty">还没有 Gork Build 账号。</div>';
      } else {
        el.accountsManage.innerHTML = state.accounts.map((acc) => {
          const active = acc.id === state.activeAccountId;
          const actual = acc.actual_cny === undefined || acc.actual_cny === null ? 0 : acc.actual_cny;
          const displayName = acc.label || compactAccountId(acc.id);
          const initial = String(displayName).trim().slice(0, 1).toUpperCase() || "A";
          return (
            `<div class="account-manage-row${active ? " is-active" : ""}" data-account-id="${escapeHtml(acc.id)}">` +
              '<div class="account-manage-top">' +
                `<span class="account-avatar" aria-hidden="true">${escapeHtml(initial)}</span>` +
                '<div class="account-manage-title">' +
                  '<div class="account-title-line">' +
                    `<strong>${escapeHtml(displayName)}</strong>` +
                    `<span class="quota-badge">${escapeHtml(R.formatMembershipType(acc.membership_type))}</span>` +
                    (active ? '<span class="quota-badge active">当前默认</span>' : "") +
                  "</div>" +
                  `<span class="account-manage-id" title="${escapeHtml(acc.id)}">${escapeHtml(acc.id)}</span>` +
                "</div>" +
                '<div class="account-manage-top-actions">' +
                  (active ? "" : '<button type="button" class="btn small ghost" data-action="make-active">设为默认</button>') +
                  '<button type="button" class="btn small ghost danger-text" data-action="delete-account">从云端移除</button>' +
                "</div>" +
              "</div>" +
              '<div class="account-manage-fields">' +
                `<label class="settings-field"><span class="settings-field-label">账号名称</span><input data-field="label" type="text" maxlength="40" value="${escapeHtml(acc.label || "")}"></label>` +
                `<label class="settings-field settings-field-fee"><span class="settings-field-label">实际月费（元）</span><input data-field="actual" type="number" min="0" step="0.01" inputmode="decimal" value="${escapeHtml(actual)}" title="0 表示按套餐月费估算"></label>` +
                '<button type="button" class="btn small primary" data-action="save-account">保存</button>' +
              "</div>" +
            "</div>"
          );
        }).join("");
      }
    }
  }

  function openSettings() {
    if (!state.snap || state.desktop || !el.settingsModal) return;
    state.settingsOpen = true;
    setFeedback(el.costFeedback, "");
    setFeedback(el.accountsFeedback, "");
    setFeedback(el.passwordFeedback, "");
    setFeedback(el.cloudDeleteFeedback, "");
    if (el.pwOld) el.pwOld.value = "";
    if (el.pwNew) el.pwNew.value = "";
    if (el.cloudDeletePassword) el.cloudDeletePassword.value = "";
    if (el.cloudDeleteBox) el.cloudDeleteBox.classList.add("hidden");
    renderSettingsContent();
    el.settingsModal.classList.remove("hidden");
  }

  function closeSettings() {
    state.settingsOpen = false;
    if (el.settingsModal) el.settingsModal.classList.add("hidden");
    if (el.cloudDeleteBox) el.cloudDeleteBox.classList.add("hidden");
  }

  function applyMutationSnapshot(snap) {
    if (!snap || typeof snap !== "object") return;
    enterApp(snap, true);
    renderSettingsContent();
  }

  async function onCostSubmit(ev) {
    ev.preventDefault();
    const monthly = Number(el.costMonthly.value);
    const rate = Number(el.costRate.value);
    if (!Number.isFinite(monthly) || monthly < 0 || monthly > 10000) {
      showSettingsFeedback(el.costFeedback, "月费必须在 0～10000 美元之间", "error");
      return;
    }
    if (!Number.isFinite(rate) || rate < 0.1 || rate > 100) {
      showSettingsFeedback(el.costFeedback, "美元汇率必须在 0.1～100 之间", "error");
      return;
    }
    const btn = el.costForm.querySelector('button[type="submit"]');
    const old = btn ? btn.textContent : "";
    if (btn) { btn.disabled = true; btn.textContent = "保存中…"; }
    try {
      const snap = await api("/api/settings", {
        method: "PATCH",
        headers: { "Content-Type": "application/json", Accept: "application/json" },
        body: JSON.stringify({ monthly_plan_usd: monthly, usd_cny_rate: rate }),
      });
      applyMutationSnapshot(snap);
      showSettingsFeedback(el.costFeedback, "成本参数已保存并同步到云端", "ok");
      toast("成本参数已保存");
    } catch (err) {
      if (err.status === 401) { closeSettings(); state.snap = null; showLogin(); return; }
      showSettingsFeedback(el.costFeedback, err.message || "保存失败", "error");
    } finally {
      if (btn) { btn.disabled = false; btn.textContent = old; }
    }
  }

  async function onAccountsManageClick(ev) {
    const btn = ev.target.closest("[data-action]");
    if (!btn) return;
    const row = btn.closest(".account-manage-row");
    if (!row) return;
    const accountId = row.getAttribute("data-account-id") || "";
    const action = btn.getAttribute("data-action");
    if (!accountId) return;
    const oldText = btn.textContent;
    btn.disabled = true;
    try {
      let snap;
      if (action === "save-account") {
        const labelInput = row.querySelector('[data-field="label"]');
        const actualInput = row.querySelector('[data-field="actual"]');
        const label = labelInput ? labelInput.value.trim() : "";
        const actual = Number(actualInput ? actualInput.value : 0);
        if (!label) {
          showSettingsFeedback(el.accountsFeedback, "账号名称不能为空", "error");
          return;
        }
        if (!Number.isFinite(actual) || actual < 0) {
          showSettingsFeedback(el.accountsFeedback, "实际月费必须是不小于 0 的数字", "error");
          return;
        }
        snap = await api(`/api/accounts/${encodeURIComponent(accountId)}`, {
          method: "PATCH",
          headers: { "Content-Type": "application/json", Accept: "application/json" },
          body: JSON.stringify({ label, actual_cny: actual }),
        });
        applyMutationSnapshot(snap);
        showSettingsFeedback(el.accountsFeedback, `已保存账号「${label}」`, "ok");
        toast("账号已保存");
      } else if (action === "make-active") {
        snap = await api(`/api/accounts/${encodeURIComponent(accountId)}/active`, {
          method: "POST",
          headers: { "Content-Type": "application/json", Accept: "application/json" },
          body: "{}",
        });
        applyMutationSnapshot(snap);
        showSettingsFeedback(el.accountsFeedback, "默认账号已切换", "ok");
        toast("默认账号已切换");
      } else if (action === "delete-account") {
        const acc = state.accounts.find((item) => item.id === accountId);
        const name = acc ? accountDisplayName(acc) : accountId;
        if (!window.confirm(`确认从云端移除账号「${name}」？\n移除后桌面端同步也会删除该账号及其用量明细。`)) {
          return;
        }
        snap = await api(`/api/accounts/${encodeURIComponent(accountId)}`, {
          method: "DELETE",
          headers: { Accept: "application/json" },
          body: "{}",
        });
        applyMutationSnapshot(snap);
        showSettingsFeedback(el.accountsFeedback, `已移除账号「${name}」`, "ok");
        toast("账号已移除");
      } else {
        return;
      }
    } catch (err) {
      if (err.status === 401) { closeSettings(); state.snap = null; showLogin(); return; }
      showSettingsFeedback(el.accountsFeedback, err.message || "操作失败", "error");
    } finally {
      btn.disabled = false;
      btn.textContent = oldText;
    }
  }

  async function onPasswordSubmit(ev) {
    ev.preventDefault();
    const oldPassword = el.pwOld ? el.pwOld.value : "";
    const newPassword = el.pwNew ? el.pwNew.value : "";
    if (!oldPassword || !newPassword) {
      showSettingsFeedback(el.passwordFeedback, "请输入原密码和新密码", "error");
      return;
    }
    const btn = el.passwordForm.querySelector('button[type="submit"]');
    const oldText = btn ? btn.textContent : "";
    if (btn) { btn.disabled = true; btn.textContent = "修改中…"; }
    try {
      const data = await api("/api/cloud/password", {
        method: "POST",
        headers: { "Content-Type": "application/json", Accept: "application/json" },
        body: JSON.stringify({ old_password: oldPassword, new_password: newPassword }),
      });
      if (el.pwOld) el.pwOld.value = "";
      if (el.pwNew) el.pwNew.value = "";
      showSettingsFeedback(el.passwordFeedback, (data && data.message) || "登录密码已修改", "ok");
      toast("登录密码已修改");
    } catch (err) {
      if (err.status === 401) { closeSettings(); state.snap = null; showLogin(); return; }
      showSettingsFeedback(el.passwordFeedback, err.message || "修改失败", "error");
    } finally {
      if (btn) { btn.disabled = false; btn.textContent = oldText; }
    }
  }

  async function onCloudDeleteConfirm() {
    const password = el.cloudDeletePassword ? el.cloudDeletePassword.value : "";
    if (!password) {
      showSettingsFeedback(el.cloudDeleteFeedback, "请输入登录密码确认注销", "error");
      return;
    }
    if (!window.confirm("确认注销云账号？云端同步数据将被永久删除，不可恢复。")) return;
    const btn = el.cloudDeleteConfirm;
    const oldText = btn ? btn.textContent : "";
    if (btn) { btn.disabled = true; btn.textContent = "注销中…"; }
    try {
      await api("/api/cloud/account", {
        method: "DELETE",
        headers: { "Content-Type": "application/json", Accept: "application/json" },
        body: JSON.stringify({ password }),
      });
      closeSettings();
      state.snap = null;
      state.allEvents = [];
      state.eventsByAccount = new Map();
      showLogin();
      toast("云账号已注销");
    } catch (err) {
      showSettingsFeedback(el.cloudDeleteFeedback, err.message || "注销失败", "error");
    } finally {
      if (btn) { btn.disabled = false; btn.textContent = oldText; }
    }
  }

  async function onLogout() {
    try {
      await api("/api/logout", { method: "POST" });
    } catch (err) { /* ignore */ }
    state.snap = null;
    state.allEvents = [];
    state.eventsByAccount = new Map();
    showLogin();
  }

  /* ---------- 数据装载 ---------- */

  function enterApp(snap, preserveView) {
    const keepView = Boolean(preserveView && state.snap);
    state.snap = snap;
    state.desktop = Boolean(snap.desktop);
    state.dbMode = Boolean(snap.db);
    state.queryMeta = snap.query_meta && typeof snap.query_meta === "object" ? snap.query_meta : null;
    state.accounts = (snap.accounts || []).filter((acc) => acc && acc.id);
    state.activeAccountId = snap.active_account_id || (state.accounts[0] && state.accounts[0].id) || "";

    if (state.dbMode) {
      // 数据库查询模式：不在页面内存里存整包明细，只保留账号/设置等元数据
      const cursorMeta = (state.queryMeta && state.queryMeta.cursor) || {};
      const doubaoMeta = (state.queryMeta && state.queryMeta.doubao) || {};
      state.allEvents = [];
      state.eventsByAccount = new Map(state.accounts.map((acc) => [acc.id, []]));
      state.allTeamEvents = [];
      state.teamEventsByAccount = new Map(state.accounts.map((acc) => [acc.id, []]));
      state.teamAvailable = Boolean(cursorMeta.team_available);
      if (!state.teamAvailable) state.filters.scope = "mine";
      state.doubaoRecords = [];
      const seenD = new Set();
      state.doubaoAccounts = (Array.isArray(doubaoMeta.accounts) ? doubaoMeta.accounts : [])
        .map((item) => {
          const id = String((item && (item.account_id || item.id)) || "");
          const label = String((item && (item.label || item.account_id || item.id)) || "");
          return id ? { id, label: label || id } : null;
        })
        .filter((item) => {
          if (!item || seenD.has(item.id)) return false;
          seenD.add(item.id);
          return true;
        })
        .sort((a, b) => a.label.localeCompare(b.label, "zh-CN"));
      if (el.doubaoTabCount) {
        el.doubaoTabCount.textContent = doubaoMeta.record_count
          ? Number(doubaoMeta.record_count).toLocaleString("en-US")
          : "";
      }
      // 元数据刷新后清空旧查询结果，回到当前标签时按新 revision 重新查
      state.cursorResult = null;
      state.cursorQueryKey = "";
      state.cursorPage = 1;
      state.cursorSeq += 1;
      if (state.cursorAbort) { try { state.cursorAbort.abort(); } catch (_) { /* ignore */ } state.cursorAbort = null; }
      state.doubaoResult = null;
      state.doubaoQueryKey = "";
      state.doubaoPage = 1;
      state.doubaoSeq += 1;
      if (state.doubaoAbort) { try { state.doubaoAbort.abort(); } catch (_) { /* ignore */ } state.doubaoAbort = null; }
      state.compareReport = null;
      state.compareRevision = null;
      state.compareSeq += 1;
    } else {
      const labelById = new Map(state.accounts.map((acc) => [acc.id, acc.label || acc.id]));
      state.allEvents = [];
      state.eventsByAccount = new Map();
      for (const acc of state.accounts) state.eventsByAccount.set(acc.id, []);
      for (const row of snap.usage || []) {
        if (!row || !state.eventsByAccount.has(row.account_id)) continue;
        const label = labelById.get(row.account_id) || row.account_id;
        const list = (row.events || []).map((ev) => Object.assign({}, ev, { _accountId: row.account_id, _accountLabel: label }));
        state.eventsByAccount.set(row.account_id, list);
        for (const ev of list) state.allEvents.push(ev);
      }
      state.allTeamEvents = [];
      state.teamEventsByAccount = new Map();
      for (const acc of state.accounts) state.teamEventsByAccount.set(acc.id, []);
      const teamRows = [];
      for (const row of snap.usage || []) {
        if (row && row.account_id && Array.isArray(row.team_events) && row.team_events.length) {
          teamRows.push({ account_id: row.account_id, events: row.team_events });
        }
      }
      for (const row of snap.team_events || []) teamRows.push(row);
      for (const row of teamRows) {
        if (!row || !state.teamEventsByAccount.has(row.account_id)) continue;
        const label = labelById.get(row.account_id) || row.account_id;
        const list = (row.events || []).map((ev) => Object.assign({}, ev, { _accountId: row.account_id, _accountLabel: label }));
        state.teamEventsByAccount.set(row.account_id, list);
        for (const ev of list) state.allTeamEvents.push(ev);
      }
      const hasTeamMembership = state.accounts.some((acc) => {
        const m = String(acc.membership_type || "").trim().toLowerCase();
        return m === "team" || m === "teams" || m === "business" || m === "enterprise" || m === "enterprise_trial";
      });
      state.teamAvailable = state.allTeamEvents.length > 0 || hasTeamMembership;
      if (!state.teamAvailable) state.filters.scope = "mine";

      loadDoubaoData(snap);
    }
    rebuildDoubaoAccountOptions();

    // 账号下拉
    el.fieldAccount.classList.toggle("hidden", state.accounts.length < 2);
    el.fAccount.innerHTML =
      '<option value="all">全部账号</option>' +
      state.accounts.map((acc) => `<option value="${escapeHtml(acc.id)}">${escapeHtml(acc.label || acc.id)}</option>`).join("");

    el.logoutBtn.classList.toggle("hidden", state.desktop || snap.storage === "local");
    el.settingsBtn.classList.toggle("hidden", Boolean(state.desktop));
    el.syncBtn.classList.toggle("hidden", !state.desktop);
    el.userEmail.textContent = state.desktop
      ? snap.email || "桌面端"
      : snap.storage === "local"
        ? "本地演示"
        : snap.email || "";

    if (!keepView) {
      // 手机端默认收起筛选，先看 KPI 与明细；桌面端默认展开
      const collapseFilters = Boolean(window.matchMedia && window.matchMedia("(max-width: 760px)").matches);
      el.filterBox.open = !collapseFilters;
      el.doubaoFilterBox.open = !collapseFilters;
    }
    // 首屏恢复上次查询条件（没有记录时默认本额度周期）；同步推送新快照时也校验失效的账号/模型选项
    applyQueryStateToUi();

    renderHeader();
    if (el.loadingView) el.loadingView.classList.add("hidden");
    el.loginView.classList.add("hidden");
    el.appView.classList.remove("hidden");
    switchView(state.view);
    if (state.dbMode) {
      writeBootstrapCache(snap);
      clearLegacySnapshotCache();
    }
  }

  function applyQueryStateToUi() {
    if (state.filters.account !== "all" && !state.accounts.some((acc) => acc.id === state.filters.account)) {
      state.filters.account = "all";
    }
    if (state.filters.rangePreset === "cycle") applyCycleRangeToFilters();
    const cursorRange = R.normalizeRange(state.filters.startDate, state.filters.endDate);
    state.filters.startDate = cursorRange.start;
    state.filters.endDate = cursorRange.end;
    el.fAccount.value = state.filters.account;
    el.fKind.value = state.filters.kind;
    el.fCategory.value = state.filters.category;
    el.fCloud.value = state.filters.cloud;
    el.fSearch.value = state.search;
    if (el.fieldScope) el.fieldScope.classList.toggle("hidden", !state.teamAvailable);
    if (!state.teamAvailable) state.filters.scope = "mine";
    if (el.fScope) {
      el.fScope.innerHTML =
        '<option value="mine">仅自己</option>' +
        (state.teamAvailable ? '<option value="team">全员</option>' : "");
      el.fScope.value = state.filters.scope;
    }
    syncDateTrigger("cursor");
    rebuildModelOptions();

    rebuildDoubaoAccountOptions();
    const doubaoRange = R.normalizeRange(state.doubaoFilters.startDate, state.doubaoFilters.endDate);
    state.doubaoFilters.startDate = doubaoRange.start;
    state.doubaoFilters.endDate = doubaoRange.end;
    if (el.dAccount) el.dAccount.value = state.doubaoFilters.account;
    if (el.dType) el.dType.value = state.doubaoFilters.type;
    if (el.dSearch) el.dSearch.value = state.doubaoSearch;
    syncDateTrigger("doubao");
    rebuildDoubaoModelOptions();
    persistQueryState();
  }

  function resetFiltersToUi() {
    state.filters = resolvedCursorDefaultFilters("all");
    state.search = "";
    state.sort = { key: "date", dir: "desc" };
    el.fAccount.value = state.filters.account;
    el.fKind.value = state.filters.kind;
    el.fCategory.value = state.filters.category;
    el.fCloud.value = state.filters.cloud;
    el.fSearch.value = state.search;
    if (el.fieldScope) el.fieldScope.classList.toggle("hidden", !state.teamAvailable);
    if (!state.teamAvailable) state.filters.scope = "mine";
    if (el.fScope) {
      el.fScope.innerHTML =
        '<option value="mine">仅自己</option>' +
        (state.teamAvailable ? '<option value="team">全员</option>' : "");
      el.fScope.value = state.filters.scope;
    }
    syncDateTrigger("cursor");
    rebuildModelOptions();
    persistQueryState();
  }

  function scopeEventsForAccountFilter() {
    const team = state.teamAvailable && state.filters.scope === "team";
    if (state.filters.account === "all") return team ? state.allTeamEvents : state.allEvents;
    const map = team ? state.teamEventsByAccount : state.eventsByAccount;
    return map.get(state.filters.account) || [];
  }

  function rebuildModelOptions() {
    if (state.dbMode) {
      rebuildCursorModelOptionsFromMeta();
      return;
    }
    const totals = new Map();
    for (const ev of scopeEventsForAccountFilter()) {
      const name = ev.model && String(ev.model).trim() ? String(ev.model) : "";
      if (!name) continue;
      totals.set(name, (totals.get(name) || 0) + (Number(ev.tokens) || 0));
    }
    state.modelNames = Array.from(totals.entries())
      .sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]))
      .map((pair) => pair[0]);
    el.fModel.innerHTML =
      '<option value="">全部模型</option>' +
      state.modelNames.map((name) => `<option value="${escapeHtml(name)}">${escapeHtml(name)}</option>`).join("");
    if (state.filters.model && !state.modelNames.includes(state.filters.model)) state.filters.model = "";
    el.fModel.value = state.filters.model;
  }

  /* ---------- 数据库查询模式（线上 Web） ---------- */

  function rebuildCursorModelOptionsFromMeta() {
    const scope = state.teamAvailable && state.filters.scope === "team" ? "team" : "mine";
    const cursorMeta = (state.queryMeta && state.queryMeta.cursor) || {};
    const scopeOpts = (cursorMeta.model_options && cursorMeta.model_options[scope]) || {};
    const names = state.filters.account === "all"
      ? (Array.isArray(scopeOpts.all) ? scopeOpts.all : [])
      : (scopeOpts.by_account && Array.isArray(scopeOpts.by_account[state.filters.account]) ? scopeOpts.by_account[state.filters.account] : []);
    state.modelNames = names.slice();
    if (!el.fModel) return;
    el.fModel.innerHTML =
      '<option value="">全部模型</option>' +
      state.modelNames.map((name) => `<option value="${escapeHtml(name)}">${escapeHtml(name)}</option>`).join("");
    if (state.filters.model && !state.modelNames.includes(state.filters.model)) {
      state.filters.model = "";
    }
    el.fModel.value = state.filters.model;
  }

  function cursorQueryKey() {
    const f = state.filters;
    return JSON.stringify([
      f.account, f.scope, f.startDate, f.endDate, f.kind, f.category, f.model, f.cloud,
      state.search, state.sort.key, state.sort.dir,
    ]);
  }

  function cursorQueryParams(page, pageSize) {
    const f = state.filters;
    const params = new URLSearchParams();
    params.set("account_id", f.account || "all");
    params.set("scope", state.teamAvailable && f.scope === "team" ? "team" : "mine");
    if (f.kind) params.set("kind", f.kind);
    if (f.category) params.set("category", f.category);
    if (f.model) params.set("model", f.model);
    if (f.cloud) params.set("cloud", f.cloud);
    if (state.search) params.set("search", state.search);
    if (f.startDate) params.set("start", f.startDate);
    if (f.endDate) params.set("end", f.endDate);
    params.set("sort", state.sort.key || "date");
    params.set("dir", state.sort.dir === "asc" ? "asc" : "desc");
    params.set("page", String(page || 1));
    params.set("page_size", String(pageSize === undefined ? state.cursorPageSize : pageSize));
    return params;
  }

  function requestCursorQuery(page) {
    if (!state.dbMode) return;
    const seq = ++state.cursorSeq;
    if (state.cursorAbort) {
      try { state.cursorAbort.abort(); } catch (_) { /* ignore */ }
      state.cursorAbort = null;
    }
    const controller = typeof AbortController !== "undefined" ? new AbortController() : null;
    state.cursorAbort = controller;
    const targetPage = page || state.cursorPage || 1;
    const opts = { headers: { Accept: "application/json" } };
    if (controller && controller.signal) opts.signal = controller.signal;
    if (!state.cursorResult || state.cursorResult.page !== targetPage && Number(state.cursorResult.total_pages) > 1) {
      if (state.cursorResult) {
        el.detailHint.textContent = "加载中…";
        el.detailTable.classList.add("loading");
      } else {
        el.detailHint.textContent = "加载中…";
        el.detailCount.textContent = "…";
        el.detailPager.classList.add("hidden");
      }
    }
    api("/api/query/cursor?" + cursorQueryParams(targetPage).toString(), opts)
      .then((data) => {
        if (seq !== state.cursorSeq) return;
        state.cursorAbort = null;
        state.cursorResult = data;
        state.cursorPage = Number(data.page) || 1;
        paintCursorQuery(data);
      })
      .catch((err) => {
        if (err && err.name === "AbortError") return;
        if (seq !== state.cursorSeq) return;
        state.cursorAbort = null;
        if (err && err.status === 401) {
          state.snap = null;
          showLogin();
          showLoginError("登录已过期，请重新登录");
          return;
        }
        if (!state.cursorResult) {
          el.detailTable.classList.add("hidden");
          el.emptyState.classList.remove("hidden");
          el.emptyText.textContent = (err && err.message) || "明细加载失败，请稍后重试";
          el.detailHint.textContent = "加载失败";
          el.detailCount.textContent = "";
          el.exportBtn.disabled = true;
          el.detailPager.classList.add("hidden");
        } else {
          el.detailHint.textContent = (err && err.message) || "加载失败";
          el.detailTable.classList.remove("loading");
          toast((err && err.message) || "明细加载失败");
        }
      });
  }

  function renderCursorPager(data) {
    if (!el.detailPager) return;
    const total = Number(data.total) || 0;
    const totalPages = Math.max(1, Number(data.total_pages) || 1);
    const page = Number(data.page) || 1;
    const pageSize = Number(data.page_size) || 0;
    if (!total || pageSize <= 0 || totalPages <= 1) {
      el.detailPager.classList.add("hidden");
      return;
    }
    el.detailPager.classList.remove("hidden");
    if (el.detailPageInfo) el.detailPageInfo.textContent = `第 ${page} / ${totalPages} 页 · 每页 ${pageSize} 条`;
    if (el.detailPrev) el.detailPrev.disabled = page <= 1;
    if (el.detailNext) el.detailNext.disabled = page >= totalPages;
    if (el.detailPageSize) el.detailPageSize.value = String([50, 100, 200].includes(pageSize) ? pageSize : 50);
  }

  function filterUsageChartHidden(series) {
    if (!series) return series;
    const hidden = new Set(state.chartHiddenModels || []);
    if (!hidden.size) return series;
    const buckets = (series.buckets || []).map((bucket) => {
      const slices = (bucket.slices || []).filter((slice) => !hidden.has(slice.model));
      let tokens = 0, cents = 0, count = 0, cny = 0;
      for (const slice of slices) {
        tokens += Number(slice.tokens) || 0;
        cents += Number(slice.cents) || 0;
        count += Number(slice.count) || 0;
        cny += Number(slice.cny) || 0;
      }
      return Object.assign({}, bucket, { slices, tokens, cents, count, cny });
    });
    return Object.assign({}, series, { buckets });
  }

  function renderCursorChartFromResult() {
    const result = state.cursorResult;
    if (!result || !result.usage_charts) return;
    state.cursorUsageCharts = result.usage_charts;
    renderCursorUsageChart();
  }

  function refreshCursorChart() {
    if (state.view !== "cursor") return;
    if (state.cursorUsageCharts && state.current) {
      renderCursorUsageChart();
      return;
    }
    render();
  }

  function paintCursorQuery(data) {
    if (!data) return;
    const report = data.report || {};
    const events = Array.isArray(data.events) ? data.events : [];
    const teamScope = Boolean(data.team_scope);
    const accountFilter = state.filters.account;
    const scopeAccount = accountFilter === "all"
      ? (state.accounts.find((acc) => acc.id === state.activeAccountId) || state.accounts[0] || null)
      : (state.accounts.find((acc) => acc.id === accountFilter) || null);
    state.current = {
      report,
      events,
      scopeAccount,
      hasUser: Boolean(data.has_user),
      teamScope,
      db: true,
      total: Number(data.total) || 0,
      page: Number(data.page) || 1,
      pageSize: Number(data.page_size) || 0,
      totalPages: Number(data.total_pages) || 1,
    };
    if (Array.isArray(data.model_names) && el.fModel) {
      state.modelNames = data.model_names.slice();
      el.fModel.innerHTML =
        '<option value="">全部模型</option>' +
        state.modelNames.map((name) => `<option value="${escapeHtml(name)}">${escapeHtml(name)}</option>`).join("");
      el.fModel.value = state.filters.model;
    }
    renderKpi(report);
    renderMeta(report);
    renderCursorChartFromResult();
    renderModels(report);
    renderDetails(report, events, Boolean(data.has_user));
    renderCursorPager(data);
    renderBanner();
  }

  /* ---------- 计算与渲染 ---------- */

  function currentSpendAndAllocation(scopeAccount) {
    const settings = (state.snap && state.snap.settings) || {};
    const actual = scopeAccount && scopeAccount.actual_cny !== undefined && scopeAccount.actual_cny !== null
      ? scopeAccount.actual_cny
      : settings.actual_cny;
    const spend = {
      monthly_plan_usd: settings.monthly_plan_usd,
      usd_cny_rate: settings.usd_cny_rate,
      actual_cny: actual,
      membership_type: (scopeAccount && scopeAccount.membership_type) || "",
    };
    const allocation = scopeAccount
      ? {
          account_kind: scopeAccount.account_kind,
          temp_start_at: scopeAccount.temp_start_at,
          temp_valid_days: scopeAccount.temp_valid_days,
          temp_valid_hours: scopeAccount.temp_valid_hours,
          billing_cycle_start: scopeAccount.billing_cycle_start,
          billing_cycle_end: scopeAccount.billing_cycle_end,
        }
      : null;
    return { spend, allocation };
  }

  function sortDefaultDir(key) {
    return key === "date" || key === "tokens" || key === "cost" || key === "cny" ? "desc" : "asc";
  }

  function applySort(list, sort) {
    const dir = sort.dir === "asc" ? 1 : -1;
    const key = sort.key;
    const valueOf = (ev) => {
      switch (key) {
        case "date": return Number(ev.timestamp_ms) || 0;
        case "account": return String(ev._accountLabel || "");
        case "user": return String(ev.user_email || "");
        case "kind": return R.kindLabel(ev.kind);
        case "model": return String(ev.model || "");
        case "tokens": return Number(ev.tokens) || 0;
        case "cost": return R.costCents(ev);
        case "cny": return Number(ev.allocated_cny) || 0;
        case "cloud": return ev.is_headless ? 1 : 0;
        default: return Number(ev.timestamp_ms) || 0;
      }
    };
    return list.sort((a, b) => {
      const av = valueOf(a);
      const bv = valueOf(b);
      let cmp;
      if (typeof av === "string") cmp = av.localeCompare(bv, "zh-CN");
      else cmp = av - bv;
      if (cmp !== 0) return cmp * dir;
      // 同值时按时间倒序兜底
      return (Number(b.timestamp_ms) || 0) - (Number(a.timestamp_ms) || 0);
    });
  }

  function activeFilterCount() {
    let n = 0;
    const f = state.filters;
    const def = resolvedCursorDefaultFilters();
    if (f.startDate !== def.startDate || f.endDate !== def.endDate) n++;
    if (f.account !== "all") n++;
    if (state.teamAvailable && f.scope === "team") n++;
    if (f.kind) n++;
    if (f.category) n++;
    if (f.model) n++;
    if (f.cloud) n++;
    if (state.search) n++;
    return n;
  }

  function render() {
    if (!state.snap) return;
    const filterCount = activeFilterCount();
    el.filterBadge.textContent = filterCount ? `已筛选 ${filterCount} 项` : "本额度周期";
    el.filterBadge.classList.toggle("active", filterCount > 0);
    renderCursorFilterChips();
    if (state.dbMode) {
      const key = cursorQueryKey();
      if (key !== state.cursorQueryKey) {
        state.cursorQueryKey = key;
        state.cursorPage = 1;
        state.cursorResult = null;
      }
      const cached = state.cursorResult;
      if (cached && Number(cached.page) === state.cursorPage) {
        paintCursorQuery(cached);
      } else {
        requestCursorQuery(state.cursorPage);
      }
      renderBanner();
      return;
    }
    const accountFilter = state.filters.account;
    const teamScope = state.teamAvailable && state.filters.scope === "team";
    let scopeEvents;
    let scopeAccount;
    if (accountFilter === "all") {
      scopeEvents = teamScope ? state.allTeamEvents : state.allEvents;
      scopeAccount = state.accounts.find((acc) => acc.id === state.activeAccountId) || state.accounts[0] || null;
    } else {
      const map = teamScope ? state.teamEventsByAccount : state.eventsByAccount;
      scopeEvents = map.get(accountFilter) || [];
      scopeAccount = state.accounts.find((acc) => acc.id === accountFilter) || null;
    }
    const { spend, allocation } = currentSpendAndAllocation(scopeAccount);
    const f = state.filters;
    const filter = {
      kind: f.kind,
      category: f.category,
      model: f.model,
      headless: f.cloud === "local" ? false : f.cloud === "cloud" ? true : null,
      search: state.search,
      startDate: f.startDate,
      endDate: f.endDate,
    };
    const report = R.buildReport(scopeEvents, filter, spend, allocation, Date.now());
    const sorted = applySort(report.events.slice(), state.sort);
    const hasUser = teamScope || scopeEvents.some((ev) => String(ev.user_email || "").trim() !== "");
    state.current = { report, events: sorted, scopeAccount, hasUser, teamScope };

    renderKpi(report);
    renderMeta(report);
    state.cursorUsageCharts = {
      daily: R.buildUsageChart(report.events, false),
      hourly: R.buildUsageChart(report.events, true),
    };
    renderCursorUsageChart();
    renderModels(report);
    renderDetails(report, sorted, hasUser);
  }

  function renderBanner() {
    if (!state.snap) return;
    const snap = state.snap;
    let banner = "";
    if (snap.storage === "envelope") {
      banner = "当前云同步是端到端加密信封模式，服务器读不到明细。请到桌面端设置里把「服务器保存明细」打开后再刷新。";
    } else if (state.view === "compare" || state.view === "quota") {
      banner = "";
    } else if (state.view === "doubao") {
      const hasDoubao = state.dbMode
        ? Boolean(state.queryMeta && state.queryMeta.doubao && Number(state.queryMeta.doubao.record_count) > 0)
        : state.doubaoRecords.length > 0;
      if (!hasDoubao) {
        banner = state.desktop
          ? "本机还没有豆包使用明细，点右上角「同步」刷新一次。"
          : state.dbMode
            ? "云端还没有豆包使用明细，先在桌面端刷新一次并同步。"
            : "云端快照里还没有豆包使用明细，先在桌面端刷新一次并同步。";
      }
    } else if (!state.accounts.length) {
      banner = "还没有可查看的 Gork Build 账号，先在桌面端添加账号。";
    } else if (state.current && state.current.teamScope && !Number(state.current.report.eventCount || 0)) {
      banner = "当前云端还没有「全员」用量明细；桌面端同步团队用量后会自动显示。";
    } else if (state.dbMode ? !(state.queryMeta && state.queryMeta.cursor && Number(state.queryMeta.cursor.event_count) > 0) : !state.allEvents.length) {
      banner = state.desktop
        ? "本机还没有用量明细，点右上角「同步」拉取一次。"
        : state.dbMode
          ? "云端还没有用量明细，先在桌面端「设置 → 云同步」同步一次。"
          : "云端快照里还没有用量明细，先在桌面端「设置 → 云同步」同步一次。";
    }
    el.banner.textContent = banner;
    el.banner.classList.toggle("hidden", !banner);
  }

  function renderFootNote() {
    const snap = state.snap;
    if (!snap || !el.footNote) return;
    const fetchedMs = R.parseIsoMs(snap.fetched_at);
    if (state.desktop) {
      el.footNote.textContent = state.view === "doubao"
        ? "桌面端内嵌视图 · 豆包使用明细来自本机缓存（保留约 120 天）· 点右上角「同步」可刷新额度与明细"
        : "桌面端内嵌视图 · 数据来自本机明细缓存（保留约 120 天）· 同步与账号管理在「用量报表」窗口";
      return;
    }
    const parts = state.view === "doubao"
      ? ["Web 版", state.dbMode
          ? "豆包明细来自云端明细库（最多保留约 120 天）· 消耗积分按「消耗」列数值汇总 · Token 为对话积分参考估算"
          : "豆包明细来自云同步快照（最多保留约 120 天）· 消耗积分按「消耗」列数值汇总 · Token 为对话积分参考估算"]
      : ["Web 版", state.dbMode
          ? "数据来自云端明细库，按查询条件分页加载（最多保留约 120 天）"
          : "数据来自云同步快照（最多保留约 120 天）"];
    if (fetchedMs) parts.push("拉取于 " + R.formatTime(fetchedMs));
    parts.push("数据管理、账号管理和成本参数可在右上角「设置」中修改并同步");
    el.footNote.textContent = parts.join(" · ");
  }

  function renderHeader() {
    const snap = state.snap;
    if (!snap) return;
    const updatedMs = R.parseIsoMs(snap.updated_at);
    const fetchedMs = R.parseIsoMs(snap.fetched_at);
    if (state.desktop) {
      el.syncStamp.textContent = fetchedMs ? "本机数据 · " + R.formatTime(fetchedMs) : "本机数据";
      renderFootNote();
      return;
    }
    if (snap.storage === "local") {
      el.syncStamp.textContent = fetchedMs ? "本地数据 · " + R.formatTime(fetchedMs) : "本地数据";
    } else {
      el.syncStamp.textContent = updatedMs ? "云端更新 " + R.formatTime(updatedMs) : "云端数据";
    }
    renderFootNote();
  }

  function renderKpiCells(container, cells) {
    if (!container) return;
    container.innerHTML = cells
      .map(([label, value, sub, title, action]) => {
        const interactive = Boolean(action && typeof action === "object");
        const titleAttr = title ? ` title="${escapeHtml(title)}"` : "";
        if (!interactive) {
          return (
            `<div class="kpi"${titleAttr}><div class="kpi-label">${escapeHtml(label)}</div>` +
            `<div class="kpi-value">${escapeHtml(value)}</div>` +
            (sub ? `<div class="kpi-sub">${escapeHtml(sub)}</div>` : "") +
            "</div>"
          );
        }
        const hint = action.hint || "查看明细";
        const popup = action.dialog ? ' aria-haspopup="dialog"' : "";
        return (
          `<button type="button" class="kpi kpi-link" data-kpi-target="${escapeHtml(action.target || "")}"${popup} ` +
          `aria-label="${escapeHtml(`${label} ${value}，${hint}`)}"${titleAttr}>` +
          `<div class="kpi-label"><span>${escapeHtml(label)}</span><span class="kpi-link-hint">${escapeHtml(hint)} ›</span></div>` +
          `<div class="kpi-value">${escapeHtml(value)}</div>` +
          (sub ? `<div class="kpi-sub">${escapeHtml(sub)}</div>` : "") +
          "</button>"
        );
      })
      .join("");
  }

  function renderKpi(report) {
    const discount = R.formatDiscount(report.totalCny, report.totalCents, report.usdCnyRate, "");
    const perMillion = R.formatPerMillionKpi(report.totalCny, report.totalTokens);
    const cells = [
      ["请求", report.eventCount.toLocaleString("en-US")],
      ["Token", R.formatTokenCount(report.totalTokens)],
      ["费用", report.hasCost ? R.formatUsdCents(report.totalCents) : "—"],
      ["折扣", discount],
      ["每百万 Token", perMillion || "—"],
    ];
    renderKpiCells(el.kpi, cells);
  }

  function renderMeta(report) {
    const parts = [];
    let kinds = `套餐内 ${report.includedCount} · 免费 ${report.freeCount} · 按需 ${report.onDemandCount}`;
    if (report.otherCount) kinds += ` · 其他 ${report.otherCount}`;
    parts.push(kinds);
    let sources = `First-party ${report.firstPartyCount} · API ${report.apiCount} · Grok Bot ${report.grokBotCount}`;
    if (report.headlessCount) sources += ` · 云端 ${report.headlessCount}`;
    parts.push(sources);
    const spend = R.formatSpendKpi(report);
    if (spend) parts.push(spend);
    el.metaLine.innerHTML = parts.map((text) => `<span>${escapeHtml(text)}</span>`).join("");
  }

  /* ---------- 每日使用走势 ---------- */

  function niceCeil(value) {
    if (!(value > 0) || !Number.isFinite(value)) return 0;
    const exp = Math.floor(Math.log10(value));
    const base = Math.pow(10, exp);
    const frac = value / base;
    let nice;
    if (frac <= 1) nice = 1;
    else if (frac <= 2) nice = 2;
    else if (frac <= 5) nice = 5;
    else nice = 10;
    return nice * base;
  }

  function formatTrendAxis(value, metric) {
    const n = Math.max(0, Number(value) || 0);
    if (metric === "cny") {
      if (n >= 10000) return "¥" + (n / 10000).toFixed(n % 10000 === 0 ? 0 : 1) + "万";
      if (n >= 100) return "¥" + Math.round(n).toLocaleString("en-US");
      if (n >= 10) return "¥" + (Math.round(n * 10) / 10).toFixed(1);
      if (n >= 1) return "¥" + (Math.round(n * 10) / 10).toFixed(1);
      const r = Math.round(n * 100) / 100;
      return "¥" + (Math.abs(r - Math.round(r)) < 1e-9 ? r.toFixed(0) : r.toFixed(2));
    }
    if (metric === "tokens") {
      if (n >= 1e8) return (n / 1e8).toFixed(1) + "亿";
      if (n >= 1e4) return (n / 1e4).toFixed(n >= 1e6 ? 0 : 1) + "万";
      return String(Math.round(n));
    }
    if (metric === "points") {
      if (n >= 10000) return (n / 10000).toFixed(1) + "万";
      if (n >= 100) return Math.round(n).toLocaleString("en-US");
      if (n >= 1) return String(Math.round(n * 10) / 10);
      return String(Math.round(n * 100) / 100);
    }
    return Math.round(n).toLocaleString("en-US");
  }

  function cursorTrendConfig(metric) {
    if (metric === "tokens") {
      return {
        metric: "tokens", label: "Token", shortLabel: "Token", axisKind: "tokens",
        value: (row) => Number(row.tokens) || 0,
        formatValue: (v) => R.formatTokenCount(v) + " Token",
        formatAvg: (v) => R.formatTokenCount(v) + " Token",
        tipExtra: (row) => `${Number(row.count) || 0} 次请求 · 费用 ${R.formatCny(Number(row.cny) || 0)}`,
        emptyText: "当前筛选暂无 Token 消耗",
      };
    }
    if (metric === "count") {
      return {
        metric: "count", label: "请求数", shortLabel: "次数", axisKind: "count",
        value: (row) => Number(row.count) || 0,
        formatValue: (v) => Math.round(v).toLocaleString("en-US") + " 次",
        formatAvg: (v) => (Math.round(v * 10) / 10).toLocaleString("en-US") + " 次",
        tipExtra: (row) => `费用 ${R.formatCny(Number(row.cny) || 0)} · ${R.formatTokenCount(Number(row.tokens) || 0)} Token`,
        emptyText: "当前筛选暂无请求记录",
      };
    }
    return {
      metric: "cny", label: "分摊实付", shortLabel: "实付", axisKind: "cny",
      value: (row) => Number(row.cny) || 0,
      formatValue: (v) => R.formatCny(v),
      formatAvg: (v) => R.formatCny(v),
      tipExtra: (row) => `${Number(row.count) || 0} 次请求 · ${R.formatTokenCount(Number(row.tokens) || 0)} Token`,
      emptyText: "当前筛选暂无实付记录",
    };
  }

  function doubaoTrendConfig(metric) {
    if (metric === "count") {
      return {
        metric: "count", label: "使用次数", shortLabel: "使用次数", axisKind: "count",
        value: (row) => Number(row.count) || 0,
        formatValue: (v) => Math.round(v).toLocaleString("en-US") + " 次",
        formatAvg: (v) => (Math.round(v * 10) / 10).toLocaleString("en-US") + " 次",
        tipExtra: (row) => `消耗 ${R.formatPointsUnit(Number(row.points) || 0)} · 免费 ${Number(row.freeCount) || 0} 次`,
        emptyText: "当前筛选暂无豆包使用记录",
      };
    }
    if (metric === "tokens") {
      return {
        metric: "tokens", label: "≈ Token（估）", shortLabel: "Token（估）", axisKind: "tokens",
        value: (row) => Number(row.estimatedTokens) || 0,
        formatValue: (v) => R.formatTokenCount(v) + " Token",
        formatAvg: (v) => R.formatTokenCount(v) + " Token",
        tipExtra: (row) => `对话 ${Number(row.chatCount) || 0} 次（免费 ${Number(row.chatFreeCount) || 0} 次）· 对话积分 ${R.formatPoints(Number(row.chatPoints) || 0)}`,
        emptyText: "当前筛选暂无对话积分可折算（图片/视频不参与 Token 估算）",
      };
    }
    return {
      metric: "points", label: "消耗积分", shortLabel: "消耗积分", axisKind: "points",
      value: (row) => Number(row.points) || 0,
      formatValue: (v) => R.formatPointsUnit(v),
      formatAvg: (v) => R.formatPointsUnit(v),
      tipExtra: (row) => `${Number(row.count) || 0} 次使用 · 免费 ${Number(row.freeCount) || 0} 次 · 节省 ${R.formatPoints(Number(row.savedPoints) || 0)} 积分`,
      emptyText: "当前筛选暂无积分消耗（可切换「使用次数」查看免费记录）",
    };
  }

  function trendSummaryHtml(stats, cfg) {
    if (!stats.days) return '<span class="trend-stat-empty">所选日期范围晚于今天</span>';
    if (!stats.hasData) return '<span class="trend-stat-empty">当前筛选暂无使用记录</span>';
    const items = [
      ["累计", cfg.formatValue(stats.total)],
      ["日均", cfg.formatAvg(stats.avg)],
      ["峰值", `${cfg.formatValue(stats.peak)}（${stats.peakDate.slice(5)}）`],
      ["活跃", `${stats.activeDays} 天`],
    ];
    return items.map(([label, value]) => `<span>${escapeHtml(label)} <b>${escapeHtml(value)}</b></span>`).join("");
  }

  function updateSegmented(container, activeMetric) {
    if (!container) return;
    container.querySelectorAll(".seg-btn").forEach((btn) => {
      const active = btn.getAttribute("data-metric") === activeMetric;
      btn.classList.toggle("active", active);
      btn.setAttribute("aria-pressed", String(active));
    });
  }

  function renderDoubaoTrend() {
    if (!el.doubaoTrend) return;
    const raw = state.doubaoUsageChartRaw;
    if (!raw) return;
    const metric = DOUBAO_TREND_KEYS.has(state.doubaoTrendMetric) ? state.doubaoTrendMetric : "points";
    const cfg = doubaoTrendConfig(metric);
    const hidden = new Set(state.doubaoChartHiddenModels || []);
    const filtered = filterDoubaoChartHidden(raw);
    const buckets = expandDoubaoDailySeries(filtered);
    const stats = usageStatsFromBuckets(buckets, cfg);
    const models = raw.models || [];
    const caption = usageChartCaption(false, buckets, cfg);
    const f = state.doubaoFilters;
    const single = Boolean(f.startDate && f.endDate && f.startDate === f.endDate);

    if (el.doubaoTrendSummary) el.doubaoTrendSummary.innerHTML = trendSummaryHtml(stats, cfg);
    if (el.doubaoTrendHint) {
      el.doubaoTrendHint.textContent = single ? "已选中单日 · 点「重置」返回当前月" : "点柱条筛选当日 · 虚线为日均";
    }
    updateSegmented(el.doubaoTrendMetrics, metric);
    if (el.doubaoUsageCaption) el.doubaoUsageCaption.textContent = caption;
    if (el.doubaoUsageLegend) {
      el.doubaoUsageLegend.innerHTML = models.map((name) => {
        const color = usageChartColor(raw, name);
        const off = hidden.has(name);
        return (
          `<button type="button" class="chart-legend-item${off ? " off" : ""}" data-chart-model="${escapeHtml(name)}" title="${escapeHtml(off ? `点击显示 ${name}` : `点击隐藏 ${name}`)}" aria-pressed="${off ? "false" : "true"}">` +
            `<span class="swatch" style="background:${color}"></span>` +
            `<span class="legend-name">${escapeHtml(name)}</span>` +
          "</button>"
        );
      }).join("");
    }
    const chart = Object.assign({}, filtered, {
      hourly: false,
      buckets,
      models,
      caption,
      config: cfg,
      selectedDate: single ? f.startDate : "",
      avg: stats.avg,
      labelFor: (name) => name,
    });
    state.doubaoTrendChart = chart;
    const allHidden = models.length > 0 && models.every((name) => hidden.has(name));
    paintStackedUsageChart(el.doubaoTrend, chart, {
      noBucketsText: "所选日期范围晚于今天",
      noDataText: allHidden ? "已隐藏全部模型，点击图例恢复显示" : cfg.emptyText,
    });
  }

  function pickTrendDate(kind, date) {
    if (!/^\d{4}-\d{2}-\d{2}$/.test(String(date || ""))) return;
    if (kind === "doubao") {
      state.doubaoFilters.startDate = date;
      state.doubaoFilters.endDate = date;
      syncDateTrigger("doubao");
      persistQueryState();
      renderDoubao();
      toast(`已筛选 ${date} 当日豆包明细，点「重置」返回本额度周期`);
      return;
    }
    state.filters.startDate = date;
    state.filters.endDate = date;
    state.filters.rangePreset = "";
    syncDateTrigger("cursor");
    persistQueryState();
    render();
    toast(`已筛选 ${date} 当日 Gork Build 明细，点「重置」返回本额度周期`);
  }

  /* ---------- 模型用量堆叠图（按日 / 按小时） ---------- */

  const USAGE_CHART_COLORS = [
    "#4f7cff", "#22c55e", "#f59e0b", "#ec4899", "#8b5cf6", "#06b6d4",
    "#ef4444", "#84cc16", "#f97316", "#6366f1", "#14b8a6", "#a855f7",
  ];

  function usageChartColor(series, modelName) {
    const idx = Math.max(0, (series.models || []).indexOf(modelName));
    return USAGE_CHART_COLORS[idx % USAGE_CHART_COLORS.length];
  }

  function emptyUsageBucket(key) {
    return {
      key,
      date: key,
      label: key.length >= 10 ? key.slice(5) : key,
      tokens: 0,
      cents: 0,
      count: 0,
      cny: 0,
      slices: [],
    };
  }

  function expandUsageDailySeries(series) {
    const f = state.filters;
    const days = R.fillDailySeries([], f.startDate, f.endDate, R.eventDate(Date.now()));
    if (!days.length) return [];
    const byKey = new Map();
    for (const bucket of (series && series.buckets) || []) {
      if (bucket && bucket.key) byKey.set(String(bucket.key), bucket);
    }
    return days.map((row) => {
      const key = row.date;
      const bucket = byKey.get(key);
      return bucket ? Object.assign({ date: key }, bucket) : emptyUsageBucket(key);
    });
  }

  function filterDoubaoChartHidden(series) {
    if (!series) return series;
    const hidden = new Set(state.doubaoChartHiddenModels || []);
    if (!hidden.size) return series;
    const buckets = (series.buckets || []).map((bucket) => {
      const slices = (bucket.slices || []).filter((slice) => !hidden.has(slice.model));
      let points = 0, chatPoints = 0, estimatedTokens = 0, count = 0, chatCount = 0;
      let freeCount = 0, chatFreeCount = 0, savedPoints = 0;
      for (const slice of slices) {
        points += Number(slice.points) || 0;
        chatPoints += Number(slice.chatPoints) || 0;
        estimatedTokens += Number(slice.estimatedTokens) || 0;
        count += Number(slice.count) || 0;
        chatCount += Number(slice.chatCount) || 0;
        freeCount += Number(slice.freeCount) || 0;
        chatFreeCount += Number(slice.chatFreeCount) || 0;
        savedPoints += Number(slice.savedPoints) || 0;
      }
      return Object.assign({}, bucket, {
        slices,
        points,
        chatPoints,
        estimatedTokens,
        count,
        chatCount,
        freeCount,
        chatFreeCount,
        savedPoints,
      });
    });
    return Object.assign({}, series, { buckets });
  }

  function emptyDoubaoChartBucket(key) {
    return {
      key,
      date: key,
      label: key.length >= 10 ? key.slice(5) : key,
      points: 0,
      chatPoints: 0,
      estimatedTokens: 0,
      count: 0,
      chatCount: 0,
      freeCount: 0,
      chatFreeCount: 0,
      savedPoints: 0,
      slices: [],
    };
  }

  function expandDoubaoDailySeries(series) {
    const f = state.doubaoFilters;
    const days = R.fillDailySeries([], f.startDate, f.endDate, R.eventDate(Date.now()));
    if (!days.length) return [];
    const byKey = new Map();
    for (const bucket of (series && series.buckets) || []) {
      if (bucket && bucket.key) byKey.set(String(bucket.key), bucket);
    }
    return days.map((row) => {
      const key = row.date;
      const bucket = byKey.get(key);
      return bucket ? Object.assign({ date: key }, bucket) : emptyDoubaoChartBucket(key);
    });
  }

  function usageStatsFromBuckets(buckets, cfg) {
    let total = 0;
    let peak = 0;
    let peakIdx = -1;
    let activeDays = 0;
    for (let i = 0; i < buckets.length; i++) {
      const value = Number(cfg.value(buckets[i])) || 0;
      total += value;
      if (value > 0) activeDays++;
      if (value > peak) { peak = value; peakIdx = i; }
    }
    return {
      total,
      avg: buckets.length ? total / buckets.length : 0,
      peak,
      peakDate: peakIdx >= 0 ? String(buckets[peakIdx].date || buckets[peakIdx].key || "") : "",
      activeDays,
      days: buckets.length,
      hasData: peak > 0,
    };
  }

  function usageChartCaption(hourly, buckets, cfg) {
    const kind = hourly ? "按小时" : "按日";
    const label = cfg.shortLabel || cfg.label;
    const prefix = `${kind}${/^[A-Za-z]/.test(label) ? " " : ""}${label}`;
    if (!buckets.length) return `${prefix}（本地时间）`;
    const first = String(buckets[0].key || "");
    const last = String(buckets[buckets.length - 1].key || "");
    if (!first || !last) return `${prefix}（本地时间）`;
    if (!hourly) {
      return first === last
        ? `${prefix}（本地时间 · ${first}）`
        : `${prefix}（本地时间 · ${first} 至 ${last}）`;
    }
    if (first.slice(0, 10) === last.slice(0, 10)) {
      const fromHour = first.slice(11, 16) || first;
      const toHour = last.slice(11, 16) || last;
      return `${prefix}（本地时间 · ${first.slice(0, 10)} ${fromHour}–${toHour}）`;
    }
    return `${prefix}（本地时间 · ${first}–${last}）`;
  }

  function paintStackedUsageChart(container, chart, opts) {
    if (!container || !chart) return;
    opts = opts || {};
    const cfg = chart.config;
    const buckets = chart.buckets || [];
    const peak = buckets.reduce((max, bucket) => Math.max(max, Number(cfg.value(bucket)) || 0), 0);
    if (!buckets.length) {
      container.innerHTML = `<div class="trend-empty">${escapeHtml(opts.noBucketsText || cfg.emptyText || "当前筛选暂无数据")}</div>`;
      return;
    }
    if (!(peak > 0)) {
      container.innerHTML = `<div class="trend-empty">${escapeHtml(opts.noDataText || cfg.emptyText || "当前筛选暂无使用记录")}</div>`;
      return;
    }
    const width = Math.max(280, Math.round(container.clientWidth || 0) || 800);
    const height = 232;
    const padL = 50;
    const padR = 14;
    const padT = 16;
    const padB = 30;
    const plotW = Math.max(120, width - padL - padR);
    const plotH = height - padT - padB;
    const yMax = niceCeil(peak);
    const parts = [];
    const aria = `${chart.caption || ""}，峰值 ${cfg.formatValue(peak)}`;
    parts.push(`<svg class="trend-svg usage-svg" viewBox="0 0 ${width} ${height}" width="${width}" height="${height}" role="img" aria-label="${escapeHtml(aria)}">`);
    for (let g = 0; g <= 4; g++) {
      const val = (yMax * g) / 4;
      const y = padT + plotH - (val / yMax) * plotH;
      parts.push(`<line class="trend-grid${g === 0 ? " base" : ""}" x1="${padL}" y1="${y.toFixed(2)}" x2="${width - padR}" y2="${y.toFixed(2)}"></line>`);
      parts.push(`<text class="trend-axis-text" x="${padL - 8}" y="${(y + 4).toFixed(2)}" text-anchor="end">${escapeHtml(formatTrendAxis(val, cfg.axisKind))}</text>`);
    }
    const avg = Number(chart.avg) || 0;
    if (!chart.hourly && avg > 0) {
      const avgY = padT + plotH - (avg / yMax) * plotH;
      parts.push(`<line class="trend-avg-line" x1="${padL}" y1="${avgY.toFixed(2)}" x2="${width - padR}" y2="${avgY.toFixed(2)}"></line>`);
    }
    const n = buckets.length;
    const slot = plotW / n;
    const barW = Math.min(38, Math.max(2, slot * 0.68));
    const rx = Math.min(2, barW / 4);
    for (let i = 0; i < n; i++) {
      const bucket = buckets[i];
      let yCursor = padT + plotH;
      for (const slice of bucket.slices || []) {
        const value = Number(cfg.value(slice)) || 0;
        if (!(value > 0)) continue;
        const h = Math.max(1, (value / yMax) * plotH);
        const y = Math.max(padT, yCursor - h);
        const x = padL + i * slot + (slot - barW) / 2;
        const color = usageChartColor(chart, slice.model);
        parts.push(`<rect class="usage-bar-slice" x="${x.toFixed(2)}" y="${y.toFixed(2)}" width="${barW.toFixed(2)}" height="${Math.max(1, yCursor - y).toFixed(2)}" rx="${rx.toFixed(2)}" fill="${color}"></rect>`);
        yCursor = y;
      }
    }
    const labelIndexes = [];
    const maxLabels = width < 460 ? 5 : 8;
    const step = Math.max(1, Math.ceil(n / maxLabels));
    for (let i = 0; i < n; i += step) labelIndexes.push(i);
    if (labelIndexes[labelIndexes.length - 1] !== n - 1) {
      if (labelIndexes.length > 1 && (n - 1 - labelIndexes[labelIndexes.length - 1]) < step * 0.6) labelIndexes.pop();
      labelIndexes.push(n - 1);
    }
    labelIndexes.forEach((i) => {
      const cx = padL + i * slot + slot / 2;
      let anchor = "middle";
      let tx = cx;
      if (n > 1 && i === 0) { anchor = "start"; tx = padL; }
      else if (n > 1 && i === n - 1) { anchor = "end"; tx = width - padR; }
      const label = buckets[i].label || "";
      parts.push(`<text class="trend-axis-text" x="${tx.toFixed(2)}" y="${height - 9}" text-anchor="${anchor}">${escapeHtml(label)}</text>`);
    });
    const selectedDate = chart.selectedDate || "";
    for (let i = 0; i < n; i++) {
      const hx = padL + i * slot;
      const bucket = buckets[i];
      const selected = Boolean(selectedDate && String(bucket.key || "").slice(0, 10) === selectedDate);
      const label = `${bucket.key || bucket.label} ${cfg.label} ${cfg.formatValue(Number(cfg.value(bucket)) || 0)}`;
      parts.push(`<rect class="usage-bar-hit${selected ? " is-selected" : ""}" data-chart-idx="${i}" x="${hx.toFixed(2)}" y="${padT}" width="${slot.toFixed(2)}" height="${plotH}" aria-label="${escapeHtml(label)}"></rect>`);
    }
    parts.push("</svg>");
    parts.push('<div class="trend-tip usage-tip" aria-hidden="true"></div>');
    container.innerHTML = `<div class="trend-chart">${parts.join("")}</div>`;
  }

  function renderCursorUsageChart() {
    if (!el.usageChart) return;
    const rawSet = state.cursorUsageCharts;
    if (!rawSet) return;
    const metric = CURSOR_TREND_KEYS.has(state.cursorTrendMetric) ? state.cursorTrendMetric : "cny";
    const cfg = cursorTrendConfig(metric);
    const hourly = Boolean(state.chartHourly);
    const hidden = new Set(state.chartHiddenModels || []);
    const filteredDaily = rawSet.daily ? filterUsageChartHidden(rawSet.daily) : null;
    const filteredHourly = rawSet.hourly ? filterUsageChartHidden(rawSet.hourly) : null;
    const dailySeries = expandUsageDailySeries(filteredDaily);
    const stats = usageStatsFromBuckets(dailySeries, cfg);
    const models = (rawSet.daily && rawSet.daily.models) || (rawSet.hourly && rawSet.hourly.models) || [];
    const buckets = hourly ? ((filteredHourly && filteredHourly.buckets) || []) : dailySeries;
    const caption = usageChartCaption(hourly, buckets, cfg);
    const single = Boolean(state.filters.startDate && state.filters.endDate && state.filters.startDate === state.filters.endDate);
    const selectedDate = single ? state.filters.startDate : "";

    if (el.cursorTrendSummary) el.cursorTrendSummary.innerHTML = trendSummaryHtml(stats, cfg);
    if (el.cursorTrendHint) {
      el.cursorTrendHint.textContent = single
        ? "已选中单日 · 点「重置」返回本额度周期"
        : (hourly ? "点柱条筛选当日" : "点柱条筛选当日 · 虚线为日均");
    }
    updateSegmented(el.cursorTrendMetrics, metric);
    if (el.usageChartGranularity) {
      el.usageChartGranularity.querySelectorAll(".seg-btn").forEach((btn) => {
        const active = (btn.getAttribute("data-hourly") === "1") === hourly;
        btn.classList.toggle("active", active);
        btn.setAttribute("aria-pressed", String(active));
      });
    }
    if (el.usageChartCaption) el.usageChartCaption.textContent = caption;
    if (el.usageChartLegend) {
      el.usageChartLegend.innerHTML = models.map((name) => {
        const color = usageChartColor({ models }, name);
        const off = hidden.has(name);
        const label = R.chartModelLabel(name);
        return (
          `<button type="button" class="chart-legend-item${off ? " off" : ""}" data-chart-model="${escapeHtml(name)}" title="${escapeHtml(off ? `点击显示 ${label}` : `点击隐藏 ${label}`)}" aria-pressed="${off ? "false" : "true"}">` +
            `<span class="swatch" style="background:${color}"></span>` +
            `<span class="legend-name">${escapeHtml(label)}</span>` +
          "</button>"
        );
      }).join("");
    }
    const chartSeries = Object.assign({}, hourly ? (filteredHourly || rawSet.hourly || {}) : (filteredDaily || rawSet.daily || {}), {
      hourly,
      buckets,
      models,
      caption,
      config: cfg,
      selectedDate,
      avg: hourly ? 0 : stats.avg,
      labelFor: (name) => R.chartModelLabel(name),
    });
    state.usageChart = chartSeries;
    const allHidden = models.length > 0 && models.every((name) => hidden.has(name));
    paintStackedUsageChart(el.usageChart, chartSeries, {
      noBucketsText: hourly ? cfg.emptyText : "所选日期范围晚于今天",
      noDataText: allHidden ? "已隐藏全部模型，点击图例恢复显示" : cfg.emptyText,
    });
  }

  function wireStackedChartEvents(container, getChart, onPick) {
    if (!container) return;
    container.addEventListener("pointermove", (ev) => {
      const chart = getChart && getChart();
      const cfg = chart && chart.config;
      const tip = container.querySelector(".usage-tip");
      if (!chart || !cfg || !tip) return;
      const hit = ev.target && ev.target.closest ? ev.target.closest(".usage-bar-hit") : null;
      if (!hit) { tip.classList.remove("show"); return; }
      const idx = Number(hit.getAttribute("data-chart-idx"));
      const bucket = (chart.buckets || [])[idx];
      if (!bucket) { tip.classList.remove("show"); return; }
      const totalValue = Number(cfg.value(bucket)) || 0;
      const labelFor = chart.labelFor || ((name) => name);
      const rows = (bucket.slices || []).filter((slice) => (Number(cfg.value(slice)) || 0) > 0)
        .slice()
        .sort((a, b) => (Number(cfg.value(b)) || 0) - (Number(cfg.value(a)) || 0))
        .map((slice) => {
          const color = usageChartColor(chart, slice.model);
          return (
            `<div class="trend-tip-row">` +
              `<span class="tip-dot" style="background:${color}"></span>` +
              `<span class="tip-model">${escapeHtml(labelFor(slice.model))}</span>` +
              `<span>${escapeHtml(cfg.formatValue(Number(cfg.value(slice)) || 0))}</span>` +
            "</div>"
          );
        }).join("");
      const mainText = cfg.metric === "tokens"
        ? cfg.formatValue(totalValue)
        : `${cfg.label} ${cfg.formatValue(totalValue)}`;
      tip.innerHTML =
        `<div class="trend-tip-date">${escapeHtml(bucket.key || bucket.label || "")}</div>` +
        `<div class="trend-tip-main">${escapeHtml(mainText)}</div>` +
        `<div class="trend-tip-sub">${escapeHtml(cfg.tipExtra(bucket))}</div>` +
        (rows ? `<div class="trend-tip-sub">${rows}</div>` : "");
      tip.classList.add("show");
      const rect = tip.parentElement.getBoundingClientRect();
      const tw = tip.offsetWidth || 170;
      let x = ev.clientX - rect.left;
      const minX = Math.min(tw / 2 + 4, rect.width / 2);
      const maxX = Math.max(rect.width - tw / 2 - 4, rect.width / 2);
      x = Math.max(minX, Math.min(maxX, x));
      tip.style.left = x.toFixed(1) + "px";
      tip.style.top = Math.min(rect.height - 2, Math.max(70, ev.clientY - rect.top - 10)).toFixed(1) + "px";
    });
    container.addEventListener("pointerleave", () => {
      const tip = container.querySelector(".usage-tip");
      if (tip) tip.classList.remove("show");
    });
    container.addEventListener("click", (ev) => {
      const hit = ev.target && ev.target.closest ? ev.target.closest(".usage-bar-hit") : null;
      if (!hit || !onPick) return;
      const chart = getChart && getChart();
      const idx = Number(hit.getAttribute("data-chart-idx"));
      const bucket = chart && (chart.buckets || [])[idx];
      const key = bucket && String(bucket.key || "");
      const date = /^\d{4}-\d{2}-\d{2}/.test(key) ? key.slice(0, 10) : "";
      if (date) onPick(date);
    });
  }

  /* ---------- 账号对比 ---------- */

  function compareCountText(value) {
    return Math.round(Number(value) || 0).toLocaleString("en-US");
  }

  function compareMoneyText(value) {
    if (value === null || value === undefined || !Number.isFinite(Number(value))) return "—";
    return R.formatCny(Number(value));
  }

  function comparePercentText(value) {
    if (value === null || value === undefined || !Number.isFinite(Number(value))) return "—";
    const pct = Math.round(Number(value) * 10) / 10;
    return `${Number.isInteger(pct) ? pct.toFixed(0) : pct.toFixed(1)}%`;
  }

  function compareActualCostCell(row, isGroup) {
    const raw = row ? row.actual_cost_cny : null;
    const hasValue = raw !== null && raw !== undefined && Number.isFinite(Number(raw));
    if (!hasValue) return '<td class="num compare-actual-cell">—</td>';
    const hasUsed = !isGroup && row.quota_used_percent !== null && row.quota_used_percent !== undefined && Number.isFinite(Number(row.quota_used_percent));
    const pctText = hasUsed ? comparePercentText(row.quota_used_percent) : "";
    const progress = hasUsed ? ` <span class="compare-usage-pct">${escapeHtml(pctText)}</span>` : "";
    const title = isGroup ? "按各账号实际费用汇总" : `折合月费 ${compareMoneyText(row.plan_cny)} × 已用额度进度 ${pctText}`;
    return `<td class="num compare-actual-cell" title="${escapeHtml(title)}">${escapeHtml(compareMoneyText(raw))}${progress}</td>`;
  }

  function compareTokensText(value) {
    return R.formatTokenCount(Number(value) || 0);
  }

  function compareDaysText(value) {
    const days = Number(value) || 0;
    if (!(days > 0)) return "—";
    return `${days.toFixed(Math.abs(days - Math.round(days)) < 1e-6 ? 0 : 1)} 天`;
  }

  function compareCategoryBest(rows, key) {
    const values = (rows || [])
      .filter((row) => row && row[key] && row[key].cny_per_million !== null && Number(row[key].tokens) > 0 && R.compareBestEligible(row))
      .map((row) => Number(row[key].cny_per_million));
    return values.length ? Math.min(...values) : null;
  }

  function compareUnitCell(value, best, extraClass) {
    const hasValue = value !== null && value !== undefined && Number.isFinite(Number(value));
    const cls = "num" + (hasValue && best !== null && Math.abs(Number(value) - Number(best)) < 1e-9 ? " compare-best" : "") + (extraClass ? " " + extraClass : "");
    return `<td class="${cls}">${hasValue ? escapeHtml(compareMoneyText(value)) : "—"}</td>`;
  }

  function renderCompareView() {
    if (!el.compareWrap) return;
    if (state.dbMode) {
      renderCompareFromDb();
      return;
    }
    const items = state.accounts.map((acc) => {
      const { spend } = currentSpendAndAllocation(acc);
      return {
        account: acc,
        account_id: acc.id,
        events: state.eventsByAccount.get(acc.id) || [],
        spend,
        has_token: acc.has_token,
        last_error: acc.last_error || "",
      };
    });
    const report = R.buildAccountCompare(items, Date.now());
    paintCompareReport(report);
  }

  function renderCompareFromDb() {
    const revision = state.snap && state.snap.revision;
    if (state.compareReport && state.compareRevision === revision) {
      paintCompareReport(state.compareReport);
      return;
    }
    const seq = ++state.compareSeq;
    if (el.compareMeta) el.compareMeta.textContent = "加载中…";
    if (!state.compareReport) {
      el.compareWrap.innerHTML = '<div class="compare-empty">正在从云端明细库汇总账号对比…</div>';
    }
    api("/api/query/compare")
      .then((data) => {
        if (seq !== state.compareSeq) return;
        const report = (data && data.report) || { rows: [], groups: [], holding_days: 30 };
        state.compareRevision = revision;
        paintCompareReport(report);
      })
      .catch((err) => {
        if (seq !== state.compareSeq) return;
        if (err && err.status === 401) {
          state.snap = null;
          showLogin();
          showLoginError("登录已过期，请重新登录");
          return;
        }
        if (el.compareMeta) el.compareMeta.textContent = "加载失败";
        el.compareWrap.innerHTML = `<div class="compare-empty">${escapeHtml((err && err.message) || "账号对比加载失败")}</div>`;
      });
  }

  function paintCompareReport(report) {
    state.compareReport = report;
    if (el.compareMeta) el.compareMeta.textContent = report.rows.length ? `${report.rows.length} 个账号 · ${report.groups.length} 个渠道` : "";
    if (!report.rows.length) {
      if (el.compareHint) el.compareHint.textContent = "还没有可对比的 Gork Build 账号。";
      el.compareWrap.innerHTML = '<div class="compare-empty">还没有可对比的 Gork Build 账号</div>';
      return;
    }
    const mixed = R.compareWindowsMixed(report.rows);
    const baseHint = "仅统计「仅自己」明细；日均持有按 30 天持有折算，窗口实付按当前计费周期、临时有效期或近 30 天计算；实际费用按折合月费 × 已用额度进度折算。";
    const mobileHint = window.matchMedia && window.matchMedia("(max-width: 760px)").matches ? " 小屏可左右滑动查看全部列。" : "";
    if (el.compareHint) el.compareHint.textContent = (mixed ? "注意：各账号窗口不同，¥/百万 Token 与 ¥/次 仅作同口径参考。" : "") + baseHint + mobileHint;
    const best = R.compareBestPerMillion(report.rows);
    const bestCat = {
      first_party: compareCategoryBest(report.rows, "first_party"),
      api: compareCategoryBest(report.rows, "api"),
      grok_bot: compareCategoryBest(report.rows, "grok_bot"),
    };
    const head =
      "<thead><tr>" +
        "<th>账号</th><th>渠道</th><th>套餐</th><th>窗口</th>" +
        '<th class="num">日均持有</th><th class="num">窗口实付</th><th class="num" title="折合月费 × 已用额度进度（100% - 当前剩余额度）">实际费用</th><th class="num">请求</th><th class="num">Token</th>' +
        '<th class="num">¥/百万Token</th><th class="num">¥/次</th>' +
      "</tr></thead>";
    const body = [];
    for (const group of report.groups) {
      body.push(
        '<tr class="compare-group-row">' +
          `<td><div class="compare-name-cell"><span class="compare-name-text">${escapeHtml(group.channel_label)}合计</span><span class="compare-sub">${group.rows.length} 个账号</span></div></td>` +
          `<td>${escapeHtml(group.channel_label)}</td><td></td><td></td>` +
          `<td class="num">${escapeHtml(compareMoneyText(group.daily_holding_cny))}</td>` +
          `<td class="num">${escapeHtml(compareMoneyText(group.total_cny))}</td>` +
          compareActualCostCell(group, true) +
          `<td class="num">${escapeHtml(compareCountText(group.event_count))}</td>` +
          `<td class="num">${escapeHtml(compareTokensText(group.total_tokens))}</td>` +
          `<td class="num">${group.total_tokens > 0 ? escapeHtml(compareMoneyText(group.total_cny / (group.total_tokens / 1000000))) : "—"}</td>` +
          `<td class="num">${group.event_count > 0 ? escapeHtml(compareMoneyText(group.total_cny / group.event_count)) : "—"}</td>` +
        "</tr>"
      );
      for (const row of group.rows) {
        const note = R.compareRowNote(row, row.has_token, row.last_error);
        body.push(
          '<tr class="compare-account-row">' +
            `<td><div class="compare-name-cell"><span class="compare-name-text" title="${escapeHtml(row.label)}">${escapeHtml(row.label)}</span>` +
              (note ? `<span class="compare-sub">${escapeHtml(note)}</span>` : "") +
            "</div></td>" +
            `<td>${escapeHtml(group.channel_label)}</td>` +
            `<td>${escapeHtml(R.formatMembershipType(row.membership_type))}</td>` +
            `<td>${escapeHtml(row.window_label)}（${escapeHtml(compareDaysText(row.window_days))}）</td>` +
            `<td class="num">${escapeHtml(compareMoneyText(row.daily_holding_cny))}</td>` +
            `<td class="num">${escapeHtml(compareMoneyText(row.total_cny))}</td>` +
            compareActualCostCell(row, false) +
            `<td class="num">${escapeHtml(compareCountText(row.event_count))}</td>` +
            `<td class="num">${escapeHtml(compareTokensText(row.total_tokens))}</td>` +
            compareUnitCell(Number(row.total_tokens) > 0 ? row.cny_per_million : null, best) +
            compareUnitCell(Number(row.event_count) > 0 ? row.cny_per_request : null, null) +
          "</tr>"
        );
        for (const [key, label] of [["first_party", "First-party"], ["api", "API"], ["grok_bot", "Grok Bot"]]) {
          const cat = row[key] || { count: 0, tokens: 0, cny: 0, cny_per_million: null, cny_per_request: null };
          if (!cat.count && !cat.tokens && !cat.cny) continue;
          body.push(
            '<tr class="compare-cat-row">' +
              `<td>└ ${escapeHtml(label)}</td><td></td><td></td><td></td><td></td>` +
              `<td class="num">${escapeHtml(compareMoneyText(cat.cny))}</td>` +
              `<td></td>` +
              `<td class="num">${escapeHtml(compareCountText(cat.count))}</td>` +
              `<td class="num">${escapeHtml(compareTokensText(cat.tokens))}</td>` +
              compareUnitCell(cat.cny_per_million, bestCat[key]) +
              compareUnitCell(cat.cny_per_request, null) +
            "</tr>"
          );
        }
      }
    }
    el.compareWrap.innerHTML = `<table class="compare-table">${head}<tbody>${body.join("")}</tbody></table>`;
  }

  function exportCompareCsv() {
    const report = state.compareReport;
    if (!report || !report.rows.length) return;
    const csv = "\ufeff" + R.buildAccountCompareCsv(report, "\r\n");
    const day = R.eventDate(Date.now()).replace(/-/g, "");
    const filename = `cursor-account-compare-${day}.csv`;
    if (bridge) {
      state.exportingCount = report.rows.length;
      bridge.send({ type: "export_csv", filename, content: csv });
      return;
    }
    const blob = new Blob([csv], { type: "text/csv;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = filename;
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 4000);
    toast(`已导出账号对比（${report.rows.length} 个账号）`);
  }

  /* ---------- 额度总览 ---------- */

  function quotaDatePart(raw) {
    const match = String(raw || "").match(/\d{4}-\d{2}-\d{2}/);
    return match ? match[0] : "";
  }

  function quotaDaysLeft(raw) {
    const part = quotaDatePart(raw);
    if (!part) return null;
    const bits = part.split("-").map(Number);
    const endMs = new Date(bits[0], bits[1] - 1, bits[2], 23, 59, 59).getTime();
    if (!Number.isFinite(endMs)) return null;
    return Math.max(0, Math.ceil((endMs - Date.now()) / R.MS_DAY));
  }

  function quotaStatus(remaining) {
    if (remaining === null || !Number.isFinite(remaining)) return { text: "等待刷新", cls: "" };
    if (remaining >= 50) return { text: "状态良好", cls: "good" };
    if (remaining >= 20) return { text: "余量偏低", cls: "warn" };
    if (remaining > 0) return { text: "即将耗尽", cls: "bad" };
    return { text: "已耗尽", cls: "bad" };
  }

  function quotaCardHtml(acc, options) {
    options = options || {};
    const rawRemaining = acc.last_remaining;
    const remaining = rawRemaining === null || rawRemaining === undefined || !Number.isFinite(Number(rawRemaining))
      ? null : Math.max(0, Math.min(100, Number(rawRemaining)));
    const status = quotaStatus(remaining);
    const width = remaining === null ? 0 : remaining;
    const isActive = Boolean(options.active);
    const meta = [];
    const period = options.period;
    if (period) meta.push(`<span><b>周期</b> ${escapeHtml(period)}${options.daysLeft !== null && options.daysLeft !== undefined ? ` · ${escapeHtml(`${options.daysLeft} 天后重置`)}` : ""}</span>`);
    if (options.usageText) meta.push(`<span><b>用量</b> ${escapeHtml(options.usageText)}</span>`);
    if (options.updatedText) meta.push(`<span><b>更新</b> ${escapeHtml(options.updatedText)}</span>`);
    else meta.push('<span><b>更新</b> 尚未刷新</span>');
    if (options.quotaSourceText) meta.push(`<span>${escapeHtml(options.quotaSourceText)}</span>`);
    return (
      `<article class="quota-item${isActive ? " is-active" : ""}">` +
        '<div class="quota-top">' +
          `<span class="quota-name" title="${escapeHtml(acc.label || acc.id)}">${escapeHtml(acc.label || compactAccountId(acc.id))}</span>` +
          (isActive ? '<span class="quota-badge active">默认</span>' : "") +
          `<span class="quota-badge">${escapeHtml(R.formatMembershipType(acc.membership_type || ""))}</span>` +
          (options.channelLabel ? `<span class="quota-badge">${escapeHtml(options.channelLabel)}</span>` : "") +
          (options.hasError ? '<span class="quota-badge error">有错误</span>' : "") +
        "</div>" +
        '<div class="quota-percent-line">' +
          `<span class="quota-percent">${remaining === null ? "—" : escapeHtml(`${Math.round(remaining * 10) / 10}%`)}</span>` +
          `<span class="quota-status ${status.cls}">${escapeHtml(status.text)}</span>` +
        "</div>" +
        `<div class="quota-bar ${status.cls === "bad" ? "bad" : status.cls === "warn" ? "warn" : ""}" role="img" aria-label="剩余额度 ${remaining === null ? "未知" : escapeHtml(String(Math.round(remaining))) + "%"}"><i style="width:${width.toFixed(1)}%"></i></div>` +
        `<div class="quota-meta">${meta.join("")}</div>` +
        (options.errorText ? `<div class="quota-error">${escapeHtml(options.errorText)}</div>` : "") +
        (options.actionHtml ? `<div class="quota-actions">${options.actionHtml}</div>` : "") +
      "</article>"
    );
  }

  function formatQuotaUpdated(raw) {
    const ms = R.parseIsoMs(raw);
    return ms ? R.formatTime(ms) : "";
  }

  function renderQuotaView() {
    if (!state.snap || !el.cursorQuotaGrid) return;
    // Cursor
    const cursorAccounts = state.accounts;
    const remainingValues = cursorAccounts
      .map((acc) => acc.last_remaining)
      .filter((v) => v !== null && v !== undefined && Number.isFinite(Number(v)))
      .map((v) => Number(v));
    const avg = remainingValues.length ? remainingValues.reduce((a, b) => a + b, 0) / remainingValues.length : null;
    const lowestAcc = cursorAccounts
      .filter((acc) => acc.last_remaining !== null && acc.last_remaining !== undefined && Number.isFinite(Number(acc.last_remaining)))
      .sort((a, b) => Number(a.last_remaining) - Number(b.last_remaining))[0];
    const activeAcc = cursorAccounts.find((acc) => acc.id === state.activeAccountId) || cursorAccounts[0] || null;
    if (el.cursorQuotaHint) {
      el.cursorQuotaHint.textContent = cursorAccounts.length ? "余量来自桌面端最近一次刷新，进度条按剩余百分比显示" : "";
    }
    if (el.cursorQuotaSummary) {
      if (!cursorAccounts.length) {
        el.cursorQuotaSummary.innerHTML = "";
      } else {
        el.cursorQuotaSummary.innerHTML =
          `<span>账号 <b>${cursorAccounts.length}</b> 个</span>` +
          `<span>平均余量 <b>${avg === null ? "—" : `${avg.toFixed(1)}%`}</b></span>` +
          `<span>最低 <b>${lowestAcc ? `${escapeHtml(accountDisplayName(lowestAcc))} ${escapeHtml(`${Math.round(Number(lowestAcc.last_remaining))}%`)}` : "—"}</b></span>` +
          `<span>默认 <b>${activeAcc ? escapeHtml(accountDisplayName(activeAcc)) : "—"}</b></span>`;
      }
    }
    if (!cursorAccounts.length) {
      el.cursorQuotaGrid.innerHTML = '<div class="quota-empty">还没有 Gork Build 账号。</div>';
    } else {
      el.cursorQuotaGrid.innerHTML = cursorAccounts.map((acc) => {
        const start = quotaDatePart(acc.billing_cycle_start);
        const end = quotaDatePart(acc.billing_cycle_end);
        let period = "";
        if (start || end) period = `${start || "—"} → ${end || "—"}`;
        else if (acc.temp_start_at) period = `临时额度 · ${acc.temp_start_at}`;
        const daysLeft = quotaDaysLeft(acc.billing_cycle_end || acc.temp_start_at);
        const channelLabel = R.channelLabel(acc.channel);
        return quotaCardHtml(acc, {
          active: acc.id === state.activeAccountId,
          channelLabel,
          period,
          daysLeft,
          updatedText: formatQuotaUpdated(acc.usage_updated_at),
          errorText: acc.last_error || "",
          hasError: Boolean(String(acc.last_error || "").trim()),
          actionHtml: `<button type="button" class="btn small" data-quota-account="${escapeHtml(acc.id)}">查看该账号用量</button>`,
        });
      }).join("");
    }

    // 豆包
    const doubaoQuota = Array.isArray(state.snap.doubao_accounts) ? state.snap.doubao_accounts : [];
    if (!doubaoQuota.length) {
      el.doubaoQuotaHint.textContent = "";
      el.doubaoQuotaGrid.innerHTML = '<div class="quota-empty">云端快照暂未包含豆包额度信息；桌面端同步最近一次额度后会自动显示。</div>';
      if (el.doubaoQuotaNote) {
        el.doubaoQuotaNote.textContent = "当前已同步豆包使用明细，额度余量需要桌面端同步新字段。仍可在「豆包使用明细」页查看积分消耗与每日走势。";
        el.doubaoQuotaNote.classList.remove("hidden");
      }
      return;
    }
    el.doubaoQuotaHint.textContent = "余量来自桌面端最近一次刷新；消耗积分按使用明细累计";
    const monthRange = R.currentMonthRange(Date.now());
    const monthlyByAccount = state.dbMode
      ? (((state.queryMeta && state.queryMeta.doubao) || {}).monthly_by_account || [])
      : [];
    el.doubaoQuotaGrid.innerHTML = doubaoQuota.map((acc) => {
      let usageText = "";
      if (state.dbMode) {
        const stat = monthlyByAccount.find((row) => row && String(row.account_id) === String(acc.id));
        if (stat && Number(stat.count) > 0) {
          usageText = `本月 ${Number(stat.count).toLocaleString("en-US")} 次 · 消耗 ${R.formatPoints(Number(stat.points) || 0)} 积分`;
        }
      } else {
        const records = state.doubaoRecords.filter((rec) => {
          if (!rec || rec._accountId !== acc.id) return false;
          const ts = Number(rec.timestamp_ms);
          if (!Number.isFinite(ts)) return false;
          const day = R.eventDate(ts);
          return day >= monthRange.start && day <= monthRange.end;
        });
        if (records.length) {
          const points = records.reduce((sum, rec) => sum + (Number(rec.points) || 0), 0);
          usageText = `本月 ${records.length.toLocaleString("en-US")} 次 · 消耗 ${R.formatPoints(points)} 积分`;
        }
      }
      let quotaSourceText = "";
      if (acc.available_points !== null && acc.available_points !== undefined && acc.available_points !== "" && Number.isFinite(Number(acc.available_points))) {
        quotaSourceText = `可用额度 ${R.formatPoints(Number(acc.available_points))} 积分`;
      }
      return quotaCardHtml(acc, {
        active: false,
        usageText,
        updatedText: formatQuotaUpdated(acc.usage_updated_at),
        errorText: acc.last_error || "",
        hasError: Boolean(String(acc.last_error || "").trim()),
        quotaSourceText,
      });
    }).join("");
    if (el.doubaoQuotaNote) {
      el.doubaoQuotaNote.textContent = "豆包可用积分来自豆包「可用额度」真实数据，由桌面端刷新后同步；Token 估算口径见「豆包使用明细」页。";
      el.doubaoQuotaNote.classList.remove("hidden");
    }
  }

  function openQuotaAccount(accountId) {
    if (!state.accounts.some((acc) => acc.id === accountId)) return;
    state.filters.account = accountId;
    state.filters.scope = "mine";
    state.filters.rangePreset = "cycle";
    const range = accountQuotaCycleRange(state.accounts.find((acc) => acc && acc.id === accountId)) || R.currentMonthRange(Date.now());
    state.filters.startDate = range.start;
    state.filters.endDate = range.end;
    if (el.fAccount) el.fAccount.value = accountId;
    if (el.fScope) el.fScope.value = "mine";
    syncDateTrigger("cursor");
    rebuildModelOptions();
    persistQueryState();
    switchView("cursor");
  }

  function renderModels(report) {
    const showCloud = report.models.some((row) => row.headlessCount > 0);
    el.modelsHint.textContent =
      report.models.length > 6
        ? `点模型名可筛选明细 · 共 ${report.models.length} 个模型，列表可滚动`
        : "点模型名可筛选明细";
    el.modelsHead.innerHTML =
      "<tr><th>模型</th><th class=\"num\">Token</th><th class=\"num\">费用</th><th class=\"num\">实付</th><th class=\"num\">折扣</th><th class=\"num\">次数</th>" +
      (showCloud ? '<th class="num">云端</th>' : "") +
      "</tr>";
    if (!report.models.length) {
      el.modelsBody.innerHTML = `<tr><td colspan="${showCloud ? 7 : 6}" class="empty-row">当前筛选没有消耗</td></tr>`;
      return;
    }
    el.modelsBody.innerHTML = report.models
      .map((row) => {
        const active = state.filters.model === row.name ? " active" : "";
        const cells = [
          `<td><button type="button" class="model-link${active}" data-model="${escapeHtml(row.name)}">${escapeHtml(row.name)}</button></td>`,
          `<td class="num">${escapeHtml(R.formatTokenCount(row.tokens))}</td>`,
          `<td class="num">${row.cents > 0 ? escapeHtml(R.formatUsdCents(row.cents)) : "—"}</td>`,
          `<td class="num">${row.cny > 0 ? escapeHtml(R.formatCny(row.cny)) : "—"}</td>`,
          `<td class="num">${escapeHtml(R.formatDiscount(row.cny, row.cents, report.usdCnyRate, ""))}</td>`,
          `<td class="num">${row.count}</td>`,
        ];
        if (showCloud) cells.push(`<td class="num">${row.headlessCount > 0 ? row.headlessCount : "—"}</td>`);
        return `<tr>${cells.join("")}</tr>`;
      })
      .join("");
  }

  const DETAIL_COLUMNS = [
    { key: "date", label: "日期 (本地时间)", cls: "" },
    { key: "account", label: "账号", cls: "" },
    { key: "user", label: "用户", cls: "" },
    { key: "kind", label: "类型", cls: "" },
    { key: "model", label: "模型", cls: "" },
    { key: "tokens", label: "Token", cls: "num" },
    { key: "cost", label: "费用", cls: "num" },
    { key: "cny", label: "实付", cls: "num" },
    { key: "cloud", label: "云端", cls: "mid" },
  ];

  function renderDetails(report, events, hasUser) {
    const showAccount = state.accounts.length > 1;
    const columns = DETAIL_COLUMNS.filter((col) => {
      if (col.key === "account") return showAccount;
      if (col.key === "user") return hasUser;
      return true;
    });

    el.detailHead.innerHTML =
      "<tr>" +
      columns
        .map((col) => {
          const sorted = state.sort.key === col.key;
          const arrow = sorted ? `<span class="arrow">${state.sort.dir === "asc" ? "▲" : "▼"}</span>` : "";
          return `<th class="${col.cls}${sorted ? " sorted" : ""}" data-key="${col.key}"><button type="button" class="th-btn" title="点击排序">${escapeHtml(col.label)}${arrow}</button></th>`;
        })
        .join("") +
      "</tr>";

    el.detailCount.textContent = `共 ${report.eventCount.toLocaleString("en-US")} 条`;
    let detailHint = activeFilterCount() > 0 ? "已按条件筛选" : "点表头可排序";
    const hiddenZero = Number(report.hiddenZeroCount) || 0;
    if (hiddenZero > 0) detailHint += ` · 已隐藏 ${hiddenZero.toLocaleString("en-US")} 条零消耗记录`;
    el.detailHint.textContent = detailHint;
    el.exportBtn.disabled = events.length === 0;

    if (!events.length) {
      el.detailTable.classList.add("hidden");
      el.detailTable.classList.remove("loading");
      el.emptyState.classList.remove("hidden");
      const hasDataset = state.dbMode
        ? Boolean(state.queryMeta && state.queryMeta.cursor && Number(state.queryMeta.cursor.event_count) > 0)
        : state.allEvents.length > 0;
      el.emptyText.textContent = hasDataset
        ? "当前筛选没有匹配的明细"
        : "云端还没有用量明细，先在桌面端同步一次";
      if (el.detailPager) el.detailPager.classList.add("hidden");
      return;
    }
    el.detailTable.classList.remove("hidden", "loading");
    el.emptyState.classList.add("hidden");

    const rows = events.map((ev) => {
      const cells = [];
      cells.push(`<td class="date-cell">${escapeHtml(R.formatTime(ev.timestamp_ms))}</td>`);
      if (showAccount) cells.push(`<td>${escapeHtml(ev._accountLabel || "")}</td>`);
      if (hasUser) cells.push(`<td>${escapeHtml(ev.user_email || "")}</td>`);
      cells.push(`<td><span class="badge kind-${kindKey(ev.kind)}">${escapeHtml(R.kindLabel(ev.kind))}</span></td>`);
      cells.push(`<td class="model-cell" title="${escapeHtml(ev.model || "")}">${escapeHtml(ev.model || "—")}</td>`);
      cells.push(`<td class="num">${escapeHtml(R.formatTokenCount(ev.tokens))}</td>`);
      cells.push(`<td class="num cost-cell">${escapeHtml(R.formatDetailCost(ev))}</td>`);
      if (String(ev.kind || "").toLowerCase() === "free") {
        cells.push('<td class="num dim">—</td>');
      } else {
        cells.push(`<td class="num cny-cell">${escapeHtml(R.formatCny(ev.allocated_cny))}</td>`);
      }
      cells.push(`<td class="mid">${ev.is_headless ? "是" : '<span class="dim">否</span>'}</td>`);
      return `<tr>${cells.join("")}</tr>`;
    });
    el.detailBody.innerHTML = rows.join("");
  }

  /* ---------- 豆包使用明细 ---------- */

  function doubaoKind(value, model) {
    return R.normalizeDoubaoKind(value, model);
  }

  function doubaoKindLabel(kind) {
    switch (doubaoKind(kind)) {
      case "image": return "图片生成";
      case "video": return "视频生成";
      default: return "对话";
    }
  }

  function loadDoubaoData(snap) {
    state.doubaoAccounts = [];
    state.doubaoRecords = [];
    const seen = new Map();
    for (const row of (snap && snap.doubao_usage) || []) {
      if (!row || !row.account_id) continue;
      const aid = String(row.account_id);
      const label = String(row.label || aid);
      if (!seen.has(aid)) seen.set(aid, label);
      for (const raw of row.records || []) {
        if (!raw || !raw.id) continue;
        const ts = Number(raw.timestamp_ms) || 0;
        if (ts <= 0) continue;
        const cost = R.doubaoCost(raw);
        const modelName = String(raw.model || "");
        const kind = doubaoKind(raw.kind, raw.model);
        state.doubaoRecords.push({
          id: String(raw.id),
          timestamp_ms: ts,
          model: modelName,
          title: String(raw.title || ""),
          kind,
          source_code: String(raw.source_code || ""),
          source_name: String(raw.source_name || ""),
          cost_text: String(raw.cost_text || ""),
          original_cost_text: String(raw.original_cost_text || ""),
          discount_text: String(raw.discount_text || ""),
          category: Number(raw.category) || 0,
          points: cost.consumed,
          list_points: cost.list,
          estimated_tokens: kind === "chat" ? R.estimateDoubaoChatTokens(cost.list, modelName) : 0,
          saved_points: cost.saved,
          is_free: cost.free,
          _accountId: aid,
          _accountLabel: label,
        });
      }
    }
    state.doubaoAccounts = Array.from(seen.entries())
      .map(([id, label]) => ({ id, label }))
      .sort((a, b) => a.label.localeCompare(b.label, "zh-CN"));
  }

  function resetDoubaoFiltersToUi() {
    state.doubaoFilters = defaultDoubaoFilters();
    state.doubaoSearch = "";
    state.doubaoSort = { key: "date", dir: "desc" };
    if (el.dAccount) el.dAccount.value = state.doubaoFilters.account;
    if (el.dType) el.dType.value = state.doubaoFilters.type;
    if (el.dSearch) el.dSearch.value = state.doubaoSearch;
    syncDateTrigger("doubao");
    rebuildDoubaoModelOptions();
    persistQueryState();
  }

  function doubaoScopeRecords() {
    if (state.doubaoFilters.account === "all") return state.doubaoRecords;
    return state.doubaoRecords.filter((rec) => rec._accountId === state.doubaoFilters.account);
  }

  function rebuildDoubaoModelOptions() {
    if (state.dbMode) {
      const dmeta = (state.queryMeta && state.queryMeta.doubao) || {};
      const opts = dmeta.model_options || {};
      const names = state.doubaoFilters.account === "all"
        ? (Array.isArray(opts.all) ? opts.all : [])
        : (opts.by_account && Array.isArray(opts.by_account[state.doubaoFilters.account]) ? opts.by_account[state.doubaoFilters.account] : []);
      state.doubaoModelNames = names.slice();
      if (!el.dModel) return;
      el.dModel.innerHTML =
        '<option value="">全部模型</option>' +
        state.doubaoModelNames.map((name) => `<option value="${escapeHtml(name)}">${escapeHtml(name)}</option>`).join("");
      if (state.doubaoFilters.model && !state.doubaoModelNames.includes(state.doubaoFilters.model)) {
        state.doubaoFilters.model = "";
      }
      el.dModel.value = state.doubaoFilters.model;
      return;
    }
    const counts = new Map();
    for (const rec of doubaoScopeRecords()) {
      const name = rec.model.trim();
      if (!name) continue;
      counts.set(name, (counts.get(name) || 0) + 1);
    }
    state.doubaoModelNames = Array.from(counts.entries())
      .sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]))
      .map((pair) => pair[0]);
    if (!el.dModel) return;
    el.dModel.innerHTML =
      '<option value="">全部模型</option>' +
      state.doubaoModelNames.map((name) => `<option value="${escapeHtml(name)}">${escapeHtml(name)}</option>`).join("");
    if (state.doubaoFilters.model && !state.doubaoModelNames.includes(state.doubaoFilters.model)) {
      state.doubaoFilters.model = "";
    }
    el.dModel.value = state.doubaoFilters.model;
  }

  function rebuildDoubaoAccountOptions() {
    if (!el.dAccount) return;
    const current = state.doubaoFilters.account;
    el.dAccount.innerHTML =
      '<option value="all">全部账号</option>' +
      state.doubaoAccounts.map((acc) => `<option value="${escapeHtml(acc.id)}">${escapeHtml(acc.label)}</option>`).join("");
    if (current !== "all" && !state.doubaoAccounts.some((acc) => acc.id === current)) {
      state.doubaoFilters.account = "all";
    }
    el.dAccount.value = state.doubaoFilters.account;
    el.doubaoFieldAccount.classList.toggle("hidden", state.doubaoAccounts.length < 2);
  }

  function activeDoubaoFilterCount() {
    let n = 0;
    const f = state.doubaoFilters;
    if (!isCurrentMonthRange(f.startDate, f.endDate)) n++;
    if (f.account !== "all") n++;
    if (f.type) n++;
    if (f.model) n++;
    if (state.doubaoSearch) n++;
    return n;
  }

  function buildDoubaoList() {
    const f = state.doubaoFilters;
    const range = R.normalizeRange(f.startDate, f.endDate);
    const startMs = R.dateStartMs(range.start);
    const endStartMs = R.dateStartMs(range.end);
    const endExclusiveMs = endStartMs === null ? null : endStartMs + R.MS_DAY;
    const search = state.doubaoSearch.trim().toLowerCase();
    const selected = state.doubaoRecords.filter((rec) => {
      if (f.account !== "all" && rec._accountId !== f.account) return false;
      if (f.type && rec.kind !== f.type) return false;
      if (f.model && rec.model !== f.model) return false;
      if (startMs !== null && rec.timestamp_ms < startMs) return false;
      if (endExclusiveMs !== null && rec.timestamp_ms >= endExclusiveMs) return false;
      if (search) {
        const hay = [
          rec.title, rec.model, rec.source_name, rec.source_code,
          rec.cost_text, rec.original_cost_text, rec.discount_text, rec._accountLabel,
        ].join(" ").toLowerCase();
        if (!hay.includes(search)) return false;
      }
      return true;
    });
    const key = state.doubaoSort.key;
    const dir = state.doubaoSort.dir === "asc" ? 1 : -1;
    const valueOf = (rec) => {
      switch (key) {
        case "date": return rec.timestamp_ms;
        case "account": return rec._accountLabel;
        case "type": return doubaoKindLabel(rec.kind);
        case "model": return rec.model;
        case "title": return rec.title;
        case "source": return rec.source_name || rec.source_code || "";
        case "cost": return Number(rec.points) || 0;
        case "tokens": return doubaoRecordEstimatedTokens(rec);
        default: return rec.timestamp_ms;
      }
    };
    return selected.sort((a, b) => {
      const av = valueOf(a);
      const bv = valueOf(b);
      const cmp = typeof av === "string"
        ? String(av).localeCompare(String(bv), "zh-CN")
        : (Number(av) || 0) - (Number(bv) || 0);
      if (cmp !== 0) return cmp * dir;
      return b.timestamp_ms - a.timestamp_ms;
    });
  }

  function doubaoTokenEstimateNote(est) {
    const e = est || R.DOUBAO_TOKEN_ESTIMATE;
    const baseRate = Math.round(Number(e.baseTokensPerPoint) || 4000).toLocaleString("en-US");
    const coeff = Number(e.baselineCoefficient) || 2.5;
    return `≈ Token 为按模型额度消耗倍率反推的参考估算，不是真实 Token 用量：1x 基准 = ${baseRate} Token/积分（对应 ${coeff} AFP/万 Token），各模型按菜单倍率折算（如 DeepSeek V4.1 Flash 0.01x ≈ 400,000 Token/积分、Kimi K3.1 Pro 高速 1.44x ≈ 2,778 Token/积分）；仅对话计入，取优惠前原价积分（含免费/折扣抵扣），图片、视频及未匹配倍率的模型不计入。`;
  }

  /* 豆包额度账号范围：筛选了单个账号就只看它；全部账号时优先跟使用明细里的账号对齐 */
  function doubaoQuotaScopeAccounts() {
    const quotaAccounts = state.snap && Array.isArray(state.snap.doubao_accounts)
      ? state.snap.doubao_accounts.filter((acc) => acc && acc.id)
      : [];
    const selected = state.doubaoFilters && state.doubaoFilters.account;
    if (selected && selected !== "all") {
      return quotaAccounts.filter((acc) => String(acc.id) === String(selected));
    }
    const usageIds = new Set((state.doubaoAccounts || []).map((acc) => String(acc.id)));
    const linked = quotaAccounts.filter((acc) => usageIds.has(String(acc.id)));
    return linked.length ? linked : quotaAccounts;
  }

  /* 豆包剩余积分：直接展示桌面端从豆包「可用额度」同步的真实可用积分（available_points），不做估算 */
  function doubaoRemainingSummary() {
    const scope = doubaoQuotaScopeAccounts();
    let points = 0;
    let counted = 0;
    let errorCount = 0;
    const details = [];
    for (const acc of scope) {
      const hasError = Boolean(String(acc.last_error || "").trim());
      if (hasError) errorCount += 1;
      const raw = acc.available_points;
      const val = raw === null || raw === undefined || raw === "" ? NaN : Number(raw);
      if (!Number.isFinite(val) || val < 0) continue;
      points += val;
      counted += 1;
      const ms = R.parseIsoMs(acc.usage_updated_at) || 0;
      details.push({ label: String(acc.label || ""), points: val, hasError, ms });
    }
    return { scopeCount: scope.length, counted, errorCount, points: Math.round(points * 100) / 100, details };
  }

  function doubaoRemainingKpiCell() {
    const summary = doubaoRemainingSummary();
    const sourceTip = "来自豆包「可用额度」接口的真实可用积分，不做估算";
    if (!summary.counted) {
      let sub = "暂未同步豆包额度";
      if (summary.errorCount > 0) sub = "额度刷新异常，请在桌面端重新登录豆包";
      else if (summary.scopeCount > 0) sub = "请在桌面端更新并刷新豆包额度";
      return ["剩余积分", "—", sub, sourceTip, { target: "doubao-quota-details", hint: "查看明细", dialog: true }];
    }
    const parts = [];
    if (summary.counted > 1) parts.push(`${summary.counted} 个账号合计`);
    parts.push("豆包可用额度");
    if (summary.errorCount > 0) parts.push(`${summary.errorCount} 个账号刷新异常`);
    const missing = summary.scopeCount - summary.counted - summary.errorCount;
    if (missing > 0) parts.push(`${missing} 个账号未同步`);
    const detailLines = summary.details.map((item) => {
      const name = item.label ? `${item.label} ` : "";
      const time = item.ms ? `，${R.formatTime(item.ms)} 更新` : "";
      return `${name}可用 ${R.formatPoints(item.points)} 积分${time}${item.hasError ? "（额度刷新异常）" : ""}`;
    });
    detailLines.push(sourceTip);
    return ["剩余积分", R.formatPoints(summary.points), parts.join(" · "), detailLines.join("；"), { target: "doubao-quota-details", hint: "查看明细", dialog: true }];
  }

  function doubaoQuotaCategoryLabel(category) {
    switch (Number(category)) {
      case 1: return "会员额度";
      case 2: return "创作额度";
      case 3: return "活动赠送";
      case 4: return "套餐额度";
      case 5: return "附加额度";
      default: return "其他额度";
    }
  }

  function doubaoQuotaCategoryKey(category) {
    switch (Number(category)) {
      case 1: return "membership";
      case 2: return "creation";
      case 3: return "gift";
      default: return "other";
    }
  }

  function doubaoQuotaRowsOf(acc) {
    const raw = acc && Array.isArray(acc.quota_details) ? acc.quota_details : [];
    const rows = [];
    for (const row of raw) {
      if (!row || typeof row !== "object") continue;
      const name = String(row.name || "").trim();
      if (!name) continue;
      const num = (key) => {
        const value = row[key];
        if (value === null || value === undefined || value === "") return null;
        const n = Number(value);
        return Number.isFinite(n) && n >= 0 ? n : null;
      };
      const total = num("total");
      const used = num("used");
      let remaining = num("remaining");
      if (remaining === null && total !== null && used !== null) remaining = Math.max(0, total - used);
      let percent = num("used_percent");
      if (percent === null && total !== null && total > 0 && used !== null) percent = Math.max(0, Math.min(100, used / total * 100));
      if (percent !== null) percent = Math.max(0, Math.min(100, percent));
      let endMs = Number(row.end_time);
      if (!Number.isFinite(endMs) || endMs <= 0) endMs = 0;
      else if (endMs < 1e12) endMs *= 1000;
      rows.push({
        category: Number(row.category) || 0,
        group: String(row.group || "").trim(),
        name,
        total,
        used,
        remaining,
        percent,
        endMs,
        timeType: Number(row.time_type) || 0,
      });
    }
    return rows;
  }

  function doubaoQuotaTimeText(row) {
    if (!row.endMs) return "";
    const when = R.formatTime(row.endMs);
    if (!when) return "";
    if (row.timeType === 2) return `${when} 到期`;
    if (row.timeType === 1) return `${when} 重置`;
    return `有效至 ${when}`;
  }

  const QUOTA_DETAIL_PREVIEW_LIMIT = 6;

  function renderDoubaoQuotaDetails() {
    if (!el.doubaoQuotaDetailsBody) return;
    const accounts = doubaoQuotaScopeAccounts();
    const sections = [];
    let totalItems = 0;
    let exhaustedTotal = 0;
    let availableTotal = 0;
    let countedPoints = 0;
    for (const acc of accounts) {
      const rows = doubaoQuotaRowsOf(acc);
      totalItems += rows.length;
      exhaustedTotal += rows.filter((row) => row.remaining !== null && row.remaining <= 0).length;
      const points = Number(acc.available_points);
      const hasPoints = Number.isFinite(points) && points >= 0;
      if (hasPoints) {
        availableTotal += points;
        countedPoints += 1;
      }
      if (!rows.length) continue;
      const accountKey = String(acc.id || "doubao");
      const expanded = Boolean(state.quotaDetailsExpanded[accountKey]);
      const visibleRows = expanded ? rows : rows.slice(0, QUOTA_DETAIL_PREVIEW_LIMIT);
      const hiddenCount = rows.length - visibleRows.length;
      const label = String(acc.label || "豆包账号");
      const updatedMs = R.parseIsoMs(acc.usage_updated_at) || 0;
      const headMeta = [];
      if (hasPoints) headMeta.push(`可用 ${R.formatPoints(points)} 积分`);
      if (updatedMs) headMeta.push(`${R.formatTime(updatedMs)} 更新`);
      headMeta.push(`${rows.length} 笔来源`);
      const rowsHtml = visibleRows.map((row) => {
        const badge = row.group || doubaoQuotaCategoryLabel(row.category);
        const catKey = doubaoQuotaCategoryKey(row.category);
        const exhausted = row.remaining !== null && row.remaining <= 0;
        const remain = row.remaining !== null ? `剩余 ${R.formatPoints(row.remaining)} 积分` : "剩余 —";
        const meta = [];
        if (row.used !== null && row.total !== null) meta.push(`已用 ${R.formatPoints(row.used)} / ${R.formatPoints(row.total)}`);
        else if (row.total !== null) meta.push(`总量 ${R.formatPoints(row.total)}`);
        if (row.percent !== null) meta.push(`${row.percent.toFixed(row.percent % 1 ? 1 : 0)}% 已用`);
        const timeText = doubaoQuotaTimeText(row);
        if (timeText) meta.push(timeText);
        const bar = row.percent !== null
          ? `<div class="quota-detail-bar" aria-hidden="true"><i style="width:${row.percent}%"></i></div>`
          : "";
        return (
          `<div class="quota-detail-row${exhausted ? " is-empty" : ""}">` +
            `<div class="quota-detail-top">` +
              `<div class="quota-detail-name-wrap">` +
                `<span class="quota-detail-cat cat-${catKey}">${escapeHtml(badge)}</span>` +
                `<span class="quota-detail-name" title="${escapeHtml(row.name)}">${escapeHtml(row.name)}</span>` +
              `</div>` +
              `<div class="quota-detail-remain">${escapeHtml(remain)}</div>` +
            `</div>` +
            `<div class="quota-detail-meta">${meta.map((t) => `<span>${escapeHtml(t)}</span>`).join("")}</div>` +
            bar +
          `</div>`
        );
      }).join("");
      const toggleHtml = rows.length > QUOTA_DETAIL_PREVIEW_LIMIT
        ? `<button type="button" class="quota-detail-toggle" data-quota-toggle="${escapeHtml(accountKey)}" aria-expanded="${expanded ? "true" : "false"}">` +
            `${expanded ? "收起明细" : `展开全部 ${rows.length} 笔`}${!expanded && hiddenCount > 0 ? `（还有 ${hiddenCount} 笔）` : ""}` +
          `</button>`
        : "";
      sections.push(
        `<div class="quota-detail-account">` +
          `<div class="quota-detail-account-head">` +
            `<span class="quota-detail-account-name">${escapeHtml(label)}</span>` +
            `<span class="quota-detail-account-meta">${escapeHtml(headMeta.join(" · "))}</span>` +
          `</div>` +
          `<div class="quota-detail-list">${rowsHtml}</div>` +
          toggleHtml +
        `</div>`
      );
    }
    if (!totalItems) {
      el.doubaoQuotaDetailsBody.innerHTML =
        '<div class="quota-detail-empty">' +
          '<strong>暂无积分获取明细</strong>' +
          '<span>在桌面端更新到最新版并刷新一次豆包额度后，这里会显示每笔积分的来源、总量、已用与到期时间。</span>' +
        '</div>';
      if (el.doubaoQuotaDetailsSummary) el.doubaoQuotaDetailsSummary.textContent = "";
      return;
    }
    el.doubaoQuotaDetailsBody.innerHTML = sections.join("");
    if (el.doubaoQuotaDetailsSummary) {
      const parts = [`共 ${totalItems} 笔积分来源`];
      if (exhaustedTotal > 0) parts.push(`其中 ${exhaustedTotal} 笔已用完`);
      if (countedPoints > 0) parts.push(`可用合计 ${R.formatPoints(availableTotal)} 积分`);
      el.doubaoQuotaDetailsSummary.textContent = parts.join(" · ");
    }
  }

  function openDoubaoQuotaDetails() {
    if (!el.doubaoQuotaDetails) return;
    state.quotaDetailsExpanded = {};
    renderDoubaoQuotaDetails();
    state.quotaDetailsOpen = true;
    el.doubaoQuotaDetails.classList.remove("hidden");
    if (el.doubaoQuotaDetailsClose) el.doubaoQuotaDetailsClose.focus();
  }

  function closeDoubaoQuotaDetails() {
    state.quotaDetailsOpen = false;
    if (el.doubaoQuotaDetails) el.doubaoQuotaDetails.classList.add("hidden");
  }

  function doubaoRecordListPoints(rec) {
    if (rec && rec.list_points !== undefined && rec.list_points !== null && Number.isFinite(Number(rec.list_points))) {
      return Number(rec.list_points) || 0;
    }
    return (Number(rec && rec.points) || 0) + (Number(rec && rec.saved_points) || 0);
  }

  function doubaoRecordEstimatedTokens(rec) {
    if (rec && rec.estimated_tokens !== undefined && rec.estimated_tokens !== null && Number.isFinite(Number(rec.estimated_tokens))) {
      return Number(rec.estimated_tokens) || 0;
    }
    if (doubaoKind(rec && rec.kind) !== "chat") return 0;
    return R.estimateDoubaoChatTokens(doubaoRecordListPoints(rec), rec && rec.model);
  }

  function renderDoubaoModels(report) {
    if (!el.doubaoModelsHead || !el.doubaoModelsBody) return;
    if (el.doubaoModelsHint) {
      el.doubaoModelsHint.textContent = report.models.length > 6
        ? `点模型名可筛选明细 · 共 ${report.models.length} 个模型，列表可滚动`
        : "点模型名可筛选明细";
    }
    el.doubaoModelsHead.innerHTML =
      '<tr><th>模型</th><th class="num">消耗积分</th><th class="num" title="仅对话模型按额度消耗倍率反推：1x=4,000 Token/积分（2.5 AFP/万 Token），各模型再按菜单倍率折算">≈ Token（估）</th><th class="num">次数</th><th class="num">免费次数</th><th class="num">节省积分</th><th class="num">占比</th></tr>';
    if (!report.models.length) {
      el.doubaoModelsBody.innerHTML = '<tr><td colspan="7" class="empty-row">当前筛选没有豆包消耗</td></tr>';
      return;
    }
    el.doubaoModelsBody.innerHTML = report.models.map((row) => {
      const active = state.doubaoFilters.model === row.name ? " active" : "";
      const share = Math.max(0, Math.min(100, (Number(row.share) || 0) * 100));
      const rateTip = Number(row.tokensPerPoint) > 0
        ? `按 ${row.multiplier}x 倍率估算（${Math.round(Number(row.tokensPerPoint)).toLocaleString("en-US")} Token/积分，优惠前原价积分）`
        : "未匹配到模型额度倍率，不参与 Token 估算";
      return (
        "<tr>" +
        `<td><button type="button" class="model-link${active}" data-model="${escapeHtml(row.name)}">${escapeHtml(row.name)}</button></td>` +
        `<td class="num">${row.points > 0 ? escapeHtml(R.formatPoints(row.points)) : "—"}</td>` +
        `<td class="num" title="${row.estimatedTokens > 0 ? rateTip : "图片/视频、零原价积分或未匹配倍率的模型不参与 Token 估算"}">${row.estimatedTokens > 0 ? escapeHtml(R.formatTokenCount(row.estimatedTokens)) : "—"}</td>` +
        `<td class="num">${row.count}</td>` +
        `<td class="num">${row.freeCount > 0 ? row.freeCount : "—"}</td>` +
        `<td class="num">${row.savedPoints > 0 ? escapeHtml(R.formatPoints(row.savedPoints)) : "—"}</td>` +
        '<td class="num"><div class="share-cell">' +
          `<span class="share-num">${share > 0 ? share.toFixed(1) + "%" : "—"}</span>` +
          `<span class="share-bar" aria-hidden="true"><i style="width:${share.toFixed(1)}%"></i></span>` +
        "</div></td>" +
        "</tr>"
      );
    }).join("");
  }

  function doubaoQueryKey() {
    const f = state.doubaoFilters;
    return JSON.stringify([
      f.account, f.startDate, f.endDate, f.type, f.model,
      state.doubaoSearch, state.doubaoSort.key, state.doubaoSort.dir,
    ]);
  }

  function doubaoQueryParams(page, pageSize) {
    const f = state.doubaoFilters;
    const params = new URLSearchParams();
    params.set("account_id", f.account || "all");
    if (f.type) params.set("type", f.type);
    if (f.model) params.set("model", f.model);
    if (state.doubaoSearch) params.set("search", state.doubaoSearch);
    if (f.startDate) params.set("start", f.startDate);
    if (f.endDate) params.set("end", f.endDate);
    params.set("sort", state.doubaoSort.key || "date");
    params.set("dir", state.doubaoSort.dir === "asc" ? "asc" : "desc");
    params.set("page", String(page || 1));
    params.set("page_size", String(pageSize === undefined ? state.doubaoPageSize : pageSize));
    return params;
  }

  function requestDoubaoQuery(page) {
    if (!state.dbMode) return;
    const seq = ++state.doubaoSeq;
    if (state.doubaoAbort) {
      try { state.doubaoAbort.abort(); } catch (_) { /* ignore */ }
      state.doubaoAbort = null;
    }
    const controller = typeof AbortController !== "undefined" ? new AbortController() : null;
    state.doubaoAbort = controller;
    const targetPage = page || state.doubaoPage || 1;
    const opts = { headers: { Accept: "application/json" } };
    if (controller && controller.signal) opts.signal = controller.signal;
    if (!state.doubaoResult) {
      el.doubaoHint.textContent = "加载中…";
      el.doubaoCount.textContent = "…";
      if (el.doubaoPager) el.doubaoPager.classList.add("hidden");
    } else {
      el.doubaoHint.textContent = "加载中…";
    }
    api("/api/query/doubao?" + doubaoQueryParams(targetPage).toString(), opts)
      .then((data) => {
        if (seq !== state.doubaoSeq) return;
        state.doubaoAbort = null;
        state.doubaoResult = data;
        state.doubaoPage = Number(data.page) || 1;
        paintDoubaoQuery(data);
      })
      .catch((err) => {
        if (err && err.name === "AbortError") return;
        if (seq !== state.doubaoSeq) return;
        state.doubaoAbort = null;
        if (err && err.status === 401) {
          state.snap = null;
          showLogin();
          showLoginError("登录已过期，请重新登录");
          return;
        }
        if (!state.doubaoResult) {
          el.doubaoTable.classList.add("hidden");
          el.doubaoEmpty.classList.remove("hidden");
          el.doubaoEmptyText.textContent = (err && err.message) || "豆包明细加载失败，请稍后重试";
          el.doubaoHint.textContent = "加载失败";
          el.doubaoCount.textContent = "";
          el.doubaoExportBtn.disabled = true;
          if (el.doubaoPager) el.doubaoPager.classList.add("hidden");
        } else {
          el.doubaoHint.textContent = (err && err.message) || "加载失败";
          toast((err && err.message) || "豆包明细加载失败");
        }
      });
  }

  function renderDoubaoPager(data) {
    if (!el.doubaoPager) return;
    const total = Number(data.total) || 0;
    const totalPages = Math.max(1, Number(data.total_pages) || 1);
    const page = Number(data.page) || 1;
    const pageSize = Number(data.page_size) || 0;
    if (!total || pageSize <= 0 || totalPages <= 1) {
      el.doubaoPager.classList.add("hidden");
      return;
    }
    el.doubaoPager.classList.remove("hidden");
    if (el.doubaoPageInfo) el.doubaoPageInfo.textContent = `第 ${page} / ${totalPages} 页 · 每页 ${pageSize} 条`;
    if (el.doubaoPrev) el.doubaoPrev.disabled = page <= 1;
    if (el.doubaoNext) el.doubaoNext.disabled = page >= totalPages;
    if (el.doubaoPageSize) el.doubaoPageSize.value = String([50, 100, 200].includes(pageSize) ? pageSize : 50);
  }

  function paintDoubaoQuery(data) {
    if (!data || !el.doubaoKpi) return;
    const report = data.report || {};
    const records = Array.isArray(data.records) ? data.records : [];
    const dmeta = (state.queryMeta && state.queryMeta.doubao) || {};
    const total = Number(data.total) || 0;
    state.doubaoCurrent = { records, report, db: true, total, page: Number(data.page) || 1, pageSize: Number(data.page_size) || 0, totalPages: Number(data.total_pages) || 1 };
    const counts = report.counts || { image: 0, video: 0, chat: 0 };
    const paidCount = Math.max(0, (Number(report.eventCount) || 0) - (Number(report.freeCount) || 0));

    const est = report.tokenEstimate || R.DOUBAO_TOKEN_ESTIMATE;
    const cells = [
      ["消耗积分", R.formatPoints(report.totalPoints), `${paidCount} 次计费`],
      doubaoRemainingKpiCell(),
      ["≈ Token 用量（估）", R.formatTokenCount(report.estimatedTokens), "仅对话 · 按模型倍率估算"],
      ["节省积分", R.formatPoints(report.savedPoints), `免费 ${Number(report.freeCount) || 0} 次`],
      ["对话", Number(counts.chat || 0).toLocaleString("en-US"), ""],
      ["图片生成", Number(counts.image || 0).toLocaleString("en-US"), ""],
      ["视频生成", Number(counts.video || 0).toLocaleString("en-US"), ""],
    ];
    renderKpiCells(el.doubaoKpi, cells);
    if (el.doubaoEstimateNote) {
      el.doubaoEstimateNote.textContent = doubaoTokenEstimateNote(est);
    }
    const metaParts = [];
    metaParts.push(`模型 ${Number(report.modelsCount) || 0} 个`);
    metaParts.push(`使用记录 ${Number(report.eventCount || 0).toLocaleString("en-US")} 条`);
    if (Array.isArray(report.sources) && report.sources.length) metaParts.push(report.sources.map((row) => `${row.name} ${row.count}`).join(" · "));
    if (report.latestMs) metaParts.push(`最近记录 ${R.formatTime(report.latestMs)}`);
    if (dmeta.record_count) metaParts.push(`云端明细 ${Number(dmeta.record_count).toLocaleString("en-US")} 条（最多保留约 120 天）`);
    el.doubaoMeta.innerHTML = metaParts.map((text) => `<span>${escapeHtml(text)}</span>`).join("");

    const dc = data.usage_charts && data.usage_charts.daily;
    state.doubaoUsageChartRaw = dc && Array.isArray(dc.buckets) ? dc : null;
    renderDoubaoTrend();
    renderDoubaoModels(report);

    const showAccount = state.doubaoAccounts.length > 1;
    const columns = [
      { key: "date", label: "时间 (本地时间)", cls: "" },
      showAccount ? { key: "account", label: "账号", cls: "" } : null,
      { key: "type", label: "类型", cls: "" },
      { key: "model", label: "模型", cls: "" },
      { key: "title", label: "内容", cls: "" },
      { key: "source", label: "额度来源", cls: "" },
      { key: "tokens", label: "≈ Token（估）", cls: "num" },
      { key: "cost", label: "消耗积分", cls: "num" },
    ].filter(Boolean);
    el.doubaoHead.innerHTML =
      "<tr>" +
      columns
        .map((col) => {
          const sorted = state.doubaoSort.key === col.key;
          const arrow = sorted ? `<span class="arrow">${state.doubaoSort.dir === "asc" ? "▲" : "▼"}</span>` : "";
          return `<th class="${col.cls}${sorted ? " sorted" : ""}" data-key="${col.key}"><button type="button" class="th-btn" title="点击排序">${escapeHtml(col.label)}${arrow}</button></th>`;
        })
        .join("") +
      "</tr>";
    const filterCount = activeDoubaoFilterCount();
    el.doubaoCount.textContent = `共 ${total.toLocaleString("en-US")} 条`;
    el.doubaoHint.textContent = filterCount > 0 ? "已按条件筛选 · 点表头可排序" : "点表头可排序";
    el.doubaoExportBtn.disabled = total === 0;

    if (!records.length) {
      el.doubaoTable.classList.add("hidden");
      el.doubaoEmpty.classList.remove("hidden");
      el.doubaoEmptyText.textContent = dmeta.record_count
        ? "当前筛选没有匹配的豆包明细"
        : "云端还没有豆包使用明细，先在桌面端刷新一次并同步";
      if (el.doubaoPager) el.doubaoPager.classList.add("hidden");
      renderBanner();
      return;
    }
    el.doubaoTable.classList.remove("hidden");
    el.doubaoEmpty.classList.add("hidden");
    el.doubaoBody.innerHTML = records.map((rec) => {
      const cells = [];
      cells.push(`<td class="date-cell">${escapeHtml(R.formatTime(rec.timestamp_ms))}</td>`);
      if (showAccount) cells.push(`<td>${escapeHtml(rec._accountLabel)}</td>`);
      const kind = doubaoKind(rec.kind);
      cells.push(`<td><span class="badge d-kind-${kind}">${escapeHtml(doubaoKindLabel(kind))}</span></td>`);
      cells.push(`<td class="model-cell" title="${escapeHtml(rec.model)}">${escapeHtml(rec.model || "—")}</td>`);
      const title = rec.title || "—";
      cells.push(`<td class="doubao-title-cell" title="${escapeHtml(title)}">${escapeHtml(title)}</td>`);
      const sourceText = [rec.source_name, rec.discount_text].filter(Boolean).join(" · ") || rec.source_code || "—";
      cells.push(`<td class="doubao-source-cell" title="${escapeHtml(sourceText)}">${escapeHtml(sourceText)}</td>`);
      let costHtml;
      if (Number(rec.points) > 0) costHtml = `<span>${escapeHtml(R.formatPoints(rec.points))}</span>`;
      else if (rec.is_free) costHtml = "<span>免费</span>";
      else costHtml = `<span>${escapeHtml(rec.cost_text || "—")}</span>`;
      if (Number(rec.saved_points) > 0) {
        const original = Number(rec.points) + Number(rec.saved_points);
        costHtml += `<span class="doubao-cell-sub">原价 ${escapeHtml(R.formatPoints(original))} 积分</span>`;
      }
      const estimated = doubaoRecordEstimatedTokens(rec);
      const tokenTitle = estimated > 0
        ? `按模型倍率估算（原价 ${R.formatPoints(doubaoRecordListPoints(rec))} 积分，约 ${estimated.toLocaleString("en-US")} Token）`
        : (kind !== "chat" ? "图片/视频生成不参与 Token 估算" : "未匹配到模型倍率或不参与 Token 估算");
      cells.push(`<td class="num doubao-token-cell" title="${escapeHtml(tokenTitle)}">${estimated > 0 ? escapeHtml(R.formatTokenCount(estimated)) : "—"}</td>`);
      cells.push(`<td class="num doubao-cost-cell">${costHtml}</td>`);
      return `<tr>${cells.join("")}</tr>`;
    }).join("");
    renderDoubaoPager(data);
    renderBanner();
  }

  function renderDoubao() {
    if (!state.snap || !el.doubaoKpi) return;
    if (state.quotaDetailsOpen) renderDoubaoQuotaDetails();
    if (state.dbMode) {
      const filterCount = activeDoubaoFilterCount();
      el.doubaoFilterBadge.textContent = filterCount ? `已筛选 ${filterCount} 项` : "当前月";
      el.doubaoFilterBadge.classList.toggle("active", filterCount > 0);
      renderDoubaoFilterChips();
      const key = doubaoQueryKey();
      if (key !== state.doubaoQueryKey) {
        state.doubaoQueryKey = key;
        state.doubaoPage = 1;
        state.doubaoResult = null;
      }
      const cached = state.doubaoResult;
      if (cached && Number(cached.page) === state.doubaoPage) paintDoubaoQuery(cached);
      else requestDoubaoQuery(state.doubaoPage);
      renderBanner();
      return;
    }
    if (el.doubaoTabCount) {
      el.doubaoTabCount.textContent = state.doubaoRecords.length
        ? state.doubaoRecords.length.toLocaleString("en-US")
        : "";
    }
    const filterCount = activeDoubaoFilterCount();
    el.doubaoFilterBadge.textContent = filterCount ? `已筛选 ${filterCount} 项` : "当前月";
    el.doubaoFilterBadge.classList.toggle("active", filterCount > 0);
    renderDoubaoFilterChips();
    const records = buildDoubaoList();
    const report = R.buildDoubaoReport(records);
    state.doubaoCurrent = { records, report };
    const counts = report.counts;
    const paidCount = records.filter((rec) => Number(rec.points) > 0).length;

    const est = report.tokenEstimate || R.DOUBAO_TOKEN_ESTIMATE;
    const cells = [
      ["消耗积分", R.formatPoints(report.totalPoints), `${paidCount} 次计费`],
      doubaoRemainingKpiCell(),
      ["≈ Token 用量（估）", R.formatTokenCount(report.estimatedTokens), "仅对话 · 按模型倍率估算"],
      ["节省积分", R.formatPoints(report.savedPoints), `免费 ${report.freeCount} 次`],
      ["对话", counts.chat.toLocaleString("en-US"), ""],
      ["图片生成", counts.image.toLocaleString("en-US"), ""],
      ["视频生成", counts.video.toLocaleString("en-US"), ""],
    ];
    renderKpiCells(el.doubaoKpi, cells);
    if (el.doubaoEstimateNote) {
      el.doubaoEstimateNote.textContent = doubaoTokenEstimateNote(est);
    }

    const metaParts = [];
    metaParts.push(`模型 ${report.modelsCount} 个`);
    metaParts.push(`使用记录 ${report.eventCount.toLocaleString("en-US")} 条`);
    if (report.sources.length) metaParts.push(report.sources.map((row) => `${row.name} ${row.count}`).join(" · "));
    if (report.latestMs) metaParts.push(`最近记录 ${R.formatTime(report.latestMs)}`);
    if (state.doubaoRecords.length) metaParts.push(`本地缓存 ${state.doubaoRecords.length.toLocaleString("en-US")} 条（保留约 120 天）`);
    el.doubaoMeta.innerHTML = metaParts.map((text) => `<span>${escapeHtml(text)}</span>`).join("");

    state.doubaoUsageChartRaw = R.buildDoubaoChart(records);
    renderDoubaoTrend();
    renderDoubaoModels(report);

    const showAccount = state.doubaoAccounts.length > 1;
    const columns = [
      { key: "date", label: "时间 (本地时间)", cls: "" },
      showAccount ? { key: "account", label: "账号", cls: "" } : null,
      { key: "type", label: "类型", cls: "" },
      { key: "model", label: "模型", cls: "" },
      { key: "title", label: "内容", cls: "" },
      { key: "source", label: "额度来源", cls: "" },
      { key: "tokens", label: "≈ Token（估）", cls: "num" },
      { key: "cost", label: "消耗积分", cls: "num" },
    ].filter(Boolean);

    el.doubaoHead.innerHTML =
      "<tr>" +
      columns
        .map((col) => {
          const sorted = state.doubaoSort.key === col.key;
          const arrow = sorted ? `<span class="arrow">${state.doubaoSort.dir === "asc" ? "▲" : "▼"}</span>` : "";
          return `<th class="${col.cls}${sorted ? " sorted" : ""}" data-key="${col.key}"><button type="button" class="th-btn" title="点击排序">${escapeHtml(col.label)}${arrow}</button></th>`;
        })
        .join("") +
      "</tr>";

    el.doubaoCount.textContent = `共 ${records.length.toLocaleString("en-US")} 条`;
    el.doubaoHint.textContent = filterCount > 0 ? "已按条件筛选 · 点表头可排序" : "点表头可排序";
    el.doubaoExportBtn.disabled = records.length === 0;

    if (!records.length) {
      el.doubaoTable.classList.add("hidden");
      el.doubaoEmpty.classList.remove("hidden");
      el.doubaoEmptyText.textContent = state.doubaoRecords.length
        ? "当前筛选没有匹配的豆包明细"
        : "云端快照里还没有豆包使用明细，先在桌面端刷新一次并同步";
      return;
    }
    el.doubaoTable.classList.remove("hidden");
    el.doubaoEmpty.classList.add("hidden");

    el.doubaoBody.innerHTML = records.map((rec) => {
      const cells = [];
      cells.push(`<td class="date-cell">${escapeHtml(R.formatTime(rec.timestamp_ms))}</td>`);
      if (showAccount) cells.push(`<td>${escapeHtml(rec._accountLabel)}</td>`);
      const kind = doubaoKind(rec.kind);
      cells.push(`<td><span class="badge d-kind-${kind}">${escapeHtml(doubaoKindLabel(kind))}</span></td>`);
      cells.push(`<td class="model-cell" title="${escapeHtml(rec.model)}">${escapeHtml(rec.model || "—")}</td>`);
      const title = rec.title || "—";
      cells.push(`<td class="doubao-title-cell" title="${escapeHtml(title)}">${escapeHtml(title)}</td>`);
      const sourceText = [rec.source_name, rec.discount_text].filter(Boolean).join(" · ") || rec.source_code || "—";
      cells.push(`<td class="doubao-source-cell" title="${escapeHtml(sourceText)}">${escapeHtml(sourceText)}</td>`);
      let costHtml;
      if (Number(rec.points) > 0) costHtml = `<span>${escapeHtml(R.formatPoints(rec.points))}</span>`;
      else if (rec.is_free) costHtml = "<span>免费</span>";
      else costHtml = `<span>${escapeHtml(rec.cost_text || "—")}</span>`;
      if (Number(rec.saved_points) > 0) {
        const original = Number(rec.points) + Number(rec.saved_points);
        costHtml += `<span class="doubao-cell-sub">原价 ${escapeHtml(R.formatPoints(original))} 积分</span>`;
      }
      const estimated = doubaoRecordEstimatedTokens(rec);
      const tokenTitle = estimated > 0
        ? `按模型倍率估算（原价 ${R.formatPoints(doubaoRecordListPoints(rec))} 积分，约 ${estimated.toLocaleString("en-US")} Token）`
        : (kind !== "chat" ? "图片/视频生成不参与 Token 估算" : "未匹配到模型倍率或不参与 Token 估算");
      cells.push(`<td class="num doubao-token-cell" title="${escapeHtml(tokenTitle)}">${estimated > 0 ? escapeHtml(R.formatTokenCount(estimated)) : "—"}</td>`);
      cells.push(`<td class="num doubao-cost-cell">${costHtml}</td>`);
      return `<tr>${cells.join("")}</tr>`;
    }).join("");
  }

  function doubaoCsvCell(value) {
    const v = value === null || value === undefined ? "" : String(value);
    return /[",\r\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v;
  }

  async function exportDoubaoCSV() {
    const curState = state.doubaoCurrent;
    if (!curState) return;
    let records = curState.records || [];
    if (state.dbMode) {
      const btn = el.doubaoExportBtn;
      const oldText = btn ? btn.textContent : "";
      if (btn) { btn.disabled = true; btn.textContent = "导出中…"; }
      try {
        const data = await api("/api/query/doubao?" + doubaoQueryParams(1, 0).toString());
        records = Array.isArray(data.records) ? data.records : [];
      } catch (err) {
        if (err && err.status === 401) {
          state.snap = null;
          showLogin();
          showLoginError("登录已过期，请重新登录");
          return;
        }
        toast((err && err.message) || "导出失败");
        return;
      } finally {
        if (btn) { btn.disabled = false; btn.textContent = oldText || "导出 CSV"; }
      }
    }
    if (!records.length) return;
    const includeAccount = state.doubaoAccounts.length > 1;
    const header = ["时间(本地时间)", "类型", "模型", "内容", "额度来源", "额度来源编码", "消耗", "消耗积分", "估算Token", "节省积分", "原价", "折扣"];
    if (includeAccount) header.unshift("账号");
    const lines = [header.map(doubaoCsvCell).join(",")];
    for (const rec of records) {
      const listPoints = Number.isFinite(Number(rec.list_points))
        ? Number(rec.list_points)
        : (Number(rec.points) || 0) + (Number(rec.saved_points) || 0);
      const estimated = rec.estimated_tokens !== undefined && rec.estimated_tokens !== null
        ? Number(rec.estimated_tokens) || 0
        : (rec.kind === "chat" ? R.estimateDoubaoChatTokens(listPoints, rec.model) : 0);
      const cells = [
        R.formatTime(rec.timestamp_ms),
        doubaoKindLabel(rec.kind),
        rec.model,
        rec.title,
        rec.source_name,
        rec.source_code,
        rec.cost_text,
        (Number(rec.points) || 0).toFixed(2),
        estimated > 0 ? String(estimated) : "",
        (Number(rec.saved_points) || 0).toFixed(2),
        rec.original_cost_text,
        rec.discount_text,
      ];
      if (includeAccount) cells.unshift(rec._accountLabel);
      lines.push(cells.map(doubaoCsvCell).join(","));
    }
    const csv = "\ufeff" + lines.join("\r\n") + "\r\n";
    const selected = state.doubaoAccounts.find((acc) => acc.id === state.doubaoFilters.account);
    const label = selected ? selected.label : "all";
    const slug = String(label).trim().replace(/[\\/:*?"<>|\s]+/g, "-").replace(/^-+|-+$/g, "") || "all";
    const day = R.eventDate(Date.now()).replace(/-/g, "");
    const filename = `doubao-usage-${slug}-${day}.csv`;
    if (bridge) {
      state.exportingCount = records.length;
      bridge.send({ type: "export_csv", filename, content: csv });
      return;
    }
    const blob = new Blob([csv], { type: "text/csv;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = filename;
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 4000);
    toast(`已导出 ${records.length.toLocaleString("en-US")} 条豆包明细`);
  }

  function switchView(view) {
    if (!["cursor", "doubao", "compare", "quota"].includes(view)) view = "cursor";
    state.view = view;
    const views = { cursor: el.cursorView, doubao: el.doubaoView, compare: el.compareView, quota: el.quotaView };
    const tabs = { cursor: el.tabCursor, doubao: el.tabDoubao, compare: el.tabCompare, quota: el.tabQuota };
    for (const key of Object.keys(views)) {
      if (views[key]) views[key].classList.toggle("hidden", key !== view);
      if (tabs[key]) {
        tabs[key].classList.toggle("active", key === view);
        tabs[key].setAttribute("aria-selected", String(key === view));
      }
    }
    persistQueryState();
    renderBanner();
    renderFootNote();
    if (view === "doubao") renderDoubao();
    else if (view === "compare") renderCompareView();
    else if (view === "quota") renderQuotaView();
    else render();
  }

  /* ---------- 导出 ---------- */

  async function exportCsv() {
    const cur = state.current;
    if (!cur) return;
    let events = cur.events || [];
    let report = cur.report || {};
    if (state.dbMode) {
      const btn = el.exportBtn;
      const oldText = btn ? btn.textContent : "";
      if (btn) { btn.disabled = true; btn.textContent = "导出中…"; }
      try {
        const data = await api("/api/query/cursor?" + cursorQueryParams(1, 0).toString());
        events = Array.isArray(data.events) ? data.events : [];
        report = data.report || report;
      } catch (err) {
        if (err && err.status === 401) {
          state.snap = null;
          showLogin();
          showLoginError("登录已过期，请重新登录");
          return;
        }
        toast((err && err.message) || "导出失败");
        return;
      } finally {
        if (btn) { btn.disabled = false; btn.textContent = oldText || "导出 CSV"; }
      }
    }
    if (!events.length) return;
    const includeAccount = state.accounts.length > 1;
    const selected = state.filters.account === "all"
      ? null
      : state.accounts.find((acc) => acc.id === state.filters.account);
    const label = selected ? selected.label || selected.id : "all";
    const day = R.eventDate(Date.now()).replace(/-/g, "");
    const csv = R.eventsToCsv(events, report.usdCnyRate, includeAccount);
    const filename = R.exportFilename(label, day);
    if (bridge) {
      state.exportingCount = events.length;
      bridge.send({ type: "export_csv", filename, content: csv });
      return;
    }
    const blob = new Blob([csv], { type: "text/csv;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = filename;
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 4000);
    toast(`已导出 ${events.length.toLocaleString("en-US")} 条明细`);
  }

  /* ---------- 桌面端桥接（原生注入 window.CRDesktop） ---------- */

  function onDesktopSnapshot(snapshot) {
    if (!snapshot || typeof snapshot !== "object") return;
    enterApp(snapshot, Boolean(state.snap));
  }

  function onDesktopSyncState(syncing) {
    state.syncing = Boolean(syncing);
    if (!el.syncBtn) return;
    el.syncBtn.disabled = state.syncing;
    el.syncBtn.textContent = state.syncing ? "同步中…" : "同步";
  }

  function onDesktopNotify(message) {
    if (message) toast(String(message));
  }

  function onDesktopExportResult(ok, message) {
    if (ok) {
      toast(`已导出 ${Number(state.exportingCount || 0).toLocaleString("en-US")} 条明细`);
    } else {
      toast(message ? String(message) : "已取消导出");
    }
    state.exportingCount = 0;
  }

  /* ---------- 主题切换 ---------- */

  function syncThemeSwitch() {
    if (!el.themeSwitch || !window.CRTheme) return;
    const pref = window.CRTheme.get();
    el.themeSwitch.querySelectorAll("[data-theme-choice]").forEach((btn) => {
      const active = btn.getAttribute("data-theme-choice") === pref;
      btn.classList.toggle("active", active);
      btn.setAttribute("aria-pressed", active ? "true" : "false");
    });
  }

  function initThemeSwitch() {
    if (!window.CRTheme) return;
    syncThemeSwitch();
    window.addEventListener("cr:themechange", syncThemeSwitch);
    if (!el.themeSwitch) return;
    el.themeSwitch.addEventListener("click", (ev) => {
      const btn = ev.target.closest("[data-theme-choice]");
      if (!btn) return;
      const choice = btn.getAttribute("data-theme-choice");
      if (choice !== "light" && choice !== "dark" && choice !== "auto") return;
      window.CRTheme.set(choice);
    });
  }

  /* ---------- 事件绑定 ---------- */

  function bindEvents() {
    el.loginForm.addEventListener("submit", onLoginSubmit);
    el.logoutBtn.addEventListener("click", onLogout);

    if (el.authExtra) {
      el.authExtra.querySelectorAll("[data-auth-open]").forEach((btn) => {
        btn.addEventListener("click", () => openAuthPanel(btn.getAttribute("data-auth-open")));
      });
    }
    document.querySelectorAll("[data-auth-open]").forEach((btn) => {
      btn.addEventListener("click", () => openAuthPanel(btn.getAttribute("data-auth-open")));
    });
    if (el.authExtraClose) el.authExtraClose.addEventListener("click", closeAuthPanel);
    if (el.registerForm) el.registerForm.addEventListener("submit", onRegisterSubmit);
    if (el.verifyForm) el.verifyForm.addEventListener("submit", onVerifySubmit);
    if (el.resetRequestForm) el.resetRequestForm.addEventListener("submit", onResetRequestSubmit);
    if (el.resetConfirmForm) el.resetConfirmForm.addEventListener("submit", onResetConfirmSubmit);
    if (el.resendForm) el.resendForm.addEventListener("submit", onResendSubmit);

    if (el.settingsBtn) el.settingsBtn.addEventListener("click", openSettings);
    if (el.settingsClose) el.settingsClose.addEventListener("click", closeSettings);
    if (el.settingsModal) {
      el.settingsModal.addEventListener("click", (ev) => {
        if (ev.target && ev.target.matches && ev.target.matches("[data-close-settings]")) closeSettings();
      });
    }
    if (el.costForm) el.costForm.addEventListener("submit", onCostSubmit);
    if (el.accountsManage) el.accountsManage.addEventListener("click", onAccountsManageClick);
    if (el.passwordForm) el.passwordForm.addEventListener("submit", onPasswordSubmit);
    if (el.cloudDeleteBtn) {
      el.cloudDeleteBtn.addEventListener("click", () => {
        if (el.cloudDeleteBox) el.cloudDeleteBox.classList.remove("hidden");
        if (el.cloudDeletePassword) el.cloudDeletePassword.focus();
      });
    }
    if (el.cloudDeleteCancel) {
      el.cloudDeleteCancel.addEventListener("click", () => {
        if (el.cloudDeleteBox) el.cloudDeleteBox.classList.add("hidden");
        setFeedback(el.cloudDeleteFeedback, "");
      });
    }
    if (el.cloudDeleteConfirm) el.cloudDeleteConfirm.addEventListener("click", onCloudDeleteConfirm);
    document.addEventListener("keydown", (ev) => {
      if (ev.key !== "Escape") return;
      if (state.quotaDetailsOpen) {
        closeDoubaoQuotaDetails();
        return;
      }
      if (state.settingsOpen) closeSettings();
    });

    el.tabCursor.addEventListener("click", () => switchView("cursor"));
    el.tabDoubao.addEventListener("click", () => switchView("doubao"));
    if (el.doubaoKpi) {
      el.doubaoKpi.addEventListener("click", (ev) => {
        const trigger = ev.target.closest("[data-kpi-target]");
        if (!trigger) return;
        const target = document.getElementById(trigger.getAttribute("data-kpi-target") || "");
        if (!target) return;
        if (target.id === "doubao-quota-details") openDoubaoQuotaDetails();
        else target.scrollIntoView({ behavior: "smooth", block: "start" });
      });
    }
    if (el.doubaoQuotaDetailsClose) {
      el.doubaoQuotaDetailsClose.addEventListener("click", closeDoubaoQuotaDetails);
    }
    if (el.doubaoQuotaDetails) {
      el.doubaoQuotaDetails.addEventListener("click", (ev) => {
        if (ev.target && ev.target.matches && ev.target.matches("[data-close-quota-details]")) {
          closeDoubaoQuotaDetails();
        }
      });
    }
    if (el.doubaoQuotaDetailsBody) {
      el.doubaoQuotaDetailsBody.addEventListener("click", (ev) => {
        const btn = ev.target.closest("[data-quota-toggle]");
        if (!btn) return;
        const key = btn.getAttribute("data-quota-toggle") || "";
        if (state.quotaDetailsExpanded[key]) delete state.quotaDetailsExpanded[key];
        else state.quotaDetailsExpanded[key] = true;
        renderDoubaoQuotaDetails();
      });
    }
    if (el.tabCompare) el.tabCompare.addEventListener("click", () => switchView("compare"));
    if (el.tabQuota) el.tabQuota.addEventListener("click", () => switchView("quota"));

    if (el.filterChips) {
      el.filterChips.addEventListener("click", (ev) => {
        const btn = ev.target.closest("[data-clear]");
        if (!btn) return;
        clearCursorFilter(btn.getAttribute("data-clear"));
      });
    }
    if (el.doubaoFilterChips) {
      el.doubaoFilterChips.addEventListener("click", (ev) => {
        const btn = ev.target.closest("[data-clear]");
        if (!btn) return;
        clearDoubaoFilter(btn.getAttribute("data-clear"));
      });
    }

    el.fAccount.addEventListener("change", () => {
      state.filters.account = el.fAccount.value;
      if (applyCycleRangeToFilters()) syncDateTrigger("cursor");
      rebuildModelOptions();
      persistQueryState();
      render();
    });
    if (el.fScope) {
      el.fScope.addEventListener("change", () => {
        state.filters.scope = el.fScope.value === "team" && state.teamAvailable ? "team" : "mine";
        rebuildModelOptions();
        persistQueryState();
        render();
      });
    }
    el.fKind.addEventListener("change", () => {
      state.filters.kind = el.fKind.value;
      persistQueryState();
      render();
    });
    el.fCategory.addEventListener("change", () => {
      state.filters.category = el.fCategory.value;
      persistQueryState();
      render();
    });
    el.fModel.addEventListener("change", () => {
      state.filters.model = el.fModel.value;
      persistQueryState();
      render();
    });
    el.fCloud.addEventListener("change", () => {
      state.filters.cloud = el.fCloud.value;
      persistQueryState();
      render();
    });

    let searchTimer = 0;
    el.fSearch.addEventListener("input", () => {
      state.search = el.fSearch.value.trim();
      persistQueryState();
      clearTimeout(searchTimer);
      searchTimer = setTimeout(() => {
        render();
      }, 120);
    });

    el.fReset.addEventListener("click", () => {
      resetFiltersToUi();
      render();
    });
    el.emptyReset.addEventListener("click", () => {
      resetFiltersToUi();
      render();
    });

    el.modelsBody.addEventListener("click", (ev) => {
      const btn = ev.target.closest(".model-link");
      if (!btn) return;
      const name = btn.getAttribute("data-model") || "";
      state.filters.model = state.filters.model === name ? "" : name;
      el.fModel.value = state.filters.model;
      persistQueryState();
      render();
    });

    if (el.cursorTrendMetrics) {
      el.cursorTrendMetrics.addEventListener("click", (ev) => {
        const btn = ev.target.closest(".seg-btn");
        if (!btn) return;
        const metric = btn.getAttribute("data-metric");
        if (!CURSOR_TREND_KEYS.has(metric) || state.cursorTrendMetric === metric) return;
        state.cursorTrendMetric = metric;
        persistQueryState();
        refreshCursorChart();
      });
    }
    if (el.doubaoTrendMetrics) {
      el.doubaoTrendMetrics.addEventListener("click", (ev) => {
        const btn = ev.target.closest(".seg-btn");
        if (!btn) return;
        const metric = btn.getAttribute("data-metric");
        if (!DOUBAO_TREND_KEYS.has(metric) || state.doubaoTrendMetric === metric) return;
        state.doubaoTrendMetric = metric;
        persistQueryState();
        renderDoubaoTrend();
      });
    }
    if (el.doubaoUsageLegend) {
      el.doubaoUsageLegend.addEventListener("click", (ev) => {
        const btn = ev.target.closest("[data-chart-model]");
        if (!btn) return;
        const name = btn.getAttribute("data-chart-model") || "";
        if (!name) return;
        const idx = state.doubaoChartHiddenModels.indexOf(name);
        if (idx >= 0) state.doubaoChartHiddenModels.splice(idx, 1);
        else state.doubaoChartHiddenModels.push(name);
        persistQueryState();
        renderDoubaoTrend();
      });
    }
    if (el.doubaoModelsBody) {
      el.doubaoModelsBody.addEventListener("click", (ev) => {
        const btn = ev.target.closest(".model-link");
        if (!btn) return;
        const name = btn.getAttribute("data-model") || "";
        state.doubaoFilters.model = state.doubaoFilters.model === name ? "" : name;
        if (el.dModel) el.dModel.value = state.doubaoFilters.model;
        persistQueryState();
        renderDoubao();
      });
    }
    wireStackedChartEvents(el.doubaoTrend, () => state.doubaoTrendChart, (date) => pickTrendDate("doubao", date));
    wireStackedChartEvents(el.usageChart, () => state.usageChart, (date) => pickTrendDate("cursor", date));

    if (el.usageChartLegend) {
      el.usageChartLegend.addEventListener("click", (ev) => {
        const btn = ev.target.closest("[data-chart-model]");
        if (!btn) return;
        const name = btn.getAttribute("data-chart-model") || "";
        if (!name) return;
        const idx = state.chartHiddenModels.indexOf(name);
        if (idx >= 0) state.chartHiddenModels.splice(idx, 1);
        else state.chartHiddenModels.push(name);
        persistQueryState();
        refreshCursorChart();
      });
    }
    if (el.usageChartGranularity) {
      el.usageChartGranularity.addEventListener("click", (ev) => {
        const btn = ev.target.closest(".seg-btn");
        if (!btn) return;
        const hourly = btn.getAttribute("data-hourly") === "1";
        if (state.chartHourly === hourly) return;
        state.chartHourly = hourly;
        persistQueryState();
        refreshCursorChart();
      });
    }
    if (el.compareExportBtn) el.compareExportBtn.addEventListener("click", exportCompareCsv);
    if (el.cursorQuotaGrid) {
      el.cursorQuotaGrid.addEventListener("click", (ev) => {
        const btn = ev.target.closest("[data-quota-account]");
        if (!btn) return;
        openQuotaAccount(btn.getAttribute("data-quota-account") || "");
      });
    }

    let resizeTimer = 0;
    window.addEventListener("resize", () => {
      if (!state.snap) return;
      clearTimeout(resizeTimer);
      resizeTimer = setTimeout(() => {
        if (state.view === "doubao") renderDoubao();
        else if (state.view === "compare") renderCompareView();
        else if (state.view === "quota") renderQuotaView();
        else render();
      }, 140);
    });

    el.detailHead.addEventListener("click", (ev) => {
      const btn = ev.target.closest(".th-btn");
      if (!btn) return;
      const th = btn.closest("th");
      const key = th && th.getAttribute("data-key");
      if (!key) return;
      if (state.sort.key === key) {
        state.sort.dir = state.sort.dir === "asc" ? "desc" : "asc";
      } else {
        state.sort = { key, dir: sortDefaultDir(key) };
      }
      persistQueryState();
      render();
    });

    el.exportBtn.addEventListener("click", exportCsv);

    if (el.detailPrev) {
      el.detailPrev.addEventListener("click", () => {
        if (!state.dbMode || !state.cursorResult) return;
        const page = Math.max(1, (Number(state.cursorResult.page) || 1) - 1);
        state.cursorPage = page;
        requestCursorQuery(page);
      });
    }
    if (el.detailNext) {
      el.detailNext.addEventListener("click", () => {
        if (!state.dbMode || !state.cursorResult) return;
        const maxPage = Math.max(1, Number(state.cursorResult.total_pages) || 1);
        const page = Math.min(maxPage, (Number(state.cursorResult.page) || 1) + 1);
        state.cursorPage = page;
        requestCursorQuery(page);
      });
    }
    if (el.detailPageSize) {
      el.detailPageSize.addEventListener("change", () => {
        if (!state.dbMode) return;
        state.cursorPageSize = Number(el.detailPageSize.value) || 50;
        state.cursorPage = 1;
        state.cursorResult = null;
        requestCursorQuery(1);
      });
    }

    el.dAccount.addEventListener("change", () => {
      state.doubaoFilters.account = el.dAccount.value;
      rebuildDoubaoModelOptions();
      persistQueryState();
      renderDoubao();
    });
    el.dType.addEventListener("change", () => {
      state.doubaoFilters.type = el.dType.value;
      persistQueryState();
      renderDoubao();
    });
    el.dModel.addEventListener("change", () => {
      state.doubaoFilters.model = el.dModel.value;
      persistQueryState();
      renderDoubao();
    });

    let doubaoSearchTimer = 0;
    el.dSearch.addEventListener("input", () => {
      state.doubaoSearch = el.dSearch.value.trim();
      persistQueryState();
      clearTimeout(doubaoSearchTimer);
      doubaoSearchTimer = setTimeout(() => {
        renderDoubao();
      }, 120);
    });

    el.dReset.addEventListener("click", () => {
      resetDoubaoFiltersToUi();
      renderDoubao();
    });
    el.doubaoEmptyReset.addEventListener("click", () => {
      resetDoubaoFiltersToUi();
      renderDoubao();
    });

    el.doubaoHead.addEventListener("click", (ev) => {
      const btn = ev.target.closest(".th-btn");
      if (!btn) return;
      const th = btn.closest("th");
      const key = th && th.getAttribute("data-key");
      if (!key) return;
      if (state.doubaoSort.key === key) {
        state.doubaoSort.dir = state.doubaoSort.dir === "asc" ? "desc" : "asc";
      } else {
        state.doubaoSort = { key, dir: sortDefaultDir(key) };
      }
      persistQueryState();
      renderDoubao();
    });

    el.doubaoExportBtn.addEventListener("click", exportDoubaoCSV);

    if (el.doubaoPrev) {
      el.doubaoPrev.addEventListener("click", () => {
        if (!state.dbMode || !state.doubaoResult) return;
        const page = Math.max(1, (Number(state.doubaoResult.page) || 1) - 1);
        state.doubaoPage = page;
        requestDoubaoQuery(page);
      });
    }
    if (el.doubaoNext) {
      el.doubaoNext.addEventListener("click", () => {
        if (!state.dbMode || !state.doubaoResult) return;
        const maxPage = Math.max(1, Number(state.doubaoResult.total_pages) || 1);
        const page = Math.min(maxPage, (Number(state.doubaoResult.page) || 1) + 1);
        state.doubaoPage = page;
        requestDoubaoQuery(page);
      });
    }
    if (el.doubaoPageSize) {
      el.doubaoPageSize.addEventListener("change", () => {
        if (!state.dbMode) return;
        state.doubaoPageSize = Number(el.doubaoPageSize.value) || 50;
        state.doubaoPage = 1;
        state.doubaoResult = null;
        requestDoubaoQuery(1);
      });
    }

    if (el.syncBtn) {
      el.syncBtn.addEventListener("click", () => {
        if (!bridge || state.syncing) return;
        onDesktopSyncState(true);
        bridge.send({ type: "sync" });
      });
    }
  }

  /* ---------- 启动 ---------- */

  async function loadBootstrapOrLocal() {
    try {
      const boot = await api("/api/bootstrap");
      if (boot && boot.db) return { db: true, snap: boot };
    } catch (err) {
      // 本地演示模式（--snapshot）没有数据库接口，回退到旧的整包快照接口
      if (!err || (err.status !== 400 && err.status !== 404)) throw err;
    }
    const snap = await api("/api/snapshot");
    return { db: false, snap };
  }

  async function boot() {
    initThemeSwitch();
    initRangePickers();
    bindEvents();
    if (DESKTOP) {
      if (el.brandSub) el.brandSub.textContent = "余量计 Remain · 桌面端";
      showLoading();
      window.CRWeb = {
        setSnapshot: onDesktopSnapshot,
        setSyncState: onDesktopSyncState,
        notify: onDesktopNotify,
        exportResult: onDesktopExportResult,
      };
      bridge.send({ type: "ready" });
      return;
    }
    showLoading();
    try {
      // 线上 Web：先渲染上次缓存的轻量元数据（不含明细数组），再后台校验并查库
      const cached = await readBootstrapCache();
      if (cached && cached.db && Array.isArray(cached.accounts)) {
        let me = null;
        try {
          me = await api("/api/me");
        } catch (err) {
          if (err && err.status === 401) {
            showLogin();
            return;
          }
        }
        if (me && (!cached.email || cached.email === me.email)) {
          enterApp(cached);
          refreshBootstrapInBackground();
          return;
        }
      }
      clearLegacySnapshotCache();
      const loaded = await loadBootstrapOrLocal();
      enterApp(loaded.snap);
    } catch (err) {
      if (err && err.status === 401) {
        showLogin();
        return;
      }
      showLogin();
      showLoginError((err && err.message) || "无法加载数据");
    }
  }

  async function refreshBootstrapInBackground() {
    try {
      const current = state.snap;
      const boot = await api("/api/bootstrap");
      if (!boot || !boot.db) return;
      if (current && boot.revision === current.revision && boot.updated_at === current.updated_at) return;
      if (Array.isArray(boot.accounts)) enterApp(boot, true);
    } catch (err) {
      if (err && err.status === 401) {
        state.snap = null;
        showLogin();
        showLoginError("登录已过期，请重新登录");
      }
      /* 网络失败时保留已渲染的元数据 */
    }
  }

  boot();
})();