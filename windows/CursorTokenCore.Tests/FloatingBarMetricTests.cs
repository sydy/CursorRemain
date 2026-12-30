using CursorTokenCore;
using Xunit;

namespace CursorTokenCore.Tests;

public class FloatingBarMetricTests
{
    [Fact]
    public void Metric_normalizes_to_quota_or_count()
    {
        Assert.Equal("quota", AppConfig.NormalizeFloatingBarMetric(null));
        Assert.Equal("quota", AppConfig.NormalizeFloatingBarMetric(""));
        Assert.Equal("quota", AppConfig.NormalizeFloatingBarMetric("quota"));
        Assert.Equal("quota", AppConfig.NormalizeFloatingBarMetric("unknown"));
        Assert.Equal("count", AppConfig.NormalizeFloatingBarMetric("count"));
        Assert.Equal("count", AppConfig.NormalizeFloatingBarMetric(" COUNT "));
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-8, 20)]
    [InlineData(1, 1)]
    [InlineData(20, 20)]
    [InlineData(999, 999)]
    [InlineData(1200, 999)]
    public void Daily_target_normalizes_to_supported_range(int raw, int expected) =>
        Assert.Equal(expected, AppConfig.NormalizeFloatingBarDailyTarget(raw));

    [Fact]
    public void Today_counts_use_max_of_remote_and_pending_and_survive_lite_adopt()
    {
        CloudUsageCache.Reset();
        try
        {
            CloudUsageCache.SetRemoteTodayCounts("cursor-a", 3, "doubao-a", 29);
            Assert.Equal(3, CloudUsageCache.TodayCursorCount("cursor-a"));
            Assert.Equal(29, CloudUsageCache.TodayDoubaoCount("doubao-a"));
            Assert.Equal(0, CloudUsageCache.TodayCursorCount("cursor-b"));

            var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            var yesterday = new DateTimeOffset(DateTimeOffset.Now.Date.AddHours(-1)).ToUnixTimeMilliseconds();
            var records = Enumerable.Range(1, 31)
                .Select(i => new DoubaoUsageRecord { Id = $"new-{i}", TimestampMs = now, Kind = "chat" })
                .Append(new DoubaoUsageRecord { Id = "old-1", TimestampMs = yesterday, Kind = "chat" })
                .ToList();
            CloudUsageCache.RecordDoubao("doubao-a", "豆包", records);
            Assert.Equal(31, CloudUsageCache.TodayDoubaoCount("doubao-a"));

            // lite 快照不含明细时，不应把已知的今日次数清空。
            CloudUsageCache.Adopt(new SyncSnapshot
            {
                Accounts = [new SyncAccount { Id = "cursor-a" }],
                Usage = [new SyncUsage { AccountId = "cursor-a" }],
                DoubaoUsage = [],
            });
            Assert.Equal(3, CloudUsageCache.TodayCursorCount("cursor-a"));
            Assert.Equal(31, CloudUsageCache.TodayDoubaoCount("doubao-a"));
        }
        finally
        {
            CloudUsageCache.Reset();
        }
    }

    [Fact]
    public void Cursor_recorded_events_dedupe_by_id_and_ignore_yesterday()
    {
        CloudUsageCache.Reset();
        try
        {
            var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            var yesterday = new DateTimeOffset(DateTimeOffset.Now.Date.AddHours(-1)).ToUnixTimeMilliseconds();
            var events = new[]
            {
                new UsageEvent { Id = "e1", TimestampMs = now },
                new UsageEvent { Id = "e1", TimestampMs = now },
                new UsageEvent { Id = "e2", TimestampMs = now },
                new UsageEvent { Id = "e-old", TimestampMs = yesterday },
            };
            CloudUsageCache.RecordEvents("cursor-a", false, events, 1, yesterday);
            Assert.Equal(2, CloudUsageCache.TodayCursorCount("cursor-a"));
        }
        finally
        {
            CloudUsageCache.Reset();
        }
    }
}