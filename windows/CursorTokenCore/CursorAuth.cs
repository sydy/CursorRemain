using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CursorTokenCore;

public sealed record CursorInstall(string Name, string StateDb, string? LaunchPath);

public sealed record CursorAuthApplyResult(
    bool Ok,
    string Message,
    string? BackupPath = null,
    int KeysWritten = 0,
    string? InstallName = null,
    bool Relaunched = false,
    string PreviousSnapshot = "",
    string FinalSnapshot = "");

/// <summary>
/// Surgical read/write of Cursor's <c>state.vscdb</c> auth keys.
/// Browser <c>web</c> cookies cannot sign the desktop app in; only a <c>session</c> JWT can.
/// </summary>
public static class CursorAuth
{
    public const string BackupSuffix = ".tray-backup";
    public const string WebTokenMessage =
        "浏览器 Cookie（JWT type=web）不能登录 Gork Build 应用，写回去会把客户端登出。"
        + "请先在 Gork Build 里登录该账号，再点「从 Gork Build 导入」，之后才能写回切换。";
    public const string NotJwtMessage = "当前 Token 不是 Gork Build 会话，无法写入客户端。请先从 Gork Build 应用导入。";
    public const string ConfirmCloseMessage =
        "会先关闭 Gork Build，再把当前账号写入客户端。请先保存未提交的改动。未保存的文件不会被强制结束。";

    public static readonly string[] OwnedKeys =
    [
        "cursorAuth/accessToken",
        "cursorAuth/refreshToken",
        "cursorAuth/cachedEmail",
        "cursorAuth/cachedSignUpType",
        "cursorAuth/cachedScopedProfile",
        "cursorAuth/stripeMembershipType",
        "cursorAuth/stripeSubscriptionStatus",
        "glass.lastSignedInAuthId",
    ];

    public static readonly string[] OptionalUpdateKeys = ["cursorAuth/cachedAccessToken"];

    public static bool CanWrite(string token) => Token.CanWriteToCursor(token);

    public static (Dictionary<string, string>? Values, string Error) BuildValues(
        string token,
        string? email = null,
        string? membershipType = null,
        string? displayName = null)
    {
        var jwt = Token.ExtractJwt(token);
        if (!Token.LooksLikeJwt(jwt))
            return (null, NotJwtMessage);
        if (Token.JwtType(jwt) == "web")
            return (null, WebTokenMessage);

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["cursorAuth/accessToken"] = jwt,
            ["cursorAuth/refreshToken"] = jwt,
            ["cursorAuth/cachedSignUpType"] = "Auth_0",
        };

        var sub = Token.JwtSubject(jwt).Trim();
        if (sub.Length == 0)
        {
            var uid = Token.AccountId(token);
            if (uid.Length > 0 && !uid.StartsWith("tok_", StringComparison.Ordinal))
                sub = "auth0|" + uid;
        }
        if (sub.Length > 0) values["glass.lastSignedInAuthId"] = sub;

        var mail = FirstNonEmpty(Token.JwtClaim(jwt, "email"), email);
        if (LooksLikeEmail(mail)) values["cursorAuth/cachedEmail"] = mail.Trim();

        var name = FirstNonEmpty(displayName, mail);
        if (!string.IsNullOrWhiteSpace(name))
            values["cursorAuth/cachedScopedProfile"] = JsonSerializer.Serialize(
                new Dictionary<string, string> { ["displayName"] = name.Trim() },
                new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        var (plan, status) = StripePlan(membershipType);
        if (plan.Length > 0)
        {
            values["cursorAuth/stripeMembershipType"] = plan;
            values["cursorAuth/stripeSubscriptionStatus"] = status;
        }
        return (values, "");
    }

