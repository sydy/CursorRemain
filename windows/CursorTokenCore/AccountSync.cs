using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CursorTokenCore;

public sealed class DeletedAccount
{
    public string Id { get; set; } = "";
    public string DeletedAt { get; set; } = "";
}

public sealed class SyncAccount
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string Token { get; set; } = "";
    public string MembershipType { get; set; } = "";
    public string AccountKind { get; set; } = AccountValidity.LongTerm;
    public string TempStartAt { get; set; } = "";
    public int TempValidDays { get; set; }
    public int TempValidHours { get; set; }
    public double ActualCny { get; set; }
    public string Channel { get; set; } = "";
    public string SyncUpdatedAt { get; set; } = "";
    public string LabelUpdatedAt { get; set; } = "";
    public double? LastRemaining { get; set; }
    public string LastError { get; set; } = "";
    public string UsageUpdatedAt { get; set; } = "";
    public string BillingCycleStart { get; set; } = "";
    public string BillingCycleEnd { get; set; } = "";
}

public sealed class SyncUsage
{
    public string AccountId { get; set; } = "";
    public List<HistoryPoint> History { get; set; } = [];
    public List<UsageEvent> Events { get; set; } = [];
    public List<UsageEvent> TeamEvents { get; set; } = [];
}

public sealed class UsageEventMeta
{
    public long LastTimestampMs { get; set; }
    public string OwningUser { get; set; } = "";
}

public sealed class SyncSettings
{
    public int RefreshIntervalMinutes { get; set; } = 10;
    public List<int> AlertThresholds { get; set; } = [50, 20, 5];
    public bool NotifyEnabled { get; set; } = true;
    public bool NotifyExhaustionRisk { get; set; } = true;
    public string TrayDisplayMode { get; set; } = "ring";
    public double MonthlyPlanUsd { get; set; }
    public double UsdCnyRate { get; set; } = UsageEvents.DefaultUsdCnyRate;
    public Dictionary<string, string> FieldUpdatedAt { get; set; } = new(StringComparer.Ordinal);
}

public sealed class SyncSnapshot
{
    public int Version { get; set; } = 1;
    public string UpdatedAt { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string ActiveAccountId { get; set; } = "";
    public string ActiveAccountUpdatedAt { get; set; } = "";
    public List<SyncAccount> Accounts { get; set; } = [];
    public List<DeletedAccount> Deleted { get; set; } = [];
    public SyncSettings? Settings { get; set; }
    public List<SyncUsage>? Usage { get; set; }
    public List<SyncDoubaoUsage>? DoubaoUsage { get; set; }
    public List<SyncDoubaoAccount>? DoubaoAccounts { get; set; }
    public Dictionary<string, UsageEventMeta>? EventMeta { get; set; }
}

public sealed class SyncStatus
{
    public bool Ok { get; set; }
    public bool Changed { get; set; }
    public bool Pushed { get; set; }
    public string Message { get; set; } = "";
    public string Path { get; set; } = "";
    /// <summary>Server said the session is dead (refresh token rotated/revoked); caller must persist the cleared session.</summary>
    public bool AuthExpired { get; set; }
}

public static class AccountSync
{
    static readonly JsonSerializerOptions QJsonOpt = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public const string Format = "cursortokentray.accounts.v1";
    public const string FormatV2 = "cursortokentray.sync.v2";
    public const string Filename = "CursorRemain.accounts.sync";
    public const string Kdf = "pbkdf2-sha256";
    public const int DefaultIterations = 600_000;
    public const int MinimumDataPassphraseLength = 16;
    public const int KeyLen = 32;
    public const int SaltLen = 16;
    public const int NonceLen = 12;
    public const int TagLen = 16;
    public const int SyncUsageHistoryDays = 21;
    public const int SyncUsageEventDays = 120;
    public const int SyncPlaintextBudget = 360_000;
    /// <summary>服务器保存明细（/v1/store）上限 8MB，但弱网下 2MB+ 上传容易超时；上传前裁剪到约 4MB（完整覆盖当前月明细）。</summary>
    public const int SyncStorePlaintextBudget = 4_000_000;
    public const int SyncCompressMinBytes = 2048;
    public static readonly string[] SettingsFieldKeys =
    [
        "refresh_interval_minutes",
        "alert_thresholds",
        "notify_enabled",
        "notify_exhaustion_risk",
        "tray_display_mode",
        "monthly_plan_usd",
        "usd_cny_rate",
    ];
    static readonly HashSet<string> FileSuffixes = new(StringComparer.OrdinalIgnoreCase) { ".sync", ".json" };

    public static string NowIso(DateTimeOffset? now = null)
    {
        var stamp = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        return stamp.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
    }

    public static string FormatLocal(string? value, string format = "yyyy-MM-dd HH:mm:ss")
    {
        var stamp = ParseIso(value);
        if (stamp is null) return (value ?? "").Trim();
        return stamp.Value.ToLocalTime().ToString(format, System.Globalization.CultureInfo.InvariantCulture);
    }

