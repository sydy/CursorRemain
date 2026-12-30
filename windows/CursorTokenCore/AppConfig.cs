using System.Collections.Concurrent;
using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace CursorTokenCore;

public static class AccountProvider
{
    public const string Cursor = "cursor";
    public const string Doubao = "doubao";

    public static string Sanitize(string? raw) =>
        RustCore.String("sanitize_provider", new { input = raw ?? "" });
}

public sealed class Account
{
    public string Id { get; set; } = "";
    /// <summary><c>cursor</c> (default) or <c>doubao</c>. Missing in old configs means cursor.</summary>
    public string Provider { get; set; } = AccountProvider.Cursor;
    public string Label { get; set; } = "";
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public bool PasswordDecryptFailed { get; set; }
    public string StoredPassword { get; set; } = "";
    public string Token { get; set; } = "";
    public string MembershipType { get; set; } = "";
    public string AccountKind { get; set; } = AccountValidity.LongTerm;
    public string TempStartAt { get; set; } = "";
    public int TempValidDays { get; set; }
    public int TempValidHours { get; set; }
    public double? LastRemaining { get; set; }
    /// <summary>Doubao real remaining points from quota_balance/detail (total_remaining_amount).</summary>
    public double? AvailablePoints { get; set; }
    /// <summary>Doubao unexpired quota grants from quota_balance/detail (groups[].items[]).</summary>
    public List<DoubaoQuotaDetail> QuotaDetails { get; set; } = [];
    public string LastError { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public string UsageUpdatedAt { get; set; } = "";
    public string SyncUpdatedAt { get; set; } = "";
    public string LabelUpdatedAt { get; set; } = "";
    public List<int> AlertNotifiedLevels { get; set; } = [];
    public bool AuthErrorNotified { get; set; }
    public bool ExhaustionNotified { get; set; }
    public bool LowQuotaNotified { get; set; }
    /// <summary>True when the on-disk <c>enc:v1:</c> blob could not be decrypted. <see cref="Token"/> is empty; <see cref="StoredToken"/> keeps the blob so a save cannot clobber it.</summary>
    public bool TokenDecryptFailed { get; set; }
    public string StoredToken { get; set; } = "";
    /// <summary>最近一次从 Gork Build 抓到的完整 <c>cursorAuth/*</c> 登录态快照（JSON，本地落盘时用 TokenProtector 加密，不参与云同步）。</summary>
    public string AuthSnapshot { get; set; } = "";
    public bool AuthSnapshotDecryptFailed { get; set; }
    public string StoredAuthSnapshot { get; set; } = "";
    /// <summary>网页会话（cursor.com Cookie 里的 WorkosCursorSessionToken），查额度/明细用，和写回客户端的 <see cref="Token"/> 分开存。</summary>
    public string WebToken { get; set; } = "";
    /// <summary>最近一次刷新被判 401。界面要显式提示，而不是继续显示上次的百分比。</summary>
    public bool AuthFailed { get; set; }
    public double ActualCny { get; set; }
    public string Channel { get; set; } = "";
    public string BillingCycleStart { get; set; } = "";
    public string BillingCycleEnd { get; set; } = "";
    public string ReportStartDate { get; set; } = "";
    public string ReportEndDate { get; set; } = "";
    /// <summary>Doubao only: real avatar from the web SSR (<c>accountInfo.data.avatar_url</c>). Empty for Cursor accounts.</summary>
    public string AvatarUrl { get; set; } = "";

    /// <summary>Avatar accepts an absolute http(s) URL; anything else becomes empty.</summary>
    public static string SanitizeAvatarUrl(string? raw)
    {
        var url = (raw ?? "").Trim();
        var lower = url.ToLowerInvariant();
        return lower.StartsWith("http://", StringComparison.Ordinal) || lower.StartsWith("https://", StringComparison.Ordinal) ? url : "";
    }

    public string DisplayLabel
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Label)) return Label.Trim();
            if (!string.IsNullOrWhiteSpace(Email)) return Email.Trim();
            if (!string.IsNullOrWhiteSpace(MembershipType)) return MembershipType.Trim();
            var aid = Id.Trim();
            if (IsDoubao) return "豆包账号";
            if (aid.StartsWith("tok_")) return "未命名账号";
            if (aid.Length > 14) return aid[..12] + "…";
            return aid.Length == 0 ? "未命名账号" : aid;
        }
    }

    public string Caption(bool isActive)
    {
        var parts = new List<string> { DisplayLabel };
        var memb = MembershipType.Trim();
        if (memb.Length > 0 && !memb.Equals(DisplayLabel, StringComparison.OrdinalIgnoreCase)) parts.Add(memb);
        if (IsTemporary) parts.Add("临时");
        if (LastRemaining is { } r) parts.Add($"剩余 {r:0}%");
        if (!string.IsNullOrWhiteSpace(LastError) && LastRemaining is null) parts.Add("已失效");
        var text = string.Join(" · ", parts);
        if (isActive) text += "  (当前)";
        return text;
    }

    public bool IsDoubao => Provider == AccountProvider.Doubao;
    public bool IsCursor => !IsDoubao;
    /// <summary>Doubao accounts are never "temporary": hint cache and validity UI do not apply.</summary>
    public bool IsTemporary => IsCursor && AccountValidity.IsTemporary(this);
}

public sealed class AppConfig
{
    public string SessionToken { get; set; } = "";
    public List<Account> Accounts { get; set; } = [];
    public string ActiveAccountId { get; set; } = "";
    public string ActiveAccountUpdatedAt { get; set; } = "";
    /// <summary>Which Doubao account the flyout shows. Local only; never part of cloud sync.</summary>
    public string ActiveDoubaoAccountId { get; set; } = "";
    /// <summary>
    /// 展示账号（托盘圆环 + 悬浮窗主卡 + 提示文字）的手动指定 id。本地设置、不参与云同步；
    /// 空 = 跟随当前账号。和 <see cref="ActiveAccountId"/> 分开存，切当前账号不会把展示源带走。
    /// </summary>
    public string TrayAccountId { get; set; } = "";
    public Dictionary<string, string> SettingsFieldUpdatedAt { get; set; } = new(StringComparer.Ordinal);
    public int RefreshIntervalMinutes { get; set; } = 10;
    public int LowQuotaThreshold { get; set; } = 20;
    public List<int> AlertThresholds { get; set; } = [50, 20, 5];
    public bool NotifyEnabled { get; set; } = true;
    public bool NotifyExhaustionRisk { get; set; } = true;
    public bool AutostartEnabled { get; set; } = true;
    public bool AutoUpdateEnabled { get; set; } = true;
    public string UpdateLastCheckAt { get; set; } = "";
    public string UpdateLastError { get; set; } = "";
    public string UpdateInstalledSha { get; set; } = "";
    public long UpdateInstalledAssetId { get; set; }
    public string TrayDisplayMode { get; set; } = "ring";
    /// <summary><c>system</c>, <c>light</c>, or <c>dark</c>. Local to this machine; not part of cloud sync.</summary>
    public string ColorMode { get; set; } = "system";
    /// <summary>贴屏幕边缘的悬浮额度条。本地设置，不参与云同步。</summary>
    public bool FloatingBarEnabled { get; set; } = true;
    /// <summary><c>left</c> or <c>right</c>.</summary>
    public string FloatingBarSide { get; set; } = "right";
    /// <summary>0.2 … 1.0，步进 0.05；低于 1 时整条悬浮条按比例透明。</summary>
    public double FloatingBarOpacity { get; set; } = 1.0;
    /// <summary><c>quota</c>（剩余额度）或 <c>count</c>（今日已用次数 ÷ 目标次数）。</summary>
    public string FloatingBarMetric { get; set; } = "quota";
    public int FloatingBarCursorDailyTarget { get; set; } = 20;
    public int FloatingBarDoubaoDailyTarget { get; set; } = 20;
    /// <summary>每天定时通过官方豆包桌面客户端活动页完成签到。只存本机、不参与云同步。</summary>
    public bool DoubaoCheckinEnabled { get; set; }
    /// <summary>本地时间 HH:mm；默认 09:00。</summary>
    public string DoubaoCheckinTime { get; set; } = DoubaoCheckinDefaultTime;
    /// <summary>上一次尝试签到的本地日期 yyyy-MM-dd，用于每天只自动执行一轮。</summary>
    public string DoubaoCheckinLastAttemptDate { get; set; } = "";
    /// <summary>当天已尝试次数，失败后隔一段时间重试，最多 3 次。</summary>
    public int DoubaoCheckinAttempts { get; set; }
    /// <summary>success / already / failed / 空。</summary>
    public string DoubaoCheckinLastResult { get; set; } = "";
    public string DoubaoCheckinLastMessage { get; set; } = "";
    /// <summary>上次尝试的本地时间戳（ISO 8601，带偏移）。</summary>
    public string DoubaoCheckinLastAt { get; set; } = "";
    public double MonthlyPlanUsd { get; set; }
    public double ActualCny { get; set; }
    public double UsdCnyRate { get; set; } = UsageEvents.DefaultUsdCnyRate;
    public bool LowQuotaNotified { get; set; }
    public bool AuthErrorNotified { get; set; }
    public List<int> AlertNotifiedLevels { get; set; } = [];
    public bool ExhaustionNotified { get; set; }
    public bool SyncEnabled { get; set; }
    public string SyncStorage { get; set; } = "";
    public string SyncSecret { get; set; } = "";
    public string SyncDeviceId { get; set; } = "";
    public string SyncLastAt { get; set; } = "";
    public string SyncLastError { get; set; } = "";
    public bool SyncSecretDecryptFailed { get; set; }
    public string StoredSyncSecret { get; set; } = "";
    public string CloudEmail { get; set; } = "";
    public string CloudAccessToken { get; set; } = "";
    public string CloudRefreshToken { get; set; } = "";
    public int CloudRevision { get; set; }
    public bool CloudAccessDecryptFailed { get; set; }
    public bool CloudRefreshDecryptFailed { get; set; }
    public string StoredCloudAccessToken { get; set; } = "";
    public string StoredCloudRefreshToken { get; set; } = "";
    public bool CloudLoggedIn =>
        !string.IsNullOrWhiteSpace(CloudAccessToken) || !string.IsNullOrWhiteSpace(CloudRefreshToken);
    public List<DeletedAccount> DeletedAccounts { get; set; } = [];
    /// <summary>True when config.json existed but could not be parsed. Save will not clobber it unless the user adds an account.</summary>
    public bool LoadError { get; set; }
    /// <summary>True when a stored <c>enc:v1:</c> session token could not be decrypted.</summary>
    public bool DecryptError { get; set; }
    public string StoredSessionToken { get; set; } = "";

