using System.Globalization;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CursorTokenCore;

public static class CloudSyncApi
{
    public const string BaseUrl = "https://sync.harker.cn";
}

public static class CloudSync
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    static readonly SemaphoreSlim RefreshLock = new(1, 1);
    static readonly AsyncLocal<HttpClient?> TestHttpLocal = new();

    /// <summary>Test-only HTTP client, scoped to the current async context so parallel tests do not collide.</summary>
    internal static HttpClient? TestHttp
    {
        get => TestHttpLocal.Value;
        set => TestHttpLocal.Value = value;
    }

    static HttpClient Client => TestHttp ?? Http;
    static readonly JsonSerializerOptions JsonOpt = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static void ApplySession(AppConfig cfg, string email, string dataPassphrase, string access, string refresh)
    {
        cfg.CloudEmail = (email ?? "").Trim().ToLowerInvariant();
        cfg.CloudAccessToken = access ?? "";
        cfg.CloudRefreshToken = refresh ?? "";
        cfg.SyncSecret = dataPassphrase ?? "";
        cfg.SyncEnabled = cfg.CloudLoggedIn;
        cfg.SyncLastError = "";
        cfg.SyncSecretDecryptFailed = false;
    }

    public static void ClearSession(AppConfig cfg, bool keepEmail = true)
    {
        if (!keepEmail) cfg.CloudEmail = "";
        cfg.CloudAccessToken = "";
        cfg.CloudRefreshToken = "";
        cfg.SyncSecret = "";
        cfg.CloudRevision = 0;
        cfg.SyncEnabled = false;
        CloudUsageCache.Reset();
    }

    /// <summary>Blocking helper for tests and file tools. Do not call from the UI thread.</summary>
    public static SyncStatus Reconcile(AppConfig cfg, DateTimeOffset? now = null, bool write = true) =>
        ReconcileAsync(cfg, now, write).GetAwaiter().GetResult();

    public static async Task RegisterAsync(string email, string password, CancellationToken ct = default)
    {
        await SendAsync("POST", "/v1/auth/register", null, new { email, password }, ct);
    }

    public static async Task VerifyEmailAsync(string email, string code, CancellationToken ct = default)
    {
        await SendAsync("POST", "/v1/auth/verify-email", null, new { email, code }, ct);
    }

    public static async Task ResendVerificationAsync(string email, string password, CancellationToken ct = default)
    {
        await SendAsync("POST", "/v1/auth/verification-email", null, new { email, password }, ct);
    }

    public static async Task RequestPasswordResetAsync(string email, CancellationToken ct = default)
    {
        await SendAsync("POST", "/v1/auth/password-reset/request", null, new { email }, ct);
    }

    public static async Task ConfirmPasswordResetAsync(string email, string code, string newPassword, CancellationToken ct = default)
    {
        await SendAsync("POST", "/v1/auth/password-reset/confirm", null, new { email, code, new_password = newPassword }, ct);
    }

    public static async Task<(string Email, string Access, string Refresh, string Storage)> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        var payload = await SendAsync("POST", "/v1/auth/login", null, new { email, password }, ct);
        return ReadAuth(payload);
    }

    public static async Task SetStorageAsync(AppConfig cfg, string mode, CancellationToken ct = default)
    {
        var value = AccountSync.NormalizeSyncStorage(mode);
        if (cfg.CloudLoggedIn)
            await AuthedAsync(cfg, HttpMethod.Put, "/v1/me/storage", new { mode = value }, ct);
        cfg.SyncStorage = value;
    }

    public static async Task ChangePasswordAsync(AppConfig cfg, string oldPassword, string newPassword, CancellationToken ct = default)
    {
        var old = (oldPassword ?? "").Trim();
        var next = (newPassword ?? "").Trim();
        if (next.Length < 8) throw new CursorApiException("密码至少 8 位");
        if (old == next) throw new CursorApiException("新密码不能与当前密码相同");
        using var got = await AuthedAsync(cfg, HttpMethod.Get, "/v1/sync", null, ct);
        var revision = ReadRevision(got, 0);
        object? envelope = null;
        if (!AccountSync.UsesServerStore(cfg)
            && got.RootElement.TryGetProperty("envelope", out var env)
            && env.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
            envelope = AccountSync.EncryptEnvelope(AccountSync.DecryptEnvelope(env, cfg.SyncSecret), cfg.SyncSecret);
        var body = new Dictionary<string, object?>
        {
            ["old_password"] = old,
            ["new_password"] = next,
            ["revision"] = revision,
        };
        if (envelope is not null) body["envelope"] = envelope;
        try
        {
            using var put = await AuthedAsync(cfg, HttpMethod.Post, "/v1/auth/password", body, ct);
            ApplyPasswordResult(cfg, cfg.SyncSecret, put, revision);
        }
        catch (CursorApiException ex) when (ex.StatusCode == 409)
        {
            using var retryGot = await AuthedAsync(cfg, HttpMethod.Get, "/v1/sync", null, ct);
            revision = ReadRevision(retryGot, 0);
            body["revision"] = revision;
            if (!AccountSync.UsesServerStore(cfg)
                && retryGot.RootElement.TryGetProperty("envelope", out var retryEnv)
                && retryEnv.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
                body["envelope"] = AccountSync.EncryptEnvelope(AccountSync.DecryptEnvelope(retryEnv, cfg.SyncSecret), cfg.SyncSecret);
            using var put = await AuthedAsync(cfg, HttpMethod.Post, "/v1/auth/password", body, ct);
            ApplyPasswordResult(cfg, cfg.SyncSecret, put, revision);
        }
    }

    public static async Task ChangeDataPassphraseAsync(AppConfig cfg, string newPassphrase, CancellationToken ct = default)
    {
        var next = (newPassphrase ?? "").Trim();
        if (next.Length < AccountSync.MinimumDataPassphraseLength)
            throw new CursorApiException("数据加密口令至少 16 位");
        var current = cfg.SyncSecret;
        if (string.IsNullOrWhiteSpace(current)) throw new CursorApiException("当前设备没有解锁数据加密口令");
        using var got = await AuthedAsync(cfg, HttpMethod.Get, "/v1/sync", null, ct);
        var revision = ReadRevision(got, 0);
        var remote = ParseRemote(got.RootElement, current);
        var local = AccountSync.SnapshotFromConfig(cfg);
        local.DeviceId = cfg.SyncDeviceId;
        var merged = AccountSync.MergeSnapshots(local, remote);
        var envelope = AccountSync.EncryptEnvelope(merged, next);
        try
        {
            using var put = await AuthedAsync(cfg, HttpMethod.Put, "/v1/sync", new { revision, envelope }, ct);
            cfg.CloudRevision = ReadRevision(put, revision + 1);
        }
        catch (CursorApiException ex) when (ex.StatusCode == 409)
        {
            using var retryGet = await AuthedAsync(cfg, HttpMethod.Get, "/v1/sync", null, ct);
            revision = ReadRevision(retryGet, 0);
            remote = ParseRemote(retryGet.RootElement, current);
            local = AccountSync.SnapshotFromConfig(cfg);
            local.DeviceId = cfg.SyncDeviceId;
            merged = AccountSync.MergeSnapshots(local, remote);
            envelope = AccountSync.EncryptEnvelope(merged, next);
            using var retryPut = await AuthedAsync(cfg, HttpMethod.Put, "/v1/sync", new { revision, envelope }, ct);
            cfg.CloudRevision = ReadRevision(retryPut, revision + 1);
        }
        cfg.SyncSecret = next;
    }

    static void ApplyPasswordResult(AppConfig cfg, string password, JsonDocument doc, int fallbackRevision)
    {
        var root = doc.RootElement;
        var access = root.TryGetProperty("access_token", out var a) ? a.GetString() ?? "" : "";
        var refresh = root.TryGetProperty("refresh_token", out var r) ? r.GetString() ?? "" : "";
        var email = root.TryGetProperty("email", out var e) ? e.GetString() ?? "" : cfg.CloudEmail;
        if (access.Length == 0) throw new CursorApiException("修改密码失败");
            ApplySession(cfg, email, password, access, refresh);
        cfg.CloudRevision = ReadRevision(doc, fallbackRevision);
    }

    public static async Task DeleteAccountAsync(AppConfig cfg, string password, CancellationToken ct = default)
    {
        var secret = (password ?? "").Trim();
        if (secret.Length == 0) throw new CursorApiException("请输入密码以确认注销");
        await AuthedAsync(cfg, HttpMethod.Delete, "/v1/me", new { password = secret }, ct);
        ClearSession(cfg, keepEmail: false);
    }

    public static async Task LogoutAsync(AppConfig cfg, CancellationToken ct = default)
    {
        var refresh = cfg.CloudRefreshToken;
        if (!string.IsNullOrWhiteSpace(refresh))
        {
            try { await SendAsync("POST", "/v1/auth/logout", null, new { refresh_token = refresh }, ct); }
            catch (Exception ex) { CrashLog.Write(ex); }
        }
        ClearSession(cfg);
    }

    public static async Task<SyncStatus> ReconcileAsync(AppConfig cfg, DateTimeOffset? now = null, bool write = true, CancellationToken ct = default)
    {
        var status = new SyncStatus { Path = CloudSyncApi.BaseUrl };
        var reason = AccountSync.SyncReady(cfg);
        if (reason.Length > 0)
        {
            status.Message = reason;
            cfg.SyncLastError = reason;
            return status;
        }
        if (AccountSync.UsesServerStore(cfg))
            return await ReconcileStoreAsync(cfg, status, now, write, ct);
        AccountSync.EnsureDeviceId(cfg);
        var stamp = AccountSync.NowIso(now);
        var passphrase = cfg.SyncSecret;
        var startedActive = cfg.ActiveAccountId;
        var local = AccountSync.SnapshotFromConfig(cfg);
        local.DeviceId = cfg.SyncDeviceId;
        try
        {
            using var got = await AuthedAsync(cfg, HttpMethod.Get, "/v1/sync", null, ct);
            var revision = got.RootElement.TryGetProperty("revision", out var rev) && rev.TryGetInt32(out var n) ? n : 0;
            var remote = ParseRemote(got.RootElement, passphrase);
            var merged = AccountSync.MergeSnapshots(local, remote);
            merged = AccountSync.MergeSnapshots(AccountSync.SnapshotFromConfig(cfg), merged);
            var changed = AccountSync.ApplySnapshotToConfig(cfg, merged);
            if (write && AccountSync.SnapshotIdentity(merged) != AccountSync.SnapshotIdentity(remote))
            {
                var put = await PutMergedAsync(cfg, merged, remote, revision, stamp, passphrase, ct);
                changed = put.Changed || changed;
                revision = put.Revision;
                if (put.Pushed)
                {
                    cfg.CloudRevision = put.Revision;
                    status.Pushed = true;
                }
                else cfg.CloudRevision = revision;
            }
            else cfg.CloudRevision = revision;
            if (AccountSync.KeepLiveActiveAccount(cfg, startedActive))
                changed = true;
            cfg.SyncLastAt = stamp;
            status.Ok = true;
            status.Changed = changed;
            status.Message = changed && status.Pushed ? "已合并并对齐云端"
                : changed ? "已从云端导入账号、设置和用量"
                : status.Pushed ? "已上传到云端"
                : "账号、设置和用量已与云端一致";
            var note = status.Pushed ? AccountSync.TrimNote(merged) : "";
            status.Message = AccountSync.AppendTrimNote(status.Message, note);
            cfg.SyncLastError = note;
            return status;
        }
        catch (CursorApiException ex) when (ex.StatusCode == 401)
        {
            ClearSession(cfg);
            status.AuthExpired = true;
            status.Message = "登录已过期，请重新登录";
            cfg.SyncLastError = status.Message;
            return status;
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            var message = string.IsNullOrWhiteSpace(ex.Message) ? "同步失败" : ex.Message;
            cfg.SyncLastError = message;
            status.Message = message;
            return status;
        }
    }

    readonly record struct PutResult(bool Pushed, bool Changed, int Revision);

    static async Task<PutResult> PutMergedAsync(
        AppConfig cfg,
        SyncSnapshot merged,
        SyncSnapshot remote,
        int revision,
        string stamp,
        string passphrase,
        CancellationToken ct)
    {
        merged.UpdatedAt = stamp;
        merged.DeviceId = cfg.SyncDeviceId;
        var envelope = AccountSync.EncryptEnvelope(merged, passphrase);
        try
        {
            using var put = await AuthedAsync(cfg, HttpMethod.Put, "/v1/sync", new { revision, envelope }, ct);
            return new PutResult(true, false, ReadRevision(put, revision + 1));
        }
        catch (CursorApiException ex) when (ex.StatusCode == 409)
        {
            using var got = await AuthedAsync(cfg, HttpMethod.Get, "/v1/sync", null, ct);
            revision = ReadRevision(got, 0);
            remote = ParseRemote(got.RootElement, passphrase);
            var local = AccountSync.SnapshotFromConfig(cfg);
            local.DeviceId = cfg.SyncDeviceId;
            merged = AccountSync.MergeSnapshots(local, remote);
            var changed = AccountSync.ApplySnapshotToConfig(cfg, merged);
            if (AccountSync.SnapshotIdentity(merged) == AccountSync.SnapshotIdentity(remote))
                return new PutResult(false, changed, revision);
            merged.UpdatedAt = stamp;
            merged.DeviceId = cfg.SyncDeviceId;
            envelope = AccountSync.EncryptEnvelope(merged, passphrase);
            using var put = await AuthedAsync(cfg, HttpMethod.Put, "/v1/sync", new { revision, envelope }, ct);
            return new PutResult(true, changed, ReadRevision(put, revision + 1));
        }
    }

    static int ReadRevision(JsonDocument doc, int fallback) =>
        doc.RootElement.TryGetProperty("revision", out var rev) && rev.TryGetInt32(out var n) ? n : fallback;

    static SyncSnapshot ParseRemote(JsonElement root, string passphrase)
    {
        if (!root.TryGetProperty("envelope", out var env) || env.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return new SyncSnapshot();
        return AccountSync.DecryptEnvelope(env, passphrase);
    }

    /// <summary>
    /// 侧边条「今日次数」：走服务端明细索引查询今天的精确次数（lite 快照不含明细）。
    /// 只取 page_size=1 的总数，单次响应几 KB；某一侧失败时保留上一次结果。
    /// </summary>
    public static async Task FetchTodayCountsAsync(AppConfig cfg, CancellationToken ct = default)
    {
        if (!cfg.CloudLoggedIn || !AccountSync.UsesServerStore(cfg)) return;
        var cursorId = (cfg.DisplayAccount?.Id ?? cfg.ActiveAccountId ?? "").Trim();
        var doubaoId = (cfg.ActiveDoubaoAccount?.Id ?? cfg.ActiveDoubaoAccountId ?? "").Trim();
        if (cursorId.Length == 0 && doubaoId.Length == 0) return;
        var date = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string? gotCursorId = null, gotDoubaoId = null;
        var cursorCount = 0;
        var doubaoCount = 0;
        if (cursorId.Length > 0)
        {
            try
            {
                var path = $"/v1/store/query/cursor?start={date}&end={date}&account_id={Uri.EscapeDataString(cursorId)}&scope=mine&page=1&page_size=1";
                using var doc = await AuthedAsync(cfg, HttpMethod.Get, path, null, ct);
                cursorCount = ReadTotal(doc.RootElement);
                gotCursorId = cursorId;
            }
            catch (Exception ex) { CrashLog.Write(ex); }
        }
        if (doubaoId.Length > 0)
        {
            try
            {
                var path = $"/v1/store/query/doubao?start={date}&end={date}&account_id={Uri.EscapeDataString(doubaoId)}&page=1&page_size=1";
                using var doc = await AuthedAsync(cfg, HttpMethod.Get, path, null, ct);
                doubaoCount = ReadTotal(doc.RootElement);
                gotDoubaoId = doubaoId;
            }
            catch (Exception ex) { CrashLog.Write(ex); }
        }
        if (gotCursorId is not null || gotDoubaoId is not null)
            CloudUsageCache.SetRemoteTodayCounts(gotCursorId, cursorCount, gotDoubaoId, doubaoCount);
    }

    static int ReadTotal(JsonElement root) =>
        root.TryGetProperty("total", out var el) && el.TryGetInt32(out var n) ? n : 0;

    static async Task<SyncStatus> ReconcileStoreAsync(AppConfig cfg, SyncStatus status, DateTimeOffset? now, bool write, CancellationToken ct)
    {
        AccountSync.EnsureDeviceId(cfg);
        var stamp = AccountSync.NowIso(now);
        var startedActive = cfg.ActiveAccountId;
        var local = AccountSync.SnapshotConfigOnly(cfg);
        local.DeviceId = cfg.SyncDeviceId;
        try
        {
            using var got = await AuthedAsync(cfg, HttpMethod.Get, "/v1/store", null, ct);
            var revision = ReadRevision(got, 0);
            var remote = ParseStore(got.RootElement);
            CloudUsageCache.Adopt(remote);
            var merged = AccountSync.MergeSnapshots(local, ConfigOnlyUpload(remote, cfg.SyncDeviceId));
            merged = AccountSync.MergeSnapshots(AccountSync.SnapshotConfigOnly(cfg), ConfigOnlyUpload(merged, cfg.SyncDeviceId));
            var changed = AccountSync.ApplySnapshotToConfig(cfg, merged, writeUsageFiles: false);
            var upload = ConfigOnlyUpload(merged, cfg.SyncDeviceId);
            if (write && AccountSync.SnapshotIdentity(upload) != AccountSync.SnapshotIdentity(ConfigOnlyUpload(remote, cfg.SyncDeviceId)))
            {
                upload.UpdatedAt = stamp;
                upload.DeviceId = cfg.SyncDeviceId;
                var put = await PutStoreAsync(cfg, upload, revision, stamp, ct);
                changed = put.Changed || changed;
                revision = put.Revision;
                status.Pushed = put.Pushed;
            }
            var uploadedDetails = false;
            if (write)
                uploadedDetails = await FlushDetailsAsync(cfg, ct);
            if (uploadedDetails)
            {
                using var latest = await AuthedAsync(cfg, HttpMethod.Get, "/v1/store", null, ct);
                revision = Math.Max(revision, ReadRevision(latest, revision));
                CloudUsageCache.Adopt(ParseStore(latest.RootElement));
            }
            if (AccountSync.KeepLiveActiveAccount(cfg, startedActive))
                changed = true;
            cfg.CloudRevision = revision;
            cfg.SyncLastAt = stamp;
            cfg.SyncStorage = "server";
            status.Ok = true;
            status.Changed = changed;
            status.Message = changed && status.Pushed ? "已合并并对齐云端"
                : changed ? "已从云端导入账号、设置和明细"
                : status.Pushed ? "已上传到云端"
                : "账号、设置和明细已与云端一致";
            cfg.SyncLastError = "";
            return status;
        }
        catch (CursorApiException ex) when (ex.StatusCode == 401)
        {
            ClearSession(cfg);
            status.AuthExpired = true;
            status.Message = "登录已过期，请重新登录";
            cfg.SyncLastError = status.Message;
            return status;
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            var message = string.IsNullOrWhiteSpace(ex.Message) ? "同步失败" : ex.Message;
            cfg.SyncLastError = message;
            status.Message = message;
            return status;
        }
    }

    static SyncSnapshot ConfigOnlyUpload(SyncSnapshot src, string deviceId) => new()
    {
        Version = src.Version,
        UpdatedAt = src.UpdatedAt,
        DeviceId = deviceId,
        ActiveAccountId = src.ActiveAccountId,
        ActiveAccountUpdatedAt = src.ActiveAccountUpdatedAt,
        Accounts = src.Accounts,
        Deleted = src.Deleted,
        Settings = src.Settings,
        Usage = null,
        DoubaoUsage = null,
        DoubaoAccounts = src.DoubaoAccounts,
        EventMeta = null,
    };

    public static async Task<bool> FlushDetailsAsync(AppConfig cfg, CancellationToken ct = default)
    {
        var uploaded = false;
        AccountSync.EnsureDeviceId(cfg);
        var legacy = TestHttp is null ? LegacyUsageMigration.Collect(cfg) : new LegacyDetailsBatch();
        if (legacy.Files.Count > 0)
        {
            if (legacy.Usage.Count == 0 && legacy.DoubaoUsage.Count == 0)
            {
                LegacyUsageMigration.DeleteFiles(legacy.Files);
                uploaded = true;
            }
            else
            {
                try
                {
                    await IngestDetailsAsync(cfg, legacy.Usage, legacy.DoubaoUsage, ct);
                    LegacyUsageMigration.DeleteFiles(legacy.Files);
                    uploaded = true;
                }
                catch (Exception ex)
                {
                    CrashLog.Write(ex);
                }
            }
        }
        var batch = CloudUsageCache.PendingBatch();
        if (batch.Usage.Count > 0 || batch.DoubaoUsage.Count > 0)
        {
            try
            {
                await IngestDetailsAsync(cfg, batch.Usage, batch.DoubaoUsage, ct);
                CloudUsageCache.AckPending(batch.Generation);
                uploaded = true;
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex);
            }
        }
        return uploaded;
    }

    public static async Task IngestDetailsAsync(
        AppConfig cfg,
        IReadOnlyList<SyncUsage> usage,
        IReadOnlyList<SyncDoubaoUsage> doubaoUsage,
        CancellationToken ct = default)
    {
        AccountSync.EnsureDeviceId(cfg);
        var body = new Dictionary<string, object?>
        {
            ["device_id"] = cfg.SyncDeviceId,
            ["device_name"] = DeviceName(),
            ["usage"] = AccountSync.UsagePayload(usage),
            ["doubao_usage"] = AccountSync.DoubaoUsagePayload(doubaoUsage),
        };
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(body, JsonOpt));
        using var doc = await AuthedBytesAsync(cfg, HttpMethod.Post, "/v1/store/ingest", bytes, ct);
    }

    public static string DeviceName()
    {
        var name = "";
        try { name = Environment.MachineName.Trim(); } catch { }
        if (name.Length == 0) name = "Windows 设备";
        return name.Length > 128 ? name[..128] : name;
    }

    public const int CollectorLeaseTtl = 120;

    public sealed class CollectorLease
    {
        public bool Acquired { get; set; }
        public string HolderDeviceId { get; set; } = "";
        public string HolderDeviceName { get; set; } = "";
        public string ExpiresAt { get; set; } = "";
        public string Message { get; set; } = "";
        public string StatusText => Acquired ? "本机正在采集" : (HolderDeviceName.Length > 0 ? $"{HolderDeviceName} 正在采集（本机待命）" : Message);
    }

    public static async Task<CollectorLease> ClaimCollectorAsync(AppConfig cfg, CancellationToken ct = default)
    {
        AccountSync.EnsureDeviceId(cfg);
        if (!cfg.CloudLoggedIn)
            return new CollectorLease { Acquired = false, Message = "未登录" };
        try
        {
            using var doc = await AuthedAsync(cfg, HttpMethod.Post, "/v1/store/collector/claim", new
            {
                device_id = cfg.SyncDeviceId,
                device_name = DeviceName(),
                ttl_seconds = CollectorLeaseTtl,
            }, ct);
            var root = doc.RootElement;
            var acquired = root.TryGetProperty("acquired", out var ac) && ac.ValueKind == JsonValueKind.True;
            var holderId = root.TryGetProperty("holder_device_id", out var hid) && hid.ValueKind == JsonValueKind.String ? hid.GetString() ?? "" : "";
            var holderName = root.TryGetProperty("holder_device_name", out var hnm) && hnm.ValueKind == JsonValueKind.String ? hnm.GetString() ?? "" : "";
            var expires = root.TryGetProperty("expires_at", out var exp) && exp.ValueKind == JsonValueKind.String ? exp.GetString() ?? "" : "";
            return new CollectorLease
            {
                Acquired = acquired,
                HolderDeviceId = holderId,
                HolderDeviceName = holderName,
                ExpiresAt = expires,
                Message = acquired ? "" : (holderName.Length == 0 ? "其他设备正在采集" : $"{holderName} 正在采集"),
            };
        }
        catch (Exception ex)
        {
            var message = string.IsNullOrWhiteSpace(ex.Message) ? "采集租约检查失败" : ex.Message;
            return new CollectorLease { Acquired = false, Message = message };
        }
    }

    public static async Task ReleaseCollectorAsync(AppConfig cfg, CancellationToken ct = default)
    {
        if (!cfg.CloudLoggedIn) return;
        try
        {
            using var _ = await AuthedAsync(cfg, HttpMethod.Post, "/v1/store/collector/release", new { device_id = cfg.SyncDeviceId }, ct);
        }
        catch (Exception ex) { CrashLog.Write(ex); }
    }

    static async Task<PutResult> PutStoreAsync(AppConfig cfg, SyncSnapshot merged, int revision, string stamp, CancellationToken ct)
    {
        merged.UpdatedAt = stamp;
        merged.DeviceId = cfg.SyncDeviceId;
        try
        {
            using var put = await AuthedBytesAsync(cfg, HttpMethod.Put, "/v1/store", StoreBodyBytes(merged, revision), ct);
            if (put.RootElement.TryGetProperty("snapshot", out var snapEl) && snapEl.ValueKind == JsonValueKind.Object)
                CloudUsageCache.Adopt(AccountSync.ParseSnapshot(snapEl));
            return new PutResult(true, false, ReadRevision(put, revision + 1));
        }
        catch (CursorApiException ex) when (ex.StatusCode == 409)
        {
            using var got = await AuthedAsync(cfg, HttpMethod.Get, "/v1/store", null, ct);
            revision = ReadRevision(got, 0);
            var remote = ParseStore(got.RootElement);
            CloudUsageCache.Adopt(remote);
            var local = AccountSync.SnapshotConfigOnly(cfg);
            local.DeviceId = cfg.SyncDeviceId;
            var combined = AccountSync.MergeSnapshots(local, ConfigOnlyUpload(remote, cfg.SyncDeviceId));
            var changed = AccountSync.ApplySnapshotToConfig(cfg, combined, writeUsageFiles: false);
            var upload = ConfigOnlyUpload(combined, cfg.SyncDeviceId);
            if (AccountSync.SnapshotIdentity(upload) == AccountSync.SnapshotIdentity(ConfigOnlyUpload(remote, cfg.SyncDeviceId)))
                return new PutResult(false, changed, revision);
            upload.UpdatedAt = stamp;
            upload.DeviceId = cfg.SyncDeviceId;
            using var put = await AuthedBytesAsync(cfg, HttpMethod.Put, "/v1/store", StoreBodyBytes(upload, revision), ct);
            if (put.RootElement.TryGetProperty("snapshot", out var snapEl2) && snapEl2.ValueKind == JsonValueKind.Object)
                CloudUsageCache.Adopt(AccountSync.ParseSnapshot(snapEl2));
            return new PutResult(true, changed, ReadRevision(put, revision + 1));
        }
    }

    static byte[] StoreBodyBytes(SyncSnapshot snap, int revision)
    {
        var prefix = "{\"revision\":" + revision.ToString(CultureInfo.InvariantCulture) + ",\"snapshot\":";
        var json = prefix + AccountSync.CanonicalJson(snap) + "}";
        return Encoding.UTF8.GetBytes(json);
    }

    static SyncSnapshot ParseStore(JsonElement root)
    {
        if (!root.TryGetProperty("snapshot", out var snap) || snap.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return new SyncSnapshot();
        return AccountSync.ParseSnapshot(snap);
    }

    static (string Email, string Access, string Refresh, string Storage) ReadAuth(JsonDocument payload)
    {
        var root = payload.RootElement;
        var access = root.TryGetProperty("access_token", out var a) ? a.GetString() ?? "" : "";
        var refresh = root.TryGetProperty("refresh_token", out var r) ? r.GetString() ?? "" : "";
        var email = root.TryGetProperty("email", out var e) ? e.GetString() ?? "" : "";
        var storage = root.TryGetProperty("sync_storage", out var s) ? s.GetString() ?? "" : "";
        if (access.Length == 0) throw new CursorApiException("登录失败");
        return (email, access, refresh, storage);
    }

    static async Task<JsonDocument> AuthedAsync(AppConfig cfg, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var access = cfg.CloudAccessToken;
        try
        {
            return await SendAsync(method.Method, path, access, body, ct);
        }
        catch (CursorApiException ex) when (ex.StatusCode == 401)
        {
            await RefreshAsync(cfg, access, ct);
            return await SendAsync(method.Method, path, cfg.CloudAccessToken, body, ct);
        }
    }

    static async Task<JsonDocument> AuthedBytesAsync(AppConfig cfg, HttpMethod method, string path, byte[]? body, CancellationToken ct)
    {
        var access = cfg.CloudAccessToken;
        try
        {
            return await SendBytesAsync(method.Method, path, access, body, ct);
        }
        catch (CursorApiException ex) when (ex.StatusCode == 401)
        {
            await RefreshAsync(cfg, access, ct);
            return await SendBytesAsync(method.Method, path, cfg.CloudAccessToken, body, ct);
        }
    }

    static byte[]? MaybeGzipStoreBody(string method, string path, byte[]? body)
    {
        var isStore = (method == "PUT" && path == "/v1/store") || (method == "POST" && path == "/v1/store/ingest");
        if (body is null || !isStore || body.Length <= 16_384) return body;
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            gz.Write(body, 0, body.Length);
        var compressed = ms.ToArray();
        return compressed.Length < body.Length ? compressed : body;
    }

    static bool IsGzippedStore(string method, string path, byte[]? original, byte[]? actual) =>
        bodyDiffers(original, actual);
    static bool bodyDiffers(byte[]? a, byte[]? b) => a is not null && b is not null && !ReferenceEquals(a, b);

    static async Task<JsonDocument> SendBytesAsync(string method, string path, string? access, byte[]? body, CancellationToken ct)
    {
        var isStorePut = (method == "PUT" && path == "/v1/store") || (method == "POST" && path == "/v1/store/ingest");
        var attempts = isStorePut ? 3 : 2;
        Exception? lastError = null;
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            var payload = MaybeGzipStoreBody(method, path, body);
            var zipped = IsGzippedStore(method, path, body, payload);
            using var req = new HttpRequestMessage(new HttpMethod(method), CloudSyncApi.BaseUrl.TrimEnd('/') + path);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (path == "/v1/store") req.Headers.TryAddWithoutValidation("X-Store-Mode", "lite");
            if (!string.IsNullOrWhiteSpace(access))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            if (payload is not null)
            {
                var content = new ByteArrayContent(payload);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                if (zipped) content.Headers.ContentEncoding.Add("gzip");
                req.Content = content;
            }
            try
            {
                using var res = await Client.SendAsync(req, ct);
                var text = await res.Content.ReadAsStringAsync(ct);
                JsonDocument doc;
                try { doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text); }
                catch { doc = JsonDocument.Parse("{}"); }
                if ((int)res.StatusCode >= 400)
                {
                    var detail = doc.RootElement.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String
                        ? d.GetString()
                        : null;
                    doc.Dispose();
                    throw new CursorApiException(string.IsNullOrWhiteSpace(detail) ? "同步失败" : detail!, (int)res.StatusCode);
                }
                return doc;
            }
            catch (CursorApiException) { throw; }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                lastError = new CursorApiException("无法连接同步服务器");
            }
            catch (HttpRequestException ex)
            {
                lastError = new CursorApiException("无法连接同步服务器： " + ex.Message);
            }
            if (attempt < attempts) await Task.Delay(1500 * attempt, ct);
        }
        throw lastError ?? new CursorApiException("无法连接同步服务器");
    }

    static async Task RefreshAsync(AppConfig cfg, string? failedAccess, CancellationToken ct)
    {
        var refresh = (cfg.CloudRefreshToken ?? "").Trim();
        if (refresh.Length == 0) throw new CursorApiException("未登录", 401);

        await RefreshLock.WaitAsync(ct);
        try
        {
            // Another thread may have already refreshed the access token successfully while we were waiting.
            if (!string.IsNullOrEmpty(failedAccess) && !string.IsNullOrEmpty(cfg.CloudAccessToken) && cfg.CloudAccessToken != failedAccess)
            {
                return;
            }

            using var doc = await SendAsync("POST", "/v1/auth/refresh", null, new { refresh_token = refresh }, ct);
            var root = doc.RootElement;
            cfg.CloudAccessToken = root.TryGetProperty("access_token", out var a) ? a.GetString() ?? "" : "";
            if (root.TryGetProperty("refresh_token", out var r))
                cfg.CloudRefreshToken = r.GetString() ?? cfg.CloudRefreshToken ?? "";
            if (string.IsNullOrEmpty(cfg.CloudAccessToken))
                throw new CursorApiException("刷新登录失败");
        }
        catch (CursorApiException ex) when (ex.StatusCode == 401)
        {
            // Only unambiguous 401 Unauthorized from the refresh endpoint indicates that the session is truly dead.
            CrashLog.Write(ex);
            ClearSession(cfg);
            throw;
        }
        catch (Exception ex)
        {
            // Network timeouts, DNS failures, temporary 5xx/429 errors must NOT clear the session.
            CrashLog.Write(ex);
            throw;
        }
        finally
        {
            RefreshLock.Release();
        }
    }

    static async Task<JsonDocument> SendAsync(string method, string path, string? access, object? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), CloudSyncApi.BaseUrl.TrimEnd('/') + path);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (path == "/v1/store") req.Headers.TryAddWithoutValidation("X-Store-Mode", "lite");
        if (!string.IsNullOrWhiteSpace(access))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        if (body is not null)
            req.Content = new StringContent(JsonSerializer.Serialize(body, JsonOpt), Encoding.UTF8, "application/json");
        HttpResponseMessage res;
        try
        {
            res = await Client.SendAsync(req, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new CursorApiException("无法连接同步服务器");
        }
        catch (HttpRequestException)
        {
            throw new CursorApiException("无法连接同步服务器");
        }
        using (res)
        {
        var text = await res.Content.ReadAsStringAsync(ct);
        JsonDocument doc;
        try { doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text); }
        catch { doc = JsonDocument.Parse("{}"); }
        if ((int)res.StatusCode >= 400)
        {
            var detail = doc.RootElement.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String
                ? d.GetString()
                : null;
            throw new CursorApiException(string.IsNullOrWhiteSpace(detail) ? "同步失败" : detail!, (int)res.StatusCode);
        }
        return doc;
        }
    }
}