    public static (string Membership, string Status) StripePlan(string? membershipType)
    {
        var raw = (membershipType ?? "").Trim();
        if (raw.Length == 0 || raw == "未知") return ("", "");
        var lower = raw.ToLowerInvariant();
        var key = lower switch
        {
            "pro" or "pro+" or "pro_plus" => lower == "pro+" ? "pro_plus" : lower,
            "ultra" => "ultra",
            "free" or "hobby" or "unpaid" => "free",
            "enterprise" or "enterprise_trial" => lower,
            "team" or "teams" => "team",
            "business" => "business",
            _ => "",
        };
        if (key.Length == 0)
        {
            if (raw.Equals("Pro", StringComparison.OrdinalIgnoreCase)) key = "pro";
            else if (raw.Equals("Pro+", StringComparison.OrdinalIgnoreCase)) key = "pro_plus";
            else if (raw.Equals("Ultra", StringComparison.OrdinalIgnoreCase)) key = "ultra";
            else if (raw.Equals("Free", StringComparison.OrdinalIgnoreCase) || raw.Equals("Hobby", StringComparison.OrdinalIgnoreCase)) key = "free";
            else if (raw.Equals("Enterprise", StringComparison.OrdinalIgnoreCase)) key = "enterprise";
            else if (raw.Equals("Team", StringComparison.OrdinalIgnoreCase)) key = "team";
            else if (raw.Equals("Business", StringComparison.OrdinalIgnoreCase)) key = "business";
            else key = lower;
        }
        var unpaid = key is "free" or "hobby" or "unpaid";
        return (unpaid ? "free" : key, unpaid ? "unpaid" : "active");
    }