    public Account? ActiveAccount =>
        CursorAccounts.FirstOrDefault(a => a.Id == ActiveAccountId) ?? CursorAccounts.FirstOrDefault();

    /// <summary>Cursor accounts only: the ring, alerts and history stay bound to them.</summary>
    public List<Account> CursorAccounts => Accounts.Where(a => a.IsCursor).ToList();
    public List<Account> DoubaoAccounts => Accounts.Where(a => a.IsDoubao).ToList();
    public Account? ActiveDoubaoAccount =>
        DoubaoAccounts.FirstOrDefault(a => a.Id == ActiveDoubaoAccountId) ?? DoubaoAccounts.FirstOrDefault();

    /// <summary>
    /// 展示账号：托盘圆环、悬浮窗主卡、提示文字都用它的额度。手动指定
    /// （<see cref="TrayAccountId"/>）优先，没指定就跟随当前账号。
    /// 单独存一个 id，是为了让「展开编辑/切换当前账号」不再顺手把展示源换掉。
    /// </summary>
    public Account? DisplayAccount =>
        CursorAccounts.FirstOrDefault(a => a.Id == TrayAccountId) ?? ActiveAccount;

    /// <summary>手动指定展示账号；传空表示恢复「跟随当前账号」。返回是否真的改了。</summary>
    public bool SetTrayAccount(string id)
    {
        var target = string.IsNullOrWhiteSpace(id)
            ? ""
            : CursorAccounts.FirstOrDefault(a => a.Id == id)?.Id ?? "";
        if (TrayAccountId == target) return false;
        TrayAccountId = target;
        return true;
    }
    public bool HasAnyAccount => Accounts.Count > 0;

    public CnySpendSettings SpendSettings(string? membership = null) =>
        new(MonthlyPlanUsd, UsdCnyRate, membership ?? ActiveAccount?.MembershipType ?? "", ActiveAccount?.ActualCny ?? ActualCny);

    public bool SetActualCny(string id, double amount)
    {
        var acc = Accounts.FirstOrDefault(a => a.Id == id);
        if (acc is null) return false;
        var clamped = UsageEvents.ClampActualCny(amount);
        if (acc.ActualCny != clamped)
        {
            acc.ActualCny = clamped;
            AccountSync.TouchAccount(acc);
        }
        else acc.ActualCny = clamped;
        SyncLegacyFields();
        return true;
    }

    public bool SetChannel(string id, string channel)
    {
        var acc = Accounts.FirstOrDefault(a => a.Id == id);
        if (acc is null) return false;
        var sanitized = UsageEvents.SanitizeChannel(channel);
        if (acc.Channel != sanitized)
        {
            acc.Channel = sanitized;
            AccountSync.TouchAccount(acc);
        }
        else acc.Channel = sanitized;
        return true;
    }

    public bool SetReportRange(string id, string start, string end)
    {
        var acc = Accounts.FirstOrDefault(a => a.Id == id);
        if (acc is null) return false;
        var (normStart, normEnd, _) = UsageEvents.NormalizeReportRange(start, end);
        acc.ReportStartDate = normStart;
        acc.ReportEndDate = normEnd;
        return true;
    }

    public (Account acc, bool created) UpsertAccount(string rawToken, string? label = null, string? membershipType = null, double? remaining = null, string? error = null, string? email = null, string? password = null, string? webToken = null, bool activate = true)
    {
        string token;
        try { token = Token.Normalize(rawToken); }
        catch { token = rawToken.Trim(); }
        if (token.Length == 0) throw new CursorApiException("Token 为空");
        var accountId = Token.AccountId(token);
        if (accountId.Length == 0) throw new CursorApiException("无法从 Token 识别账号");
        var existing = Accounts.FirstOrDefault(a => a.Id == accountId && a.IsCursor);
        var created = existing is null;
        if (existing is null)
        {
            existing = new Account { Id = accountId, Token = token };
            if (Accounts.Count == 0) CopyLegacyFlags(existing);
            Accounts.Add(existing);
        }
        var identityChanged = created || existing.Token != token;
        if (!created && existing.Token != token)
        {
            // 新登录态换了 Token，旧快照可能已失效；由导入/切换流程重新抓取快照。
            existing.AuthSnapshot = "";
            existing.AuthSnapshotDecryptFailed = false;
            existing.StoredAuthSnapshot = "";
        }
        existing.Token = token;
        existing.TokenDecryptFailed = false;
        existing.StoredToken = "";
        if (email is not null)
        {
            var newEmail = CursorPasswordLogin.SanitizeEmail(email);
            if (existing.Email != newEmail) identityChanged = true;
            existing.Email = newEmail;
            if (label is null)
            {
                var fallback = CursorPasswordLogin.DefaultLabel(newEmail, existing.Label);
                if (existing.Label != fallback) identityChanged = true;
                existing.Label = fallback;
            }
        }
        if (password is not null)
        {
            if (existing.Password != password) identityChanged = true;
            existing.Password = password;
            existing.PasswordDecryptFailed = false;
            existing.StoredPassword = "";
        }
        var labelChanged = false;
        if (label is not null)
        {
            var newLabel = label.Trim();
            if (existing.Label != newLabel)
            {
                identityChanged = true;
                labelChanged = true;
            }
            existing.Label = newLabel;
        }
        if (webToken is not null)
        {
            var web = webToken.Trim();
            if (web.Length > 0) existing.WebToken = web;
        }
        if (membershipType is not null) existing.MembershipType = membershipType.Trim();
        if (remaining is not null)
        {
            existing.LastRemaining = Numbers.Round2(remaining.Value);
            existing.LastError = "";
            existing.AuthFailed = false;
        }
        if (error is not null) existing.LastError = error;
        if (identityChanged || string.IsNullOrWhiteSpace(existing.SyncUpdatedAt))
        {
            AccountSync.TouchAccount(existing);
            AccountSync.ForgetDeleted(this, accountId);
        }
        if (labelChanged || (created && label is not null)) existing.LabelUpdatedAt = existing.SyncUpdatedAt;
        if (activate)
        {
            if (ActiveAccountId != accountId) AccountSync.TouchActiveAccount(this);
            ActiveAccountId = accountId;
            SessionActiveAccountId = accountId;
        }
        SyncLegacyFields();
        return (existing, created);
    }

