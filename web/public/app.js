/* Cursor 余量 · 用量明细 Web 原型页面逻辑 */
(function () {
  "use strict";

  const R = window.CRReport;
  const $ = (sel) => document.querySelector(sel);
  // 桌面端（WKWebView / WebView2）会注入 window.CRDesktop；线上浏览器模式没有这个对象
  const bridge = window.CRDesktop && window.CRDesktop.isDesktop ? window.CRDesktop : null;
  const DESKTOP = Boolean(bridge);

  const el = {
    loadingView: $("#loading-view"),
    loginView: $("#login-view"),
    appView: $("#app-view"),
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
  };

  const state = {
    snap: null,
    accounts: [],
    allEvents: [],
    eventsByAccount: new Map(),
    activeAccountId: "",
    filters: { account: "all", startDate: "", endDate: "", kind: "", category: "", model: "", cloud: "" },
    search: "",
    sort: { key: "date", dir: "desc" },
    modelNames: [],
    current: null,
    desktop: false,
    syncing: false,
    exportingCount: 0,
  };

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

    if (keepView) {
      // 同步完推送新快照时保留筛选/排序/搜索，只校验选项是否还有效
      if (state.filters.account !== "all" && !state.accounts.some((acc) => acc.id === state.filters.account)) {
        state.filters.account = "all";
      }
      el.fAccount.value = state.filters.account;
      rebuildModelOptions();
    } else {
      // 手机端默认收起筛选，先看 KPI 与明细；桌面端默认展开
      el.filterBox.open = !(window.matchMedia && window.matchMedia("(max-width: 760px)").matches);
      resetFiltersToUi();
    }

    // 顶部提示
    let banner = "";
    if (snap.storage === "envelope") {
      banner = "当前云同步是端到端加密信封模式，服务器读不到明细。请到桌面端设置里把「服务器保存明细」打开后再刷新。";
    } else if (!state.accounts.length) {
      banner = "还没有可查看的 Cursor 账号，先在桌面端添加账号。";
    } else if (!state.allEvents.length) {
      banner = state.desktop
        ? "本机还没有用量明细，点右上角「同步」拉取一次。"
        : "云端快照里还没有用量明细，先在桌面端「设置 → 云同步」同步一次。";
    }
    el.banner.textContent = banner;
    el.banner.classList.toggle("hidden", !banner);

    renderHeader();
    if (el.loadingView) el.loadingView.classList.add("hidden");
    el.loginView.classList.add("hidden");
    el.appView.classList.remove("hidden");
    render();
  }

  function resetFiltersToUi() {
    state.filters = { account: "all", startDate: "", endDate: "", kind: "", category: "", model: "", cloud: "" };
    state.search = "";
    state.sort = { key: "date", dir: "desc" };
    el.fStart.value = "";
    el.fEnd.value = "";
    el.fAccount.value = "all";
    el.fKind.value = "";
    el.fCategory.value = "";
    el.fCloud.value = "";
    el.fSearch.value = "";
    rebuildModelOptions();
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
    renderModels(report);
    renderDetails(report, sorted, hasUser);
  }

  function renderHeader() {
    const snap = state.snap;
    if (!snap) return;
    const updatedMs = R.parseIsoMs(snap.updated_at);
    const fetchedMs = R.parseIsoMs(snap.fetched_at);
    if (state.desktop) {
      el.syncStamp.textContent = fetchedMs ? "本机数据 · " + R.formatTime(fetchedMs) : "本机数据";
      el.footNote.textContent = "桌面端内嵌视图 · 数据来自本机明细缓存（保留 120 天）· 用量图与账号对比在「用量报表」窗口";
      return;
    }
    if (snap.storage === "local") {
      el.syncStamp.textContent = fetchedMs ? "本地数据 · " + R.formatTime(fetchedMs) : "本地数据";
    } else {
      el.syncStamp.textContent = updatedMs ? "云端更新 " + R.formatTime(updatedMs) : "云端数据";
    }
    const parts = ["Web 原型 v0.1", "数据来自云同步快照（服务端保留近 21 天）"];
    if (fetchedMs) parts.push("拉取于 " + R.formatTime(fetchedMs));
    parts.push("同步、用量图与账号对比仍在桌面端");
    el.footNote.textContent = parts.join(" · ");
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
    el.kpi.innerHTML = cells
      .map(([label, value]) => `<div class="kpi"><div class="kpi-label">${escapeHtml(label)}</div><div class="kpi-value">${escapeHtml(value)}</div></div>`)
      .join("");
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
    el.detailHint.textContent = activeFilterCount() > 0 ? "已按条件筛选" : "点表头可排序";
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

  /* ---------- 事件绑定 ---------- */

  function bindEvents() {
    el.loginForm.addEventListener("submit", onLoginSubmit);
    el.logoutBtn.addEventListener("click", onLogout);

    el.fStart.addEventListener("change", () => {
      state.filters.startDate = el.fStart.value;
      render();
    });
    el.fEnd.addEventListener("change", () => {
      state.filters.endDate = el.fEnd.value;
      render();
    });
    el.fAccount.addEventListener("change", () => {
      state.filters.account = el.fAccount.value;
      rebuildModelOptions();
      render();
    });
    el.fKind.addEventListener("change", () => {
      state.filters.kind = el.fKind.value;
      render();
    });
    el.fCategory.addEventListener("change", () => {
      state.filters.category = el.fCategory.value;
      render();
    });
    el.fModel.addEventListener("change", () => {
      state.filters.model = el.fModel.value;
      render();
    });
    el.fCloud.addEventListener("change", () => {
      state.filters.cloud = el.fCloud.value;
      render();
    });

    let searchTimer = 0;
    el.fSearch.addEventListener("input", () => {
      clearTimeout(searchTimer);
      searchTimer = setTimeout(() => {
        state.search = el.fSearch.value.trim();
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
      render();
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
      render();
    });

    el.exportBtn.addEventListener("click", exportCsv);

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