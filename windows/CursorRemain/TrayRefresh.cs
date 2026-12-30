using CursorTokenCore;

namespace CursorRemain;

sealed partial class TrayContext
{
    async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RefreshCollectorLeaseAsync();
                await RefreshAll();
                _ = TryReconcileAsync(save: true);
                TrimProcessMemory();
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { CrashLog.Write(ex); }
            if (ct.IsCancellationRequested) break;
            if (_refreshNow)
            {
                _refreshNow = false;
                continue;
            }
            var minutes = Math.Max(1, _config.RefreshIntervalMinutes);
            var delay = TimeSpan.FromSeconds(Math.Max(60, minutes * 60));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _delayCts = linked;
            try { await Task.Delay(delay, linked.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            finally
            {
                if (ReferenceEquals(_delayCts, linked)) _delayCts = null;
            }
            _refreshNow = false;
        }
    }

    /// <summary>FallbackToken: 首选凭证 401 时的备用凭证（网页会话失效就退回 session token，反之亦然）。</summary>
    sealed record RefreshTarget(string Id, string Token, string Provider, bool TokenDecryptFailed, string FallbackToken = "", bool IncludeDoubaoUsage = false, string Label = "");
    sealed record RefreshOutcome(string Id, string Provider, UsageSnapshot? Snap, string? Error, bool AuthError, string Stamp,
        bool DoubaoUsageAttempted = false, bool DoubaoUsageOk = false, double? AvailablePoints = null, List<DoubaoQuotaDetail>? QuotaDetails = null);

    /// <summary>Doubao refreshes the quota about every 5 minutes; manual refresh ignores this.</summary>
    static readonly TimeSpan DoubaoMinInterval = TimeSpan.FromMinutes(5);
    static readonly TimeSpan DoubaoDetailsInterval = TimeSpan.FromMinutes(30);
    static readonly TimeSpan DoubaoDetailsRetry = TimeSpan.FromMinutes(5);
    readonly DoubaoClient _doubaoClient = new();
    readonly Dictionary<string, DateTimeOffset> _doubaoNextFetch = new(StringComparer.Ordinal);
    readonly Dictionary<string, DateTimeOffset> _doubaoDetailsNextFetch = new(StringComparer.Ordinal);
    /// <summary>真实用户名只拉一次；失败后不跟着每轮额度刷新反复拉整页 HTML。</summary>
    readonly HashSet<string> _doubaoNameTried = new(StringComparer.Ordinal);
    UsageSnapshot? _doubaoUsage;
    string? _doubaoError;
    string? _doubaoUpdated;
    string? _doubaoOutcomeId;
    bool _collectorPrimary = true;
    string _collectorNote = "";
    readonly Dictionary<string, DateTimeOffset> _cursorEventsNextFetch = new(StringComparer.Ordinal);
    static readonly TimeSpan CursorEventsInterval = TimeSpan.FromMinutes(30);
    bool ShouldCollectDetails => !_config.CloudLoggedIn || !_config.SyncEnabled || _collectorPrimary;
    public string CollectorStatusText => !_config.CloudLoggedIn || !_config.SyncEnabled ? "未登录云同步，本机暂存" : (_collectorPrimary ? "本机正在采集" : (_collectorNote.Length > 0 ? _collectorNote + "（本机待命）" : "其他设备正在采集（本机待命）"));