    /// <summary>
    /// 把网页会话写进已有 Gork Build 账号：它只用来查额度和明细，原来的 session token 继续留给客户端写回。
    /// Token 失效的账号重新登录后走这里，不用先删账号再加回来。
    /// </summary>
    public bool SetWebToken(string accountId, string webToken)
    {
        var acc = Accounts.FirstOrDefault(a => a.Id == accountId && a.IsCursor);
        var web = (webToken ?? "").Trim();
        if (acc is null || web.Length == 0) return false;
        acc.WebToken = web;
        acc.AuthFailed = false;
        acc.LastError = "";
        return true;
    }

    /// <summary>
    /// Adds or updates a Doubao account. The Cookie goes into <c>Token</c> directly,
    /// bypassing <c>Token.Normalize</c>. <paramref name="existingId"/> lets a re-login
    /// reuse the previous entry even when no stable user id is available.
    /// <paramref name="canonicalId"/> is the stable id derived from Doubao SSR user_id;
    /// when it differs from a legacy entry id, that entry is re-keyed in place.
    /// </summary>
    public (Account acc, bool created) UpsertDoubaoAccount(string rawCookie, string? label = null, string? membershipType = null, double? remaining = null, string? error = null, string? existingId = null, string? canonicalId = null, bool activate = true)
    {
        var cookie = DoubaoCredentials.Normalize(rawCookie);
        if (cookie.Length == 0) throw new CursorApiException("豆包 Cookie 为空");
        var requested = (existingId ?? "").Trim();
        var preferred = (canonicalId ?? "").Trim();
        var accountId = preferred.Length > 0 ? preferred : (requested.Length == 0 ? DoubaoCredentials.AccountId(cookie) : requested);
        if (accountId.Length == 0) accountId = DoubaoCredentials.RandomAccountId();
        if (!DoubaoCredentials.IsValidAccountId(accountId)) throw new CursorApiException("豆包账号标识无效");
        if (requested.Length > 0 && requested != accountId)
        {
            var old = Accounts.FirstOrDefault(a => a.Id == requested && a.IsDoubao);
            if (old is not null)
            {
                if (Accounts.Any(a => a.Id == accountId && a.IsDoubao))
                    Accounts.Remove(old);
                else
                    old.Id = accountId;
                if (ActiveDoubaoAccountId == requested) ActiveDoubaoAccountId = accountId;
            }
        }
        var existing = Accounts.FirstOrDefault(a => a.Id == accountId && a.IsDoubao);
        var created = existing is null;
        if (existing is null)
        {
            existing = new Account { Id = accountId, Provider = AccountProvider.Doubao, Token = cookie };
            Accounts.Add(existing);
        }
        existing.Token = cookie;
        existing.TokenDecryptFailed = false;
        existing.StoredToken = "";
        existing.LastError = error ?? "";
        if (label is not null) existing.Label = label.Trim();
        if (membershipType is not null) existing.MembershipType = membershipType.Trim();
        if (remaining is not null) existing.LastRemaining = Numbers.Round2(remaining.Value);
        existing.UpdatedAt = AccountSync.NowIso();
        if (activate) ActiveDoubaoAccountId = accountId;
        SyncLegacyFields();
        return (existing, created);
    }

    public bool SetActiveDoubaoAccount(string id)
    {
        if (!Accounts.Any(a => a.Id == id && a.IsDoubao)) return false;
        ActiveDoubaoAccountId = id;
        return true;
    }

    /// <summary>
    /// Last account the user picked this session. Cloud merge must not revert a
    /// switch that happened while reconcile was in flight.
    /// </summary>
    public string SessionActiveAccountId { get; set; } = "";

    public bool SetActiveAccount(string id)
    {
        if (!Accounts.Any(a => a.Id == id && a.IsCursor)) return false;
        if (ActiveAccountId != id) AccountSync.TouchActiveAccount(this);
        ActiveAccountId = id;
        SessionActiveAccountId = id;
        SyncLegacyFields();
        return true;
    }

    public bool RenameAccount(string id, string label)
    {
        var acc = Accounts.FirstOrDefault(a => a.Id == id);
        if (acc is null) return false;
        var newLabel = label.Trim();
        if (acc.Label != newLabel)
        {
            acc.Label = newLabel;
            AccountSync.TouchAccount(acc);
            acc.LabelUpdatedAt = acc.SyncUpdatedAt;
        }
        else acc.Label = newLabel;
        return true;
    }

    public bool UpdateAccountValidity(string id, string kind, string startAt, int days, int hours)
    {
        var acc = Accounts.FirstOrDefault(a => a.Id == id);
        if (acc is null) return false;
        var newKind = AccountValidity.SanitizeKind(kind);
        var newStart = (startAt ?? "").Trim();
        var newDays = AccountValidity.ClampDays(days);
        var newHours = AccountValidity.ClampHours(hours);
        var changed = !AccountValidity.ValidityEquals(acc, newKind, newStart, newDays, newHours);
        acc.AccountKind = newKind;
        acc.TempStartAt = newStart;
        acc.TempValidDays = newDays;
        acc.TempValidHours = newHours;
        if (changed) AccountSync.TouchAccount(acc);
        return true;
    }

    public bool RemoveAccount(string id, string? expectedProvider = null)
    {
        var removed = Accounts.FirstOrDefault(a => a.Id == id);
        if (removed is null) return false;
        // 防止「删除豆包账号」误落到 Gork Build 账号：调用方声明类型时必须严格匹配。
        if (expectedProvider is not null && removed.Provider != expectedProvider) return false;
        var n = Accounts.RemoveAll(a => a.Id == id);
        if (n == 0) return false;
        if (removed is { IsDoubao: true })
        {
            // Doubao never joins cloud sync, so it must not enter deletedAccounts.
            if (ActiveDoubaoAccountId == id) ActiveDoubaoAccountId = DoubaoAccounts.FirstOrDefault()?.Id ?? "";
            SyncLegacyFields();
            return true;
        }
        if (ActiveAccountId == id)
        {
            ActiveAccountId = CursorAccounts.FirstOrDefault()?.Id ?? "";
            SessionActiveAccountId = ActiveAccountId;
            AccountSync.TouchActiveAccount(this);
        }
        AccountSync.RememberDeleted(this, id);
        SyncLegacyFields();
        return true;
    }

    /// <summary>
    /// Drop accounts that are not in the authoritative in-memory id set. The background refresh
    /// rebuilds its working copy from disk; without this pruning a stale on-disk copy can resurrect
    /// an account the user just deleted before the asynchronous save landed. Cursor tombstones are
    /// preserved so a later cloud merge cannot bring the deleted account back either.
    /// </summary>
    public void PruneToAccounts(IEnumerable<string> liveAccountIds)
    {
        var keep = liveAccountIds.ToHashSet(StringComparer.Ordinal);
        foreach (var acc in Accounts.Where(a => !keep.Contains(a.Id)).ToList())
        {
            if (acc.IsCursor) AccountSync.RememberDeleted(this, acc.Id);
        }
        Accounts.RemoveAll(a => !keep.Contains(a.Id));
        if (!Accounts.Any(a => a.Id == ActiveAccountId))
        {
            ActiveAccountId = CursorAccounts.FirstOrDefault()?.Id ?? "";
            SessionActiveAccountId = ActiveAccountId;
        }
        if (!Accounts.Any(a => a.Id == ActiveDoubaoAccountId))
            ActiveDoubaoAccountId = DoubaoAccounts.FirstOrDefault()?.Id ?? "";
        SyncLegacyFields();
    }

    public HashSet<string> ExistingTokenVariants()
    {
        var skip = new HashSet<string>();
        foreach (var acc in Accounts)
        {
            foreach (var v in Token.Variants(acc.Token)) skip.Add(v);
            if (!string.IsNullOrWhiteSpace(acc.Token)) skip.Add(acc.Token.Trim());
        }
        return skip;
    }

