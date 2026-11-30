using CursorTokenCore;
using Xunit;

namespace CursorTokenCore.Tests;

/// <summary>托盘展示源：手动指定、缺省跟随当前账号、落盘后仍然记住。</summary>
public class TraySourceTests
{
    static string NewDir() => Path.Combine(Path.GetTempPath(), "cursorremain-tray-" + Guid.NewGuid().ToString("N"));

    static AppConfig Seed(string dir)
    {
        var cfg = new AppConfig();
        cfg.Accounts.Add(new Account { Id = "user_A", Token = "tok-a", Label = "年付主账号" });
        cfg.Accounts.Add(new Account { Id = "user_B", Token = "tok-b", Label = "Grok账号" });
        cfg.SetActiveAccount("user_A");
        ConfigStore.Save(cfg, dir);
        return cfg;
    }

    [Fact]
    public void DefaultsToActiveAccountWhenNothingPicked()
    {
        var cfg = Seed(NewDir());
        Assert.Equal("", cfg.TrayAccountId);
        Assert.Equal("user_A", cfg.DisplayAccount?.Id);
    }

    [Fact]
    public void ManuallyPickedAccountWinsOverActive()
    {
        var cfg = Seed(NewDir());
        Assert.True(cfg.SetTrayAccount("user_B"));
        Assert.Equal("user_B", cfg.DisplayAccount?.Id);
        // 切当前账号不该把展示账号带走。
        cfg.SetActiveAccount("user_A");
        Assert.Equal("user_B", cfg.DisplayAccount?.Id);
    }

    [Fact]
    public void PickIsSavedAndReloaded()
    {
        var dir = NewDir();
        try
        {
            var cfg = Seed(dir);
            cfg.SetTrayAccount("user_B");
            ConfigStore.Save(cfg, dir);
            var reloaded = ConfigStore.Load(dir);
            Assert.Equal("user_B", reloaded.TrayAccountId);
            Assert.Equal("user_B", reloaded.DisplayAccount?.Id);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ClearingFallsBackToActive()
    {
        var cfg = Seed(NewDir());
        cfg.SetTrayAccount("user_B");
        Assert.True(cfg.SetTrayAccount(""));
        Assert.Equal("", cfg.TrayAccountId);
        Assert.Equal(cfg.ActiveAccountId, cfg.DisplayAccount?.Id);
        Assert.False(cfg.SetTrayAccount(""));
    }

    [Fact]
    public void UnknownOrDoubaoIdIsRejected()
    {
        var cfg = Seed(NewDir());
        Assert.False(cfg.SetTrayAccount("user_missing"));
        cfg.UpsertDoubaoAccount("sessionid=aaa; uid_tt=111", existingId: "doubao_D1", activate: true);
        Assert.False(cfg.SetTrayAccount("doubao_D1"));
        Assert.Equal("", cfg.TrayAccountId);
    }
}
