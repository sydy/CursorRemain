using CursorTokenCore;
using Xunit;

namespace CursorTokenCore.Tests;

public class DoubaoCheckinPolicyTests
{
    static readonly TimeSpan Tz = TimeSpan.FromHours(8);

    static AppConfig Enabled(string time = "09:00") => new()
    {
        DoubaoCheckinEnabled = true,
        DoubaoCheckinTime = time,
    };

    [Theory]
    [InlineData("09:00", "09:00")]
    [InlineData("9:05", "09:05")]
    [InlineData(" 23:59 ", "23:59")]
    [InlineData("0:00", "00:00")]
    [InlineData("24:00", "09:00")]
    [InlineData("12:60", "09:00")]
    [InlineData("", "09:00")]
    [InlineData("abc", "09:00")]
    public void Time_normalizes_to_hh_mm(string raw, string expected) =>
        Assert.Equal(expected, AppConfig.NormalizeDoubaoCheckinTime(raw));

    [Fact]
    public void Disabled_is_never_due()
    {
        var cfg = new AppConfig { DoubaoCheckinEnabled = false, DoubaoCheckinTime = "00:00" };
        Assert.False(DoubaoCheckinPolicy.IsDue(cfg, new DateTimeOffset(2026, 12, 30, 23, 0, 0, Tz)));
    }

    [Fact]
    public void Due_at_or_after_scheduled_time_once_per_day()
    {
        var cfg = Enabled("09:00");
        Assert.False(DoubaoCheckinPolicy.IsDue(cfg, new DateTimeOffset(2026, 12, 30, 8, 59, 59, Tz)));
        Assert.True(DoubaoCheckinPolicy.IsDue(cfg, new DateTimeOffset(2026, 12, 30, 9, 0, 0, Tz)));
        Assert.True(DoubaoCheckinPolicy.IsDue(cfg, new DateTimeOffset(2026, 12, 30, 21, 30, 0, Tz)));
    }

    [Theory]
    [InlineData("success")]
    [InlineData("already")]
    [InlineData("")]
    public void Finished_today_does_not_repeat(string result)
    {
        var cfg = Enabled("09:00");
        cfg.DoubaoCheckinLastAttemptDate = "2026-12-30";
        cfg.DoubaoCheckinLastResult = result;
        cfg.DoubaoCheckinLastAt = new DateTimeOffset(2026, 12, 30, 9, 1, 0, Tz).ToString("o");
        Assert.False(DoubaoCheckinPolicy.IsDue(cfg, new DateTimeOffset(2026, 12, 30, 23, 0, 0, Tz)));
    }

    [Fact]
    public void Failed_retries_after_backoff_up_to_three_attempts()
    {
        var cfg = Enabled("09:00");
        cfg.DoubaoCheckinLastAttemptDate = "2026-12-30";
        cfg.DoubaoCheckinLastResult = "failed";
        cfg.DoubaoCheckinAttempts = 1;
        cfg.DoubaoCheckinLastAt = new DateTimeOffset(2026, 12, 30, 9, 0, 0, Tz).ToString("o");
        Assert.False(DoubaoCheckinPolicy.IsDue(cfg, new DateTimeOffset(2026, 12, 30, 9, 14, 59, Tz)));
        Assert.True(DoubaoCheckinPolicy.IsDue(cfg, new DateTimeOffset(2026, 12, 30, 9, 15, 0, Tz)));

        cfg.DoubaoCheckinAttempts = 2;
        cfg.DoubaoCheckinLastAt = new DateTimeOffset(2026, 12, 30, 9, 15, 0, Tz).ToString("o");
        Assert.False(DoubaoCheckinPolicy.IsDue(cfg, new DateTimeOffset(2026, 12, 30, 9, 44, 59, Tz)));
        Assert.True(DoubaoCheckinPolicy.IsDue(cfg, new DateTimeOffset(2026, 12, 30, 9, 45, 0, Tz)));

        cfg.DoubaoCheckinAttempts = 3;
        cfg.DoubaoCheckinLastAt = new DateTimeOffset(2026, 12, 30, 9, 45, 0, Tz).ToString("o");
        Assert.False(DoubaoCheckinPolicy.IsDue(cfg, new DateTimeOffset(2026, 12, 30, 23, 59, 0, Tz)));
    }

    [Fact]
    public void Next_day_starts_new_round()
    {
        var cfg = Enabled("09:00");
        cfg.DoubaoCheckinLastAttemptDate = "2026-12-30";
        cfg.DoubaoCheckinLastResult = "success";
        cfg.DoubaoCheckinLastAt = new DateTimeOffset(2026, 12, 30, 9, 0, 0, Tz).ToString("o");
        Assert.False(DoubaoCheckinPolicy.IsDue(cfg, new DateTimeOffset(2026, 12, 31, 8, 59, 0, Tz)));
        Assert.True(DoubaoCheckinPolicy.IsDue(cfg, new DateTimeOffset(2026, 12, 31, 9, 0, 1, Tz)));
    }

    [Fact]
    public void Status_text_summarizes_result()
    {
        var cfg = new AppConfig();
        Assert.Equal("尚未签到", DoubaoCheckinPolicy.FormatStatus(cfg));

        cfg.DoubaoCheckinLastResult = "success";
        cfg.DoubaoCheckinLastAt = new DateTimeOffset(2026, 12, 30, 9, 5, 0, Tz).ToString("o");
        Assert.Contains("签到成功", DoubaoCheckinPolicy.FormatStatus(cfg));

        cfg.DoubaoCheckinLastResult = "failed";
        cfg.DoubaoCheckinLastMessage = "未找到豆包客户端";
        Assert.Contains("签到失败：未找到豆包客户端", DoubaoCheckinPolicy.FormatStatus(cfg));
    }
}