    async Task RefreshAll()
    {
        var generation = Interlocked.Increment(ref _refreshGeneration);
        var forced = _refreshNow;
        var collect = ShouldCollectDetails;
        // 刷新前先抓一次 Gork Build 实时登录态，把最新快照（含续期后的 token）回写到对应账号。
        Dictionary<string, string>? liveSnapshot = null;
        string? liveDb = null;
        try
        {
            var install = CursorAuth.ResolveTarget();
            if (install is not null)
            {
                liveDb = install.StateDb;
                var captured = CursorAuth.CaptureSnapshot(install.StateDb);
                if (CursorAuth.CleanSnapshot(captured) is not null) liveSnapshot = captured;
            }
        }
        catch (Exception ex) { CrashLog.Write(ex); }
        var allTargets = _config.Accounts
            .Select(a =>
            {
                // Gork Build 账号优先用网页会话查额度：客户端重新登录会轮换 session token，
                // 网页 Cookie 还能继续用，不会因为一次重新登录就把明细打空。
                var hasWeb = a.Provider == AccountProvider.Cursor && !string.IsNullOrWhiteSpace(a.WebToken);
                var includeDoubaoUsage = collect && a.Provider == AccountProvider.Doubao
                    && (forced || DoubaoFetchAllowed(_doubaoDetailsNextFetch, a.Id));
                return new RefreshTarget(a.Id, hasWeb ? a.WebToken : a.Token, a.Provider, a.TokenDecryptFailed, hasWeb ? a.Token : "", includeDoubaoUsage, a.DisplayLabel);
            })
            .ToList();
        if (allTargets.Count == 0)
        {
            _usage = null;
            _error = "未配置 Token，请打开设置粘贴";
            _updated = null;
            _doubaoUsage = null;
            _doubaoError = null;
            _doubaoUpdated = null;
            UpdateUi();
            return;
        }
        var activeId = _config.ActiveAccountId;
        var cursorTargets = allTargets.Where(a => a.Provider != AccountProvider.Doubao).ToList();
        var doubaoTargets = allTargets.Where(a => a.Provider == AccountProvider.Doubao)
            .Where(a => forced || DoubaoFetchAllowed(_doubaoNextFetch, a.Id))
            .ToList();
        // 先把展示账号拉一遍，圆环/悬浮窗的数字不必等其它账号排队。
        var activeTarget = cursorTargets.FirstOrDefault(a => a.Id == (_config.DisplayAccount?.Id ?? activeId))
            ?? cursorTargets.FirstOrDefault(a => a.Id == activeId);
        var others = cursorTargets.Where(a => a.Id != activeTarget?.Id).ToList();

        var outcomes = new List<RefreshOutcome>();
        if (activeTarget is { Id: { Length: > 0 } })
        {
            var activeOutcome = await FetchOne(activeTarget);
            ApplyActiveOutcome(activeOutcome, generation);
            outcomes.Add(activeOutcome);
        }

        if (others.Count > 0)
        {
            var otherOutcomes = await BoundedWork.MapAsync(others, async acc =>
            {
                var o = await FetchOne(acc);
                ApplyActiveOutcome(o, generation);
                return o;
            });
            outcomes.AddRange(otherOutcomes);
        }

        if (doubaoTargets.Count > 0)
        {
            var doubaoOutcomes = await BoundedWork.MapAsync(doubaoTargets, async acc => await FetchOne(acc));
            outcomes.AddRange(doubaoOutcomes);
            var now = DateTimeOffset.UtcNow;
            var interval = DoubaoMinInterval > TimeSpan.FromMinutes(Math.Max(1, _config.RefreshIntervalMinutes))
                ? DoubaoMinInterval
                : TimeSpan.FromMinutes(Math.Max(1, _config.RefreshIntervalMinutes));
            foreach (var o in doubaoOutcomes)
            {
                _doubaoNextFetch[o.Id] = now + interval;
                if (o.DoubaoUsageAttempted)
                    _doubaoDetailsNextFetch[o.Id] = now + (o.DoubaoUsageOk ? DoubaoDetailsInterval : DoubaoDetailsRetry);
            }
        }

        var notices = new List<(string Title, string Body, bool Warn)>();
        // 账号还没有名字时补一次真实用户名（豆包昵称在 /chat 页面的 SSR 数据里）。
        var doubaoIdentityFills = await FetchMissingDoubaoIdentities();
        // 内存当前账号集合是结构权威：后台刷新从磁盘重建副本时，不能把本轮之前已删除的账号带回。
        var authoritativeIds = _config.Accounts.Select(a => a.Id).ToList();
        AppConfig cfg;
        try
        {
            cfg = ConfigStore.Update(live =>
            {
                if (liveSnapshot is not null)
                    CursorAuth.SyncSnapshotToConfig(live, liveSnapshot, liveDb);
                foreach (var o in outcomes)
                {
                    var acc = live.Accounts.FirstOrDefault(a => a.Id == o.Id);
                    if (acc is null) continue;
                    if (acc.IsDoubao)
                    {
                        if (o.Snap is { } doubaoSnap)
                        {
                            live.ApplySnapshot(o.Id, doubaoSnap.MembershipType, doubaoSnap.RemainingPercent, "", o.Stamp, availablePoints: o.AvailablePoints, quotaDetails: o.QuotaDetails);
                            acc.AuthErrorNotified = false;
                            // No billing cycle for Doubao, so exhaustion-risk alerts stay off this release.
                            foreach (var n in AlertLogic.Evaluate(live, acc, doubaoSnap, exhaustionRisk: false))
                                notices.Add((n.Title, n.Body, false));
                        }
                        else if (o.Error is not null)
                        {
                            live.ApplySnapshot(o.Id, error: o.Error, updatedAt: o.Stamp);
                            if (o.AuthError && !acc.AuthErrorNotified)
                            {
                                acc.AuthErrorNotified = true;
                                if (live.NotifyEnabled)
                                {
                                    var body = string.IsNullOrEmpty(acc.DisplayLabel) ? o.Error : $"账号「{acc.DisplayLabel}」：{o.Error}";
                                    notices.Add(("豆包登录已失效", body, true));
                                }
                            }
                        }
                        continue;
                    }
                    if (o.Snap is { } snap)
                    {
                        AccountValidity.ApplyEndOverride(snap, acc);
                        live.ApplySnapshot(o.Id, snap.MembershipType, snap.RemainingPercent, "", o.Stamp, snap.BillingCycleStart, AccountValidity.StoredCycleEnd(snap), authFailed: false);
                        acc.AuthErrorNotified = false;
                        foreach (var n in AlertLogic.Evaluate(live, acc, snap))
                            notices.Add((n.Title, n.Body, false));
                    }
                    else if (o.Error is not null)
                    {
                        live.ApplySnapshot(o.Id, error: o.Error, updatedAt: o.Stamp, authFailed: o.AuthError ? true : (bool?)null);
                        if (o.AuthError && !acc.AuthErrorNotified)
                        {
                            acc.AuthErrorNotified = true;
                            if (live.NotifyEnabled)
                            {
                                var body = string.IsNullOrEmpty(acc.DisplayLabel) ? o.Error : $"账号「{acc.DisplayLabel}」：{o.Error}";
                                notices.Add(("Token 需要更新", body, true));
                            }
                        }
                    }
                }
                live.SyncLegacyFields();
                foreach (var (id, identity) in doubaoIdentityFills)
                {
                    var acc = live.Accounts.FirstOrDefault(a => a.Id == id && a.IsDoubao);
                    if (acc is null) continue;
                    if (string.IsNullOrWhiteSpace(acc.Label) && !string.IsNullOrWhiteSpace(identity.Name))
                        acc.Label = identity.Name;
                    var avatar = Account.SanitizeAvatarUrl(identity.AvatarUrl);
                    if (avatar.Length > 0 && acc.AvatarUrl != avatar) acc.AvatarUrl = avatar;
                }
            }, liveAccountIds: authoritativeIds);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            cfg = _config;
        }

        _config = cfg;
        var doubaoIds = cfg.DoubaoAccounts.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var key in _doubaoDetailsNextFetch.Keys.Where(k => !doubaoIds.Contains(k)).ToList())
            _doubaoDetailsNextFetch.Remove(key);
        var active = outcomes.FirstOrDefault(o => o.Id == cfg.ActiveAccountId && o.Provider != AccountProvider.Doubao);
        if (active is not null) ApplyActiveOutcome(active, generation);
        else if (cfg.CursorAccounts.Count == 0)
        {
            _usage = null;
            _error = cfg.HasAnyAccount ? "未添加 Gork Build 账号" : "未配置 Token，请打开设置粘贴";
            _updated = null;
        }
        var doubao = outcomes.FirstOrDefault(o => o.Id == cfg.ActiveDoubaoAccount?.Id);
        if (doubao is not null) ApplyDoubaoOutcome(doubao);
        else if (cfg.ActiveDoubaoAccount is null) { _doubaoUsage = null; _doubaoError = null; _doubaoUpdated = null; }
        UpdateUi();
        if (collect)
        {
            await SyncCursorEventsAsync(outcomes);
            UpdateUi();
        }
        OnUi(() =>
        {
            foreach (var n in notices)
                _icon.ShowBalloonTip(n.Warn ? 5000 : 4000, n.Title, n.Body, n.Warn ? ToolTipIcon.Warning : ToolTipIcon.Info);
            if (_settings is { IsDisposed: false }) _settings.FinishAccountCheck(!_refreshNow);
        });
    }

    /// <summary>豆包账号真实用户名：从 `/chat` 页面的 SSR 数据里补，每个账号只试一次。</summary>
    async Task<Dictionary<string, DoubaoIdentity>> FetchMissingDoubaoIdentities()
    {
        var fills = new Dictionary<string, DoubaoIdentity>(StringComparer.Ordinal);
        foreach (var acc in _config.DoubaoAccounts)
        {
            if (!string.IsNullOrWhiteSpace(acc.Label) && !string.IsNullOrWhiteSpace(acc.AvatarUrl)) continue;
            if (acc.TokenDecryptFailed || string.IsNullOrWhiteSpace(acc.Token)) continue;
            if (!_doubaoNameTried.Add(acc.Id)) continue;
            try
            {
                var identity = await _doubaoClient.FetchAccountIdentity(acc.Token, 20);
                if (!string.IsNullOrWhiteSpace(identity.Name) || !string.IsNullOrWhiteSpace(identity.AvatarUrl))
                    fills[acc.Id] = identity;
            }
            catch
            {
                // 名字/头像只是展示项，失败保持套餐名兜底，不打扰用户。
            }
        }
        return fills;
    }

    void ApplyActiveOutcome(RefreshOutcome o, long generation)
    {
        if (o.Provider == AccountProvider.Doubao) return;
        // 展示账号（不一定是当前账号）的结果才允许刷新圆环/悬浮窗，否则托盘和弹窗会各说各话。
        var displayId = _config.DisplayAccount?.Id ?? _config.ActiveAccountId;
        if (!RefreshGeneration.ShouldApply(o.Id, displayId, generation, Volatile.Read(ref _refreshGeneration)))
            return;
        if (o.Snap is { } snap) { _usage = snap; _error = null; _updated = o.Stamp; }
        else if (o.Error is not null) { _usage = null; _error = o.Error; _updated = o.Stamp; }
        UpdateUi();
    }

    static bool DoubaoFetchAllowed(Dictionary<string, DateTimeOffset> next, string id) =>
        !next.TryGetValue(id, out var at) || DateTimeOffset.UtcNow >= at;

    // Only the active Doubao account's own result may paint the flyout block.
    UsageSnapshot? CurrentDoubaoUsage => _doubaoOutcomeId == _config.ActiveDoubaoAccountId ? _doubaoUsage : null;
    string? CurrentDoubaoError => _doubaoOutcomeId == _config.ActiveDoubaoAccountId ? _doubaoError : null;
    string? CurrentDoubaoUpdated => _doubaoOutcomeId == _config.ActiveDoubaoAccountId ? _doubaoUpdated : null;

    void ApplyDoubaoOutcome(RefreshOutcome o)
    {
        _doubaoOutcomeId = o.Id;
        if (o.Snap is { } snap) { _doubaoUsage = snap; _doubaoError = null; }
        else if (o.Error is not null) { _doubaoUsage = null; _doubaoError = o.Error; }
        _doubaoUpdated = o.Stamp;
    }

    async Task<RefreshOutcome> FetchOne(RefreshTarget acc)
    {
        var stamp = AccountSync.NowIso();
        if (acc.TokenDecryptFailed)
            return new RefreshOutcome(acc.Id, acc.Provider, null, TokenProtector.DecryptFailedMessage, false, stamp);
        if (string.IsNullOrWhiteSpace(acc.Token))
            return new RefreshOutcome(acc.Id, acc.Provider, null,
                acc.Provider == AccountProvider.Doubao ? "未配置豆包 Cookie，请重新登录" : "未配置 Token，请打开设置粘贴",
                false, stamp);
        if (acc.Provider == AccountProvider.Doubao)
        {
            try
            {
                var snap = await _doubaoClient.FetchQuota(acc.Token, 20);
                if (ShouldCollectDetails) RecordHistorySnapshot(snap, acc.Id);
                double? availablePoints = null;
                List<DoubaoQuotaDetail>? quotaDetails = null;
                try
                {
                    var balance = await _doubaoClient.FetchAvailablePoints(acc.Token, 20);
                    availablePoints = balance.Points;
                    quotaDetails = balance.QuotaDetails;
                }
                catch (CursorApiException err)
                {
                    CrashLog.Write(new Exception($"豆包可用积分获取失败（{acc.Id}）：{err.Message}"));
                }
                catch (Exception ex)
                {
                    CrashLog.Write(new Exception($"豆包可用积分获取失败（{acc.Id}）：{ex.Message}"));
                }
                var detailsAttempted = false;
                var detailsOk = false;
                if (acc.IncludeDoubaoUsage)
                {
                    detailsAttempted = true;
                    try
                    {
                        var details = await _doubaoClient.FetchUsageDetails(acc.Token, acc.Id, 20, label: acc.Label);
                        detailsOk = details.Error is null && !details.AuthError;
                        if (!detailsOk)
                            CrashLog.Write(new Exception($"豆包使用明细刷新失败（{acc.Id}）：{details.Error ?? "登录状态失效"}"));
                    }
                    catch (Exception ex)
                    {
                        CrashLog.Write(ex);
                    }
                }
                return new RefreshOutcome(acc.Id, acc.Provider, snap, null, false, stamp, detailsAttempted, detailsOk, availablePoints, quotaDetails);
            }
            catch (CursorApiException err)
            {
                return new RefreshOutcome(acc.Id, acc.Provider, null, err.Message, err.IsAuthError, stamp);
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex);
                return new RefreshOutcome(acc.Id, acc.Provider, null, "刷新失败：" + ex.Message, false, stamp);
            }
        }
        var candidates = new List<string> { acc.Token };
        if (!string.IsNullOrWhiteSpace(acc.FallbackToken) && acc.FallbackToken != acc.Token)
            candidates.Add(acc.FallbackToken);
        CursorApiException? lastError = null;
        foreach (var candidate in candidates)
        {
            try
            {
                var snap = await _client.FetchUsageSummary(candidate, 20);
                if (ShouldCollectDetails) RecordHistorySnapshot(snap, acc.Id);
                return new RefreshOutcome(acc.Id, acc.Provider, snap, null, false, stamp);
            }
            catch (CursorApiException err)
            {
                lastError = err;
                if (!err.IsAuthError) break;
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex);
                return new RefreshOutcome(acc.Id, acc.Provider, null, "刷新失败：" + ex.Message, false, stamp);
            }
        }
        return new RefreshOutcome(acc.Id, acc.Provider, null, lastError?.Message ?? "刷新失败", lastError?.IsAuthError ?? false, stamp);
    }
    static void RecordHistorySnapshot(UsageSnapshot snap, string accountId)
    {
        var point = new HistoryPoint(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0,
            Math.Round(snap.RemainingPercent, 2, MidpointRounding.AwayFromZero),
            snap.AutoPercentUsed is { } auto ? Math.Round(auto, 2, MidpointRounding.AwayFromZero) : null,
            snap.ApiPercentUsed is { } api ? Math.Round(api, 2, MidpointRounding.AwayFromZero) : null);
        CloudUsageCache.RecordHistory(accountId, point);
    }

    async Task CollectorLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RefreshCollectorLeaseAsync();
                await Task.Delay(TimeSpan.FromSeconds(40), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { CrashLog.Write(ex); }
        }
    }

    async Task RefreshCollectorLeaseAsync()
    {
        if (!_config.CloudLoggedIn || !_config.SyncEnabled)
        {
            _collectorPrimary = true;
            _collectorNote = "";
            return;
        }
        var snapshot = _config;
        var beforeAccess = snapshot.CloudAccessToken;
        var beforeRefresh = snapshot.CloudRefreshToken;
        var lease = await CloudSync.ClaimCollectorAsync(snapshot);
        if (!string.IsNullOrEmpty(snapshot.CloudAccessToken) && snapshot.CloudAccessToken != beforeAccess
            || !string.IsNullOrEmpty(snapshot.CloudRefreshToken) && snapshot.CloudRefreshToken != beforeRefresh)
        {
            try
            {
                var access = snapshot.CloudAccessToken;
                var refresh = snapshot.CloudRefreshToken;
                ConfigStore.Update(live =>
                {
                    live.CloudAccessToken = access;
                    live.CloudRefreshToken = refresh;
                });
            }
            catch (Exception ex) { CrashLog.Write(ex); }
        }
        if (beforeAccess.Length > 0 && !snapshot.CloudLoggedIn)
        {
            _collectorPrimary = true;
            _collectorNote = "登录已过期，请重新登录";
            CloudSync.ClearSession(_config);
            try { ConfigStore.Save(_config); } catch (Exception ex) { CrashLog.Write(ex); }
            OnUi(() =>
            {
                _settings?.RefreshCloudUi();
                UpdateUi();
            });
            return;
        }
        var became = _collectorPrimary != lease.Acquired;
        _collectorPrimary = lease.Acquired;
        _collectorNote = lease.Acquired ? "" : lease.Message;
        if (became)
        {
            RequestRefresh();
            OnUi(() =>
            {
                _settings?.RefreshCloudUi();
                if (_settings is { IsDisposed: false }) _settings.RefreshCollectorUi();
            });
        }
    }

    async Task SyncCursorEventsAsync(List<RefreshOutcome> outcomes)
    {
        if (!ShouldCollectDetails) return;
        var now = DateTimeOffset.UtcNow;
        var nowMs = now.ToUnixTimeMilliseconds();
        foreach (var acc in _config.CursorAccounts.ToList())
        {
            if (UsageParser.IsXMembership(acc.MembershipType)) continue;
            if (_cursorEventsNextFetch.TryGetValue(acc.Id, out var due) && now < due) continue;
            _cursorEventsNextFetch[acc.Id] = now + CursorEventsInterval;
            var token = (acc.Token ?? "").Trim();
            if (token.Length == 0) continue;
            var snap = outcomes.FirstOrDefault(o => o.Id == acc.Id)?.Snap;
            var eventState = CloudUsageCache.GetEventState(acc.Id);
            var watermark = eventState.WatermarkMs;
            var window = UsageEvents.ResolveSyncWindow(
                snap?.BillingCycleStart,
                snap?.BillingCycleEnd,
                snap?.BillingCycleEndOverridden == true,
                snap?.ApiBillingCycleEnd,
                nowMs,
                watermark);
            var teamId = snap is null ? -1 : UsageParser.TeamId(snap.Raw);
            int? userId = null;
            var uid = snap is null ? -1 : UsageParser.UserId(snap.Raw);
            if (uid <= 0
                && int.TryParse(eventState.OwningUser, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var metaUid)
                && metaUid > 0)
            {
                uid = metaUid;
            }
            if (uid > 0) userId = uid;
            try
            {
                var fetched = await _client.FetchUsageEvents(
                    token,
                    window.StartMs,
                    window.EndMs,
                    teamId > 0 ? teamId : null,
                    userId,
                    window.StopAtMs,
                    ct: _cts.Token);
                var cutoff = nowMs - UsageEvents.RetentionDays * 86_400_000L;
                CloudUsageCache.RecordEvents(acc.Id, false, fetched.events, userId, cutoff);
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested) { }
            catch (Exception ex) { CrashLog.Write(ex); }
        }
    }

}
