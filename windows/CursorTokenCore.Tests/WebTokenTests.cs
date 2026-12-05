using System.Text.Json;
using CursorTokenCore;
using Xunit;

namespace CursorTokenCore.Tests;

public class WebTokenTests
{
    static string Jwt(string sub, string type)
    {
        static string B64(object obj) => Convert
            .ToBase64String(JsonSerializer.SerializeToUtf8Bytes(obj))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{B64(new { alg = "none", typ = "JWT" })}.{B64(new { sub, type })}.sig";
    }

    static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cursortoken-web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>网页会话与「Token 失效」标记要能落盘再读回来，刷新成功要能清掉。</summary>
    [Fact]
    public void WebTokenAndAuthFailedRoundTrip()
    {
        var dir = TempDir();
        try
        {
            var session = Jwt("auth0|user_01WEBX", "session");
            var web = Jwt("auth0|user_01WEBX", "web");
            var cfg = new AppConfig();
            var (acc, created) = cfg.UpsertAccount(session, webToken: web, activate: true);
            Assert.True(created);
            Assert.Equal(web, acc.WebToken);
            ConfigStore.Save(cfg, dir);

            var loaded = ConfigStore.Load(dir);
            var saved = Assert.Single(loaded.Accounts);
            Assert.Equal(web, saved.WebToken);
            Assert.False(saved.AuthFailed);

            saved.LastRemaining = 100;
            loaded.ApplySnapshot(saved.Id, error: "Token 已过期或无效", authFailed: true);
            ConfigStore.Save(loaded, dir);

            var reloaded = ConfigStore.Load(dir);
            var dead = Assert.Single(reloaded.Accounts);
            Assert.True(dead.AuthFailed);
            Assert.Null(dead.LastRemaining);          // 失效时不能留上次的百分比
            Assert.Equal(web, dead.WebToken);         // 失效不影响网页会话

            reloaded.ApplySnapshot(dead.Id, remaining: 88, error: "", authFailed: false);
            Assert.False(reloaded.Accounts[0].AuthFailed);
            Assert.Equal(88d, reloaded.Accounts[0].LastRemaining!.Value, 3);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