    public static Dictionary<string, string> ReadValues(string dbPath, IEnumerable<string>? keys = null)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(dbPath)) return found;
        var want = (keys ?? OwnedKeys.Concat(OptionalUpdateKeys)).ToHashSet(StringComparer.Ordinal);
        try
        {
            using var conn = Open(dbPath, readOnly: true);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT key, value FROM ItemTable";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var key = r.IsDBNull(0) ? "" : r.GetString(0);
                if (!want.Contains(key)) continue;
                var value = r.IsDBNull(1) ? "" : r.GetValue(1)?.ToString() ?? "";
                if (key.Length > 0) found[key] = value;
            }
        }
        catch { }
        return found;
    }

    public const string GlassAuthKey = "glass.lastSignedInAuthId";

    public static bool IsSnapshotKey(string key) =>
        key.StartsWith("cursorAuth/", StringComparison.Ordinal) || key == GlassAuthKey;

    public static Dictionary<string, string>? CleanSnapshot(IReadOnlyDictionary<string, string>? raw)
    {
        if (raw is null) return null;
        var clean = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in raw)
        {
            if (!IsSnapshotKey(key) || value is null) continue;
            clean[key] = value;
        }
        if (!clean.TryGetValue("cursorAuth/accessToken", out var access) || string.IsNullOrWhiteSpace(access))
            return null;
        return clean;
    }

    public static Dictionary<string, string> CaptureSnapshot(string dbPath)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath)) return found;
        try
        {
            using var conn = Open(dbPath, readOnly: true);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT key, value FROM ItemTable";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var key = r.IsDBNull(0) ? "" : r.GetString(0);
                if (!IsSnapshotKey(key)) continue;
                var raw = r.IsDBNull(1) ? null : r.GetValue(1);
                var value = raw switch
                {
                    null => "",
                    string s => s,
                    byte[] bytes => Encoding.UTF8.GetString(bytes),
                    _ => raw.ToString() ?? "",
                };
                found[key] = value;
            }
        }
        catch { }
        return found;
    }

    public static string EncodeSnapshot(IReadOnlyDictionary<string, string>? keys)
    {
        var clean = CleanSnapshot(keys);
        if (clean is null) return "";
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["version"] = 1,
            ["keys"] = clean,
        });
    }

    public static Dictionary<string, string>? DecodeSnapshot(string? encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded)) return null;
        try
        {
            using var doc = JsonDocument.Parse(encoded);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var root = doc.RootElement;
            var source = root.TryGetProperty("keys", out var nested) && nested.ValueKind == JsonValueKind.Object
                ? nested
                : root;
            var raw = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var prop in source.EnumerateObject())
            {
                if (!IsSnapshotKey(prop.Name)) continue;
                if (prop.Value.ValueKind == JsonValueKind.String)
                    raw[prop.Name] = prop.Value.GetString() ?? "";
                else if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number)
                    raw[prop.Name] = prop.Value.GetRawText();
            }
            return CleanSnapshot(raw);
        }
        catch { return null; }
    }

    public static bool SnapshotsEqual(IReadOnlyDictionary<string, string>? left, IReadOnlyDictionary<string, string>? right)
    {
        var a = CleanSnapshot(left);
        var b = CleanSnapshot(right);
        if (a is null || b is null) return false;
        if (a.Count != b.Count) return false;
        foreach (var (key, value) in a)
        {
            if (!b.TryGetValue(key, out var other) || !string.Equals(value, other, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    public static string SnapshotAccessToken(IReadOnlyDictionary<string, string>? keys, string? stateDbPath = null)
    {
        if (keys is null || !keys.TryGetValue("cursorAuth/accessToken", out var raw) || string.IsNullOrWhiteSpace(raw))
            return "";
        var plain = raw;
        if (CursorSafeStorage.IsEncrypted(raw))
        {
            if (!CursorSafeStorage.TryPlaintext(raw, stateDbPath, out plain) || string.IsNullOrWhiteSpace(plain))
                return "";
        }
        plain = plain.Trim();
        try
        {
            var jwt = Token.ExtractJwt(plain);
            if (Token.LooksLikeJwt(jwt)) return jwt;
        }
        catch { }
        return Token.LooksLikeJwt(plain) ? plain : "";
    }

    public static string SnapshotEmail(IReadOnlyDictionary<string, string>? keys, string? stateDbPath = null)
    {
        if (keys is null) return "";
        if (keys.TryGetValue("cursorAuth/cachedEmail", out var cached) && LooksLikeEmail(cached))
            return cached.Trim();
        var jwt = SnapshotAccessToken(keys, stateDbPath);
        if (jwt.Length == 0) return "";
        try
        {
            var claim = Token.JwtClaim(jwt, "email").Trim();
            if (LooksLikeEmail(claim)) return claim;
        }
        catch { }
        return "";
    }

    public static string SnapshotAccountId(IReadOnlyDictionary<string, string>? keys)
    {
        if (keys is null) return "";
        string? fromClaims = null;
        if (keys.TryGetValue("cursorAuth/cachedScopedProfile", out var profile) && !string.IsNullOrWhiteSpace(profile))
        {
            try
            {
                using var doc = JsonDocument.Parse(profile);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("authId", out var auth)
                    && auth.ValueKind == JsonValueKind.String)
                    fromClaims = auth.GetString();
            }
            catch { }
        }
        foreach (var candidate in new[]
        {
            keys.TryGetValue("cursorAuth/userId", out var userId) ? userId : "",
            keys.TryGetValue("cursorAuth/stripeMembershipAuthId", out var stripeAuthId) ? stripeAuthId : "",
            fromClaims ?? "",
            keys.TryGetValue(GlassAuthKey, out var glass) ? glass : "",
        })
        {
            var id = LastPipeSegment(candidate);
            if (id.Length > 0) return id;
        }
        return "";
    }

    public static long? SnapshotExpiresAt(IReadOnlyDictionary<string, string>? keys, string? stateDbPath = null)
    {
        var jwt = SnapshotAccessToken(keys, stateDbPath);
        if (jwt.Length == 0) return null;
        try
        {
            var payload = Token.JwtPayload(jwt);
            if (payload is null || !payload.TryGetValue("exp", out var raw) || raw is null) return null;
            if (raw is JsonElement je)
            {
                if (je.ValueKind == JsonValueKind.Number && je.TryGetInt64(out var number)) return number;
                if (je.ValueKind == JsonValueKind.String && long.TryParse(je.GetString(), out number)) return number;
            }
            return long.TryParse(raw.ToString(), out var parsed) ? parsed : null;
        }
        catch { return null; }
    }

    /// <summary>已存快照的 accessToken 仍可解密、未过期（或没有 exp 声明）时才直接复用。</summary>
    public static bool IsSnapshotFresh(IReadOnlyDictionary<string, string>? keys, string? stateDbPath = null, long marginSeconds = 600)
    {
        var cleaned = CleanSnapshot(keys);
        if (cleaned is null) return false;
        var jwt = SnapshotAccessToken(cleaned, stateDbPath);
        if (jwt.Length == 0) return false;
        var exp = SnapshotExpiresAt(cleaned, stateDbPath);
        if (exp is null) return true;
        return exp.Value > DateTimeOffset.UtcNow.ToUnixTimeSeconds() + marginSeconds;
    }

    public static bool SnapshotMatchesAccount(IReadOnlyDictionary<string, string>? keys, Account account, string? stateDbPath = null)
    {
        var cleaned = CleanSnapshot(keys);
        if (cleaned is null) return false;
        var accountId = account.Id.Trim();
        var snapshotId = SnapshotAccountId(cleaned);
        if (accountId.Length > 0 && snapshotId.Length > 0 && snapshotId.Equals(accountId, StringComparison.OrdinalIgnoreCase))
            return true;
        var email = SnapshotEmail(cleaned, stateDbPath);
        if (email.Length > 0)
        {
            if (email.Equals((account.Email ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            try
            {
                var tokenEmail = Token.JwtClaim(account.Token, "email").Trim();
                if (LooksLikeEmail(tokenEmail) && email.Equals(tokenEmail, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
        }
        var jwt = SnapshotAccessToken(cleaned, stateDbPath);
        if (jwt.Length > 0)
        {
            try
            {
                var subjectId = LastPipeSegment(Token.JwtSubject(jwt));
                if (subjectId.Length > 0 && subjectId.Equals(accountId, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
        }
        return false;
    }

    /// <summary>
    /// 把从 Gork Build 读到的实时登录态回写到匹配的账号。匹配不到账号时不猜测、不改任何账号。
    /// </summary>
    public static bool SyncSnapshotToConfig(AppConfig cfg, IReadOnlyDictionary<string, string>? keys, string? stateDbPath = null)
    {
        var cleaned = CleanSnapshot(keys);
        if (cleaned is null) return false;
        var matches = cfg.Accounts.Where(a => a.IsCursor && SnapshotMatchesAccount(cleaned, a, stateDbPath)).ToList();
        if (matches.Count == 0) return false;
        var acc = matches.FirstOrDefault(a => a.Id == cfg.ActiveAccountId) ?? matches[0];
        var changed = false;
        var encoded = EncodeSnapshot(cleaned);
        if (encoded.Length > 0 && acc.AuthSnapshot != encoded)
        {
            acc.AuthSnapshot = encoded;
            acc.AuthSnapshotDecryptFailed = false;
            acc.StoredAuthSnapshot = "";
            changed = true;
        }
        var email = SnapshotEmail(cleaned, stateDbPath);
        if (string.IsNullOrWhiteSpace(acc.Email) && LooksLikeEmail(email))
        {
            acc.Email = email;
            changed = true;
        }
        var jwt = SnapshotAccessToken(cleaned, stateDbPath);
        if (jwt.Length > 0 && CanWrite(jwt))
        {
            var normalized = jwt;
            try { normalized = Token.Normalize(jwt); } catch { }
            if (!string.IsNullOrWhiteSpace(normalized) && acc.Token != normalized)
            {
                acc.Token = normalized;
                acc.TokenDecryptFailed = false;
                acc.StoredToken = "";
                changed = true;
            }
        }
        return changed;
    }

    static string LastPipeSegment(string? raw)
    {
        var text = (raw ?? "").Trim();
        if (text.Length == 0) return "";
        var bar = text.LastIndexOf('|');
        return bar >= 0 ? text[(bar + 1)..].Trim() : text;
    }

    public static CursorAuthApplyResult WriteSnapshot(string dbPath, IReadOnlyDictionary<string, string>? values, bool backup = true)
    {
        if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
            return new CursorAuthApplyResult(false, "未找到 Gork Build 状态库，请先至少启动并登录过一次 Gork Build。");
        var cleaned = CleanSnapshot(values);
        if (cleaned is null)
            return new CursorAuthApplyResult(false, "登录态快照不完整（缺少 accessToken），未写入。");

        string? backupPath = null;
        if (backup)
        {
            try { backupPath = Backup(dbPath); }
            catch (Exception ex)
            {
                return new CursorAuthApplyResult(false, "备份 Gork Build 状态库失败，已中止写入：" + ex.Message);
            }
        }

        var before = CaptureSnapshot(dbPath);
        if (!WriteSnapshotCore(dbPath, cleaned, out var written, out var error))
            return new CursorAuthApplyResult(false, error, backupPath);
        var after = CaptureSnapshot(dbPath);
        if (!SnapshotsEqual(after, cleaned))
        {
            var beforeSnap = CleanSnapshot(before);
            if (beforeSnap is not null) WriteSnapshotCore(dbPath, beforeSnap, out _, out _);
            return new CursorAuthApplyResult(false, "写入 Gork Build 后校验登录态失败，已回滚。", backupPath);
        }
        return new CursorAuthApplyResult(true, $"已写入 Gork Build（{written} 项）", backupPath, written);
    }

    /// <summary>整表替换 Gork Build 的登录态：先删掉全部旧 <c>cursorAuth/*</c> 与 glass 键，再写入快照。</summary>
    static bool WriteSnapshotCore(string dbPath, IReadOnlyDictionary<string, string> values, out int written, out string error)
    {
        written = 0;
        error = "";
        try
        {
            using var conn = Open(dbPath, readOnly: false);
            using var tx = conn.BeginTransaction();
            using (var del = conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM ItemTable WHERE key LIKE 'cursorAuth/%' OR key = $glass";
                del.Parameters.AddWithValue("$glass", GlassAuthKey);
                del.ExecuteNonQuery();
            }
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO ItemTable(key, value) VALUES ($k, $v)";
            var pk = cmd.Parameters.Add("$k", Microsoft.Data.Sqlite.SqliteType.Text);
            var pv = cmd.Parameters.Add("$v", Microsoft.Data.Sqlite.SqliteType.Text);
            foreach (var (key, value) in values)
            {
                if (!IsSnapshotKey(key)) continue;
                pk.Value = key;
                pv.Value = value ?? "";
                cmd.ExecuteNonQuery();
                written++;
            }
            tx.Commit();
            return true;
        }
        catch (Exception ex)
        {
            error = "写入 Gork Build 状态库失败：" + ex.Message;
            return false;
        }
    }

    public static CursorAuthApplyResult WriteValues(string dbPath, IReadOnlyDictionary<string, string> values, bool backup = true) =>
        WriteSnapshot(dbPath, values, backup);

    public static string Backup(string dbPath)
    {
        var dest = dbPath + BackupSuffix;
        File.Copy(dbPath, dest, true);
        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            var side = dbPath + suffix;
            if (File.Exists(side))
            {
                try { File.Copy(side, dest + suffix, true); } catch { }
            }
        }
        return dest;
    }

    public static IEnumerable<CursorInstall> FindInstalls(string? appData = null, string? localAppData = null, string? home = null)
    {
        var roaming = appData
            ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrEmpty(roaming) && !string.IsNullOrEmpty(home))
            roaming = Path.Combine(home, "AppData", "Roaming");
        var local = localAppData
            ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local) && !string.IsNullOrEmpty(home))
            local = Path.Combine(home, "AppData", "Local");

        foreach (var (name, folder) in new[]
        {
            ("Cursor", "Cursor"),
            ("Cursor Nightly", "Cursor Nightly"),
            ("Cursor Insiders", "Cursor - Insiders"),
        })
        {
            var db = Path.Combine(roaming, folder, "User", "globalStorage", "state.vscdb");
            if (!File.Exists(db)) continue;
            yield return new CursorInstall(name, db, FindLaunchPath(name, local));
        }
    }

    public static CursorInstall? ResolveTarget(IEnumerable<CursorInstall>? installs = null)
    {
        var list = (installs ?? FindInstalls()).ToList();
        if (list.Count == 0) return null;
        foreach (var inst in list)
        {
            if (IsRunning(inst)) return inst;
        }
        return list[0];
    }

    public static bool IsRunning(CursorInstall install)
    {
        try
        {
            foreach (var proc in System.Diagnostics.Process.GetProcesses())
            {
                using (proc)
                {
                    try
                    {
                        if (!IsCursorProcess(proc, install)) continue;
                        if (!proc.HasExited) return true;
                    }
                    catch { }
                }
            }
        }
        catch (Exception ex) { CrashLog.Write(ex); }
        return false;
    }

    public static bool RequestClose(CursorInstall install)
    {
        var any = false;
        try
        {
            foreach (var proc in System.Diagnostics.Process.GetProcesses())
            {
                using (proc)
                {
                    try
                    {
                        if (!IsCursorProcess(proc, install)) continue;
                        if (proc.HasExited) continue;
                        any = true;
                        try { proc.CloseMainWindow(); } catch { }
                    }
                    catch { }
                }
            }
        }
        catch (Exception ex) { CrashLog.Write(ex); }
        return any;
    }

    public static bool WaitUntilGone(CursorInstall install, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (!IsRunning(install)) return true;
            Thread.Sleep(250);
        }
        return !IsRunning(install);
    }

    public static bool Launch(CursorInstall install)
    {
        var path = install.LaunchPath;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            path = FindLaunchPath(install.Name, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// 关闭 Gork Build → 整表替换登录态 → 校验 → 重新打开；校验失败自动恢复切换前快照。
    /// </summary>
    public static CursorAuthApplyResult ApplySnapshot(
        IReadOnlyDictionary<string, string>? snapshot,
        bool closeIfRunning = true,
        bool relaunch = true,
        TimeSpan? wait = null,
        IEnumerable<CursorInstall>? installs = null,
        Func<CursorInstall, bool>? isRunning = null,
        Func<CursorInstall, bool>? requestClose = null,
        Func<CursorInstall, bool>? waitGone = null,
        Func<CursorInstall, bool>? launch = null,
        Func<string, IReadOnlyDictionary<string, string>, bool, CursorAuthApplyResult>? write = null)
    {
        var cleaned = CleanSnapshot(snapshot);
        if (cleaned is null)
            return new CursorAuthApplyResult(false, "登录态快照不完整（缺少 accessToken），无法写入 Gork Build。");

        var target = ResolveTarget(installs);
        if (target is null)
            return new CursorAuthApplyResult(false, "未找到 Gork Build 状态库，请先至少启动并登录过一次 Gork Build。");

        var runningFn = isRunning ?? IsRunning;
        var closeFn = requestClose ?? RequestClose;
        var goneFn = waitGone ?? (inst => WaitUntilGone(inst, wait ?? TimeSpan.FromSeconds(10)));
        var launchFn = launch ?? Launch;
        var writeFn = write ?? WriteSnapshot;

        var wasRunning = runningFn(target);
        if (wasRunning)
        {
            if (!closeIfRunning)
                return new CursorAuthApplyResult(false, "Gork Build 正在运行。请先关闭后再写入，以免冲掉未保存的文件。", InstallName: target.Name);
            closeFn(target);
            if (!goneFn(target))
                return new CursorAuthApplyResult(false,
                    "Gork Build 没有退出（可能有未保存的改动）。请先手动关闭后再试，不会强制结束。",
                    InstallName: target.Name);
        }

        // 关掉客户端后再读一次，确保拿到的是落盘后的最新登录态；失败时用它回滚。
        var before = CleanSnapshot(CaptureSnapshot(target.StateDb));
        var beforeEncoded = before is null ? "" : EncodeSnapshot(before);
        var written = writeFn(target.StateDb, cleaned, true);
        if (!written.Ok)
            return written with { InstallName = target.Name, PreviousSnapshot = beforeEncoded };

        var after = CaptureSnapshot(target.StateDb);
        if (!SnapshotsEqual(after, cleaned))
        {
            if (before is not null) WriteSnapshotCore(target.StateDb, before, out _, out _);
            if (wasRunning)
            {
                try { launchFn(target); } catch { }
            }
            return new CursorAuthApplyResult(false, "切换后校验 Gork Build 登录态失败，已恢复切换前状态。",
                written.BackupPath, 0, target.Name, false, beforeEncoded, EncodeSnapshot(after));
        }

        var started = false;
        if (relaunch) started = launchFn(target);
        var msg = written.Message + " · " + target.Name;
        if (relaunch)
            msg += started ? "，已重新打开。" : "。请手动打开 Gork Build。";
        else
            msg += "。请重新打开 Gork Build 后生效。";
        return written with
        {
            Message = msg,
            InstallName = target.Name,
            Relaunched = started,
            PreviousSnapshot = beforeEncoded,
            FinalSnapshot = EncodeSnapshot(after),
        };
    }

    /// <summary>兼容旧调用：把单个 Token 变成基础快照后再走整表切换。</summary>
    public static CursorAuthApplyResult Apply(
        string token,
        string? email = null,
        string? membershipType = null,
        string? displayName = null,
        bool closeIfRunning = true,
        bool relaunch = true,
        TimeSpan? wait = null,
        IEnumerable<CursorInstall>? installs = null,
        Func<CursorInstall, bool>? isRunning = null,
        Func<CursorInstall, bool>? requestClose = null,
        Func<CursorInstall, bool>? waitGone = null,
        Func<CursorInstall, bool>? launch = null,
        Func<string, IReadOnlyDictionary<string, string>, bool, CursorAuthApplyResult>? write = null)
    {
        var built = BuildValues(token, email, membershipType, displayName);
        if (built.Values is null) return new CursorAuthApplyResult(false, built.Error);
        return ApplySnapshot(built.Values, closeIfRunning, relaunch, wait, installs, isRunning, requestClose, waitGone, launch, write);
    }

    static Microsoft.Data.Sqlite.SqliteConnection Open(string dbPath, bool readOnly)
    {
        var conn = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = readOnly
                ? Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly
                : Microsoft.Data.Sqlite.SqliteOpenMode.ReadWrite,
        }.ToString());
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout = 5000";
        pragma.ExecuteNonQuery();
        return conn;
    }

    static bool IsCursorProcess(System.Diagnostics.Process proc, CursorInstall install)
    {
        var name = proc.ProcessName;
        if (!name.Contains("Cursor", StringComparison.OrdinalIgnoreCase)) return false;
        string? file = null;
        try { file = proc.MainModule?.FileName; } catch { }
        if (string.IsNullOrEmpty(file))
        {
            // If we cannot see the path, only match the default Cursor install by process name.
            return install.Name == "Cursor" && name.Equals("Cursor", StringComparison.OrdinalIgnoreCase);
        }
        var hay = file.Replace('/', Path.DirectorySeparatorChar);
        if (install.Name.Contains("Nightly", StringComparison.OrdinalIgnoreCase))
            return hay.Contains("Cursor Nightly", StringComparison.OrdinalIgnoreCase);
        if (install.Name.Contains("Insiders", StringComparison.OrdinalIgnoreCase))
            return hay.Contains("Cursor - Insiders", StringComparison.OrdinalIgnoreCase)
                || hay.Contains("Cursor Insiders", StringComparison.OrdinalIgnoreCase);
        return hay.Contains($"{Path.DirectorySeparatorChar}Cursor{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
            || hay.EndsWith($"{Path.DirectorySeparatorChar}Cursor.exe", StringComparison.OrdinalIgnoreCase);
    }

    static string? FindLaunchPath(string name, string localAppData)
    {
        if (string.IsNullOrEmpty(localAppData)) return null;
        var folders = name.Contains("Nightly", StringComparison.OrdinalIgnoreCase)
            ? new[] { "cursor nightly", "Cursor Nightly" }
            : name.Contains("Insiders", StringComparison.OrdinalIgnoreCase)
                ? new[] { "cursor insiders", "Cursor Insiders", "cursor-insiders" }
                : new[] { "cursor", "Cursor" };
        foreach (var folder in folders)
        {
            var candidate = Path.Combine(localAppData, "Programs", folder, "Cursor.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    static string FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v)) return v!;
        }
        return "";
    }

    public static bool LooksLikeEmail(string? value)
    {
        var text = (value ?? "").Trim();
        var at = text.IndexOf('@');
        return at > 0 && at < text.Length - 1 && !text.Contains(' ');
    }
}
