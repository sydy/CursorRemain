using System.Text;
using System.Text.Json;
using CursorTokenCore;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CursorTokenCore.Tests;

public class CursorAuthTests
{
    static string Jwt(object payload)
    {
        var header = B64Url("{\"alg\":\"none\"}");
        var body = B64Url(JsonSerializer.Serialize(payload));
        return $"{header}.{body}.sig";
    }

    static string B64Url(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    static string SessionToken(string user = "user_01SESS") =>
        Jwt(new Dictionary<string, string> { ["sub"] = "auth0|" + user, ["type"] = "session" });

    static string WebToken(string user = "user_01WEB") =>
        Jwt(new Dictionary<string, string>
        {
            ["sub"] = "auth0|" + user,
            ["type"] = "web",
            ["workosSessionId"] = "wos_x",
        });

    [Fact]
    public void JwtTypeDistinguishesSessionAndWeb()
    {
        var session = SessionToken();
        var web = WebToken();
        Assert.Equal("session", Token.JwtType(session));
        Assert.Equal("web", Token.JwtType(web));
        Assert.True(Token.CanWriteToCursor(session));
        Assert.False(Token.CanWriteToCursor(web));
        Assert.True(Token.CanWriteToCursor(userIdPrefix(session)));
        Assert.False(Token.CanWriteToCursor("not-a-jwt-token-value"));
    }

    static string userIdPrefix(string jwt) => "user_01SESS%3A%3A" + jwt;

    [Fact]
    public void BuildValuesRefusesWebAndWritesSessionKeys()
    {
        var web = CursorAuth.BuildValues(WebToken());
        Assert.Null(web.Values);
        Assert.Contains("浏览器 Cookie", web.Error);

        var jwt = SessionToken();
        var built = CursorAuth.BuildValues(
            "user_01SESS::" + jwt,
            email: "work@example.com",
            membershipType: "Pro",
            displayName: "工作号");
        Assert.True(string.IsNullOrEmpty(built.Error));
        var values = built.Values;
        Assert.NotNull(values);
        Assert.Equal(jwt, values!["cursorAuth/accessToken"]);
        Assert.Equal(jwt, values["cursorAuth/refreshToken"]);
        Assert.Equal("auth0|user_01SESS", values["glass.lastSignedInAuthId"]);
        Assert.Equal("work@example.com", values["cursorAuth/cachedEmail"]);
        Assert.Equal("Auth_0", values["cursorAuth/cachedSignUpType"]);
        Assert.Equal("pro", values["cursorAuth/stripeMembershipType"]);
        Assert.Equal("active", values["cursorAuth/stripeSubscriptionStatus"]);
        Assert.Contains("工作号", values["cursorAuth/cachedScopedProfile"]);
    }

    [Theory]
    [InlineData("Free", "free", "unpaid")]
    [InlineData("Hobby", "free", "unpaid")]
    [InlineData("Pro+", "pro_plus", "active")]
    [InlineData("Ultra", "ultra", "active")]
    [InlineData("Enterprise", "enterprise", "active")]
    public void StripePlanMapsLabels(string input, string membership, string status)
    {
        var got = CursorAuth.StripePlan(input);
        Assert.Equal(membership, got.Membership);
        Assert.Equal(status, got.Status);
    }

    [Fact]
    public void WriteSnapshotReplacesAllAuthKeysAndBacksUp()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctt_auth_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = Path.Combine(dir, "state.vscdb");
            SeedDb(db, new Dictionary<string, string>
            {
                ["cursorAuth/accessToken"] = "old-token",
                ["cursorAuth/cachedEmail"] = "old@example.com",
                ["cursorAuth/onboardingDate"] = "2024-01-01T00:00:00.000Z",
                ["cursorAuth/cachedAccessToken"] = "old-cached",
                ["mcpOAuth.secret.demo"] = "keep-secret",
                ["theme"] = "dark",
            }, kv: ("chat-1", "transcript"));

            var snapshot = FullSnapshot("user_01NEW", "new@example.com");
            var result = CursorAuth.WriteSnapshot(db, snapshot, backup: true);
            Assert.True(result.Ok, result.Message);
            Assert.True(File.Exists(result.BackupPath));
            Assert.Equal("old-token", CursorAuth.ReadValues(result.BackupPath!)["cursorAuth/accessToken"]);

            var got = ReadAll(db);
            Assert.Equal(snapshot["cursorAuth/accessToken"], got["cursorAuth/accessToken"]);
            Assert.Equal(snapshot["cursorAuth/refreshToken"], got["cursorAuth/refreshToken"]);
            Assert.Equal("dpop-secret", got["cursorAuth/dpopKey"]);
            Assert.Equal("new@example.com", got["cursorAuth/cachedEmail"]);
            Assert.False(got.ContainsKey("cursorAuth/onboardingDate"));
            Assert.False(got.ContainsKey("cursorAuth/cachedAccessToken"));
            Assert.Equal("keep-secret", got["mcpOAuth.secret.demo"]);
            Assert.Equal("dark", got["theme"]);
            Assert.Equal("transcript", ReadKv(db, "chat-1"));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static Dictionary<string, string> FullSnapshot(string user = "user_01SESS", string email = "a@example.com") => new()
    {
        ["cursorAuth/accessToken"] = SessionToken(user),
        ["cursorAuth/refreshToken"] = "refresh-" + user,
        ["cursorAuth/cachedEmail"] = email,
        ["cursorAuth/cachedSignUpType"] = "Auth_0",
        ["cursorAuth/cachedScopedProfile"] = $"{{\"authId\":\"auth0|{user}\",\"displayName\":\"Test\"}}",
        ["cursorAuth/stripeMembershipAuthId"] = "auth0|" + user,
        ["cursorAuth/stripeMembershipType"] = "free",
        ["cursorAuth/stripeSubscriptionStatus"] = "",
        ["cursorAuth/userId"] = "auth0|" + user,
        ["cursorAuth/dpopKey"] = "dpop-secret",
        ["glass.lastSignedInAuthId"] = "auth0|" + user,
    };

    [Fact]
    public void CaptureAndDecodeSnapshotKeepOnlyAuthKeys()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctt_snap_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = Path.Combine(dir, "state.vscdb");
            SeedDb(db, new Dictionary<string, string>
            {
                ["cursorAuth/accessToken"] = "tok",
                ["cursorAuth/refreshToken"] = "rt",
                ["glass.lastSignedInAuthId"] = "auth0|user_x",
                ["mcpOAuth.secret.demo"] = "keep-secret",
                ["theme"] = "dark",
            });
            var captured = CursorAuth.CaptureSnapshot(db);
            Assert.Equal(3, captured.Count);
            Assert.False(captured.ContainsKey("theme"));
            var encoded = CursorAuth.EncodeSnapshot(captured);
            var decoded = CursorAuth.DecodeSnapshot(encoded);
            Assert.NotNull(decoded);
            Assert.True(CursorAuth.SnapshotsEqual(captured, decoded));
            Assert.Null(CursorAuth.DecodeSnapshot("{\"keys\":{\"cursorAuth/cachedEmail\":\"x@y.z\"}}"));
            Assert.Null(CursorAuth.DecodeSnapshot("not-json"));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ApplySnapshotClosesReplacesRelaunchesAndReturnsSnapshots()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctt_apply_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = Path.Combine(dir, "state.vscdb");
            var old = FullSnapshot("user_01OLD", "old@example.com");
            var next = FullSnapshot("user_01NEW", "new@example.com");
            SeedDb(db, old);
            var install = new CursorInstall("Cursor Test", db, null);
            var closed = false;
            var launched = false;
            var ok = CursorAuth.ApplySnapshot(
                next,
                closeIfRunning: true,
                relaunch: true,
                installs: [install],
                isRunning: _ => true,
                requestClose: _ => { closed = true; return true; },
                waitGone: _ => true,
                launch: _ => { launched = true; return true; });
            Assert.True(ok.Ok, ok.Message);
            Assert.True(closed);
            Assert.True(launched);
            Assert.True(ok.Relaunched);
            Assert.Contains("已重新打开", ok.Message);
            Assert.True(CursorAuth.SnapshotsEqual(next, CursorAuth.CaptureSnapshot(db)));
            Assert.True(CursorAuth.SnapshotsEqual(old, CursorAuth.DecodeSnapshot(ok.PreviousSnapshot)));
            Assert.True(CursorAuth.SnapshotsEqual(next, CursorAuth.DecodeSnapshot(ok.FinalSnapshot)));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ApplySnapshotRollsBackWhenPostWriteVerificationFails()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctt_rollback_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = Path.Combine(dir, "state.vscdb");
            var old = FullSnapshot("user_01OLD", "old@example.com");
            var next = FullSnapshot("user_01NEW", "new@example.com");
            SeedDb(db, old);
            var install = new CursorInstall("Cursor Test", db, null);
            var relaunched = false;
            var failed = CursorAuth.ApplySnapshot(
                next,
                closeIfRunning: true,
                relaunch: true,
                installs: [install],
                isRunning: _ => true,
                requestClose: _ => true,
                waitGone: _ => true,
                launch: _ => { relaunched = true; return true; },
                write: (path, _, _) =>
                {
                    var bad = new Dictionary<string, string>(next) { ["cursorAuth/accessToken"] = "corrupted" };
                    CursorAuth.WriteSnapshot(path, bad, backup: false);
                    return new CursorAuthApplyResult(true, "fake write", null, bad.Count);
                });
            Assert.False(failed.Ok);
            Assert.Contains("已恢复", failed.Message);
            Assert.True(relaunched);
            Assert.True(CursorAuth.SnapshotsEqual(old, CursorAuth.CaptureSnapshot(db)));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void SyncSnapshotToConfigMatchesByAccountAndUpdatesToken()
    {
        var cfg = new AppConfig
        {
            Accounts =
            [
                new Account { Id = "user_01OLD", Token = SessionToken("user_01OLD"), Email = "old@example.com" },
                new Account { Id = "user_01NEW", Token = SessionToken("user_01NEW"), Email = "new@example.com" },
            ],
            ActiveAccountId = "user_01OLD",
        };
        var snap = FullSnapshot("user_01NEW", "new@example.com");
        Assert.True(CursorAuth.SyncSnapshotToConfig(cfg, snap));
        Assert.Equal("", cfg.Accounts[0].AuthSnapshot);
        Assert.NotEqual("", cfg.Accounts[1].AuthSnapshot);
        Assert.True(CursorAuth.SnapshotsEqual(snap, CursorAuth.DecodeSnapshot(cfg.Accounts[1].AuthSnapshot)));
        Assert.False(CursorAuth.SyncSnapshotToConfig(cfg, snap));
        var unknown = FullSnapshot("user_999", "unknown@example.com");
        Assert.False(CursorAuth.SyncSnapshotToConfig(cfg, unknown));
        Assert.Equal("", cfg.Accounts[0].AuthSnapshot);
    }

    [Fact]
    public void SwitchServiceUsesStoredFreshSnapshotWithoutExchange()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctt_switch_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = Path.Combine(dir, "state.vscdb");
            var old = FullSnapshot("user_OLD", "old@example.com");
            var targetSnap = FullSnapshot("user_TARGET", "target@example.com");
            SeedDb(db, old);
            var install = new CursorInstall("TestCursor Nightly", db, null);
            var target = new Account
            {
                Id = "user_TARGET",
                Token = WebToken("user_TARGET"),
                WebToken = WebToken("user_TARGET"),
                Email = "target@example.com",
                AuthSnapshot = CursorAuth.EncodeSnapshot(targetSnap),
            };
            var cfg = new AppConfig
            {
                Accounts =
                [
                    new Account { Id = "user_OLD", Token = SessionToken("user_OLD"), Email = "old@example.com" },
                    target,
                ],
                ActiveAccountId = "user_OLD",
            };
            var persisted = false;
            var outcome = CursorSwitchService.SwitchAsync(
                target,
                cfg,
                closeIfRunning: true,
                relaunch: false,
                installs: [install],
                persist: c =>
                {
                    persisted = true;
                    Assert.True(CursorAuth.SnapshotsEqual(targetSnap, CursorAuth.DecodeSnapshot(c.Accounts[1].AuthSnapshot)));
                },
                exchange: (_, _, _, _) => throw new Exception("fresh snapshot should not exchange")).GetAwaiter().GetResult();
            Assert.True(outcome.Ok, outcome.Message);
            Assert.True(persisted);
            Assert.True(CursorAuth.SnapshotsEqual(targetSnap, CursorAuth.CaptureSnapshot(db)));
            Assert.True(CursorAuth.SnapshotsEqual(old, CursorAuth.DecodeSnapshot(outcome.PreviousSnapshot)));
            Assert.True(CursorAuth.SnapshotsEqual(old, CursorAuth.DecodeSnapshot(cfg.Accounts[0].AuthSnapshot)));
            Assert.Equal("user_TARGET", cfg.Accounts[1].Id);
            Assert.Equal(SessionToken("user_TARGET"), Token.ExtractJwt(cfg.Accounts[1].Token));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void SwitchServiceExchangesWhenSnapshotExpired()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctt_switch_ex_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = Path.Combine(dir, "state.vscdb");
            SeedDb(db, FullSnapshot("user_OLD", "old@example.com"));
            var install = new CursorInstall("TestCursor Nightly", db, null);
            var expiredJwt = Jwt(new Dictionary<string, object>
            {
                ["sub"] = "auth0|user_TARGET",
                ["type"] = "session",
                ["exp"] = 1,
            });
            var expired = new Dictionary<string, string>(FullSnapshot("user_TARGET", "target@example.com"))
            {
                ["cursorAuth/accessToken"] = expiredJwt,
            };
            var web = WebToken("user_TARGET");
            var target = new Account
            {
                Id = "user_TARGET",
                Token = web,
                WebToken = web,
                Email = "target@example.com",
                AuthSnapshot = CursorAuth.EncodeSnapshot(expired),
            };
            var cfg = new AppConfig
            {
                Accounts = [target],
                ActiveAccountId = "user_TARGET",
            };
            var freshJwt = SessionToken("user_TARGET");
            var exchanged = 0;
            var outcome = CursorSwitchService.SwitchAsync(
                target,
                cfg,
                closeIfRunning: true,
                relaunch: false,
                installs: [install],
                exchange: (token, email, _, _) =>
                {
                    exchanged++;
                    Assert.Equal(web, token);
                    Assert.Equal("target@example.com", email);
                    return Task.FromResult(new CursorIdeSession(freshJwt, "session_rt_x", "auth0|user_TARGET", "user_TARGET", "target@example.com"));
                }).GetAwaiter().GetResult();
            Assert.True(outcome.Ok, outcome.Message);
            Assert.Equal(1, exchanged);
            var saved = CursorAuth.CaptureSnapshot(db);
            Assert.Equal(freshJwt, saved["cursorAuth/accessToken"]);
            Assert.Equal("session_rt_x", saved["cursorAuth/refreshToken"]);
            Assert.Equal(web, cfg.Accounts[0].WebToken);
            Assert.Equal(freshJwt, Token.ExtractJwt(cfg.Accounts[0].Token));
            Assert.True(CursorAuth.IsSnapshotFresh(CursorAuth.DecodeSnapshot(cfg.Accounts[0].AuthSnapshot), db));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void SwitchServiceRejectsMismatchedExchangeAndKeepsDb()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctt_switch_bad_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = Path.Combine(dir, "state.vscdb");
            var old = FullSnapshot("user_OLD", "old@example.com");
            SeedDb(db, old);
            var install = new CursorInstall("TestCursor Nightly", db, null);
            var web = WebToken("user_TARGET");
            var target = new Account { Id = "user_TARGET", Token = web, Email = "target@example.com" };
            var cfg = new AppConfig { Accounts = [target], ActiveAccountId = "user_TARGET" };
            var persisted = false;
            var outcome = CursorSwitchService.SwitchAsync(
                target,
                cfg,
                closeIfRunning: true,
                relaunch: false,
                installs: [install],
                persist: _ => persisted = true,
                exchange: (_, _, _, _) => Task.FromResult(
                    new CursorIdeSession(SessionToken("user_OTHER"), "rt", "auth0|user_OTHER", "user_OTHER", "other@example.com"))).GetAwaiter().GetResult();
            Assert.False(outcome.Ok);
            Assert.Contains("不一致", outcome.Message);
            Assert.False(persisted);
            Assert.True(CursorAuth.SnapshotsEqual(old, CursorAuth.CaptureSnapshot(db)));
            Assert.Equal("", cfg.Accounts[0].AuthSnapshot);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void SafeStorageEncryptDecryptRoundTripsAndRejectsTampering()
    {
        var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        Assert.True(CursorSafeStorage.TryEncryptWithKey(key, "jwt-value", out var stored));
        Assert.StartsWith(CursorSafeStorage.ValuePrefix, stored);
        Assert.True(CursorSafeStorage.TryDecryptWithKey(key, stored, out var plain));
        Assert.Equal("jwt-value", plain);
        var tampered = stored[..^2] + (stored[^2] == 'A' ? "BB" : "AA");
        Assert.False(CursorSafeStorage.TryDecryptWithKey(key, tampered, out _));
        var wrongKey = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        Assert.False(CursorSafeStorage.TryDecryptWithKey(wrongKey, stored, out _));
    }

    [Fact]
    public void ConfigPersistsAuthSnapshotEncryptedAndExcludesItFromCloudSync()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctt_cfg_snap_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var cfg = new AppConfig
            {
                Accounts =
                [
                    new Account
                    {
                        Id = "user_01CFG",
                        Token = SessionToken("user_01CFG"),
                        Email = "cfg@example.com",
                        AuthSnapshot = CursorAuth.EncodeSnapshot(FullSnapshot("user_01CFG", "cfg@example.com")),
                    },
                ],
                ActiveAccountId = "user_01CFG",
            };
            ConfigStore.Save(cfg, dir);
            var raw = File.ReadAllText(Path.Combine(dir, "config.json"));
            Assert.Contains("auth_snapshot", raw);
            if (OperatingSystem.IsWindows())
            {
                Assert.DoesNotContain(SessionToken("user_01CFG"), raw);
                Assert.Contains(TokenProtector.Prefix, raw);
            }
            var loaded = ConfigStore.Load(dir);
            Assert.Equal(cfg.Accounts[0].AuthSnapshot, loaded.Accounts[0].AuthSnapshot);
            var cloud = AccountSync.SnapshotFromConfig(cfg);
            var cloudJson = JsonSerializer.Serialize(cloud);
            Assert.DoesNotContain("auth_snapshot", cloudJson);
            Assert.DoesNotContain("dpopKey", cloudJson);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ApplyRefusesWhenStillRunningAndWritesWhenClosed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctt_auth2_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = Path.Combine(dir, "state.vscdb");
            SeedDb(db, new Dictionary<string, string> { ["cursorAuth/accessToken"] = "old" });
            var install = new CursorInstall("Cursor", db, null);
            var jwt = SessionToken();
            var stillRunning = CursorAuth.Apply(
                jwt,
                closeIfRunning: true,
                relaunch: true,
                installs: [install],
                isRunning: _ => true,
                requestClose: _ => true,
                waitGone: _ => false,
                launch: _ => throw new Exception("must not launch"),
                write: (_, _, _) => throw new Exception("must not write"));
            Assert.False(stillRunning.Ok);
            Assert.Contains("没有退出", stillRunning.Message);
            Assert.Equal("old", CursorAuth.ReadValues(db)["cursorAuth/accessToken"]);

            var ok = CursorAuth.Apply(
                jwt,
                email: "a@b.c",
                membershipType: "Pro",
                displayName: "A",
                closeIfRunning: true,
                relaunch: true,
                installs: [install],
                isRunning: _ => false,
                requestClose: _ => throw new Exception("must not close"),
                waitGone: _ => true,
                launch: _ => true);
            Assert.True(ok.Ok, ok.Message);
            Assert.True(ok.Relaunched);
            Assert.Equal(jwt, CursorAuth.ReadValues(db)["cursorAuth/accessToken"]);
            Assert.Contains("已重新打开", ok.Message);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void SafeStorageReadsLocalStateDpapiKeyAndSessionImporterDecryptsToken()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "ctt_safe_" + Guid.NewGuid().ToString("N"));
        var dbDir = Path.Combine(root, "Cursor", "User", "globalStorage");
        Directory.CreateDirectory(dbDir);
        try
        {
            var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            var wrapped = System.Security.Cryptography.ProtectedData.Protect(
                key, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
            var dpapiBlob = Encoding.ASCII.GetBytes("DPAPI").Concat(wrapped).ToArray();
            File.WriteAllText(Path.Combine(root, "Cursor", "Local State"),
                "{\"os_crypt\":{\"encrypted_key\":\"" + Convert.ToBase64String(dpapiBlob) + "\"}}");
            Assert.True(CursorSafeStorage.TryEncryptWithKey(key, SessionToken("user_SAFE"), out var encrypted));
            var db = Path.Combine(dbDir, "state.vscdb");
            SeedDb(db, new Dictionary<string, string> { ["cursorAuth/accessToken"] = encrypted });
            Assert.Equal(SessionToken("user_SAFE"), SessionImporter.ReadCursorAccessToken(db));
            Assert.True(CursorSafeStorage.TryPlaintext(encrypted, db, out var plain));
            Assert.Equal(SessionToken("user_SAFE"), plain);
            // 换一个没有 Local State 的状态库路径时不能偷偷借用其他安装的密钥。
            Assert.False(CursorSafeStorage.TryPlaintext(encrypted, Path.Combine(root, "Other", "User", "globalStorage", "state.vscdb"), out _));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task SessionExchangeFollowsCsrfCallbackPollAndBuildsSnapshot()
    {
        var handler = new FakeExchangeHandler();
        using var http = new HttpClient(handler);
        var web = WebToken("user_EX");
        var session = await CursorSessionExchange.ExchangeAsync(web, "ex@example.com", http, maxAttempts: 0, retryIntervalSeconds: 0.05);
        Assert.Equal(SessionToken("user_EX"), session.AccessToken);
        Assert.Equal("session_rt_unit", session.RefreshToken);
        Assert.Equal("auth0|user_EX", session.AuthId);
        Assert.Equal("user_EX", session.AccountId);
        Assert.Equal("ex@example.com", session.Email);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Contains("GET https://cursor.com/api/csrf-token", handler.Requests[0]);
        Assert.Contains("POST https://cursor.com/api/auth/loginDeepCallbackControl", handler.Requests[1]);
        Assert.Contains("GET https://api2.cursor.sh/auth/poll?uuid=", handler.Requests[2]);
        Assert.Contains("WorkosCursorSessionToken=", handler.LastCsrfCookie);

        var account = new Account { Id = "user_EX", Label = "EX", Email = "ex@example.com", MembershipType = "Pro" };
        var snapshot = CursorSessionExchange.BuildSnapshot(session, account,
            stateDbPath: Path.Combine(Path.GetTempPath(), "ctt_no_local_state", "User", "globalStorage", "state.vscdb"));
        Assert.Equal(SessionToken("user_EX"), snapshot["cursorAuth/accessToken"]);
        Assert.Equal("session_rt_unit", snapshot["cursorAuth/refreshToken"]);
        Assert.Equal("auth0|user_EX", snapshot["cursorAuth/userId"]);
        Assert.Equal("auth0|user_EX", snapshot["glass.lastSignedInAuthId"]);
        Assert.Equal("ex@example.com", snapshot["cursorAuth/cachedEmail"]);
        Assert.Equal("pro", snapshot["cursorAuth/stripeMembershipType"]);
        Assert.Contains("EX", snapshot["cursorAuth/cachedScopedProfile"]);
    }

    sealed class FakeExchangeHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public string LastCsrfCookie { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add($"{request.Method} {request.RequestUri}");
            if (request.RequestUri!.AbsoluteUri.EndsWith("/api/csrf-token", StringComparison.Ordinal))
            {
                LastCsrfCookie = request.Headers.TryGetValues("Cookie", out var cookies) ? string.Join(";", cookies) : "";
                return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"token\":\"csrf_unit\"}", Encoding.UTF8, "application/json"),
                };
            }
            if (request.RequestUri.AbsoluteUri.Contains("loginDeepCallbackControl", StringComparison.Ordinal))
            {
                var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
                Assert.Contains("\"uuid\"", body);
                Assert.Contains("\"challenge\"", body);
                Assert.Equal("csrf_unit", request.Headers.GetValues("x-csrf-token").Single());
                return new HttpResponseMessage(System.Net.HttpStatusCode.NoContent);
            }
            if (request.RequestUri.AbsoluteUri.StartsWith("https://api2.cursor.sh/auth/poll", StringComparison.Ordinal))
            {
                var payload = JsonSerializer.Serialize(new Dictionary<string, string>
                {
                    ["accessToken"] = SessionToken("user_EX"),
                    ["refreshToken"] = "user_EX::session_rt_unit",
                    ["authId"] = "auth0|user_EX",
                });
                return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                };
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public void FindInstallsUsesInjectedRoots()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctt_auth3_" + Guid.NewGuid().ToString("N"));
        var dbDir = Path.Combine(dir, "Cursor", "User", "globalStorage");
        Directory.CreateDirectory(dbDir);
        var db = Path.Combine(dbDir, "state.vscdb");
        File.WriteAllText(db, "x");
        try
        {
            var found = CursorAuth.FindInstalls(appData: dir, localAppData: dir).ToList();
            Assert.Single(found);
            Assert.Equal("Cursor", found[0].Name);
            Assert.Equal(db, found[0].StateDb);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static void SeedDb(string path, Dictionary<string, string> items, (string key, string value)? kv = null)
    {
        using var conn = new SqliteConnection($"Data Source={path}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE ItemTable (key TEXT UNIQUE ON CONFLICT REPLACE, value BLOB);
            CREATE TABLE cursorDiskKV (key TEXT, value BLOB);
            """;
        cmd.ExecuteNonQuery();
        foreach (var (k, v) in items)
        {
            cmd.CommandText = "INSERT INTO ItemTable(key, value) VALUES ($k, $v)";
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$k", k);
            cmd.Parameters.AddWithValue("$v", v);
            cmd.ExecuteNonQuery();
        }
        if (kv is { } row)
        {
            cmd.CommandText = "INSERT INTO cursorDiskKV(key, value) VALUES ($k, $v)";
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$k", row.key);
            cmd.Parameters.AddWithValue("$v", row.value);
            cmd.ExecuteNonQuery();
        }
    }

    static Dictionary<string, string> ReadAll(string path)
    {
        var found = new Dictionary<string, string>();
        using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT key, value FROM ItemTable";
        using var r = cmd.ExecuteReader();
        while (r.Read()) found[r.GetString(0)] = r.GetValue(1)?.ToString() ?? "";
        return found;
    }

    static string ReadKv(string path, string key)
    {
        using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM cursorDiskKV WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar()?.ToString() ?? "";
    }
}