    public void ApplySnapshot(string accountId, string? membershipType = null, double? remaining = null, string? error = null, string? updatedAt = null, string? billingCycleStart = null, string? billingCycleEnd = null, bool? authFailed = null, double? availablePoints = null, List<DoubaoQuotaDetail>? quotaDetails = null)
    {
        var acc = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (acc is null) return;
        var prevRemaining = acc.LastRemaining;
        var prevPoints = acc.AvailablePoints;
        var prevQuotaDetails = DoubaoQuotaDetail.Signature(acc.QuotaDetails);
        var prevError = acc.LastError ?? "";
        var prevStart = acc.BillingCycleStart ?? "";
        var prevEnd = acc.BillingCycleEnd ?? "";
        if (membershipType is not null) acc.MembershipType = membershipType.Trim();
        if (remaining is not null) acc.LastRemaining = Numbers.Round2(remaining.Value);
        if (availablePoints is not null) acc.AvailablePoints = Numbers.Round2(availablePoints.Value);
        if (quotaDetails is not null) acc.QuotaDetails = DoubaoQuotaDetail.Clean(quotaDetails);
        if (error is not null) acc.LastError = error;
        else if (remaining is not null) acc.LastError = "";
        if (authFailed is not null)
        {
            acc.AuthFailed = authFailed.Value;
            // 失效时清掉上次剩余百分比，别在界面上留个假的 100%。
            if (authFailed.Value)
            {
                acc.LastRemaining = null;
                acc.AvailablePoints = null;
                acc.QuotaDetails = [];
            }
        }
        else if (remaining is not null) acc.AuthFailed = false;
        if (updatedAt is not null) acc.UpdatedAt = updatedAt;
        if (billingCycleStart is not null) acc.BillingCycleStart = billingCycleStart.Trim();
        if (billingCycleEnd is not null) acc.BillingCycleEnd = billingCycleEnd.Trim();
        var quotaDetailsChanged = DoubaoQuotaDetail.Signature(acc.QuotaDetails) != prevQuotaDetails;
        var usageTouched = remaining is not null || availablePoints is not null || quotaDetails is not null || error is not null || billingCycleStart is not null || billingCycleEnd is not null;
        if (usageTouched && (
            acc.LastRemaining != prevRemaining
            || acc.AvailablePoints != prevPoints
            || quotaDetailsChanged
            || (acc.LastError ?? "") != prevError
            || (acc.BillingCycleStart ?? "") != prevStart
            || (acc.BillingCycleEnd ?? "") != prevEnd
            || string.IsNullOrWhiteSpace(acc.UsageUpdatedAt)))
            acc.UsageUpdatedAt = AccountSync.NowIso();
    }

    public void SyncLegacyFields()
    {
        if (!DoubaoAccounts.Any(a => a.Id == ActiveDoubaoAccountId))
            ActiveDoubaoAccountId = DoubaoAccounts.FirstOrDefault()?.Id ?? "";
        var acc = ActiveAccount;
        if (acc is null)
        {
            // Doubao-only config: clear Cursor legacy fields, never the account list.
            SessionToken = ActiveAccountId = "";
            AlertNotifiedLevels = [];
            AuthErrorNotified = ExhaustionNotified = LowQuotaNotified = false;
            return;
        }
        ActiveAccountId = acc.Id;
        SessionToken = acc.Token;
        AlertNotifiedLevels = [.. acc.AlertNotifiedLevels];
        AuthErrorNotified = acc.AuthErrorNotified;
        ExhaustionNotified = acc.ExhaustionNotified;
        LowQuotaNotified = acc.LowQuotaNotified;
        ActualCny = UsageEvents.ClampActualCny(acc.ActualCny);
    }

    void CopyLegacyFlags(Account account)
    {
        account.AlertNotifiedLevels = AlertNotifiedLevels.Where(x => x is >= 1 and <= 100).OrderBy(x => x).ToList();
        account.AuthErrorNotified = AuthErrorNotified;
        account.ExhaustionNotified = ExhaustionNotified;
        account.LowQuotaNotified = LowQuotaNotified;
        if (account.ActualCny <= 0 && ActualCny > 0)
            account.ActualCny = UsageEvents.ClampActualCny(ActualCny);
    }

    public static string NormalizeAppearance(string? raw) =>
        RustCore.String("normalize_appearance", new { input = raw ?? "" });

    public const double FloatingBarMinOpacity = 0.2;
    public const double FloatingBarOpacityStep = 0.05;
    public const int FloatingBarDefaultDailyTarget = 20;
    public const int FloatingBarMinDailyTarget = 1;
    public const int FloatingBarMaxDailyTarget = 999;
    public const string DoubaoCheckinDefaultTime = "09:00";

    /// <summary>接受 9:00 / 09:00 之类的输入，统一为 HH:mm；无效输入回退到默认 09:00。</summary>
    public static string NormalizeDoubaoCheckinTime(string? raw)
    {
        var text = (raw ?? "").Trim().Replace('：', ':');
        var parts = text.Split(':');
        if (parts.Length == 2
            && int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m)
            && h is >= 0 and <= 23 && m is >= 0 and <= 59)
            return $"{h:00}:{m:00}";
        return DoubaoCheckinDefaultTime;
    }

    public static bool TryParseDoubaoCheckinTime(string? raw, out int hour, out int minute)
    {
        hour = 9;
        minute = 0;
        var text = (raw ?? "").Trim().Replace('：', ':');
        var parts = text.Split(':');
        if (parts.Length != 2) return false;
        if (!int.TryParse(parts[0], out var h) || !int.TryParse(parts[1], out var m)) return false;
        if (h is < 0 or > 23 || m is < 0 or > 59) return false;
        hour = h;
        minute = m;
        return true;
    }

    public static string NormalizeFloatingBarSide(string? raw) =>
        string.Equals(raw?.Trim(), "left", StringComparison.OrdinalIgnoreCase) ? "left" : "right";

    public static string NormalizeFloatingBarMetric(string? raw) =>
        string.Equals(raw?.Trim(), "count", StringComparison.OrdinalIgnoreCase) ? "count" : "quota";

    public static int NormalizeFloatingBarDailyTarget(int raw) =>
        raw <= 0 ? FloatingBarDefaultDailyTarget : Math.Clamp(raw, FloatingBarMinDailyTarget, FloatingBarMaxDailyTarget);

    public static double NormalizeFloatingBarOpacity(double raw)
    {
        if (double.IsNaN(raw) || double.IsInfinity(raw)) return 1.0;
        var clamped = Math.Clamp(raw, FloatingBarMinOpacity, 1.0);
        return Math.Round(clamped / FloatingBarOpacityStep, MidpointRounding.AwayFromZero) * FloatingBarOpacityStep;
    }
}

public static class AppPaths
{
    public const string AppName = "CursorRemain";
    public const string LegacyAppName = "CursorTokenTray";
    public const string DisplayName = "余量计 Remain";
    public const string SettingsTitle = "余量计设置";

    public static string ConfigDirectory(string? overrideDir = null)
    {
        if (!string.IsNullOrEmpty(overrideDir)) return overrideDir;
        var dest = Path.Combine(RoamingAppData(), AppName);
        TryMigrateLegacyDirectory(Path.Combine(RoamingAppData(), LegacyAppName), dest);
        return dest;
    }

    public static string LegacyConfigDirectory() => Path.Combine(RoamingAppData(), LegacyAppName);

    static string RoamingAppData() =>
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    /// <summary>
    /// Move or copy an old CursorTokenTray config folder into CursorRemain.
    /// If dest already has config.json it wins. Returns true when dest received data.
    /// </summary>
    public static bool TryMigrateLegacyDirectory(string? sourceDir, string? destDir)
    {
        var source = (sourceDir ?? "").Trim();
        var dest = (destDir ?? "").Trim();
        if (source.Length == 0 || dest.Length == 0) return false;
        try
        {
            var sourceFull = Path.GetFullPath(source);
            var destFull = Path.GetFullPath(dest);
            if (string.Equals(sourceFull, destFull, StringComparison.OrdinalIgnoreCase)) return false;
            if (File.Exists(Path.Combine(destFull, "config.json"))) return false;
            if (!Directory.Exists(sourceFull)) return false;
            if (!Directory.Exists(destFull))
            {
                var parent = Path.GetDirectoryName(destFull);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                try
                {
                    Directory.Move(sourceFull, destFull);
                    return true;
                }
                catch
                {
                    Directory.CreateDirectory(destFull);
                    CopyDirectory(sourceFull, destFull);
                    return File.Exists(Path.Combine(destFull, "config.json"));
                }
            }
            CopyDirectory(sourceFull, destFull);
            return File.Exists(Path.Combine(destFull, "config.json"));
        }
        catch
        {
            return false;
        }
    }

    static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var target = Path.Combine(dest, Path.GetFileName(file));
            if (!File.Exists(target)) File.Copy(file, target, false);
        }
        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            var name = Path.GetFileName(dir);
            if (name.Length == 0) continue;
            CopyDirectory(dir, Path.Combine(dest, name));
        }
    }

    public static string ConfigPath(string? dir = null) => Path.Combine(ConfigDirectory(dir), "config.json");
    public static string ErrorLogPath(string? dir = null) => Path.Combine(ConfigDirectory(dir), "error.log");
    public static string HistoryPath(string? accountId, string? dir = null)
    {
        var root = ConfigDirectory(dir);
        var aid = (accountId ?? "").Trim();
        return aid.Length == 0 ? Path.Combine(root, "usage_history.jsonl") : Path.Combine(root, $"usage_history.{Token.SafeAccountId(aid)}.jsonl");
    }

    public static string UsageEventsPath(string? accountId, bool teamScope, string? dir = null)
    {
        var root = ConfigDirectory(dir);
        var aid = Token.SafeAccountId((accountId ?? "").Trim());
        if (aid.Length == 0) aid = "account";
        return Path.Combine(root, teamScope ? $"usage_events.{aid}.team.jsonl" : $"usage_events.{aid}.jsonl");
    }
    public static string DoubaoUsagePath(string? accountId, string? dir = null)
    {
        var root = ConfigDirectory(dir);
        var aid = Token.SafeAccountId((accountId ?? "").Trim());
        if (aid.Length == 0) aid = "account";
        return Path.Combine(root, $"doubao_usage.{aid}.json");
    }
}

