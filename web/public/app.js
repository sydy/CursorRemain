/* Cursor 余量 · 用量明细 Web 原型页面逻辑 */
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
  const DOUBAO_TREND_KEYS = new Set(["points", "count"]);

  function defaultCursorFilters() {
    const range = R.currentMonthRange(Date.now());
    return {
      account: "all",
      startDate: range.start,
      endDate: range.end,
      kind: "",
      category: "",
      model: "",
      cloud: "",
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

  function normalizeStoredCursor(raw) {
    const defaults = defaultCursorFilters();
    const src = raw && typeof raw === "object" ? raw : {};
    const f = src.filters && typeof src.filters === "object" ? src.filters : {};
    return {
      filters: {
        account: typeof f.account === "string" && f.account ? f.account : "all",
        startDate: readStoredDate(f, "startDate", defaults.startDate),
        endDate: readStoredDate(f, "endDate", defaults.endDate),
        kind: CURSOR_KINDS.includes(f.kind) ? f.kind : "",
        category: CURSOR_CATEGORIES.includes(f.category) ? f.category : "",
        model: typeof f.model === "string" ? f.model : "",
        cloud: CURSOR_CLOUDS.includes(f.cloud) ? f.cloud : "",
      },
      search: typeof src.search === "string" ? src.search : "",
      sort: normalizeStoredSort(src.sort, CURSOR_SORT_KEYS, { key: "date", dir: "desc" }),
      trendMetric: CURSOR_TREND_KEYS.has(src.trendMetric) ? src.trendMetric : "cny",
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
    };
  }

  const SAVED_QUERY = readPersistedQuery();
  const INITIAL_CURSOR_QUERY = normalizeStoredCursor(SAVED_QUERY && SAVED_QUERY.cursor);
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
    logoutBtn: $("#logout-btn"),
    banner: $("#banner"),

    fStart: $("#f-start"),
    fEnd: $("#f-end"),
    fAccount: $("#f-account"),
    fKind: $("#f-kind"),
    fCategory: $("#f-category"),
    fModel: $("#f-model"),
    fCloud: $("#f-cloud"),
    fSearch: $("#f-search"),
    fReset: $("#f-reset"),
    fieldAccount: $("#field-account"),
    filterBox: $("#filter-box"),
    filterBadge: $("#filter-badge"),

    kpi: $("#kpi"),
    metaLine: $("#meta-line"),
    cursorTrendSummary: $("#cursor-trend-summary"),
    cursorTrendHint: $("#cursor-trend-hint"),
    cursorTrendMetrics: $("#cursor-trend-metrics"),
    cursorTrend: $("#cursor-trend"),

    modelsHead: $("#models-head"),
    modelsBody: $("#models-body"),
    modelsHint: $("#models-hint"),

    detailCount: $("#detail-count"),
    detailHint: $("#detail-hint"),
    exportBtn: $("#export-btn"),
    detailHead: $("#detail-head"),
    detailBody: $("#detail-body"),
    detailTable: $("#detail-table"),
    emptyState: $("#empty-state"),
    emptyText: $("#empty-text"),
    emptyReset: $("#empty-reset"),

    footNote: $("#foot-note"),
    toast: $("#toast"),

    tabCursor: $("#tab-cursor"),
    tabDoubao: $("#tab-doubao"),
    doubaoTabCount: $("#doubao-tab-count"),
    cursorView: $("#cursor-view"),
    doubaoView: $("#doubao-view"),

    dStart: $("#d-start"),
    dEnd: $("#d-end"),
    dAccount: $("#d-account"),
    dType: $("#d-type"),
    dModel: $("#d-model"),
    dSearch: $("#d-search"),
    dReset: $("#d-reset"),
    doubaoFieldAccount: $("#doubao-field-account"),
    doubaoFilterBox: $("#doubao-filter-box"),
    doubaoFilterBadge: $("#doubao-filter-badge"),
    doubaoKpi: $("#doubao-kpi"),
    doubaoMeta: $("#doubao-meta-line"),
    doubaoTrendSummary: $("#doubao-trend-summary"),
    doubaoTrendHint: $("#doubao-trend-hint"),
    doubaoTrendMetrics: $("#doubao-trend-metrics"),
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
  };

  const state = {
    snap: null,
    accounts: [],
    allEvents: [],
    eventsByAccount: new Map(),
    activeAccountId: "",
    filters: Object.assign({}, INITIAL_CURSOR_QUERY.filters),
    search: INITIAL_CURSOR_QUERY.search,
    sort: Object.assign({}, INITIAL_CURSOR_QUERY.sort),
    cursorTrendMetric: INITIAL_CURSOR_QUERY.trendMetric,
    cursorTrend: null,
    modelNames: [],
    current: null,
    desktop: false,
    syncing: false,
    exportingCount: 0,
    view: SAVED_QUERY && SAVED_QUERY.view === "doubao" ? "doubao" : "cursor",
    doubaoAccounts: [],
    doubaoRecords: [],
    doubaoFilters: Object.assign({}, INITIAL_DOUBAO_QUERY.filters),
    doubaoSearch: INITIAL_DOUBAO_QUERY.search,
    doubaoSort: Object.assign({}, INITIAL_DOUBAO_QUERY.sort),
    doubaoTrendMetric: INITIAL_DOUBAO_QUERY.trendMetric,
    doubaoTrend: null,
    doubaoModelNames: [],
    doubaoCurrent: { records: [] },
  };

  function persistQueryState() {
    let payload = "";
    try {
      payload = JSON.stringify({
        version: 1,
        view: state.view,
        cursor: { filters: state.filters, search: state.search, sort: state.sort, trendMetric: state.cursorTrendMetric },
        doubao: { filters: state.doubaoFilters, search: state.doubaoSearch, sort: state.doubaoSort, trendMetric: state.doubaoTrendMetric },
      });
    } catch (_) {
      return;
    }
    try {
      window.localStorage.setItem(QUERY_STORAGE_KEY, payload);
    } catch (_) { /* ignore */ }
    try { window.name = WINDOW_NAME_PREFIX + payload; } catch (_) { /* ignore */ }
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
    let data = null;
    try {
      data = await resp.json();
    } catch (err) {
      data = null;
    }
    if (!resp.ok) {
      const error = new Error((data && data.detail) || "请求失败（" + resp.status + "）");
      error.status = resp.status;
      throw error;
    }
    return data;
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
    if (el.loadingView) el.loadingView.classList.add("hidden");
    el.appView.classList.add("hidden");
    el.loginView.classList.remove("hidden");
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
      const snap = await api("/api/snapshot");
      enterApp(snap);
    } catch (err) {
      showLoginError(err.status === 401 ? "邮箱或密码不正确（与云同步账号一致）" : err.message || "登录失败");
    } finally {
      el.loginBtn.disabled = false;
      el.loginBtn.textContent = "登录";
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
    state.accounts = (snap.accounts || []).filter((acc) => acc && acc.id);
    state.activeAccountId = snap.active_account_id || (state.accounts[0] && state.accounts[0].id) || "";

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
    loadDoubaoData(snap);
    rebuildDoubaoAccountOptions();

    // 账号下拉
    el.fieldAccount.classList.toggle("hidden", state.accounts.length < 2);
    el.fAccount.innerHTML =
      '<option value="all">全部账号</option>' +
      state.accounts.map((acc) => `<option value="${escapeHtml(acc.id)}">${escapeHtml(acc.label || acc.id)}</option>`).join("");

    el.logoutBtn.classList.toggle("hidden", state.desktop || snap.storage === "local");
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
    // 首屏恢复上次查询条件（没有记录时用当前自然月）；同步推送新快照时也校验失效的账号/模型选项
    applyQueryStateToUi();

    renderHeader();
    if (el.loadingView) el.loadingView.classList.add("hidden");
    el.loginView.classList.add("hidden");
    el.appView.classList.remove("hidden");
    switchView(state.view);
  }

  function applyQueryStateToUi() {
    if (state.filters.account !== "all" && !state.accounts.some((acc) => acc.id === state.filters.account)) {
      state.filters.account = "all";
    }
    el.fStart.value = state.filters.startDate;
    el.fEnd.value = state.filters.endDate;
    el.fAccount.value = state.filters.account;
    el.fKind.value = state.filters.kind;
    el.fCategory.value = state.filters.category;
    el.fCloud.value = state.filters.cloud;
    el.fSearch.value = state.search;
    rebuildModelOptions();

    rebuildDoubaoAccountOptions();
    if (el.dStart) el.dStart.value = state.doubaoFilters.startDate;
    if (el.dEnd) el.dEnd.value = state.doubaoFilters.endDate;
    if (el.dAccount) el.dAccount.value = state.doubaoFilters.account;
    if (el.dType) el.dType.value = state.doubaoFilters.type;
    if (el.dSearch) el.dSearch.value = state.doubaoSearch;
    rebuildDoubaoModelOptions();
    persistQueryState();
  }

  function resetFiltersToUi() {
    state.filters = defaultCursorFilters();
    state.search = "";
    state.sort = { key: "date", dir: "desc" };
    el.fStart.value = state.filters.startDate;
    el.fEnd.value = state.filters.endDate;
    el.fAccount.value = state.filters.account;
    el.fKind.value = state.filters.kind;
    el.fCategory.value = state.filters.category;
    el.fCloud.value = state.filters.cloud;
    el.fSearch.value = state.search;
    rebuildModelOptions();
    persistQueryState();
  }

  function scopeEventsForAccountFilter() {
    if (state.filters.account === "all") return state.allEvents;
    return state.eventsByAccount.get(state.filters.account) || [];
  }

  function rebuildModelOptions() {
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
    if (f.startDate) n++;
    if (f.endDate) n++;
    if (f.account !== "all") n++;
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
    el.filterBadge.textContent = filterCount ? `已筛选 ${filterCount} 项` : "全部明细";
    el.filterBadge.classList.toggle("active", filterCount > 0);
    const accountFilter = state.filters.account;
    let scopeEvents;
    let scopeAccount;
    if (accountFilter === "all") {
      scopeEvents = state.allEvents;
      scopeAccount = state.accounts.find((acc) => acc.id === state.activeAccountId) || state.accounts[0] || null;
    } else {
      scopeEvents = state.eventsByAccount.get(accountFilter) || [];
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
    const hasUser = scopeEvents.some((ev) => String(ev.user_email || "").trim() !== "");
    state.current = { report, events: sorted, scopeAccount, hasUser };

    renderKpi(report);
    renderMeta(report);
    renderCursorTrend(report);
    renderModels(report);
    renderDetails(report, sorted, hasUser);
  }

  function renderBanner() {
    if (!state.snap) return;
    const snap = state.snap;
    let banner = "";
    if (snap.storage === "envelope") {
      banner = "当前云同步是端到端加密信封模式，服务器读不到明细。请到桌面端设置里把「服务器保存明细」打开后再刷新。";
    } else if (state.view === "doubao") {
      if (!state.doubaoRecords.length) {
        banner = state.desktop
          ? "本机还没有豆包使用明细，点右上角「同步」刷新一次。"
          : "云端快照里还没有豆包使用明细，先在桌面端刷新一次并同步。";
      }
    } else if (!state.accounts.length) {
      banner = "还没有可查看的 Cursor 账号，先在桌面端添加账号。";
    } else if (!state.allEvents.length) {
      banner = state.desktop
        ? "本机还没有用量明细，点右上角「同步」拉取一次。"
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
      ? ["Web 版", "豆包明细来自云同步快照（最多保留约 120 天）· 消耗积分按「消耗」列数值汇总"]
      : ["Web 版", "数据来自云同步快照（最多保留约 120 天）"];
    if (fetchedMs) parts.push("拉取于 " + R.formatTime(fetchedMs));
    parts.push("同步与账号管理仍在桌面端");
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
      .map(([label, value, sub]) => (
        `<div class="kpi"><div class="kpi-label">${escapeHtml(label)}</div>` +
        `<div class="kpi-value">${escapeHtml(value)}</div>` +
        (sub ? `<div class="kpi-sub">${escapeHtml(sub)}</div>` : "") +
        "</div>"
      ))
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
        metric: "tokens", label: "Token", axisKind: "tokens",
        value: (row) => Number(row.tokens) || 0,
        formatValue: (v) => R.formatTokenCount(v) + " Token",
        formatAvg: (v) => R.formatTokenCount(v) + " Token",
        tipExtra: (row) => `${Number(row.count) || 0} 次请求 · 费用 ${R.formatCny(Number(row.cny) || 0)}`,
        emptyText: "当前筛选暂无 Token 消耗",
      };
    }
    if (metric === "count") {
      return {
        metric: "count", label: "请求数", axisKind: "count",
        value: (row) => Number(row.count) || 0,
        formatValue: (v) => Math.round(v).toLocaleString("en-US") + " 次",
        formatAvg: (v) => (Math.round(v * 10) / 10).toLocaleString("en-US") + " 次",
        tipExtra: (row) => `费用 ${R.formatCny(Number(row.cny) || 0)} · ${R.formatTokenCount(Number(row.tokens) || 0)} Token`,
        emptyText: "当前筛选暂无请求记录",
      };
    }
    return {
      metric: "cny", label: "分摊实付", axisKind: "cny",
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
        metric: "count", label: "使用次数", axisKind: "count",
        value: (row) => Number(row.count) || 0,
        formatValue: (v) => Math.round(v).toLocaleString("en-US") + " 次",
        formatAvg: (v) => (Math.round(v * 10) / 10).toLocaleString("en-US") + " 次",
        tipExtra: (row) => `消耗 ${R.formatPointsUnit(Number(row.points) || 0)} · 免费 ${Number(row.freeCount) || 0} 次`,
        emptyText: "当前筛选暂无豆包使用记录",
      };
    }
    return {
      metric: "points", label: "消耗积分", axisKind: "points",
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

  function renderTrendChart(container, series, cfg, options) {
    options = options || {};
    const width = Math.max(280, Math.round(container.clientWidth || 0) || 800);
    const height = 220;
    const padL = 50;
    const padR = 14;
    const padT = 16;
    const padB = 30;
    const plotW = Math.max(120, width - padL - padR);
    const plotH = height - padT - padB;
    const values = series.map((row) => Number(cfg.value(row)) || 0);
    let total = 0;
    let peak = 0;
    let peakIdx = -1;
    let activeDays = 0;
    for (let i = 0; i < values.length; i++) {
      const v = values[i];
      total += v;
      if (v > 0) activeDays++;
      if (v > peak) { peak = v; peakIdx = i; }
    }
    const stats = {
      total,
      avg: series.length ? total / series.length : 0,
      peak,
      peakDate: peakIdx >= 0 ? series[peakIdx].date : "",
      activeDays,
      days: series.length,
      hasData: peak > 0,
      startDate: series.length ? series[0].date : "",
      endDate: series.length ? series[series.length - 1].date : "",
    };
    if (!series.length) {
      container.innerHTML = `<div class="trend-empty">${escapeHtml(options.emptyText || "当前筛选暂无数据")}</div>`;
      return stats;
    }
    if (!(peak > 0)) {
      container.innerHTML = `<div class="trend-empty">${escapeHtml(cfg.emptyText || "当前筛选暂无使用记录")}</div>`;
      return stats;
    }
    const yMax = niceCeil(peak);
    const parts = [];
    const aria = `${cfg.label}每日使用走势，${stats.startDate} 至 ${stats.endDate}，累计 ${cfg.formatValue(total)}，峰值 ${cfg.formatValue(peak)}（${stats.peakDate}）`;
    parts.push(`<svg class="trend-svg" viewBox="0 0 ${width} ${height}" width="${width}" height="${height}" role="img" aria-label="${escapeHtml(aria)}">`);
    for (let g = 0; g <= 4; g++) {
      const val = (yMax * g) / 4;
      const y = padT + plotH - (val / yMax) * plotH;
      parts.push(`<line class="trend-grid${g === 0 ? " base" : ""}" x1="${padL}" y1="${y.toFixed(2)}" x2="${width - padR}" y2="${y.toFixed(2)}"></line>`);
      parts.push(`<text class="trend-axis-text" x="${padL - 8}" y="${(y + 4).toFixed(2)}" text-anchor="end">${escapeHtml(formatTrendAxis(val, cfg.axisKind))}</text>`);
    }
    if (stats.avg > 0) {
      const avgY = padT + plotH - (stats.avg / yMax) * plotH;
      parts.push(`<line class="trend-avg-line" x1="${padL}" y1="${avgY.toFixed(2)}" x2="${width - padR}" y2="${avgY.toFixed(2)}"></line>`);
    }
    const n = series.length;
    const slot = plotW / n;
    const barW = Math.min(34, Math.max(2.2, slot * 0.62));
    const rx = Math.min(4, barW / 2);
    const selectedDate = options.selectedDate || "";
    for (let i = 0; i < n; i++) {
      const v = values[i];
      if (!(v > 0)) continue;
      const h = Math.max(2, (v / yMax) * plotH);
      const x = padL + i * slot + (slot - barW) / 2;
      const y = padT + plotH - h;
      const cls = "trend-bar" + (series[i].date === stats.peakDate ? " is-peak" : "") + (selectedDate && series[i].date === selectedDate ? " is-selected" : "");
      parts.push(`<rect class="${cls}" x="${x.toFixed(2)}" y="${y.toFixed(2)}" width="${barW.toFixed(2)}" height="${h.toFixed(2)}" rx="${rx.toFixed(2)}"></rect>`);
    }
    const labelIndexes = [];
    const maxLabels = width < 460 ? 5 : 7;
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
      parts.push(`<text class="trend-axis-text" x="${tx.toFixed(2)}" y="${height - 9}" text-anchor="${anchor}">${escapeHtml(series[i].date.slice(5))}</text>`);
    });
    for (let i = 0; i < n; i++) {
      const hx = padL + i * slot;
      const date = series[i].date;
      const label = `${date} ${cfg.label} ${cfg.formatValue(values[i])}`;
      parts.push(`<rect class="trend-hit" data-trend-idx="${i}" data-trend-date="${escapeHtml(date)}" x="${hx.toFixed(2)}" y="${padT}" width="${slot.toFixed(2)}" height="${plotH}" aria-label="${escapeHtml(label)}"></rect>`);
    }
    parts.push("</svg>");
    parts.push('<div class="trend-tip" aria-hidden="true"></div>');
    container.innerHTML = `<div class="trend-chart">${parts.join("")}</div>`;
    return stats;
  }

  function updateSegmented(container, activeMetric) {
    if (!container) return;
    container.querySelectorAll(".seg-btn").forEach((btn) => {
      const active = btn.getAttribute("data-metric") === activeMetric;
      btn.classList.toggle("active", active);
      btn.setAttribute("aria-pressed", String(active));
    });
  }

  function renderCursorTrend(report) {
    if (!el.cursorTrend) return;
    const metric = CURSOR_TREND_KEYS.has(state.cursorTrendMetric) ? state.cursorTrendMetric : "cny";
    const cfg = cursorTrendConfig(metric);
    const f = state.filters;
    const series = R.fillDailySeries(report.daily, f.startDate, f.endDate, R.eventDate(Date.now()));
    const single = Boolean(f.startDate && f.endDate && f.startDate === f.endDate);
    const stats = renderTrendChart(el.cursorTrend, series, cfg, {
      selectedDate: single ? f.startDate : "",
      emptyText: series.length ? "" : "所选日期范围晚于今天",
    });
    if (el.cursorTrendSummary) el.cursorTrendSummary.innerHTML = trendSummaryHtml(stats, cfg);
    if (el.cursorTrendHint) el.cursorTrendHint.textContent = single ? "已选中单日 · 点「重置」返回本月" : "点柱条筛选当日 · 虚线为日均";
    updateSegmented(el.cursorTrendMetrics, metric);
    state.cursorTrend = { series, config: cfg, stats, onPick: (date) => pickTrendDate("cursor", date) };
  }

  function renderDoubaoTrend(report) {
    if (!el.doubaoTrend) return;
    const metric = DOUBAO_TREND_KEYS.has(state.doubaoTrendMetric) ? state.doubaoTrendMetric : "points";
    const cfg = doubaoTrendConfig(metric);
    const f = state.doubaoFilters;
    const series = R.fillDailySeries(report.daily, f.startDate, f.endDate, R.eventDate(Date.now()));
    const single = Boolean(f.startDate && f.endDate && f.startDate === f.endDate);
    const stats = renderTrendChart(el.doubaoTrend, series, cfg, {
      selectedDate: single ? f.startDate : "",
      emptyText: series.length ? "" : "所选日期范围晚于今天",
    });
    if (el.doubaoTrendSummary) el.doubaoTrendSummary.innerHTML = trendSummaryHtml(stats, cfg);
    if (el.doubaoTrendHint) el.doubaoTrendHint.textContent = single ? "已选中单日 · 点「重置」返回本月" : "点柱条筛选当日 · 虚线为日均";
    updateSegmented(el.doubaoTrendMetrics, metric);
    state.doubaoTrend = { series, config: cfg, stats, onPick: (date) => pickTrendDate("doubao", date) };
  }

  function pickTrendDate(kind, date) {
    if (!/^\d{4}-\d{2}-\d{2}$/.test(String(date || ""))) return;
    if (kind === "doubao") {
      state.doubaoFilters.startDate = date;
      state.doubaoFilters.endDate = date;
      if (el.dStart) el.dStart.value = date;
      if (el.dEnd) el.dEnd.value = date;
      persistQueryState();
      renderDoubao();
      toast(`已筛选 ${date} 当日豆包明细，点「重置」返回本月`);
      return;
    }
    state.filters.startDate = date;
    state.filters.endDate = date;
    if (el.fStart) el.fStart.value = date;
    if (el.fEnd) el.fEnd.value = date;
    persistQueryState();
    render();
    toast(`已筛选 ${date} 当日 Cursor 明细，点「重置」返回本月`);
  }

  function wireTrendEvents(container, getTrend) {
    if (!container) return;
    container.addEventListener("pointermove", (ev) => {
      const trend = getTrend && getTrend();
      const tip = container.querySelector(".trend-tip");
      if (!trend || !tip) return;
      const hit = ev.target && ev.target.closest ? ev.target.closest(".trend-hit") : null;
      if (!hit) { tip.classList.remove("show"); return; }
      const idx = Number(hit.getAttribute("data-trend-idx"));
      const row = trend.series[idx];
      if (!row) { tip.classList.remove("show"); return; }
      const val = Number(trend.config.value(row)) || 0;
      tip.innerHTML =
        `<div class="trend-tip-date">${escapeHtml(row.date)}</div>` +
        `<div class="trend-tip-main">${escapeHtml(trend.config.label + " " + trend.config.formatValue(val))}</div>` +
        `<div class="trend-tip-sub">${escapeHtml(trend.config.tipExtra(row))}</div>`;
      tip.classList.add("show");
      const rect = tip.parentElement.getBoundingClientRect();
      const tw = tip.offsetWidth || 150;
      let x = ev.clientX - rect.left;
      const minX = Math.min(tw / 2 + 4, rect.width / 2);
      const maxX = Math.max(rect.width - tw / 2 - 4, rect.width / 2);
      x = Math.max(minX, Math.min(maxX, x));
      tip.style.left = x.toFixed(1) + "px";
      tip.style.top = Math.min(rect.height - 2, Math.max(66, ev.clientY - rect.top - 10)).toFixed(1) + "px";
    });
    container.addEventListener("pointerleave", () => {
      const tip = container.querySelector(".trend-tip");
      if (tip) tip.classList.remove("show");
    });
    container.addEventListener("click", (ev) => {
      const hit = ev.target && ev.target.closest ? ev.target.closest(".trend-hit") : null;
      if (!hit) return;
      const trend = getTrend && getTrend();
      const date = hit.getAttribute("data-trend-date");
      if (trend && trend.onPick && date) trend.onPick(date);
    });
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
      el.emptyState.classList.remove("hidden");
      el.emptyText.textContent = state.allEvents.length
        ? "当前筛选没有匹配的明细"
        : "云端快照里还没有用量明细，先在桌面端同步一次";
      return;
    }
    el.detailTable.classList.remove("hidden");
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
        state.doubaoRecords.push({
          id: String(raw.id),
          timestamp_ms: ts,
          model: String(raw.model || ""),
          title: String(raw.title || ""),
          kind: doubaoKind(raw.kind, raw.model),
          source_code: String(raw.source_code || ""),
          source_name: String(raw.source_name || ""),
          cost_text: String(raw.cost_text || ""),
          original_cost_text: String(raw.original_cost_text || ""),
          discount_text: String(raw.discount_text || ""),
          category: Number(raw.category) || 0,
          points: cost.consumed,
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
    if (el.dStart) el.dStart.value = state.doubaoFilters.startDate;
    if (el.dEnd) el.dEnd.value = state.doubaoFilters.endDate;
    if (el.dAccount) el.dAccount.value = state.doubaoFilters.account;
    if (el.dType) el.dType.value = state.doubaoFilters.type;
    if (el.dSearch) el.dSearch.value = state.doubaoSearch;
    rebuildDoubaoModelOptions();
    persistQueryState();
  }

  function doubaoScopeRecords() {
    if (state.doubaoFilters.account === "all") return state.doubaoRecords;
    return state.doubaoRecords.filter((rec) => rec._accountId === state.doubaoFilters.account);
  }

  function rebuildDoubaoModelOptions() {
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
    if (f.startDate) n++;
    if (f.endDate) n++;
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

  function renderDoubaoModels(report) {
    if (!el.doubaoModelsHead || !el.doubaoModelsBody) return;
    if (el.doubaoModelsHint) {
      el.doubaoModelsHint.textContent = report.models.length > 6
        ? `点模型名可筛选明细 · 共 ${report.models.length} 个模型，列表可滚动`
        : "点模型名可筛选明细";
    }
    el.doubaoModelsHead.innerHTML =
      '<tr><th>模型</th><th class="num">消耗积分</th><th class="num">次数</th><th class="num">免费次数</th><th class="num">节省积分</th><th class="num">占比</th></tr>';
    if (!report.models.length) {
      el.doubaoModelsBody.innerHTML = '<tr><td colspan="6" class="empty-row">当前筛选没有豆包消耗</td></tr>';
      return;
    }
    el.doubaoModelsBody.innerHTML = report.models.map((row) => {
      const active = state.doubaoFilters.model === row.name ? " active" : "";
      const share = Math.max(0, Math.min(100, (Number(row.share) || 0) * 100));
      return (
        "<tr>" +
        `<td><button type="button" class="model-link${active}" data-model="${escapeHtml(row.name)}">${escapeHtml(row.name)}</button></td>` +
        `<td class="num">${row.points > 0 ? escapeHtml(R.formatPoints(row.points)) : "—"}</td>` +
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

  function renderDoubao() {
    if (!state.snap || !el.doubaoKpi) return;
    if (el.doubaoTabCount) {
      el.doubaoTabCount.textContent = state.doubaoRecords.length
        ? state.doubaoRecords.length.toLocaleString("en-US")
        : "";
    }
    const filterCount = activeDoubaoFilterCount();
    el.doubaoFilterBadge.textContent = filterCount ? `已筛选 ${filterCount} 项` : "全部明细";
    el.doubaoFilterBadge.classList.toggle("active", filterCount > 0);
    const records = buildDoubaoList();
    const report = R.buildDoubaoReport(records);
    state.doubaoCurrent = { records, report };
    const counts = report.counts;
    const paidCount = records.filter((rec) => Number(rec.points) > 0).length;

    const cells = [
      ["消耗积分", R.formatPoints(report.totalPoints), `${paidCount} 次计费`],
      ["节省积分", R.formatPoints(report.savedPoints), `免费 ${report.freeCount} 次`],
      ["使用记录", report.eventCount.toLocaleString("en-US"), ""],
      ["对话", counts.chat.toLocaleString("en-US"), ""],
      ["图片生成", counts.image.toLocaleString("en-US"), ""],
      ["视频生成", counts.video.toLocaleString("en-US"), ""],
    ];
    renderKpiCells(el.doubaoKpi, cells);

    const metaParts = [];
    metaParts.push(`模型 ${report.modelsCount} 个`);
    if (report.sources.length) metaParts.push(report.sources.map((row) => `${row.name} ${row.count}`).join(" · "));
    if (report.latestMs) metaParts.push(`最近记录 ${R.formatTime(report.latestMs)}`);
    if (state.doubaoRecords.length) metaParts.push(`本地缓存 ${state.doubaoRecords.length.toLocaleString("en-US")} 条（保留约 120 天）`);
    el.doubaoMeta.innerHTML = metaParts.map((text) => `<span>${escapeHtml(text)}</span>`).join("");

    renderDoubaoTrend(report);
    renderDoubaoModels(report);

    const showAccount = state.doubaoAccounts.length > 1;
    const columns = [
      { key: "date", label: "时间 (本地时间)", cls: "" },
      showAccount ? { key: "account", label: "账号", cls: "" } : null,
      { key: "type", label: "类型", cls: "" },
      { key: "model", label: "模型", cls: "" },
      { key: "title", label: "内容", cls: "" },
      { key: "source", label: "额度来源", cls: "" },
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
      cells.push(`<td class="num doubao-cost-cell">${costHtml}</td>`);
      return `<tr>${cells.join("")}</tr>`;
    }).join("");
  }

  function doubaoCsvCell(value) {
    const v = value === null || value === undefined ? "" : String(value);
    return /[",\r\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v;
  }

  function exportDoubaoCSV() {
    const cur = state.doubaoCurrent;
    if (!cur || !cur.records.length) return;
    const includeAccount = state.doubaoAccounts.length > 1;
    const header = ["时间(本地时间)", "类型", "模型", "内容", "额度来源", "额度来源编码", "消耗", "消耗积分", "节省积分", "原价", "折扣"];
    if (includeAccount) header.unshift("账号");
    const lines = [header.map(doubaoCsvCell).join(",")];
    for (const rec of cur.records) {
      const cells = [
        R.formatTime(rec.timestamp_ms),
        doubaoKindLabel(rec.kind),
        rec.model,
        rec.title,
        rec.source_name,
        rec.source_code,
        rec.cost_text,
        (Number(rec.points) || 0).toFixed(2),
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
      state.exportingCount = cur.records.length;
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
    toast(`已导出 ${cur.records.length.toLocaleString("en-US")} 条豆包明细`);
  }

  function switchView(view) {
    state.view = view === "doubao" ? "doubao" : "cursor";
    const isDoubao = state.view === "doubao";
    el.cursorView.classList.toggle("hidden", isDoubao);
    el.doubaoView.classList.toggle("hidden", !isDoubao);
    el.tabCursor.classList.toggle("active", !isDoubao);
    el.tabDoubao.classList.toggle("active", isDoubao);
    el.tabCursor.setAttribute("aria-selected", String(!isDoubao));
    el.tabDoubao.setAttribute("aria-selected", String(isDoubao));
    persistQueryState();
    renderBanner();
    renderFootNote();
    if (isDoubao) renderDoubao();
    else render();
  }

  /* ---------- 导出 ---------- */

  function exportCsv() {
    const cur = state.current;
    if (!cur || !cur.events.length) return;
    const includeAccount = state.accounts.length > 1;
    const selected = state.filters.account === "all"
      ? null
      : state.accounts.find((acc) => acc.id === state.filters.account);
    const label = selected ? selected.label || selected.id : "all";
    const day = R.eventDate(Date.now()).replace(/-/g, "");
    const csv = R.eventsToCsv(cur.events, cur.report.usdCnyRate, includeAccount);
    const filename = R.exportFilename(label, day);
    if (bridge) {
      state.exportingCount = cur.events.length;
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
    toast(`已导出 ${cur.events.length.toLocaleString("en-US")} 条明细`);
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

    el.tabCursor.addEventListener("click", () => switchView("cursor"));
    el.tabDoubao.addEventListener("click", () => switchView("doubao"));

    el.fStart.addEventListener("change", () => {
      state.filters.startDate = el.fStart.value;
      persistQueryState();
      render();
    });
    el.fEnd.addEventListener("change", () => {
      state.filters.endDate = el.fEnd.value;
      persistQueryState();
      render();
    });
    el.fAccount.addEventListener("change", () => {
      state.filters.account = el.fAccount.value;
      rebuildModelOptions();
      persistQueryState();
      render();
    });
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
        render();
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
        renderDoubao();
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
    wireTrendEvents(el.cursorTrend, () => state.cursorTrend);
    wireTrendEvents(el.doubaoTrend, () => state.doubaoTrend);

    let resizeTimer = 0;
    window.addEventListener("resize", () => {
      if (!state.snap) return;
      clearTimeout(resizeTimer);
      resizeTimer = setTimeout(() => {
        if (state.view === "doubao") renderDoubao();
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

    el.dStart.addEventListener("change", () => {
      state.doubaoFilters.startDate = el.dStart.value;
      persistQueryState();
      renderDoubao();
    });
    el.dEnd.addEventListener("change", () => {
      state.doubaoFilters.endDate = el.dEnd.value;
      persistQueryState();
      renderDoubao();
    });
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

    if (el.syncBtn) {
      el.syncBtn.addEventListener("click", () => {
        if (!bridge || state.syncing) return;
        onDesktopSyncState(true);
        bridge.send({ type: "sync" });
      });
    }
  }

  /* ---------- 启动 ---------- */

  async function boot() {
    initThemeSwitch();
    bindEvents();
    if (DESKTOP) {
      if (el.brandSub) el.brandSub.textContent = "Cursor 余量 · 桌面端";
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
      const snap = await api("/api/snapshot");
      enterApp(snap);
    } catch (err) {
      showLogin();
      if (err.status !== 401) showLoginError(err.message || "无法加载数据");
    }
  }

  boot();
})();