    public static DateTimeOffset? ParseIso(string? value)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0) return null;
        if (DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out var stamp))
            return stamp;
        return null;
    }

    public static int CompareIso(string? left, string? right) =>
        RustCore.Call("compare_iso", new { left = left ?? "", right = right ?? "" }).GetInt32();

    public static string NewerIso(string? left, string? right) =>
        RustCore.String("newer_iso", new { left = left ?? "", right = right ?? "" });

    public static string ResolveSyncPath(string path)
    {
        var raw = (path ?? "").Trim();
        if (raw.Length == 0) return "";
        var expanded = raw.StartsWith('~')
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), raw[1..].TrimStart('/', '\\'))
            : raw;
        var suffix = Path.GetExtension(expanded);
        if (raw.EndsWith('/') || raw.EndsWith('\\') || Directory.Exists(expanded) || !FileSuffixes.Contains(suffix))
            return Path.Combine(expanded, Filename);
        return expanded;
    }

    public static string EnsureDeviceId(AppConfig cfg)
    {
        if (!string.IsNullOrWhiteSpace(cfg.SyncDeviceId)) return cfg.SyncDeviceId.Trim();
        cfg.SyncDeviceId = Guid.NewGuid().ToString();
        return cfg.SyncDeviceId;
    }

    public static List<DeletedAccount> SanitizeDeleted(IEnumerable<DeletedAccount>? raw)
    {
        var best = new Dictionary<string, string>(StringComparer.Ordinal);
        if (raw is not null)
        {
            foreach (var item in raw)
            {
                var id = (item.Id ?? "").Trim();
                var deletedAt = (item.DeletedAt ?? "").Trim();
                if (id.Length == 0 || deletedAt.Length == 0) continue;
                if (!best.TryGetValue(id, out var prev) || CompareIso(deletedAt, prev) >= 0)
                    best[id] = deletedAt;
            }
        }
        return best.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new DeletedAccount { Id = kv.Key, DeletedAt = kv.Value }).ToList();
    }

    public static void RememberDeleted(AppConfig cfg, string accountId, string? deletedAt = null)
    {
        var id = (accountId ?? "").Trim();
        if (id.Length == 0) return;
        var rows = SanitizeDeleted(cfg.DeletedAccounts).Where(r => r.Id != id).ToList();
        rows.Add(new DeletedAccount { Id = id, DeletedAt = deletedAt ?? NowIso() });
        cfg.DeletedAccounts = SanitizeDeleted(rows);
    }

    public static void ForgetDeleted(AppConfig cfg, string accountId)
    {
        var id = (accountId ?? "").Trim();
        cfg.DeletedAccounts = SanitizeDeleted(cfg.DeletedAccounts).Where(r => r.Id != id).ToList();
    }

    public static void TouchAccount(Account account, string? stamp = null) =>
        account.SyncUpdatedAt = stamp ?? NowIso();

    public static SyncAccount SnapshotAccount(Account account) => new()
    {
        Id = (account.Id ?? "").Trim(),
        Label = (account.Label ?? "").Trim(),
        Email = CursorPasswordLogin.SanitizeEmail(account.Email),
        Password = account.Password ?? "",
        Token = (account.Token ?? "").Trim(),
        MembershipType = (account.MembershipType ?? "").Trim(),
        AccountKind = AccountValidity.SanitizeKind(account.AccountKind),
        TempStartAt = (account.TempStartAt ?? "").Trim(),
        TempValidDays = AccountValidity.ClampDays(account.TempValidDays),
        TempValidHours = AccountValidity.ClampHours(account.TempValidHours),
        ActualCny = UsageEvents.ClampActualCny(account.ActualCny),
        Channel = UsageEvents.SanitizeChannel(account.Channel),
        SyncUpdatedAt = (account.SyncUpdatedAt ?? "").Trim(),
        LabelUpdatedAt = (account.LabelUpdatedAt ?? "").Trim(),
        LastRemaining = account.LastRemaining,
        LastError = account.LastError ?? "",
        UsageUpdatedAt = (account.UsageUpdatedAt ?? "").Trim(),
        BillingCycleStart = (account.BillingCycleStart ?? "").Trim(),
        BillingCycleEnd = (account.BillingCycleEnd ?? "").Trim(),
    };

    public static SyncAccount SnapshotAccount(SyncAccount account) => new()
    {
        Id = (account.Id ?? "").Trim(),
        Label = (account.Label ?? "").Trim(),
        Email = CursorPasswordLogin.SanitizeEmail(account.Email),
        Password = account.Password ?? "",
        Token = (account.Token ?? "").Trim(),
        MembershipType = (account.MembershipType ?? "").Trim(),
        AccountKind = AccountValidity.SanitizeKind(account.AccountKind),
        TempStartAt = (account.TempStartAt ?? "").Trim(),
        TempValidDays = AccountValidity.ClampDays(account.TempValidDays),
        TempValidHours = AccountValidity.ClampHours(account.TempValidHours),
        ActualCny = UsageEvents.ClampActualCny(account.ActualCny),
        Channel = UsageEvents.SanitizeChannel(account.Channel),
        SyncUpdatedAt = (account.SyncUpdatedAt ?? "").Trim(),
        LabelUpdatedAt = (account.LabelUpdatedAt ?? "").Trim(),
        LastRemaining = account.LastRemaining,
        LastError = account.LastError ?? "",
        UsageUpdatedAt = (account.UsageUpdatedAt ?? "").Trim(),
        BillingCycleStart = (account.BillingCycleStart ?? "").Trim(),
        BillingCycleEnd = (account.BillingCycleEnd ?? "").Trim(),
    };

    static bool HasUsageFields(SyncAccount row) =>
        !string.IsNullOrWhiteSpace(row.UsageUpdatedAt)
        || row.LastRemaining is not null
        || !string.IsNullOrWhiteSpace(row.BillingCycleStart)
        || !string.IsNullOrWhiteSpace(row.BillingCycleEnd)
        || !string.IsNullOrWhiteSpace(row.LastError);

    static SyncAccount CombineAccounts(SyncAccount left, SyncAccount right)
    {
        var identCmp = CompareIso(left.SyncUpdatedAt, right.SyncUpdatedAt);
        var ident = identCmp > 0 ? left : identCmp < 0 ? right : (left.Token.Length > 0 || right.Token.Length == 0 ? left : right);
        var usageCmp = CompareIso(left.UsageUpdatedAt, right.UsageUpdatedAt);
        SyncAccount usage;
        if (usageCmp > 0) usage = left;
        else if (usageCmp < 0) usage = right;
        else usage = left.LastRemaining is not null || right.LastRemaining is null ? left : right;
        var merged = SnapshotAccount(ident);
        if (string.IsNullOrEmpty(merged.Email))
            merged.Email = CursorPasswordLogin.SanitizeEmail(
                string.IsNullOrEmpty(left.Email) ? right.Email : left.Email);
        if (string.IsNullOrEmpty(merged.Password))
            merged.Password = string.IsNullOrEmpty(left.Password) ? right.Password : left.Password;
        var labelFrom = ChooseLabel(left, right, ident);
        merged.Label = labelFrom.Label;
        merged.LabelUpdatedAt = labelFrom.LabelUpdatedAt;
        merged.LastRemaining = usage.LastRemaining;
        merged.LastError = usage.LastError;
        merged.UsageUpdatedAt = usage.UsageUpdatedAt;
        merged.BillingCycleStart = usage.BillingCycleStart;
        merged.BillingCycleEnd = usage.BillingCycleEnd;
        return merged;
    }

    static SyncAccount ChooseLabel(SyncAccount left, SyncAccount right, SyncAccount ident)
    {
        if (!string.IsNullOrEmpty(left.LabelUpdatedAt) || !string.IsNullOrEmpty(right.LabelUpdatedAt))
        {
            var cmp = CompareIso(left.LabelUpdatedAt, right.LabelUpdatedAt);
            return cmp > 0 ? left : cmp < 0 ? right : ident;
        }
        var leftCustom = IsCustomLabel(left.Label, left.Email);
        var rightCustom = IsCustomLabel(right.Label, right.Email);
        if (leftCustom && !rightCustom) return left;
        if (rightCustom && !leftCustom) return right;
        return ident;
    }

    static bool IsCustomLabel(string label, string email)
    {
        label = (label ?? "").Trim();
        if (label.Length == 0) return false;
        email = CursorPasswordLogin.SanitizeEmail(email);
        return email.Length == 0 || !label.Equals(email, StringComparison.OrdinalIgnoreCase);
    }

    internal static List<HistoryPoint> MergeHistory(IEnumerable<HistoryPoint>? left, IEnumerable<HistoryPoint>? right)
    {
        var best = new Dictionary<long, HistoryPoint>();
        foreach (var src in (left ?? []).Concat(right ?? []))
        {
            var key = (long)Math.Round(src.Ts * 1000);
            if (!best.TryGetValue(key, out var prev)
                || ((src.Auto is not null || src.Api is not null) && prev.Auto is null && prev.Api is null))
                best[key] = src;
        }
        return best.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();
    }

    static SyncUsage SnapshotUsage(SyncUsage raw) => new()
    {
        AccountId = (raw.AccountId ?? "").Trim(),
        History = [.. raw.History],
        Events = UsageEvents.Merge(raw.Events, []),
        TeamEvents = UsageEvents.Merge(raw.TeamEvents, []),
    };

    public static List<SyncUsage>? MergeUsage(IEnumerable<SyncUsage>? local, IEnumerable<SyncUsage>? remote, ISet<string> keepIds)
    {
        if (local is null && remote is null) return null;
        var rows = new Dictionary<string, SyncUsage>(StringComparer.Ordinal);
        foreach (var src in (local ?? []).Concat(remote ?? []))
        {
            var row = SnapshotUsage(src);
            if (row.AccountId.Length == 0 || (keepIds.Count > 0 && !keepIds.Contains(row.AccountId))) continue;
            if (!rows.TryGetValue(row.AccountId, out var prev))
            {
                rows[row.AccountId] = row;
                continue;
            }
            rows[row.AccountId] = new SyncUsage
            {
                AccountId = row.AccountId,
                History = MergeHistory(prev.History, row.History),
                Events = UsageEvents.Merge(prev.Events, row.Events),
                TeamEvents = UsageEvents.Merge(prev.TeamEvents, row.TeamEvents),
            };
        }
        return rows.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value).ToList();
    }

    static List<SyncUsage> SnapshotUsageFromFiles(IEnumerable<string> accountIds, string? directory = null)
    {
        var cutoff = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - SyncUsageEventDays * 86400L * 1000;
        var rows = new List<SyncUsage>();
        foreach (var aid in accountIds)
        {
            if (string.IsNullOrWhiteSpace(aid)) continue;
            var history = UsageHistory.LoadRecent(SyncUsageHistoryDays, aid, directory);
            var events = UsageEvents.Prune(UsageEvents.Load(aid, false, directory), cutoff);
            var team = UsageEvents.Prune(UsageEvents.Load(aid, true, directory), cutoff);
            if (history.Count == 0 && events.Count == 0 && team.Count == 0) continue;
            rows.Add(new SyncUsage { AccountId = aid, History = history, Events = events, TeamEvents = team });
        }
        return rows;
    }

    static bool ApplyUsageToFiles(IEnumerable<SyncUsage>? usage, ISet<string> keepIds, string? directory = null)
    {
        if (usage is null) return false;
        var changed = false;
        foreach (var src in usage)
        {
            var row = SnapshotUsage(src);
            if (row.AccountId.Length == 0 || !keepIds.Contains(row.AccountId)) continue;
            if (UsageHistory.Replace(row.History, row.AccountId, directory)) changed = true;
            // 同步快照为了体积只带近 21 天，回写时必须并进本地已有明细，
            // 否则每轮云同步都会把更早的历史从本地删掉（报表里那些日期就永远空了）。
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (UsageEvents.MergeIntoFile(row.Events, row.AccountId, false, directory, nowMs)) changed = true;
            if (UsageEvents.MergeIntoFile(row.TeamEvents, row.AccountId, true, directory, nowMs)) changed = true;
        }
        return changed;
    }

    static string UsageIdentity(IEnumerable<SyncUsage>? usage)
    {
        if (usage is null) return "";
        return string.Join("|", usage.OrderBy(u => u.AccountId, StringComparer.Ordinal).Select(u =>
        {
            var hist = string.Join(",", u.History.OrderBy(p => p.Ts).Select(p =>
            {
                var ts = (long)Math.Round(p.Ts * 100, MidpointRounding.AwayFromZero);
                var rem = (long)Math.Round(p.Remaining * 10000, MidpointRounding.AwayFromZero);
                var auto = p.Auto.HasValue ? ((long)Math.Round(p.Auto.Value * 10000, MidpointRounding.AwayFromZero)).ToString() : "-1";
                var api = p.Api.HasValue ? ((long)Math.Round(p.Api.Value * 10000, MidpointRounding.AwayFromZero)).ToString() : "-1";
                return $"{ts}:{rem}:{auto}:{api}";
            }));
            var events = string.Join(",", u.Events.Select(e => e.Id).OrderBy(x => x, StringComparer.Ordinal));
            var team = string.Join(",", u.TeamEvents.Select(e => e.Id).OrderBy(x => x, StringComparer.Ordinal));
            return $"{u.AccountId}\n{hist}\n{events}\n{team}";
        }));
    }

    public static Dictionary<string, string> SanitizeFieldUpdatedAt(Dictionary<string, string>? raw)
    {
        var outMap = new Dictionary<string, string>(StringComparer.Ordinal);
        if (raw is null) return outMap;
        foreach (var key in SettingsFieldKeys)
        {
            if (!raw.TryGetValue(key, out var stamp)) continue;
            stamp = (stamp ?? "").Trim();
            if (stamp.Length > 0 && ParseIso(stamp) is not null) outMap[key] = stamp;
        }
        return outMap;
    }

    public static SyncSettings SnapshotSettings(AppConfig cfg) => CopySettings(new SyncSettings
    {
        RefreshIntervalMinutes = Math.Max(1, cfg.RefreshIntervalMinutes),
        AlertThresholds = cfg.AlertThresholds.Count == 0 ? [50, 20, 5] : [.. cfg.AlertThresholds],
        NotifyEnabled = cfg.NotifyEnabled,
        NotifyExhaustionRisk = cfg.NotifyExhaustionRisk,
        TrayDisplayMode = cfg.TrayDisplayMode is "ring" or "number" or "dot" ? cfg.TrayDisplayMode : "ring",
        MonthlyPlanUsd = UsageEvents.ClampMonthlyPlanUsd(cfg.MonthlyPlanUsd),
        UsdCnyRate = UsageEvents.ClampUsdCnyRate(cfg.UsdCnyRate),
        FieldUpdatedAt = SanitizeFieldUpdatedAt(cfg.SettingsFieldUpdatedAt),
    });

    public static SyncSettings SnapshotSettings(SyncSettings settings) => CopySettings(settings);

    static SyncSettings CopySettings(SyncSettings settings) => new()
    {
        RefreshIntervalMinutes = Math.Max(1, settings.RefreshIntervalMinutes),
        AlertThresholds = settings.AlertThresholds.Count == 0 ? [50, 20, 5] : [.. settings.AlertThresholds],
        NotifyEnabled = settings.NotifyEnabled,
        NotifyExhaustionRisk = settings.NotifyExhaustionRisk,
        TrayDisplayMode = settings.TrayDisplayMode is "ring" or "number" or "dot" ? settings.TrayDisplayMode : "ring",
        MonthlyPlanUsd = UsageEvents.ClampMonthlyPlanUsd(settings.MonthlyPlanUsd),
        UsdCnyRate = UsageEvents.ClampUsdCnyRate(settings.UsdCnyRate),
        FieldUpdatedAt = SanitizeFieldUpdatedAt(settings.FieldUpdatedAt),
    };

    static object? SettingsFieldValue(SyncSettings row, string key) => key switch
    {
        "refresh_interval_minutes" => row.RefreshIntervalMinutes,
        "alert_thresholds" => string.Join(",", row.AlertThresholds),
        "notify_enabled" => row.NotifyEnabled,
        "notify_exhaustion_risk" => row.NotifyExhaustionRisk,
        "tray_display_mode" => row.TrayDisplayMode,
        "monthly_plan_usd" => row.MonthlyPlanUsd,
        "usd_cny_rate" => row.UsdCnyRate,
        _ => null,
    };

    static void SetSettingsField(SyncSettings row, string key, SyncSettings src)
    {
        switch (key)
        {
            case "refresh_interval_minutes": row.RefreshIntervalMinutes = src.RefreshIntervalMinutes; break;
            case "alert_thresholds": row.AlertThresholds = [.. src.AlertThresholds]; break;
            case "notify_enabled": row.NotifyEnabled = src.NotifyEnabled; break;
            case "notify_exhaustion_risk": row.NotifyExhaustionRisk = src.NotifyExhaustionRisk; break;
            case "tray_display_mode": row.TrayDisplayMode = src.TrayDisplayMode; break;
            case "monthly_plan_usd": row.MonthlyPlanUsd = src.MonthlyPlanUsd; break;
            case "usd_cny_rate": row.UsdCnyRate = src.UsdCnyRate; break;
        }
    }

    public static void ApplySettings(AppConfig cfg, SyncSettings? settings)
    {
        if (settings is null) return;
        var row = SnapshotSettings(settings);
        cfg.RefreshIntervalMinutes = row.RefreshIntervalMinutes;
        cfg.AlertThresholds = row.AlertThresholds;
        cfg.NotifyEnabled = row.NotifyEnabled;
        cfg.NotifyExhaustionRisk = row.NotifyExhaustionRisk;
        cfg.TrayDisplayMode = row.TrayDisplayMode;
        cfg.MonthlyPlanUsd = row.MonthlyPlanUsd;
        cfg.UsdCnyRate = row.UsdCnyRate;
        if (row.FieldUpdatedAt.Count > 0)
            cfg.SettingsFieldUpdatedAt = new Dictionary<string, string>(row.FieldUpdatedAt, StringComparer.Ordinal);
    }

    public static void TouchActiveAccount(AppConfig cfg, string? stamp = null) =>
        cfg.ActiveAccountUpdatedAt = stamp ?? NowIso();

    public static void TouchChangedSettings(AppConfig cfg, SyncSettings previous, string? stamp = null)
    {
        var when = stamp ?? NowIso();
        var before = SnapshotSettings(previous);
        var after = SnapshotSettings(cfg);
        var stamps = SanitizeFieldUpdatedAt(cfg.SettingsFieldUpdatedAt);
        foreach (var key in SettingsFieldKeys)
        {
            if (!Equals(SettingsFieldValue(before, key), SettingsFieldValue(after, key)))
                stamps[key] = when;
        }
        cfg.SettingsFieldUpdatedAt = stamps;
    }

    public static SyncSettings? MergeSettings(SyncSettings? local, SyncSettings? remote, string? localFallback, string? remoteFallback)
    {
        if (local is null && remote is null) return null;
        if (local is null) return SnapshotSettings(remote!);
        if (remote is null) return SnapshotSettings(local);
        var left = SnapshotSettings(local);
        var right = SnapshotSettings(remote);
        var merged = new SyncSettings();
        var stamps = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in SettingsFieldKeys)
        {
            var lAt = left.FieldUpdatedAt.TryGetValue(key, out var ls) ? ls : localFallback ?? "";
            var rAt = right.FieldUpdatedAt.TryGetValue(key, out var rs) ? rs : remoteFallback ?? "";
            if (CompareIso(rAt, lAt) > 0)
            {
                SetSettingsField(merged, key, right);
                if (!string.IsNullOrWhiteSpace(rAt)) stamps[key] = rAt;
            }
            else
            {
                SetSettingsField(merged, key, left);
                if (!string.IsNullOrWhiteSpace(lAt)) stamps[key] = lAt;
            }
        }
        var row = SnapshotSettings(merged);
        row.FieldUpdatedAt = SanitizeFieldUpdatedAt(stamps);
        return row;
    }

    public static string SettingsIdentity(SyncSettings? settings)
    {
        if (settings is null) return "";
        var row = SnapshotSettings(settings);
        return $"{row.RefreshIntervalMinutes}\n{string.Join(",", row.AlertThresholds)}\n{row.NotifyEnabled}\n{row.NotifyExhaustionRisk}\n{row.TrayDisplayMode}\n{row.MonthlyPlanUsd}\n{row.UsdCnyRate}";
    }

    /// <summary>只含账号、设置和豆包元数据的轻量快照（不含用量明细），用于同步完成后的配置合并。</summary>
    public static SyncSnapshot SnapshotConfigOnly(AppConfig cfg)
    {
        var accounts = new List<SyncAccount>();
        foreach (var acc in cfg.CursorAccounts)
        {
            var row = SnapshotAccount(acc);
            if (row.Id.Length == 0 || row.Token.Length == 0) continue;
            accounts.Add(row);
        }
        return new SyncSnapshot
        {
            Version = 1,
            UpdatedAt = cfg.SyncLastAt ?? "",
            DeviceId = cfg.SyncDeviceId ?? "",
            ActiveAccountId = cfg.ActiveAccountId ?? "",
            ActiveAccountUpdatedAt = cfg.ActiveAccountUpdatedAt ?? "",
            Accounts = accounts,
            Deleted = SanitizeDeleted(cfg.DeletedAccounts),
            Settings = SnapshotSettings(cfg),
            Usage = null,
            DoubaoUsage = null,
            DoubaoAccounts = cfg.DoubaoAccounts.Select(a => new SyncDoubaoAccount
            {
                Id = a.Id,
                Label = a.DisplayLabel,
                MembershipType = a.MembershipType,
                LastRemaining = a.LastRemaining,
                AvailablePoints = a.AvailablePoints,
                QuotaDetails = DoubaoQuotaDetail.Clean(a.QuotaDetails),
                UsageUpdatedAt = a.UsageUpdatedAt,
                LastError = a.LastError,
                HasToken = !string.IsNullOrWhiteSpace(a.Token),
            }).ToList(),
        };
    }

    public static SyncSnapshot SnapshotFromConfig(AppConfig cfg, string? directory = null)
    {
        var accounts = new List<SyncAccount>();
        foreach (var acc in cfg.CursorAccounts)
        {
            // Doubao credentials stay out of cloud sync: old clients would treat the Cookie as a
            // Cursor token and send it to cursor.com. Only public usage details ride in `doubao_usage`.
            var row = SnapshotAccount(acc);
            if (row.Id.Length == 0 || row.Token.Length == 0) continue;
            accounts.Add(row);
        }
        return new SyncSnapshot
        {
            Version = 1,
            UpdatedAt = cfg.SyncLastAt ?? "",
            DeviceId = cfg.SyncDeviceId ?? "",
            ActiveAccountId = cfg.ActiveAccountId ?? "",
            ActiveAccountUpdatedAt = cfg.ActiveAccountUpdatedAt ?? "",
            Accounts = accounts,
            Deleted = SanitizeDeleted(cfg.DeletedAccounts),
            Settings = SnapshotSettings(cfg),
            Usage = SnapshotUsageFromFiles(accounts.Select(a => a.Id), directory),
            DoubaoUsage = DoubaoUsageStore.Rows(cfg, directory),
            DoubaoAccounts = cfg.DoubaoAccounts.Select(a => new SyncDoubaoAccount
            {
                Id = a.Id,
                Label = a.DisplayLabel,
                MembershipType = a.MembershipType,
                LastRemaining = a.LastRemaining,
                AvailablePoints = a.AvailablePoints,
                QuotaDetails = DoubaoQuotaDetail.Clean(a.QuotaDetails),
                UsageUpdatedAt = a.UsageUpdatedAt,
                LastError = a.LastError,
                HasToken = !string.IsNullOrWhiteSpace(a.Token),
            }).ToList(),
        };
    }

    public static string DoubaoAccountsIdentity(List<SyncDoubaoAccount>? rows)
    {
        if (rows is null || rows.Count == 0) return "";
        return string.Join("|", rows.OrderBy(r => r.Id, StringComparer.Ordinal).Select(r =>
            $"{r.Id}\n{r.Label}\n{r.MembershipType}\n{r.LastRemaining}\n{r.AvailablePoints}\n{DoubaoQuotaDetail.Signature(r.QuotaDetails)}\n{r.UsageUpdatedAt}\n{r.LastError}\n{r.HasToken}"));
    }

    public static string SnapshotIdentity(SyncSnapshot snap)
    {
        var accounts = snap.Accounts.OrderBy(a => a.Id, StringComparer.Ordinal)
            .Select(a => $"{a.Id}\n{a.Label}\n{a.Email}\n{a.Password}\n{a.Token}\n{a.MembershipType}\n{a.AccountKind}\n{a.TempStartAt}\n{a.TempValidDays}\n{a.TempValidHours}\n{a.ActualCny}\n{a.Channel}\n{a.SyncUpdatedAt}\n{a.LabelUpdatedAt}\n{a.LastRemaining}\n{a.LastError}\n{a.UsageUpdatedAt}\n{a.BillingCycleStart}\n{a.BillingCycleEnd}");
        var deleted = snap.Deleted.OrderBy(d => d.Id, StringComparer.Ordinal)
            .Select(d => $"{d.Id}\n{d.DeletedAt}");
        return $"{snap.ActiveAccountId}\n{string.Join("|", accounts)}\n{string.Join("|", deleted)}\n{SettingsIdentity(snap.Settings)}\n{UsageIdentity(snap.Usage)}\n{DoubaoUsageStore.Identity(snap.DoubaoUsage)}\n{DoubaoAccountsIdentity(snap.DoubaoAccounts)}";
    }

    public static SyncSnapshot MergeSnapshots(SyncSnapshot local, SyncSnapshot remote)
    {
        var result = RustCore.Call("merge_sync_snapshots", new { local = SnapshotJson(local), remote = SnapshotJson(remote) });
        return SnapshotFromJson(result);
    }

    static object SnapshotJson(SyncSnapshot snap) => new
    {
        updated_at = snap.UpdatedAt,
        device_id = snap.DeviceId,
        active_account_id = snap.ActiveAccountId,
        active_account_updated_at = snap.ActiveAccountUpdatedAt,
        accounts = snap.Accounts.Select(a => new
        {
            id = a.Id, label = a.Label, email = a.Email, password = a.Password, token = a.Token,
            membership_type = a.MembershipType, account_kind = a.AccountKind, temp_start_at = a.TempStartAt,
            temp_valid_days = a.TempValidDays, temp_valid_hours = a.TempValidHours, actual_cny = a.ActualCny,
            channel = a.Channel, sync_updated_at = a.SyncUpdatedAt, label_updated_at = a.LabelUpdatedAt, last_remaining = a.LastRemaining,
            last_error = a.LastError, usage_updated_at = a.UsageUpdatedAt,
            billing_cycle_start = a.BillingCycleStart, billing_cycle_end = a.BillingCycleEnd,
        }),
        deleted = snap.Deleted.Select(d => new { id = d.Id, deleted_at = d.DeletedAt }),
        settings = snap.Settings is null ? null : (object)new
        {
            refresh_interval_minutes = snap.Settings.RefreshIntervalMinutes,
            alert_thresholds = snap.Settings.AlertThresholds,
            notify_enabled = snap.Settings.NotifyEnabled,
            notify_exhaustion_risk = snap.Settings.NotifyExhaustionRisk,
            tray_display_mode = snap.Settings.TrayDisplayMode,
            monthly_plan_usd = snap.Settings.MonthlyPlanUsd,
            usd_cny_rate = snap.Settings.UsdCnyRate,
            field_updated_at = snap.Settings.FieldUpdatedAt,
        },
        usage = snap.Usage?.Select(u => new
        {
            account_id = u.AccountId,
            history = u.History.Select(h => new { ts = h.Ts, remaining = h.Remaining, auto = h.Auto, api = h.Api }),
            events = u.Events.Select(EventJson),
            team_events = u.TeamEvents.Select(EventJson),
        }),
        doubao_usage = snap.DoubaoUsage?.Select(u => new
        {
            account_id = u.AccountId,
            label = u.Label,
            records = u.Records.Select(r => r.ToDict()),
        }),
        doubao_accounts = snap.DoubaoAccounts?.Select(a => new
        {
            id = a.Id,
            label = a.Label,
            membership_type = a.MembershipType,
            last_remaining = a.LastRemaining,
            available_points = a.AvailablePoints,
            quota_details = a.QuotaDetails.Select(item => item.ToDict()),
            usage_updated_at = a.UsageUpdatedAt,
            last_error = a.LastError,
            has_token = a.HasToken,
        }),
    };

    internal static List<object> UsagePayload(IEnumerable<SyncUsage> rows) =>
        rows.Select(u => (object)new
        {
            account_id = u.AccountId,
            history = u.History.Select(h => new { ts = h.Ts, remaining = h.Remaining, auto = h.Auto, api = h.Api }),
            events = u.Events.Select(EventJson),
            team_events = u.TeamEvents.Select(EventJson),
        }).ToList();

    internal static List<object> DoubaoUsagePayload(IEnumerable<SyncDoubaoUsage> rows) =>
        rows.Select(u => (object)new
        {
            account_id = u.AccountId,
            label = u.Label,
            records = u.Records.Select(r => r.ToDict()),
        }).ToList();

    static object EventJson(UsageEvent ev) => new
    {
        id = ev.Id, timestamp_ms = ev.TimestampMs, model = ev.Model, kind = ev.Kind,
        user_email = ev.UserEmail, owning_user = ev.OwningUser, tokens = ev.Tokens,
        input_tokens = ev.InputTokens, output_tokens = ev.OutputTokens,
        cache_write_tokens = ev.CacheWriteTokens, cache_read_tokens = ev.CacheReadTokens,
        charged_cents = ev.ChargedCents, total_cents = ev.TotalCents,
        is_headless = ev.IsHeadless, is_chargeable = ev.IsChargeable,
    };

    static SyncSnapshot SnapshotFromJson(JsonElement raw)
    {
        var snap = ParseSnapshot(raw);
        if (raw.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Array)
        {
            snap.Usage = usage.EnumerateArray().Select(row => new SyncUsage
            {
                AccountId = Str(row, "account_id"),
                History = row.TryGetProperty("history", out var history) ? history.EnumerateArray().Select(point => new HistoryPoint(
                    point.GetProperty("ts").GetDouble(),
                    point.GetProperty("remaining").GetDouble(),
                    point.TryGetProperty("auto", out var auto) && auto.ValueKind == JsonValueKind.Number ? auto.GetDouble() : null,
                    point.TryGetProperty("api", out var api) && api.ValueKind == JsonValueKind.Number ? api.GetDouble() : null)).ToList() : [],
                Events = UsageEvents.EventsFromRust(row, "events"),
                TeamEvents = UsageEvents.EventsFromRust(row, "team_events"),
            }).ToList();
        }
        return snap;
    }

    public static bool ApplySnapshotToConfig(AppConfig cfg, SyncSnapshot snap, string? directory = null, bool writeUsageFiles = true)
    {
        string Before() => string.Join("|", cfg.Accounts.Select(a =>
            $"{a.Id}\n{a.Token}\n{a.Label}\n{a.LabelUpdatedAt}\n{a.Email}\n{a.Password}\n{a.MembershipType}\n{a.AccountKind}\n{a.TempStartAt}\n{a.TempValidDays}\n{a.TempValidHours}\n{a.ActualCny}\n{a.Channel}\n{a.SyncUpdatedAt}\n{a.LastRemaining}\n{a.UsageUpdatedAt}\n{a.BillingCycleStart}\n{a.BillingCycleEnd}"));
        var before = Before();
        var beforeSettings = SettingsIdentity(SnapshotSettings(cfg));
        var existing = cfg.Accounts.ToDictionary(a => a.Id, StringComparer.Ordinal);
        var merged = new List<Account>();
        foreach (var row in snap.Accounts)
        {
            var ident = SnapshotAccount(row);
            if (ident.Id.Length == 0 || ident.Token.Length == 0) continue;
            if (!existing.TryGetValue(ident.Id, out var old))
            {
                var created = new Account
                {
                    Id = ident.Id,
                    Token = ident.Token,
                    Label = ident.Label,
                    Email = ident.Email,
                    Password = ident.Password,
                    MembershipType = ident.MembershipType,
                    AccountKind = ident.AccountKind,
                    TempStartAt = ident.TempStartAt,
                    TempValidDays = ident.TempValidDays,
                    TempValidHours = ident.TempValidHours,
                    ActualCny = ident.ActualCny,
                    Channel = ident.Channel,
                    SyncUpdatedAt = ident.SyncUpdatedAt,
                    LabelUpdatedAt = ident.LabelUpdatedAt,
                };
                ApplyUsageFields(created, ident);
                merged.Add(created);
                continue;
            }
            old.Token = ident.Token;
            old.Label = ident.Label;
            if (ident.Email.Length > 0) old.Email = ident.Email;
            if (ident.Password.Length > 0) old.Password = ident.Password;
            if (ident.MembershipType.Length > 0) old.MembershipType = ident.MembershipType;
            old.AccountKind = ident.AccountKind;
            old.TempStartAt = ident.TempStartAt;
            old.TempValidDays = ident.TempValidDays;
            old.TempValidHours = ident.TempValidHours;
            old.ActualCny = ident.ActualCny;
            old.Channel = ident.Channel;
            old.SyncUpdatedAt = ident.SyncUpdatedAt;
            old.LabelUpdatedAt = ident.LabelUpdatedAt;
            ApplyUsageFields(old, ident);
            merged.Add(old);
        }
        // Local-only accounts (Doubao) are never part of the snapshot and must survive.
        var localOnly = cfg.Accounts.Where(a => a.IsDoubao).ToList();
        cfg.Accounts = merged.Concat(localOnly).ToList();
        cfg.DeletedAccounts = SanitizeDeleted(snap.Deleted);
        var ids = merged.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        if (ids.Contains(snap.ActiveAccountId)) cfg.ActiveAccountId = snap.ActiveAccountId;
        else cfg.ActiveAccountId = merged.Count > 0 ? merged[0].Id : "";
        ApplySettings(cfg, snap.Settings);
        cfg.ActiveAccountUpdatedAt = snap.ActiveAccountUpdatedAt ?? "";
        var usageChanged = writeUsageFiles && ApplyUsageToFiles(snap.Usage, ids, directory);
        var doubaoIds = cfg.DoubaoAccounts.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var doubaoChanged = writeUsageFiles && DoubaoUsageStore.ApplyToFiles(snap.DoubaoUsage, doubaoIds, directory);
        ApplyDoubaoAccounts(snap.DoubaoAccounts, cfg);
        cfg.SyncLegacyFields();
        return before != Before() || beforeSettings != SettingsIdentity(SnapshotSettings(cfg)) || usageChanged || doubaoChanged;
    }

    static void ApplyDoubaoAccounts(List<SyncDoubaoAccount>? rows, AppConfig cfg)
    {
        if (rows is null || rows.Count == 0) return;
        var byId = rows.GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var acc in cfg.DoubaoAccounts)
        {
            if (!byId.TryGetValue(acc.Id, out var row)) continue;
            if (!string.IsNullOrWhiteSpace(row.MembershipType)) acc.MembershipType = row.MembershipType;
            if (string.IsNullOrWhiteSpace(acc.Label) && !string.IsNullOrWhiteSpace(row.Label)) acc.Label = row.Label;
            var localAt = acc.UsageUpdatedAt ?? "";
            var remoteAt = row.UsageUpdatedAt ?? "";
            var cmp = string.CompareOrdinal(remoteAt, localAt);
            if (cmp > 0 || (cmp == 0 && acc.LastRemaining is null && row.LastRemaining is not null))
            {
                acc.LastRemaining = row.LastRemaining;
                acc.AvailablePoints = row.AvailablePoints;
                acc.QuotaDetails = DoubaoQuotaDetail.Clean(row.QuotaDetails);
                acc.UsageUpdatedAt = remoteAt;
                acc.LastError = row.LastError ?? "";
            }
            else if (cmp == 0 && acc.AvailablePoints is null && row.AvailablePoints is not null)
            {
                acc.AvailablePoints = row.AvailablePoints;
            }
            if (cmp == 0 && acc.QuotaDetails.Count == 0 && row.QuotaDetails.Count > 0)
            {
                acc.QuotaDetails = DoubaoQuotaDetail.Clean(row.QuotaDetails);
            }
        }
    }

    /// <summary>
    /// Fold a finished sync back onto the config the user has open.
    /// Accounts imported or deleted after the request started stay with that live copy.
    /// Returns whether the live account set differed from the synced copy.
    /// </summary>
    public static bool AdoptReconciled(AppConfig live, AppConfig reconciled)
    {
        // Compare Cursor accounts only: Doubao is not synced and must not look "extra".
        var reconciledIds = reconciled.CursorAccounts.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var combined = MergeSnapshots(SnapshotConfigOnly(live), SnapshotConfigOnly(reconciled));
        ApplySnapshotToConfig(live, combined);
        live.SyncLastAt = reconciled.SyncLastAt;
        live.SyncLastError = reconciled.SyncLastError;
        live.CloudRevision = reconciled.CloudRevision;
        live.SyncStorage = reconciled.SyncStorage;
        if (!string.IsNullOrWhiteSpace(reconciled.SyncDeviceId)) live.SyncDeviceId = reconciled.SyncDeviceId;
        live.CloudEmail = reconciled.CloudEmail;
        live.CloudAccessToken = reconciled.CloudAccessToken;
        live.CloudRefreshToken = reconciled.CloudRefreshToken;
        live.SyncSecret = reconciled.SyncSecret;
        live.SyncEnabled = reconciled.SyncEnabled;
        live.SyncSecretDecryptFailed = reconciled.SyncSecretDecryptFailed;
        live.CloudAccessDecryptFailed = reconciled.CloudAccessDecryptFailed;
        live.CloudRefreshDecryptFailed = reconciled.CloudRefreshDecryptFailed;
        live.DecryptError = reconciled.DecryptError;
        return live.CursorAccounts.Select(a => a.Id).ToHashSet(StringComparer.Ordinal).SetEquals(reconciledIds) == false;
    }

    /// <summary>
    /// Restore the account the user picked while a merge was applying the snapshot.
    /// No-op when they did not switch, or when that account is gone.
    /// </summary>
    public static bool KeepLiveActiveAccount(AppConfig cfg, string startedActive, string? liveActive = null)
    {
        var live = (liveActive ?? cfg.SessionActiveAccountId ?? "").Trim();
        startedActive = (startedActive ?? "").Trim();
        if (live.Length == 0 || live == startedActive) return false;
        if (!cfg.CursorAccounts.Any(a => a.Id == live)) return false;
        if (cfg.ActiveAccountId == live) return false;
        cfg.ActiveAccountId = live;
        cfg.SyncLegacyFields();
        return true;
    }

    static void ApplyUsageFields(Account account, SyncAccount ident)
    {
        if (!HasUsageFields(ident)) return;
        account.LastRemaining = ident.LastRemaining;
        account.LastError = ident.LastError ?? "";
        account.UsageUpdatedAt = ident.UsageUpdatedAt ?? "";
        account.BillingCycleStart = ident.BillingCycleStart ?? "";
        account.BillingCycleEnd = ident.BillingCycleEnd ?? "";
        if (ParseIso(account.UsageUpdatedAt) is not null && CompareIso(account.UpdatedAt, account.UsageUpdatedAt) < 0)
            account.UpdatedAt = account.UsageUpdatedAt;
    }

    public static byte[] DeriveKey(string passphrase, byte[] salt, int iterations = DefaultIterations)
    {
        if (string.IsNullOrEmpty(passphrase)) throw new CursorApiException("同步口令不能为空");
        if (iterations < 1000) throw new CursorApiException("KDF 迭代次数过低");
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, iterations, HashAlgorithmName.SHA256, KeyLen);
    }

    public static string GenerateDataPassphrase() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string CanonicalJson(SyncSnapshot snap)
    {
        static string Q(string value)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value ?? "", QJsonOpt);
            return Encoding.UTF8.GetString(bytes);
        }
        var accounts = string.Join(",", snap.Accounts.Select(a =>
        {
            var extra = "";
            if (AccountValidity.SanitizeKind(a.AccountKind) != AccountValidity.LongTerm
                || !string.IsNullOrEmpty(a.TempStartAt)
                || a.TempValidDays != 0
                || a.TempValidHours != 0)
            {
                extra += $",\"account_kind\":{Q(AccountValidity.SanitizeKind(a.AccountKind))},\"temp_start_at\":{Q(a.TempStartAt ?? "")},\"temp_valid_days\":{a.TempValidDays},\"temp_valid_hours\":{a.TempValidHours}";
            }
            if (a.ActualCny != 0)
                extra += $",\"actual_cny\":{CanonicalNumber(a.ActualCny)}";
            if (!string.IsNullOrEmpty(a.Channel))
                extra += $",\"channel\":{Q(a.Channel)}";
            if (!string.IsNullOrEmpty(a.Email))
                extra += $",\"email\":{Q(a.Email)}";
            if (!string.IsNullOrEmpty(a.Password))
                extra += $",\"password\":{Q(a.Password)}";
            if (a.LastRemaining is { } remaining)
                extra += $",\"last_remaining\":{CanonicalNumber(remaining)}";
            if (!string.IsNullOrEmpty(a.LastError))
                extra += $",\"last_error\":{Q(a.LastError)}";
            if (!string.IsNullOrEmpty(a.UsageUpdatedAt))
                extra += $",\"usage_updated_at\":{Q(a.UsageUpdatedAt)}";
            if (!string.IsNullOrEmpty(a.BillingCycleStart))
                extra += $",\"billing_cycle_start\":{Q(a.BillingCycleStart)}";
            if (!string.IsNullOrEmpty(a.BillingCycleEnd))
                extra += $",\"billing_cycle_end\":{Q(a.BillingCycleEnd)}";
            if (!string.IsNullOrEmpty(a.LabelUpdatedAt))
                extra += $",\"label_updated_at\":{Q(a.LabelUpdatedAt)}";
            return $"{{\"id\":{Q(a.Id)},\"label\":{Q(a.Label)},\"membership_type\":{Q(a.MembershipType)},\"sync_updated_at\":{Q(a.SyncUpdatedAt)},\"token\":{Q(a.Token)}{extra}}}";
        }));
        var deleted = string.Join(",", snap.Deleted.Select(d =>
            $"{{\"deleted_at\":{Q(d.DeletedAt)},\"id\":{Q(d.Id)}}}")
        );
        var settings = "";
        if (snap.Settings is { } s)
        {
            var row = SnapshotSettings(s);
            var thresholds = string.Join(",", row.AlertThresholds);
            var fieldAt = "";
            if (row.FieldUpdatedAt.Count > 0)
            {
                var pairs = string.Join(",", row.FieldUpdatedAt.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => $"{Q(kv.Key)}:{Q(kv.Value)}"));
                fieldAt = $",\"field_updated_at\":{{{pairs}}}";
            }
            settings = $",\"settings\":{{\"alert_thresholds\":[{thresholds}]{fieldAt},\"monthly_plan_usd\":{CanonicalNumber(row.MonthlyPlanUsd)},\"notify_enabled\":{(row.NotifyEnabled ? "true" : "false")},\"notify_exhaustion_risk\":{(row.NotifyExhaustionRisk ? "true" : "false")},\"refresh_interval_minutes\":{row.RefreshIntervalMinutes},\"tray_display_mode\":{Q(row.TrayDisplayMode)},\"usd_cny_rate\":{CanonicalNumber(row.UsdCnyRate)}}}";
        }
        var usage = "";
        if (snap.Usage is { Count: > 0 } rows)
        {
            var packed = string.Join(",", rows.Select(u =>
            {
                var hist = string.Join(",", u.History.Select(p =>
                {
                    var auto = p.Auto is { } av ? CanonicalNumber(av) : "null";
                    var api = p.Api is { } pv ? CanonicalNumber(pv) : "null";
                    return $"{{\"api\":{api},\"auto\":{auto},\"remaining\":{CanonicalNumber(p.Remaining)},\"ts\":{CanonicalNumber(p.Ts)}}}";
                }));
                var evs = string.Join(",", u.Events.Select(CanonicalEvent));
                var team = string.Join(",", u.TeamEvents.Select(CanonicalEvent));
                return $"{{\"account_id\":{Q(u.AccountId)},\"events\":[{evs}],\"history\":[{hist}],\"team_events\":[{team}]}}";
            }));
            usage = $",\"usage\":[{packed}]";
        }
        var doubaoUsage = "";
        if (snap.DoubaoUsage is { Count: > 0 } dRows)
        {
            var packed = string.Join(",", dRows.OrderBy(r => r.AccountId, StringComparer.Ordinal).Select(row =>
            {
                var recs = string.Join(",", row.Records.OrderByDescending(r => r.TimestampMs).ThenBy(r => r.Id, StringComparer.Ordinal)
                    .Select(CanonicalDoubaoRecord));
                return $"{{\"account_id\":{Q(row.AccountId)},\"label\":{Q(row.Label)},\"records\":[{recs}]}}";
            }));
            doubaoUsage = $",\"doubao_usage\":[{packed}]";
        }
        var doubaoAccounts = "";
        if (snap.DoubaoAccounts is { Count: > 0 } daRows)
        {
            var packed = string.Join(",", daRows.OrderBy(r => r.Id, StringComparer.Ordinal).Select(row =>
            {
                var remaining = row.LastRemaining is { } v ? CanonicalNumber(v) : "null";
                var points = row.AvailablePoints is { } p ? CanonicalNumber(p) : "null";
                var tokenFlag = row.HasToken ? "true" : "false";
                var details = DoubaoQuotaDetail.Clean(row.QuotaDetails);
                var detailsJson = "";
                if (details.Count > 0)
                {
                    var packedDetails = string.Join(",", details.Select(d =>
                    {
                        var end = d.EndTime is { } et ? et.ToString(CultureInfo.InvariantCulture) : "null";
                        return $"{{\"category\":{d.Category},\"end_time\":{end},\"group\":{Q(d.Group)},\"name\":{Q(d.Name)},\"remaining\":{(d.Remaining is { } rm ? CanonicalNumber(rm) : "null")},\"time_type\":{d.TimeType},\"total\":{(d.Total is { } tt ? CanonicalNumber(tt) : "null")},\"used\":{(d.Used is { } uu ? CanonicalNumber(uu) : "null")},\"used_percent\":{(d.UsedPercent is { } up ? CanonicalNumber(up) : "null")}}}";
                    }));
                    detailsJson = $",\"quota_details\":[{packedDetails}]";
                }
                return $"{{\"available_points\":{points},\"has_token\":{tokenFlag},\"id\":{Q(row.Id)},\"label\":{Q(row.Label)},\"last_error\":{Q(row.LastError)},\"last_remaining\":{remaining},\"membership_type\":{Q(row.MembershipType)}{detailsJson},\"usage_updated_at\":{Q(row.UsageUpdatedAt)}}}";
            }));
            doubaoAccounts = $",\"doubao_accounts\":[{packed}]";
        }
        var activeAt = string.IsNullOrWhiteSpace(snap.ActiveAccountUpdatedAt) ? "" : $",\"active_account_updated_at\":{Q(snap.ActiveAccountUpdatedAt)}";
        return $"{{\"accounts\":[{accounts}],\"active_account_id\":{Q(snap.ActiveAccountId)}{activeAt},\"deleted\":[{deleted}],\"device_id\":{Q(snap.DeviceId)}{doubaoAccounts}{doubaoUsage}{settings},\"updated_at\":{Q(snap.UpdatedAt)}{usage},\"version\":{snap.Version}}}";
    }

    static string CanonicalDoubaoRecord(DoubaoUsageRecord r)
    {
        static string Q(string value)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value ?? "", QJsonOpt);
            return Encoding.UTF8.GetString(bytes);
        }
        return $"{{\"category\":{r.Category},\"cost_text\":{Q(r.CostText)},\"discount_text\":{Q(r.DiscountText)},\"id\":{Q(r.Id)},\"kind\":{Q(r.Kind)},\"model\":{Q(r.Model)},\"original_cost_text\":{Q(r.OriginalCostText)},\"source_code\":{Q(r.SourceCode)},\"source_name\":{Q(r.SourceName)},\"timestamp_ms\":{r.TimestampMs},\"title\":{Q(r.Title)}}}";
    }

    static string CanonicalEvent(UsageEvent ev)
    {
        static string Q(string value)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value ?? "", QJsonOpt);
            return Encoding.UTF8.GetString(bytes);
        }
        var charged = ev.ChargedCents is { } c ? CanonicalNumber(c) : "null";
        var total = ev.TotalCents is { } t ? CanonicalNumber(t) : "null";
        return $"{{\"cache_read_tokens\":{ev.CacheReadTokens},\"cache_write_tokens\":{ev.CacheWriteTokens},\"charged_cents\":{charged},\"id\":{Q(ev.Id)},\"input_tokens\":{ev.InputTokens},\"is_chargeable\":{(ev.IsChargeable ? "true" : "false")},\"is_headless\":{(ev.IsHeadless ? "true" : "false")},\"kind\":{Q(ev.Kind)},\"model\":{Q(ev.Model)},\"output_tokens\":{ev.OutputTokens},\"owning_user\":{Q(ev.OwningUser)},\"timestamp_ms\":{ev.TimestampMs},\"tokens\":{ev.Tokens},\"total_cents\":{total},\"user_email\":{Q(ev.UserEmail)}}}";
    }

    public static Dictionary<string, object> EncryptEnvelope(SyncSnapshot payload, string passphrase, byte[]? salt = null, byte[]? nonce = null, int iterations = DefaultIterations)
    {
        var saltB = salt ?? RandomNumberGenerator.GetBytes(SaltLen);
        var nonceB = nonce ?? RandomNumberGenerator.GetBytes(NonceLen);
        if (saltB.Length != SaltLen || nonceB.Length != NonceLen) throw new CursorApiException("salt/nonce 长度不正确");
        var toSeal = TrimSnapshotForUpload(payload);
        var raw = Encoding.UTF8.GetBytes(CanonicalJson(toSeal));
        var compression = "";
        if (raw.Length >= SyncCompressMinBytes)
        {
            raw = GzipCompress(raw);
            compression = "gzip";
        }
        var key = DeriveKey(passphrase, saltB, iterations);
        var ciphertext = new byte[raw.Length];
        var tag = new byte[TagLen];
        using var aes = new AesGcm(key, TagLen);
        aes.Encrypt(nonceB, raw, ciphertext, tag);
        var blob = new byte[ciphertext.Length + tag.Length];
        Buffer.BlockCopy(ciphertext, 0, blob, 0, ciphertext.Length);
        Buffer.BlockCopy(tag, 0, blob, ciphertext.Length, tag.Length);
        var envelope = new Dictionary<string, object>
        {
            ["format"] = toSeal.Settings is null && (toSeal.Usage is null || toSeal.Usage.Count == 0)
                && (toSeal.DoubaoUsage is null || toSeal.DoubaoUsage.Count == 0) ? Format : FormatV2,
            ["kdf"] = Kdf,
            ["iterations"] = iterations,
            ["salt"] = Convert.ToBase64String(saltB),
            ["nonce"] = Convert.ToBase64String(nonceB),
            ["ciphertext"] = Convert.ToBase64String(blob),
        };
        if (compression.Length > 0) envelope["compression"] = compression;
        return envelope;
    }

    public static int UsageRecordCount(SyncSnapshot? snap)
    {
        var n = 0;
        if (snap?.Usage is not null)
        {
            foreach (var row in snap.Usage)
                n += row.History.Count + row.Events.Count + row.TeamEvents.Count;
        }
        if (snap?.DoubaoUsage is not null)
        {
            foreach (var row in snap.DoubaoUsage)
                n += row.Records.Count;
        }
        return n;
    }

    public static string FormatTrimNote(int dropped) =>
        RustCore.String("format_trim_note", new { dropped });

    public static bool IsTrimNote(string? text) =>
        RustCore.Call("is_trim_note", new { text = text ?? "" }).GetBoolean();

    public static string TrimNote(SyncSnapshot original, int budget = SyncPlaintextBudget)
    {
        var trimmed = TrimSnapshotForUpload(original, budget);
        return FormatTrimNote(Math.Max(0, UsageRecordCount(original) - UsageRecordCount(trimmed)));
    }

    public static string AppendTrimNote(string message, string? note) =>
        RustCore.String("append_trim_note", new { message = message ?? "", note = note ?? "" });

    public static SyncSnapshot TrimSnapshotForUpload(SyncSnapshot snap, int budget = SyncPlaintextBudget)
    {
        var clone = CloneSnapshot(snap);
        // 先给豆包明细预留最多 40% 预算，避免 Cursor 事件把预算吃光后豆包记录被全部裁掉。
        if (snap.DoubaoUsage is { Count: > 0 })
        {
            var doubaoCap = Math.Max(0, budget * 2 / 5);
            var probe = CloneSnapshot(snap);
            probe.Usage = null;
            probe.DoubaoUsage = snap.DoubaoUsage;
            if (Encoding.UTF8.GetByteCount(CanonicalJson(probe)) > doubaoCap)
            {
                var all = CollectDoubaoTrimItems(snap.DoubaoUsage);
                var lo = 0;
                var hi = all.Count;
                while (lo < hi)
                {
                    var mid = lo + (hi - lo + 1) / 2;
                    var test = CloneSnapshot(snap);
                    test.Usage = null;
                    test.DoubaoUsage = RebuildDoubaoRows(all, mid);
                    if (Encoding.UTF8.GetByteCount(CanonicalJson(test)) <= doubaoCap) lo = mid;
                    else hi = mid - 1;
                }
                clone.DoubaoUsage = RebuildDoubaoRows(all, lo);
            }
            else clone.DoubaoUsage = snap.DoubaoUsage;
        }
        if (snap.Usage is not null)
        {
            var items = CollectUsageTrimItems(snap.Usage);
            clone.Usage = RebuildUsage(items, items.Count);
            if (Encoding.UTF8.GetByteCount(CanonicalJson(clone)) > budget)
            {
                var lo = 0;
                var hi = items.Count;
                while (lo < hi)
                {
                    var mid = lo + (hi - lo + 1) / 2;
                    var probe = CloneSnapshot(clone);
                    probe.Usage = RebuildUsage(items, mid);
                    if (Encoding.UTF8.GetByteCount(CanonicalJson(probe)) <= budget) lo = mid;
                    else hi = mid - 1;
                }
                clone.Usage = RebuildUsage(items, lo);
                if (Encoding.UTF8.GetByteCount(CanonicalJson(clone)) > budget) clone.Usage = [];
            }
        }
        if (Encoding.UTF8.GetByteCount(CanonicalJson(clone)) > budget)
        {
            clone.DoubaoUsage = [];
            clone.Usage = [];
        }
        return clone;
    }

    readonly record struct DoubaoTrimItem(string AccountId, string Label, DoubaoUsageRecord Record);

    static List<DoubaoTrimItem> CollectDoubaoTrimItems(IEnumerable<SyncDoubaoUsage> rows)
    {
        var items = new List<DoubaoTrimItem>();
        foreach (var row in rows)
            foreach (var rec in row.Records)
                items.Add(new DoubaoTrimItem(row.AccountId, row.Label, rec));
        items.Sort((left, right) =>
        {
            var cmp = left.Record.TimestampMs.CompareTo(right.Record.TimestampMs);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(left.Record.Id, right.Record.Id);
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(left.AccountId, right.AccountId);
        });
        return items;
    }

    static List<SyncDoubaoUsage> RebuildDoubaoRows(List<DoubaoTrimItem> items, int keepNewest)
    {
        var start = Math.Max(0, items.Count - Math.Max(0, keepNewest));
        if (start >= items.Count) return [];
        var grouped = new Dictionary<string, SyncDoubaoUsage>(StringComparer.Ordinal);
        var order = new List<string>();
        for (var i = start; i < items.Count; i++)
        {
            var item = items[i];
            if (!grouped.TryGetValue(item.AccountId, out var row))
            {
                row = new SyncDoubaoUsage { AccountId = item.AccountId, Label = item.Label };
                grouped[item.AccountId] = row;
                order.Add(item.AccountId);
            }
            if (row.Label.Length == 0) row.Label = item.Label;
            row.Records.Add(item.Record);
        }
        return order.Select(id =>
        {
            var row = grouped[id];
            row.Records = [.. row.Records.OrderBy(r => r.TimestampMs).ThenBy(r => r.Id, StringComparer.Ordinal)];
            return row;
        }).Where(r => r.Records.Count > 0).ToList();
    }

    readonly record struct UsageTrimItem(double Ts, int KindOrder, string AccountId, string Kind, object Record);

    static List<UsageTrimItem> CollectUsageTrimItems(IEnumerable<SyncUsage> usage)
    {
        var items = new List<UsageTrimItem>();
        foreach (var row in usage)
        {
            foreach (var point in row.History)
                items.Add(new UsageTrimItem(point.Ts, 0, row.AccountId, "history", point));
            foreach (var ev in row.Events)
                items.Add(new UsageTrimItem(ev.TimestampMs / 1000.0, 1, row.AccountId, "events", ev));
            foreach (var ev in row.TeamEvents)
                items.Add(new UsageTrimItem(ev.TimestampMs / 1000.0, 2, row.AccountId, "team", ev));
        }
        items.Sort((left, right) =>
        {
            var cmp = left.Ts.CompareTo(right.Ts);
            if (cmp != 0) return cmp;
            cmp = left.KindOrder.CompareTo(right.KindOrder);
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(left.AccountId, right.AccountId);
        });
        return items;
    }

    static List<SyncUsage> RebuildUsage(List<UsageTrimItem> items, int keepNewest)
    {
        var start = Math.Max(0, items.Count - Math.Max(0, keepNewest));
        var rows = new Dictionary<string, SyncUsage>(StringComparer.Ordinal);
        var order = new List<string>();
        for (var i = start; i < items.Count; i++)
        {
            var item = items[i];
            if (!rows.TryGetValue(item.AccountId, out var row))
            {
                row = new SyncUsage { AccountId = item.AccountId };
                rows[item.AccountId] = row;
                order.Add(item.AccountId);
            }
            switch (item.Kind)
            {
                case "history": row.History.Add((HistoryPoint)item.Record); break;
                case "events": row.Events.Add((UsageEvent)item.Record); break;
                default: row.TeamEvents.Add((UsageEvent)item.Record); break;
            }
        }
        var rebuilt = new List<SyncUsage>();
        foreach (var id in order)
        {
            var row = rows[id];
            row.History = [.. row.History.OrderBy(p => p.Ts)];
            row.Events = [.. row.Events.OrderBy(e => e.TimestampMs)];
            row.TeamEvents = [.. row.TeamEvents.OrderBy(e => e.TimestampMs)];
            if (row.History.Count > 0 || row.Events.Count > 0 || row.TeamEvents.Count > 0)
                rebuilt.Add(row);
        }
        return rebuilt;
    }

    static SyncSnapshot CloneSnapshot(SyncSnapshot snap) => new()
    {
        Version = snap.Version,
        UpdatedAt = snap.UpdatedAt,
        DeviceId = snap.DeviceId,
        ActiveAccountId = snap.ActiveAccountId,
        ActiveAccountUpdatedAt = snap.ActiveAccountUpdatedAt,
        Accounts = snap.Accounts,
        Deleted = snap.Deleted,
        Settings = snap.Settings,
        Usage = snap.Usage,
        DoubaoUsage = snap.DoubaoUsage,
    };

    static bool LooksLikeGzip(byte[] raw) => raw.Length >= 2 && raw[0] == 0x1F && raw[1] == 0x8B;

    static byte[] MaybeGunzip(byte[] raw, string compression)
    {
        var kind = (compression ?? "").Trim().ToLowerInvariant();
        if (kind == "gzip" || (kind.Length == 0 && LooksLikeGzip(raw)))
        {
            try { return GzipDecompress(raw); }
            catch { throw new CursorApiException("同步文件损坏"); }
        }
        if (kind.Length > 0) throw new CursorApiException("不支持的同步压缩");
        return raw;
    }

    static byte[] GzipCompress(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            gz.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    static byte[] GzipDecompress(byte[] raw)
    {
        using var input = new MemoryStream(raw);
        using var gz = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gz.CopyTo(output);
        return output.ToArray();
    }

    public static SyncSnapshot DecryptEnvelope(JsonElement envelope, string passphrase)
    {
        var format = Str(envelope, "format");
        if (format != Format && format != FormatV2) throw new CursorApiException("不是余量计 Remain 账号同步文件");
        if (Str(envelope, "kdf") != Kdf) throw new CursorApiException("不支持的同步文件密钥算法");
        byte[] salt, nonce, blob;
        int iterations;
        try
        {
            iterations = envelope.TryGetProperty("iterations", out var it) && it.TryGetInt32(out var n) ? n : 0;
            salt = Convert.FromBase64String(Str(envelope, "salt"));
            nonce = Convert.FromBase64String(Str(envelope, "nonce"));
            blob = Convert.FromBase64String(Str(envelope, "ciphertext"));
        }
        catch { throw new CursorApiException("同步文件损坏"); }
        if (salt.Length != SaltLen || nonce.Length != NonceLen || blob.Length < TagLen)
            throw new CursorApiException("同步文件损坏");
        var key = DeriveKey(passphrase, salt, iterations);
        var cipher = blob[..^TagLen];
        var tag = blob[^TagLen..];
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, TagLen);
            aes.Decrypt(nonce, cipher, tag, plain);
        }
        catch
        {
            throw new CursorApiException("同步口令不正确或文件已损坏");
        }
        plain = MaybeGunzip(plain, Str(envelope, "compression"));
        using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(plain));
        return ParseSnapshot(doc.RootElement);
    }

    public static SyncSnapshot ParseSnapshot(JsonElement raw)
    {
        var snap = new SyncSnapshot
        {
            Version = 1,
            UpdatedAt = Str(raw, "updated_at"),
            DeviceId = Str(raw, "device_id"),
            ActiveAccountId = Str(raw, "active_account_id"),
            ActiveAccountUpdatedAt = Str(raw, "active_account_updated_at"),
        };
        if (raw.TryGetProperty("accounts", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var acc = new SyncAccount
                {
                    Id = Str(item, "id").Trim(),
                    Label = Str(item, "label").Trim(),
                    Email = CursorPasswordLogin.SanitizeEmail(Str(item, "email")),
                    Password = Str(item, "password"),
                    Token = Str(item, "token").Trim(),
                    MembershipType = Str(item, "membership_type").Trim(),
                    AccountKind = AccountValidity.SanitizeKind(Str(item, "account_kind")),
                    TempStartAt = Str(item, "temp_start_at").Trim(),
                    TempValidDays = AccountValidity.ClampDays(IntVal(item, "temp_valid_days")),
                    TempValidHours = AccountValidity.ClampHours(IntVal(item, "temp_valid_hours")),
                    ActualCny = UsageEvents.ClampActualCny(DoubleVal(item, "actual_cny")),
                    Channel = UsageEvents.SanitizeChannel(Str(item, "channel")),
                    SyncUpdatedAt = Str(item, "sync_updated_at").Trim(),
                    LabelUpdatedAt = Str(item, "label_updated_at").Trim(),
                    LastRemaining = item.TryGetProperty("last_remaining", out var lr) && lr.ValueKind == JsonValueKind.Number ? lr.GetDouble() : null,
                    LastError = Str(item, "last_error"),
                    UsageUpdatedAt = Str(item, "usage_updated_at").Trim(),
                    BillingCycleStart = Str(item, "billing_cycle_start").Trim(),
                    BillingCycleEnd = Str(item, "billing_cycle_end").Trim(),
                };
                if (acc.Id.Length > 0) snap.Accounts.Add(acc);
            }
        }
        if (raw.TryGetProperty("deleted", out var del) && del.ValueKind == JsonValueKind.Array)
        {
            var rows = new List<DeletedAccount>();
            foreach (var item in del.EnumerateArray())
                rows.Add(new DeletedAccount { Id = Str(item, "id").Trim(), DeletedAt = Str(item, "deleted_at").Trim() });
            snap.Deleted = SanitizeDeleted(rows);
        }
        if (raw.TryGetProperty("settings", out var set) && set.ValueKind == JsonValueKind.Object)
        {
            var mode = Str(set, "tray_display_mode").Trim().ToLowerInvariant();
            var thresholds = ConfigStore.ParseThresholds(set.TryGetProperty("alert_thresholds", out var at) ? at : default);
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            if (set.TryGetProperty("field_updated_at", out var fu) && fu.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in fu.EnumerateObject())
                    fields[prop.Name] = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() ?? "" : "";
            }
            snap.Settings = SnapshotSettings(new SyncSettings
            {
                RefreshIntervalMinutes = Math.Max(1, IntVal(set, "refresh_interval_minutes") ?? 10),
                AlertThresholds = thresholds,
                NotifyEnabled = set.TryGetProperty("notify_enabled", out var ne) && ne.ValueKind == JsonValueKind.False ? false : true,
                NotifyExhaustionRisk = set.TryGetProperty("notify_exhaustion_risk", out var nr) && nr.ValueKind == JsonValueKind.False ? false : true,
                TrayDisplayMode = mode is "ring" or "number" or "dot" ? mode : "ring",
                MonthlyPlanUsd = UsageEvents.ClampMonthlyPlanUsd(DoubleVal(set, "monthly_plan_usd")),
                UsdCnyRate = UsageEvents.ClampUsdCnyRate(DoubleVal(set, "usd_cny_rate") == 0 ? UsageEvents.DefaultUsdCnyRate : DoubleVal(set, "usd_cny_rate")),
                FieldUpdatedAt = fields,
            });
        }
        if (raw.TryGetProperty("usage", out var usageEl) && usageEl.ValueKind == JsonValueKind.Array)
        {
            var rows = new List<SyncUsage>();
            foreach (var item in usageEl.EnumerateArray())
            {
                var row = new SyncUsage { AccountId = Str(item, "account_id").Trim() };
                if (row.AccountId.Length == 0) continue;
                if (item.TryGetProperty("history", out var hist) && hist.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in hist.EnumerateArray())
                    {
                        if (!p.TryGetProperty("ts", out var ts) || ts.ValueKind != JsonValueKind.Number) continue;
                        if (!p.TryGetProperty("remaining", out var rem) || rem.ValueKind != JsonValueKind.Number) continue;
                        row.History.Add(new HistoryPoint(ts.GetDouble(), rem.GetDouble(), NumOpt(p, "auto"), NumOpt(p, "api")));
                    }
                }
                if (item.TryGetProperty("events", out var evs) && evs.ValueKind == JsonValueKind.Array)
                    row.Events = UsageEvents.Merge(ParseEvents(evs), []);
                if (item.TryGetProperty("team_events", out var team) && team.ValueKind == JsonValueKind.Array)
                    row.TeamEvents = UsageEvents.Merge(ParseEvents(team), []);
                rows.Add(row);
            }
            snap.Usage = rows;
        }
        if (raw.TryGetProperty("doubao_usage", out var doubaoEl) && doubaoEl.ValueKind == JsonValueKind.Array)
        {
            var rows = new List<SyncDoubaoUsage>();
            foreach (var item in doubaoEl.EnumerateArray())
            {
                var aid = Str(item, "account_id").Trim();
                if (aid.Length == 0) continue;
                var records = new List<DoubaoUsageRecord>();
                if (item.TryGetProperty("records", out var recs) && recs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var rec in recs.EnumerateArray())
                    {
                        var parsed = DoubaoUsageRecord.FromJson(rec);
                        if (parsed is not null) records.Add(parsed);
                    }
                }
                rows.Add(new SyncDoubaoUsage { AccountId = aid, Label = Str(item, "label"), Records = records });
            }
            snap.DoubaoUsage = rows;
        }
        if (raw.TryGetProperty("doubao_accounts", out var doubaoAccountsEl) && doubaoAccountsEl.ValueKind == JsonValueKind.Array)
        {
            var rows = new List<SyncDoubaoAccount>();
            foreach (var item in doubaoAccountsEl.EnumerateArray())
            {
                var aid = Str(item, "id").Trim();
                if (aid.Length == 0) continue;
                rows.Add(new SyncDoubaoAccount
                {
                    Id = aid,
                    Label = Str(item, "label").Trim(),
                    MembershipType = Str(item, "membership_type").Trim(),
                    LastRemaining = item.TryGetProperty("last_remaining", out var lr) && lr.ValueKind == JsonValueKind.Number ? lr.GetDouble() : null,
                    AvailablePoints = item.TryGetProperty("available_points", out var ap) && ap.ValueKind == JsonValueKind.Number ? ap.GetDouble() : null,
                    QuotaDetails = item.TryGetProperty("quota_details", out var qd) ? DoubaoQuotaDetail.FromJson(qd) : [],
                    UsageUpdatedAt = Str(item, "usage_updated_at").Trim(),
                    LastError = Str(item, "last_error"),
                    HasToken = item.TryGetProperty("has_token", out var ht) && ht.ValueKind == JsonValueKind.True,
                });
            }
            snap.DoubaoAccounts = rows;
        }
        if (raw.TryGetProperty("event_meta", out var metaEl) && metaEl.ValueKind == JsonValueKind.Object)
        {
            var metaMap = new Dictionary<string, UsageEventMeta>(StringComparer.Ordinal);
            foreach (var prop in metaEl.EnumerateObject())
            {
                var aid = prop.Name.Trim();
                if (aid.Length == 0 || prop.Value.ValueKind != JsonValueKind.Object) continue;
                long ts = 0;
                if (prop.Value.TryGetProperty("last_timestamp_ms", out var tsEl) && tsEl.ValueKind == JsonValueKind.Number)
                {
                    if (!tsEl.TryGetInt64(out ts) && tsEl.TryGetDouble(out var d)) ts = (long)d;
                }
                var owner = Str(prop.Value, "owning_user").Trim();
                metaMap[aid] = new UsageEventMeta { LastTimestampMs = Math.Max(0, ts), OwningUser = owner };
            }
            snap.EventMeta = metaMap.Count == 0 ? null : metaMap;
        }
        return snap;
    }

    static List<UsageEvent> ParseEvents(JsonElement arr)
    {
        var events = new List<UsageEvent>();
        foreach (var item in arr.EnumerateArray())
        {
            try
            {
                var ev = UsageEvents.FromDict(JsonBag.Parse(item.GetRawText()));
                if (ev is not null) events.Add(ev);
            }
            catch { }
        }
        return events;
    }

    static double? NumOpt(JsonElement raw, string key)
    {
        if (!raw.TryGetProperty(key, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return d;
        return null;
    }

    static string Str(JsonElement raw, string key) =>
        raw.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static int? IntVal(JsonElement raw, string key)
    {
        if (!raw.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out n)) return n;
        return null;
    }

    static double DoubleVal(JsonElement raw, string key)
    {
        if (!raw.TryGetProperty(key, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return d;
        if (v.ValueKind == JsonValueKind.String
            && double.TryParse((v.GetString() ?? "").Replace("，", "."), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
            return d;
        return 0;
    }

    static string CanonicalNumber(double value)
    {
        var text = value.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
        return string.IsNullOrEmpty(text) ? "0" : text;
    }

    public static JsonElement? ReadEnvelope(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.Clone();
        }
        catch
        {
            throw new CursorApiException("无法读取同步文件");
        }
    }

    public static void WriteEnvelope(string path, Dictionary<string, object> envelope)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        var json = JsonSerializer.Serialize(envelope, new JsonSerializerOptions { WriteIndented = true });
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        if (File.Exists(path))
        {
            try { File.Replace(tmp, path, null); }
            catch
            {
                File.Copy(tmp, path, true);
                try { File.Delete(tmp); } catch { }
            }
        }
        else File.Move(tmp, path, true);
    }

    public static string NormalizeSyncStorage(string raw, string secret = "")
    {
        var value = (raw ?? "").Trim().ToLowerInvariant();
        if (value is "server" or "envelope") return value;
        return string.IsNullOrWhiteSpace(secret) ? "server" : "envelope";
    }

    public static bool UsesServerStore(AppConfig cfg) =>
        NormalizeSyncStorage(cfg.SyncStorage, cfg.SyncSecret) == "server";

    public static string SyncReady(AppConfig cfg)
    {
        if (!cfg.SyncEnabled || !cfg.CloudLoggedIn) return "请先登录云同步";
        if (UsesServerStore(cfg)) return "";
        if (string.IsNullOrWhiteSpace(cfg.SyncSecret)) return "请重新登录以解锁同步密钥";
        return "";
    }

    public static SyncStatus Reconcile(AppConfig cfg, DateTimeOffset? now = null, bool write = true) =>
        CloudSync.Reconcile(cfg, now, write);

    public static string ExportToFile(AppConfig cfg, string path, string? passphrase = null)
    {
        var secret = (passphrase ?? cfg.SyncSecret ?? "").Trim();
        if (secret.Length == 0) throw new CursorApiException("请设置同步口令");
        var dest = FileSuffixes.Contains(Path.GetExtension(path)) ? path : ResolveSyncPath(path);
        var snap = SnapshotFromConfig(cfg);
        snap.UpdatedAt = NowIso();
        snap.DeviceId = EnsureDeviceId(cfg);
        WriteEnvelope(dest, EncryptEnvelope(snap, secret));
        return dest;
    }

    public static void ImportFromFile(AppConfig cfg, string path, string? passphrase = null)
    {
        var secret = (passphrase ?? cfg.SyncSecret ?? "").Trim();
        if (secret.Length == 0) throw new CursorApiException("请设置同步口令");
        var envelope = ReadEnvelope(path) ?? throw new CursorApiException("找不到同步文件");
        var remote = DecryptEnvelope(envelope, secret);
        var merged = MergeSnapshots(SnapshotFromConfig(cfg), remote);
        ApplySnapshotToConfig(cfg, merged);
        cfg.SyncLastAt = NowIso();
        cfg.SyncLastError = "";
    }
}