public sealed class ConfigLockException : IOException
{
    public ConfigLockException() : base("无法获取配置文件锁，请稍后重试") { }
}

public static class ConfigStore
{
    const int DefaultLockWaitMs = 8000;
    static readonly ConcurrentDictionary<string, string> LastGoodJson = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Test hook so lock-timeout tests do not wait the full production interval.</summary>
    internal static int LockWaitMilliseconds { get; set; } = DefaultLockWaitMs;

    public static AppConfig Load(string? directory = null)
    {
        var dir = AppPaths.ConfigDirectory(directory);
        Directory.CreateDirectory(dir);
        try
        {
            return WithLock(dir, () =>
            {
                var cfg = LoadUnlocked(dir);
                Remember(dir, cfg);
                return cfg;
            }, write: false);
        }
        catch (ConfigLockException)
        {
            if (TryLastGood(dir, out var cached)) return cached;
            throw;
        }
    }

    public static void Save(AppConfig cfg, string? directory = null)
    {
        var dir = AppPaths.ConfigDirectory(directory);
        Directory.CreateDirectory(dir);
        WithLock(dir, () =>
        {
            SaveUnlocked(cfg, dir);
            Remember(dir, cfg);
            return 0;
        }, write: true);
    }

    /// <summary>深拷贝配置，供后台切换流程修改后再落盘，避免直接改到 UI 正在读的对象。</summary>
    public static AppConfig Clone(AppConfig cfg)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(ToDict(cfg)));
        return Normalize(doc.RootElement);
    }

    /// <summary>
    /// Reload from disk, apply <paramref name="mutate"/>, and save under the same lock
    /// so a long-running refresh cannot clobber settings saved in the meantime.
    /// </summary>
    public static AppConfig Update(Action<AppConfig> mutate, string? directory = null, IEnumerable<string>? liveAccountIds = null)
    {
        var dir = AppPaths.ConfigDirectory(directory);
        Directory.CreateDirectory(dir);
        return WithLock(dir, () =>
        {
            var cfg = LoadUnlocked(dir);
            if (cfg.LoadError && cfg.Accounts.Count == 0) return cfg;
            mutate(cfg);
            if (liveAccountIds is not null) cfg.PruneToAccounts(liveAccountIds);
            SaveUnlocked(cfg, dir);
            Remember(dir, cfg);
            return cfg;
        }, write: true);
    }

    static AppConfig LoadUnlocked(string dir)
    {
        var path = AppPaths.ConfigPath(dir);
        if (!File.Exists(path))
        {
            var fresh = new AppConfig();
            SaveUnlocked(fresh, dir);
            return fresh;
        }
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return Normalize(doc.RootElement);
        }
        catch
        {
            TryQuarantine(path);
            return new AppConfig { LoadError = true };
        }
    }

    static void SaveUnlocked(AppConfig cfg, string dir)
    {
        if (cfg.LoadError && cfg.Accounts.Count == 0) return;
        cfg.LoadError = false;
        var path = AppPaths.ConfigPath(dir);
        var json = JsonSerializer.Serialize(ToDict(cfg), new JsonSerializerOptions { WriteIndented = true });
        AtomicWrite(path, json);
    }

    static T WithLock<T>(string dir, Func<T> body, bool write)
    {
        Directory.CreateDirectory(dir);
        var lockPath = Path.Combine(dir, "config.lock");
        var until = DateTime.UtcNow.AddMilliseconds(LockWaitMilliseconds);
        while (true)
        {
            try
            {
                using var fs = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return body();
            }
            catch (IOException) when (DateTime.UtcNow < until)
            {
                Thread.Sleep(25);
            }
            catch (IOException)
            {
                throw new ConfigLockException();
            }
        }
    }

    static string DirKey(string dir) => Path.GetFullPath(dir);

    static void Remember(string dir, AppConfig cfg)
    {
        try { LastGoodJson[DirKey(dir)] = JsonSerializer.Serialize(ToDict(cfg)); }
        catch { }
    }

    static bool TryLastGood(string dir, out AppConfig cfg)
    {
        cfg = null!;
        if (!LastGoodJson.TryGetValue(DirKey(dir), out var json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            cfg = Normalize(doc.RootElement);
            return true;
        }
        catch
        {
            return false;
        }
    }

    static void AtomicWrite(string path, string contents)
    {
        var tmp = path + ".tmp";
        var bytes = System.Text.Encoding.UTF8.GetBytes(contents);
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(true);
        }
        if (File.Exists(path))
        {
            try { File.Replace(tmp, path, null); }
            catch
            {
                File.Copy(tmp, path, true);
                try { File.Delete(tmp); } catch { }
            }
        }
        else
        {
            File.Move(tmp, path, true);
        }
        RestrictToOwner(path);
    }

    static void RestrictToOwner(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var user = WindowsIdentity.GetCurrent().User;
            if (user is null) return;
            var security = new FileSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(security);
        }
        catch
        {
            // ACL is best-effort; a saved config is still better than failing the write.
        }
    }

    static void TryQuarantine(string path)
    {
        try { File.Copy(path, path + ".corrupt", true); } catch { }
    }

    public static AppConfig Normalize(JsonElement raw)
    {
        var cfg = new AppConfig();
        if (raw.TryGetProperty("session_token", out var st))
        {
            var stored = st.GetString() ?? "";
            if (TokenProtector.TryUnprotect(stored, out var plain))
                cfg.SessionToken = plain;
            else
            {
                cfg.SessionToken = "";
                cfg.DecryptError = true;
                cfg.StoredSessionToken = stored;
            }
        }
        if (raw.TryGetProperty("active_account_id", out var aid)) cfg.ActiveAccountId = aid.GetString() ?? "";
        if (raw.TryGetProperty("tray_account_id", out var taid)) cfg.TrayAccountId = (taid.GetString() ?? "").Trim();
        if (raw.TryGetProperty("active_doubao_account_id", out var daid)) cfg.ActiveDoubaoAccountId = (daid.GetString() ?? "").Trim();
        cfg.ActiveAccountUpdatedAt = Str(raw, "active_account_updated_at").Trim();
        cfg.SettingsFieldUpdatedAt = ParseFieldUpdatedAt(raw);
        if (raw.TryGetProperty("refresh_interval_minutes", out var ri) && ri.TryGetInt32(out var riv)) cfg.RefreshIntervalMinutes = Math.Max(1, riv);
        if (raw.TryGetProperty("low_quota_threshold", out var lq) && lq.TryGetInt32(out var lqv)) cfg.LowQuotaThreshold = Math.Clamp(lqv, 1, 100);
        cfg.NotifyEnabled = Bool(raw, "notify_enabled", true);
        cfg.NotifyExhaustionRisk = Bool(raw, "notify_exhaustion_risk", true);
        cfg.AutostartEnabled = Bool(raw, "autostart_enabled", true);
        cfg.AutoUpdateEnabled = Bool(raw, "auto_update_enabled", true);
        cfg.UpdateLastCheckAt = Str(raw, "update_last_check_at").Trim();
        cfg.UpdateLastError = Str(raw, "update_last_error");
        cfg.UpdateInstalledSha = AppUpdate.NormalizeSha(Str(raw, "update_installed_sha"));
        if (raw.TryGetProperty("update_installed_asset_id", out var uaid))
        {
            if (uaid.ValueKind == JsonValueKind.Number && uaid.TryGetInt64(out var uaidv))
                cfg.UpdateInstalledAssetId = Math.Max(0, uaidv);
            else if (uaid.ValueKind == JsonValueKind.String && long.TryParse(uaid.GetString(), out uaidv))
                cfg.UpdateInstalledAssetId = Math.Max(0, uaidv);
        }
        cfg.LowQuotaNotified = Bool(raw, "low_quota_notified", false);
        cfg.AuthErrorNotified = Bool(raw, "auth_error_notified", false);
        cfg.ExhaustionNotified = Bool(raw, "exhaustion_notified", false);
        if (!string.IsNullOrWhiteSpace(cfg.SessionToken))
        {
            try { cfg.SessionToken = Token.Normalize(cfg.SessionToken); } catch { }
        }
        var mode = Str(raw, "tray_display_mode", "ring").Trim().ToLowerInvariant();
        cfg.TrayDisplayMode = mode is "ring" or "number" or "dot" ? mode : "ring";
        cfg.ColorMode = AppConfig.NormalizeAppearance(Str(raw, "color_mode", "system"));
        cfg.FloatingBarEnabled = Bool(raw, "floating_bar_enabled", true);
        cfg.FloatingBarSide = AppConfig.NormalizeFloatingBarSide(Str(raw, "floating_bar_side", "right"));
        cfg.FloatingBarOpacity = AppConfig.NormalizeFloatingBarOpacity(DoubleVal(raw, "floating_bar_opacity", 1.0));
        cfg.FloatingBarMetric = AppConfig.NormalizeFloatingBarMetric(Str(raw, "floating_bar_metric", "quota"));
        cfg.FloatingBarCursorDailyTarget = AppConfig.NormalizeFloatingBarDailyTarget(IntVal(raw, "floating_bar_cursor_daily_target") ?? AppConfig.FloatingBarDefaultDailyTarget);
        cfg.FloatingBarDoubaoDailyTarget = AppConfig.NormalizeFloatingBarDailyTarget(IntVal(raw, "floating_bar_doubao_daily_target") ?? AppConfig.FloatingBarDefaultDailyTarget);
        cfg.DoubaoCheckinEnabled = Bool(raw, "doubao_checkin_enabled", false);
        cfg.DoubaoCheckinTime = AppConfig.NormalizeDoubaoCheckinTime(Str(raw, "doubao_checkin_time", AppConfig.DoubaoCheckinDefaultTime));
        cfg.DoubaoCheckinLastAttemptDate = Str(raw, "doubao_checkin_last_attempt_date").Trim();
        cfg.DoubaoCheckinAttempts = Math.Max(0, IntVal(raw, "doubao_checkin_attempts") ?? 0);
        cfg.DoubaoCheckinLastResult = Str(raw, "doubao_checkin_last_result").Trim();
        cfg.DoubaoCheckinLastMessage = Str(raw, "doubao_checkin_last_message");
        cfg.DoubaoCheckinLastAt = Str(raw, "doubao_checkin_last_at").Trim();
        cfg.MonthlyPlanUsd = UsageEvents.ClampMonthlyPlanUsd(DoubleVal(raw, "monthly_plan_usd", 0));
        cfg.ActualCny = UsageEvents.ClampActualCny(DoubleVal(raw, "actual_cny", 0));
        cfg.UsdCnyRate = UsageEvents.ClampUsdCnyRate(DoubleVal(raw, "usd_cny_rate", UsageEvents.DefaultUsdCnyRate));
        if (!raw.TryGetProperty("alert_thresholds", out _) && raw.TryGetProperty("low_quota_threshold", out _))
            cfg.AlertThresholds = [cfg.LowQuotaThreshold];
        else
            cfg.AlertThresholds = ParseThresholds(raw.TryGetProperty("alert_thresholds", out var at) ? at : default);
        cfg.AlertNotifiedLevels = ParseIntList(raw.TryGetProperty("alert_notified_levels", out var an) ? an : default);
        cfg.Accounts = ParseAccounts(raw);
        MigrateLegacyActualCny(cfg, raw);
        if (cfg.Accounts.Any(a => a.TokenDecryptFailed)) cfg.DecryptError = true;
        cfg.SyncEnabled = Bool(raw, "sync_enabled", false);
        string storedSecret = "";
        if (raw.TryGetProperty("sync_secret", out var ss))
        {
            var stored = ss.GetString() ?? "";
            if (TokenProtector.TryUnprotect(stored, out var plain))
                cfg.SyncSecret = plain;
            else
            {
                cfg.SyncSecret = "";
                cfg.SyncSecretDecryptFailed = true;
                cfg.StoredSyncSecret = stored;
            }
            storedSecret = cfg.SyncSecret;
        }
        cfg.SyncStorage = AccountSync.NormalizeSyncStorage(Str(raw, "sync_storage"), storedSecret);
        cfg.SyncDeviceId = Str(raw, "sync_device_id").Trim();
        cfg.SyncLastAt = Str(raw, "sync_last_at").Trim();
        cfg.SyncLastError = Str(raw, "sync_last_error");
        cfg.CloudEmail = Str(raw, "cloud_email").Trim().ToLowerInvariant();
        UnprotectField(raw, "cloud_access_token", v => cfg.CloudAccessToken = v, () =>
        {
            cfg.CloudAccessDecryptFailed = true;
            cfg.StoredCloudAccessToken = Str(raw, "cloud_access_token");
        });
        UnprotectField(raw, "cloud_refresh_token", v => cfg.CloudRefreshToken = v, () =>
        {
            cfg.CloudRefreshDecryptFailed = true;
            cfg.StoredCloudRefreshToken = Str(raw, "cloud_refresh_token");
        });
        if (raw.TryGetProperty("cloud_revision", out var cr) && cr.TryGetInt32(out var crv))
            cfg.CloudRevision = Math.Max(0, crv);
        if (!cfg.CloudLoggedIn) cfg.SyncEnabled = false;
        cfg.DeletedAccounts = ParseDeleted(raw);
        return NormalizeAccounts(cfg, raw);
    }

    public static List<int> ParseThresholds(object? value)
    {
        if (value is JsonElement { ValueKind: JsonValueKind.Undefined }) value = null;
        var res = RustCore.Call("parse_thresholds", new { value });
        if (res.ValueKind == JsonValueKind.Array)
            return res.EnumerateArray().Select(x => x.GetInt32()).ToList();
        return [50, 20, 5];
    }

    static AppConfig NormalizeAccounts(AppConfig cfg, JsonElement raw)
    {
        var seen = new HashSet<string>();
        cfg.Accounts = cfg.Accounts.Where(a => seen.Add(a.Id)).ToList();
        var token = cfg.SessionToken;
        try { token = Token.Normalize(token); } catch { token = token.Trim(); }
        var activeId = cfg.ActiveAccountId.Trim();
        if (token.Length > 0)
        {
            // Only Cursor accounts reconcile against session_token; a Doubao Cookie is never a Cursor token.
            var active = cfg.CursorAccounts.FirstOrDefault(a => a.Id == activeId);
            if (active is null || active.Token != token)
                cfg.UpsertAccount(token, activate: true);
        }
        if (cfg.CursorAccounts.Count > 0)
        {
            var ids = cfg.CursorAccounts.Select(a => a.Id).ToHashSet();
            if (!ids.Contains(cfg.ActiveAccountId)) cfg.ActiveAccountId = cfg.CursorAccounts[0].Id;
        }
        else cfg.ActiveAccountId = "";
        if (!cfg.DoubaoAccounts.Any(a => a.Id == cfg.ActiveDoubaoAccountId))
            cfg.ActiveDoubaoAccountId = cfg.DoubaoAccounts.FirstOrDefault()?.Id ?? "";
        cfg.SyncLegacyFields();
        return cfg;
    }

    static void MigrateLegacyActualCny(AppConfig cfg, JsonElement raw)
    {
        var legacy = UsageEvents.ClampActualCny(cfg.ActualCny);
        if (legacy <= 0) return;
        if (!raw.TryGetProperty("accounts", out var arr) || arr.ValueKind != JsonValueKind.Array) return;
        var specified = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in arr.EnumerateArray())
        {
            if (item.TryGetProperty("actual_cny", out _) || item.TryGetProperty("actualCny", out _))
                specified.Add(Str(item, "id").Trim());
        }
        foreach (var acc in cfg.Accounts)
        {
            if (!specified.Contains(acc.Id) && acc.ActualCny <= 0)
                acc.ActualCny = legacy;
        }
    }

    static List<Account> ParseAccounts(JsonElement raw)
    {
        if (!raw.TryGetProperty("accounts", out var arr) || arr.ValueKind != JsonValueKind.Array) return [];
        var list = new List<Account>();
        foreach (var item in arr.EnumerateArray())
        {
            var acc = Sanitize(item);
            if (acc is not null) list.Add(acc);
        }
        return list;
    }

    static Account? Sanitize(JsonElement raw)
    {
        // Read provider first: a Doubao Cookie must not go through Token.Normalize,
        // and its id cannot be derived from a Cursor token.
        if (AccountProvider.Sanitize(Str(raw, "provider")) == AccountProvider.Doubao)
            return SanitizeDoubao(raw);
        var stored = Str(raw, "token");
        var decryptFailed = !TokenProtector.TryUnprotect(stored, out var tokenRaw);
        string token;
        try { token = decryptFailed ? "" : Token.Normalize(tokenRaw); } catch { token = tokenRaw.Trim(); }
        var id = Str(raw, "id").Trim();
        if (id.Length == 0 && token.Length > 0) id = Token.AccountId(token);
        if (id.Length == 0) return null;
        if (token.Length == 0 && !decryptFailed) return null;
        var acc = new Account { Id = id, Token = token };
        if (decryptFailed)
        {
            acc.TokenDecryptFailed = true;
            acc.StoredToken = stored;
            acc.LastError = TokenProtector.DecryptFailedMessage;
        }
        acc.Label = Str(raw, "label").Trim();
        acc.Email = CursorPasswordLogin.SanitizeEmail(Str(raw, "email"));
        var storedSnapshot = Str(raw, "auth_snapshot");
        if (storedSnapshot.Length == 0) storedSnapshot = Str(raw, "authSnapshot");
        if (storedSnapshot.Length > 0)
        {
            if (TokenProtector.TryUnprotect(storedSnapshot, out var snapshotRaw))
            {
                var decoded = CursorAuth.DecodeSnapshot(snapshotRaw);
                if (decoded is not null) acc.AuthSnapshot = CursorAuth.EncodeSnapshot(decoded);
            }
            else
            {
                acc.AuthSnapshotDecryptFailed = true;
                acc.StoredAuthSnapshot = storedSnapshot;
            }
        }
        var storedWeb = Str(raw, "web_token");
        if (storedWeb.Length == 0) storedWeb = Str(raw, "webToken");
        if (storedWeb.Length > 0 && TokenProtector.TryUnprotect(storedWeb, out var webRaw))
            acc.WebToken = webRaw.Trim();
        acc.AuthFailed = Bool(raw, "auth_failed", Bool(raw, "authFailed", false));
        var storedPassword = Str(raw, "password");
        if (storedPassword.Length > 0)
        {
            var passFailed = !TokenProtector.TryUnprotect(storedPassword, out var passwordRaw);
            if (passFailed)
            {
                acc.PasswordDecryptFailed = true;
                acc.StoredPassword = storedPassword;
            }
            else acc.Password = passwordRaw;
        }
        var membership = Str(raw, "membership_type");
        if (membership.Length == 0) membership = Str(raw, "membershipType");
        acc.MembershipType = membership.Trim();
        acc.AccountKind = AccountValidity.SanitizeKind(Str(raw, "account_kind"));
        acc.TempStartAt = Str(raw, "temp_start_at").Trim();
        acc.TempValidDays = AccountValidity.ClampDays(IntVal(raw, "temp_valid_days"));
        acc.TempValidHours = AccountValidity.ClampHours(IntVal(raw, "temp_valid_hours"));
        if (!decryptFailed) acc.LastError = Str(raw, "last_error");
        acc.UpdatedAt = Str(raw, "updated_at");
        acc.UsageUpdatedAt = Str(raw, "usage_updated_at").Trim();
        acc.SyncUpdatedAt = Str(raw, "sync_updated_at");
        acc.LabelUpdatedAt = Str(raw, "label_updated_at").Trim();
        if (raw.TryGetProperty("last_remaining", out var lr) && lr.ValueKind is JsonValueKind.Number)
            acc.LastRemaining = Numbers.Round2(lr.GetDouble());
        if (raw.TryGetProperty("available_points", out var ap) && ap.ValueKind is JsonValueKind.Number)
            acc.AvailablePoints = Numbers.Round2(ap.GetDouble());
        if (raw.TryGetProperty("quota_details", out var qd))
            acc.QuotaDetails = DoubaoQuotaDetail.FromJson(qd);
        acc.AlertNotifiedLevels = ParseIntList(raw.TryGetProperty("alert_notified_levels", out var an) ? an : default);
        acc.AuthErrorNotified = Bool(raw, "auth_error_notified", false);
        acc.ExhaustionNotified = Bool(raw, "exhaustion_notified", false);
        acc.LowQuotaNotified = Bool(raw, "low_quota_notified", false);
        if (raw.TryGetProperty("actual_cny", out _) || raw.TryGetProperty("actualCny", out _))
            acc.ActualCny = UsageEvents.ClampActualCny(DoubleVal(raw, "actual_cny", DoubleVal(raw, "actualCny", 0)));
        acc.Channel = UsageEvents.SanitizeChannel(Str(raw, "channel"));
        var cycleStart = Str(raw, "billing_cycle_start");
        if (cycleStart.Length == 0) cycleStart = Str(raw, "billingCycleStart");
        acc.BillingCycleStart = cycleStart.Trim();
        var cycleEnd = Str(raw, "billing_cycle_end");
        if (cycleEnd.Length == 0) cycleEnd = Str(raw, "billingCycleEnd");
        acc.BillingCycleEnd = cycleEnd.Trim();
        var reportStart = Str(raw, "report_start_date");
        if (reportStart.Length == 0) reportStart = Str(raw, "reportStartDate");
        acc.ReportStartDate = UsageEvents.SanitizeReportDate(reportStart);
        var reportEnd = Str(raw, "report_end_date");
        if (reportEnd.Length == 0) reportEnd = Str(raw, "reportEndDate");
        acc.ReportEndDate = UsageEvents.SanitizeReportDate(reportEnd);
        acc.AvatarUrl = Account.SanitizeAvatarUrl(Str(raw, "avatar_url", Str(raw, "avatarUrl")));
        return acc;
    }

    /// <summary>Doubao account: <c>token</c> is the raw Cookie header, encrypted with TokenProtector.</summary>
    static Account? SanitizeDoubao(JsonElement raw)
    {
        var stored = Str(raw, "token");
        var decryptFailed = !TokenProtector.TryUnprotect(stored, out var rawCookie);
        var cookie = decryptFailed ? "" : DoubaoCredentials.Normalize(rawCookie);
        if (cookie.Length == 0 && !decryptFailed) return null;
        var id = Str(raw, "id").Trim();
        if (!DoubaoCredentials.IsValidAccountId(id))
            id = DoubaoCredentials.AccountId(cookie);
        if (id.Length == 0) return null;
        var acc = new Account { Id = id, Provider = AccountProvider.Doubao, Token = cookie };
        if (decryptFailed)
        {
            acc.TokenDecryptFailed = true;
            acc.StoredToken = stored;
            acc.LastError = TokenProtector.DecryptFailedMessage;
        }
        acc.Label = Str(raw, "label").Trim();
        var membership = Str(raw, "membership_type");
        if (membership.Length == 0) membership = Str(raw, "membershipType");
        acc.MembershipType = membership.Trim();
        acc.AvatarUrl = Account.SanitizeAvatarUrl(Str(raw, "avatar_url", Str(raw, "avatarUrl")));
        acc.AccountKind = AccountValidity.LongTerm;
        acc.TempStartAt = "";
        acc.TempValidDays = 0;
        acc.TempValidHours = 0;
        if (!decryptFailed) acc.LastError = Str(raw, "last_error");
        acc.UpdatedAt = Str(raw, "updated_at");
        acc.UsageUpdatedAt = Str(raw, "usage_updated_at").Trim();
        if (raw.TryGetProperty("last_remaining", out var lr) && lr.ValueKind is JsonValueKind.Number)
            acc.LastRemaining = Numbers.Round2(lr.GetDouble());
        if (raw.TryGetProperty("available_points", out var ap) && ap.ValueKind is JsonValueKind.Number)
            acc.AvailablePoints = Numbers.Round2(ap.GetDouble());
        if (raw.TryGetProperty("quota_details", out var qd))
            acc.QuotaDetails = DoubaoQuotaDetail.FromJson(qd);
        acc.AlertNotifiedLevels = ParseIntList(raw.TryGetProperty("alert_notified_levels", out var an) ? an : default);
        acc.AuthErrorNotified = Bool(raw, "auth_error_notified", false);
        acc.ExhaustionNotified = Bool(raw, "exhaustion_notified", false);
        acc.LowQuotaNotified = Bool(raw, "low_quota_notified", false);
        return acc;
    }

    static List<int> ParseIntList(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Array) return [];
        return el.EnumerateArray().Select(x => x.TryGetInt32(out var n) ? n : (int?)null).Where(n => n is >= 1 and <= 100).Select(n => n!.Value).Distinct().OrderBy(x => x).ToList();
    }

    static void UnprotectField(JsonElement raw, string key, Action<string> ok, Action fail)
    {
        if (!raw.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.String) return;
        var stored = v.GetString() ?? "";
        if (stored.Length == 0) return;
        if (TokenProtector.TryUnprotect(stored, out var plain)) ok(plain);
        else fail();
    }

    static bool Bool(JsonElement raw, string key, bool fallback) =>
        raw.TryGetProperty(key, out var v) ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => fallback } : fallback;

    static string Str(JsonElement raw, string key, string fallback = "") =>
        raw.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;

    static int? IntVal(JsonElement raw, string key)
    {
        if (!raw.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out n)) return n;
        return null;
    }

    static double DoubleVal(JsonElement raw, string key, double fallback)
    {
        if (!raw.TryGetProperty(key, out var v)) return fallback;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return d;
        if (v.ValueKind == JsonValueKind.String
            && double.TryParse((v.GetString() ?? "").Replace("，", "."), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
            return d;
        return fallback;
    }

    static object ToDict(AppConfig cfg) => new
    {
        session_token = TokenProtector.DiskToken(cfg.SessionToken, cfg.StoredSessionToken, cfg.DecryptError && string.IsNullOrEmpty(cfg.SessionToken)),
        accounts = cfg.Accounts.Select(a => new Dictionary<string, object?>
        {
            ["id"] = a.Id,
            ["provider"] = a.Provider,
            ["label"] = a.Label,
            ["email"] = a.Email,
            ["password"] = TokenProtector.DiskToken(a.Password, a.StoredPassword, a.PasswordDecryptFailed),
            ["token"] = TokenProtector.DiskToken(a.Token, a.StoredToken, a.TokenDecryptFailed),
            ["auth_snapshot"] = TokenProtector.DiskToken(a.AuthSnapshot, a.StoredAuthSnapshot, a.AuthSnapshotDecryptFailed && string.IsNullOrEmpty(a.AuthSnapshot)),
            ["membership_type"] = a.MembershipType,
            ["account_kind"] = AccountValidity.SanitizeKind(a.AccountKind),
            ["temp_start_at"] = a.TempStartAt ?? "",
            ["temp_valid_days"] = a.TempValidDays,
            ["temp_valid_hours"] = a.TempValidHours,
            ["last_remaining"] = a.LastRemaining,
            ["available_points"] = a.AvailablePoints,
            ["quota_details"] = a.QuotaDetails.Select(item => item.ToDict()).ToList(),
            ["last_error"] = a.LastError,
            ["updated_at"] = a.UpdatedAt,
            ["usage_updated_at"] = a.UsageUpdatedAt,
            ["sync_updated_at"] = a.SyncUpdatedAt,
            ["label_updated_at"] = a.LabelUpdatedAt,
            ["alert_notified_levels"] = a.AlertNotifiedLevels,
            ["auth_error_notified"] = a.AuthErrorNotified,
            ["exhaustion_notified"] = a.ExhaustionNotified,
            ["low_quota_notified"] = a.LowQuotaNotified,
            ["actual_cny"] = a.ActualCny,
            ["channel"] = a.Channel,
            ["billing_cycle_start"] = a.BillingCycleStart,
            ["billing_cycle_end"] = a.BillingCycleEnd,
            ["report_start_date"] = a.ReportStartDate,
            ["report_end_date"] = a.ReportEndDate,
            ["avatar_url"] = a.AvatarUrl ?? "",
            ["auth_failed"] = a.AuthFailed,
            ["web_token"] = string.IsNullOrWhiteSpace(a.WebToken) ? null : TokenProtector.Protect(a.WebToken),
        }).ToList(),
        active_account_id = cfg.ActiveAccountId,
        active_account_updated_at = cfg.ActiveAccountUpdatedAt,
        tray_account_id = cfg.TrayAccountId,
        active_doubao_account_id = cfg.ActiveDoubaoAccountId,
        settings_field_updated_at = cfg.SettingsFieldUpdatedAt,
        refresh_interval_minutes = cfg.RefreshIntervalMinutes,
        low_quota_threshold = cfg.LowQuotaThreshold,
        alert_thresholds = cfg.AlertThresholds,
        notify_enabled = cfg.NotifyEnabled,
        notify_exhaustion_risk = cfg.NotifyExhaustionRisk,
        autostart_enabled = cfg.AutostartEnabled,
        auto_update_enabled = cfg.AutoUpdateEnabled,
        update_last_check_at = cfg.UpdateLastCheckAt,
        update_last_error = cfg.UpdateLastError,
        update_installed_sha = cfg.UpdateInstalledSha,
        update_installed_asset_id = cfg.UpdateInstalledAssetId,
        tray_display_mode = cfg.TrayDisplayMode,
        color_mode = AppConfig.NormalizeAppearance(cfg.ColorMode),
        floating_bar_enabled = cfg.FloatingBarEnabled,
        floating_bar_side = AppConfig.NormalizeFloatingBarSide(cfg.FloatingBarSide),
        floating_bar_opacity = AppConfig.NormalizeFloatingBarOpacity(cfg.FloatingBarOpacity),
        floating_bar_metric = AppConfig.NormalizeFloatingBarMetric(cfg.FloatingBarMetric),
        floating_bar_cursor_daily_target = AppConfig.NormalizeFloatingBarDailyTarget(cfg.FloatingBarCursorDailyTarget),
        floating_bar_doubao_daily_target = AppConfig.NormalizeFloatingBarDailyTarget(cfg.FloatingBarDoubaoDailyTarget),
        doubao_checkin_enabled = cfg.DoubaoCheckinEnabled,
        doubao_checkin_time = AppConfig.NormalizeDoubaoCheckinTime(cfg.DoubaoCheckinTime),
        doubao_checkin_last_attempt_date = cfg.DoubaoCheckinLastAttemptDate,
        doubao_checkin_attempts = Math.Max(0, cfg.DoubaoCheckinAttempts),
        doubao_checkin_last_result = cfg.DoubaoCheckinLastResult,
        doubao_checkin_last_message = cfg.DoubaoCheckinLastMessage,
        doubao_checkin_last_at = cfg.DoubaoCheckinLastAt,
        monthly_plan_usd = cfg.MonthlyPlanUsd,
        actual_cny = cfg.ActualCny,
        usd_cny_rate = cfg.UsdCnyRate,
        low_quota_notified = cfg.LowQuotaNotified,
        auth_error_notified = cfg.AuthErrorNotified,
        alert_notified_levels = cfg.AlertNotifiedLevels,
        exhaustion_notified = cfg.ExhaustionNotified,
        sync_enabled = cfg.SyncEnabled,
        sync_storage = AccountSync.NormalizeSyncStorage(cfg.SyncStorage, cfg.SyncSecret),
        sync_secret = TokenProtector.DiskToken(cfg.SyncSecret, cfg.StoredSyncSecret, cfg.SyncSecretDecryptFailed && string.IsNullOrEmpty(cfg.SyncSecret)),
        sync_device_id = cfg.SyncDeviceId,
        sync_last_at = cfg.SyncLastAt,
        sync_last_error = cfg.SyncLastError,
        cloud_email = cfg.CloudEmail,
        cloud_access_token = TokenProtector.DiskToken(cfg.CloudAccessToken, cfg.StoredCloudAccessToken, cfg.CloudAccessDecryptFailed && string.IsNullOrEmpty(cfg.CloudAccessToken)),
        cloud_refresh_token = TokenProtector.DiskToken(cfg.CloudRefreshToken, cfg.StoredCloudRefreshToken, cfg.CloudRefreshDecryptFailed && string.IsNullOrEmpty(cfg.CloudRefreshToken)),
        cloud_revision = cfg.CloudRevision,
        deleted_accounts = cfg.DeletedAccounts.Select(d => new Dictionary<string, object?>
        {
            ["id"] = d.Id,
            ["deleted_at"] = d.DeletedAt,
        }).ToList(),
    };

    static Dictionary<string, string> ParseFieldUpdatedAt(JsonElement raw)
    {
        if (!raw.TryGetProperty("settings_field_updated_at", out var obj) || obj.ValueKind != JsonValueKind.Object)
            return new Dictionary<string, string>(StringComparer.Ordinal);
        var rows = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var prop in obj.EnumerateObject())
            rows[prop.Name] = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() ?? "" : "";
        return AccountSync.SanitizeFieldUpdatedAt(rows);
    }

    static List<DeletedAccount> ParseDeleted(JsonElement raw)
    {
        if (!raw.TryGetProperty("deleted_accounts", out var arr) || arr.ValueKind != JsonValueKind.Array) return [];
        var rows = new List<DeletedAccount>();
        foreach (var item in arr.EnumerateArray())
            rows.Add(new DeletedAccount { Id = Str(item, "id").Trim(), DeletedAt = Str(item, "deleted_at").Trim() });
        return AccountSync.SanitizeDeleted(rows);
    }
}
