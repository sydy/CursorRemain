using System.Text.Json;
using CursorTokenCore;
using Xunit;

namespace CursorTokenCore.Tests;

/// <summary>Doubao fixtures shared with the macOS tests and the Rust core.</summary>
public class DoubaoFixtureTests
{
    static string FixturePath(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 12 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "fixtures", name);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        for (var i = 0; i < 12 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "fixtures", name);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException(name);
    }

    static JsonElement Load(string name) =>
        JsonDocument.Parse(File.ReadAllText(FixturePath(name))).RootElement.Clone();

    static double Num(JsonElement el, string key) =>
        el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    static string Text(JsonElement el, string key) =>
        el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static bool Flag(JsonElement el, string key) =>
        el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

    static UsageWindow WindowFromRust(JsonElement raw) => new()
    {
        Key = Text(raw, "key"),
        Label = Text(raw, "label"),
        UsedPercent = Num(raw, "used_percent"),
        LessThanOnePercent = Flag(raw, "less_than_one_percent"),
        Exhausted = Flag(raw, "exhausted"),
        Unlimited = Flag(raw, "unlimited"),
        UsedAmount = raw.TryGetProperty("used_amount", out var ua) && ua.ValueKind == JsonValueKind.String ? ua.GetString() : null,
        TotalAmount = raw.TryGetProperty("total_amount", out var ta) && ta.ValueKind == JsonValueKind.String ? ta.GetString() : null,
        ResetAt = raw.TryGetProperty("reset_at", out var ra) && ra.ValueKind == JsonValueKind.String ? ra.GetString() : null,
        Count = raw.TryGetProperty("count", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : null,
    };

    [Fact]
    public void QuotaCases()
    {
        foreach (var cse in Load("doubao_quota_cases.json").EnumerateArray())
        {
            var name = Text(cse, "name");
            var payload = JsonBag.Parse(cse.GetProperty("payload").GetRawText());
            var result = UsageParser.ParseDoubaoQuota(payload, DateTimeOffset.Parse("2025-11-20T00:00:00Z"));
            var expected = cse.GetProperty("expected");
            if (expected.TryGetProperty("error_contains", out var err))
            {
                Assert.True((result.Error ?? "").Contains(err.GetString() ?? "", StringComparison.Ordinal), name);
                Assert.Equal(Flag(expected, "auth_error"), result.AuthError);
                Assert.Null(result.Snapshot);
                continue;
            }
            var snap = result.Snapshot ?? throw new InvalidOperationException(name);
            Assert.Equal(Num(expected, "used_percent"), snap.UsedPercent, 4);
            Assert.Equal(Num(expected, "remaining_percent"), snap.RemainingPercent, 4);
            Assert.Equal(Text(expected, "membership_type"), snap.MembershipType);
            Assert.Equal("percent", snap.BillingMode);
            var wanted = expected.GetProperty("windows").EnumerateArray().ToList();
            Assert.Equal(wanted.Count, snap.Windows.Count);
            for (var i = 0; i < wanted.Count; i++)
            {
                var window = snap.Windows[i];
                var want = wanted[i];
                Assert.Equal(Text(want, "key"), window.Key);
                Assert.Equal(Text(want, "label"), window.Label);
                Assert.Equal(Num(want, "used_percent"), window.UsedPercent, 4);
                Assert.Equal(Flag(want, "less_than_one_percent"), window.LessThanOnePercent);
                Assert.Equal(Flag(want, "exhausted"), window.Exhausted);
                Assert.Equal(Flag(want, "unlimited"), window.Unlimited);
                Assert.Equal(want.TryGetProperty("reset_at", out var ra) && ra.ValueKind == JsonValueKind.String ? ra.GetString() : null, window.ResetAt);
                if (want.TryGetProperty("count", out var c) && c.ValueKind == JsonValueKind.Number)
                    Assert.Equal(c.GetInt32(), window.Count);
            }
        }
    }

    [Fact]
    public void FormatCases()
    {
        var root = Load("doubao_format_cases.json");
        foreach (var row in root.GetProperty("window_text").EnumerateArray())
            Assert.Equal(Text(row, "output"), UsageParser.DoubaoWindowText(WindowFromRust(row.GetProperty("window"))));
        foreach (var row in root.GetProperty("reset_text").EnumerateArray())
        {
            var now = DateTimeOffset.Parse(Text(row, "now"));
            Assert.Equal(Text(row, "output"), UsageParser.DoubaoResetText(WindowFromRust(row.GetProperty("window")), now));
        }
        foreach (var row in root.GetProperty("cookie_normalize").EnumerateArray())
            Assert.Equal(Text(row, "output"), DoubaoCredentials.Normalize(Text(row, "input")));
        foreach (var row in root.GetProperty("provider").EnumerateArray())
            Assert.Equal(Text(row, "output"), AccountProvider.Sanitize(Text(row, "input")));
        foreach (var row in root.GetProperty("identity").EnumerateArray())
        {
            var cookie = Text(row, "cookie");
            var id = DoubaoCredentials.AccountId(JsonBag.Parse(row.GetProperty("payload").GetRawText()), cookie);
            Assert.Equal(Text(row, "account_id"), id);
        }
    }

    [Fact]
    public void AccountAvatarCases()
    {
        foreach (var cse in Load("doubao_account_avatar_cases.json").EnumerateArray())
        {
            Assert.Equal(Text(cse, "expected"), UsageParser.DoubaoAccountAvatar(Text(cse, "html")));
        }
    }

    [Fact]
    public void AccountNameCases()
    {
        foreach (var cse in Load("doubao_account_name_cases.json").EnumerateArray())
        {
            Assert.Equal(Text(cse, "expected"), UsageParser.DoubaoAccountName(Text(cse, "html")));
        }
    }

    [Fact]
    public void AccountUserIdCases()
    {
        foreach (var cse in Load("doubao_account_user_id_cases.json").EnumerateArray())
        {
            Assert.Equal(Text(cse, "expected"), UsageParser.DoubaoAccountUserId(Text(cse, "html")));
        }
        Assert.Equal("doubao_4ad45098c25b0752", DoubaoCredentials.AccountIdFromUserId("4088413765786299"));
    }

    [Fact]
    public void UpsertDoubaoAccountMigratesLegacyIdToCanonicalId()
    {
        var cfg = new AppConfig();
        const string legacy = "doubao_7761cd21c2e98bdc";
        const string canonical = "doubao_4ad45098c25b0752";
        var (first, created) = cfg.UpsertDoubaoAccount("sessionid=old; uid_tt=111", existingId: legacy, activate: true);
        Assert.True(created);
        Assert.Equal(legacy, first.Id);
        var (migrated, createdAgain) = cfg.UpsertDoubaoAccount(
            "sessionid=new; uid_tt=222",
            existingId: legacy,
            canonicalId: canonical,
            activate: true);
        Assert.False(createdAgain);
        Assert.Equal(canonical, migrated.Id);
        Assert.Equal("sessionid=new; uid_tt=222", migrated.Token);
        Assert.Single(cfg.DoubaoAccounts);
        Assert.Equal(canonical, cfg.DoubaoAccounts[0].Id);
        Assert.Equal(canonical, cfg.ActiveDoubaoAccountId);
    }

    [Fact]
    public void RemoveAccountRequiresMatchingProvider()
    {
        var cfg = new AppConfig();
        cfg.Accounts.Add(new Account { Id = "user_test_keep", Provider = AccountProvider.Cursor, Token = "tok" });
        var (doubao, _) = cfg.UpsertDoubaoAccount("sessionid=abc; uid_tt=87654321");
        // 用 Cursor 身份去删豆包账号必须失败，且不能误删 Cursor 账号。
        Assert.False(cfg.RemoveAccount(doubao.Id, AccountProvider.Cursor));
        Assert.Single(cfg.CursorAccounts);
        Assert.Single(cfg.DoubaoAccounts);
        // 反过来用豆包身份删 Cursor 账号也必须失败。
        Assert.False(cfg.RemoveAccount("user_test_keep", AccountProvider.Doubao));
        Assert.Single(cfg.CursorAccounts);
        Assert.True(cfg.RemoveAccount(doubao.Id, AccountProvider.Doubao));
        Assert.Single(cfg.CursorAccounts);
    }

    [Fact]
    public void LooksLoggedInRequiresScanSession()
    {
        // 页面刚加载只有访客 Cookie，不能当成登录成功。
        Assert.False(DoubaoCredentials.LooksLoggedIn("uid_tt=87654321; odin_tt=abc"));
        Assert.True(DoubaoCredentials.LooksLoggedIn("sessionid=abc123; uid_tt=87654321"));
    }

    [Fact]
    public void DoubaoAccountsStayLocalAndOffCursorPaths()
    {
        var cfg = new AppConfig();
        var snap = UsageParser.ParseDoubaoQuota(
            JsonBag.Parse("{\"code\":0,\"data\":{\"member_info\":{\"user_id\":\"12345678\",\"membership_type\":\"高级\"},\"window_limit_section\":{\"usage_exhausted\":false,\"window_limit_groups\":[{\"window_limits\":[{\"window_type\":4,\"used_percent\":65}]}]}}}"),
            DateTimeOffset.Parse("2025-11-20T00:00:00Z"));
        var (acc, _) = cfg.UpsertDoubaoAccount("sessionid=abc; uid_tt=87654321", membershipType: snap.Snapshot!.MembershipType, remaining: snap.Snapshot.RemainingPercent);
        Assert.True(acc.IsDoubao);
        Assert.Single(cfg.DoubaoAccounts);
        Assert.Empty(cfg.CursorAccounts);
        Assert.Null(cfg.ActiveAccount);
        Assert.Equal(acc.Id, cfg.ActiveDoubaoAccount?.Id);
        Assert.StartsWith("doubao_", acc.Id, StringComparison.Ordinal);

        var snapCfg = AccountSync.SnapshotFromConfig(cfg);
        Assert.Empty(snapCfg.Accounts);
        Assert.Equal(acc.Id, cfg.ActiveDoubaoAccountId);

        cfg.RemoveAccount(acc.Id);
        Assert.Empty(cfg.DoubaoAccounts);
        Assert.False(cfg.DeletedAccounts.Any(d => d.Id == acc.Id));
    }

    [Fact]
    public void DoubaoQuotaDetailsSurviveSnapshotRoundTrip()
    {
        var cfg = new AppConfig();
        var (acc, _) = cfg.UpsertDoubaoAccount("sessionid=abc; uid_tt=87654321", membershipType: "高级", remaining: 90);
        acc.AvailablePoints = 6119;
        acc.UsageUpdatedAt = "2026-12-28T08:00:00.000Z";
        acc.QuotaDetails = DoubaoQuotaDetail.FromJson(JsonBag.Parse(
            "[{\"category\":3,\"group\":\"活动赠送额度\",\"name\":\"活动赠送\",\"total\":1000,\"used\":100,\"remaining\":900,\"used_percent\":10,\"end_time\":1795347718376,\"time_type\":2}]").RawElement);
        Assert.Single(acc.QuotaDetails);

        var snap = AccountSync.SnapshotFromConfig(cfg);
        Assert.Single(snap.DoubaoAccounts![0].QuotaDetails);
        var canonical = AccountSync.CanonicalJson(snap);
        Assert.Contains("\"quota_details\":[", canonical);
        var parsed = AccountSync.ParseSnapshot(JsonBag.Parse(canonical).RawElement);
        var row = Assert.Single(parsed.DoubaoAccounts!);
        var detail = Assert.Single(row.QuotaDetails);
        Assert.Equal("活动赠送额度", detail.Group);
        Assert.Equal("活动赠送", detail.Name);
        Assert.Equal(900, detail.Remaining);
        Assert.Equal(1795347718376, detail.EndTime);
        Assert.Equal(2, detail.TimeType);
    }

    [Fact]
    public void UsageTimelineCases()
    {
        foreach (var cse in Load("doubao_usage_cases.json").EnumerateArray())
        {
            var name = Text(cse, "name");
            var category = (int)Num(cse, "category");
            var parsed = RustCore.Call("parse_doubao_usage_timeline", new
            {
                payload = cse.GetProperty("payload").Clone(),
                category,
            });
            if (name == "chat_and_image_entries")
            {
                Assert.True(Flag(parsed, "ok"), name);
                Assert.True(Flag(parsed, "has_more"), name);
                Assert.Equal("v4.next-page", Text(parsed, "next_cursor"));
                var entries = parsed.GetProperty("entries").EnumerateArray().ToList();
                Assert.Equal(2, entries.Count);
                var chat = entries[0];
                Assert.Equal("D1#chat-1", Text(chat, "id"));
                Assert.Equal("chat", Text(chat, "kind"));
                Assert.Equal("帮我把 这段文字 润色一下", Text(chat, "title"));
                Assert.Equal("豆包订阅", Text(chat, "source_name"));
                Assert.Equal("task_order_free", Text(chat, "source_code"));
                Assert.Equal("免费", Text(chat, "cost_text"));
                var image = entries[1];
                Assert.Equal("image", Text(image, "kind"));
                Assert.Equal("Seedream 5.5", Text(image, "model"));
                Assert.Equal(7, (int)Num(image, "category"));
                Assert.Equal("活动赠送", Text(image, "source_name"));
                Assert.Equal("28.07", Text(image, "cost_text"));
            }
            else if (name == "login_expired")
            {
                Assert.False(Flag(parsed, "ok"), name);
                Assert.True(Flag(parsed, "auth_error"), name);
            }
            else if (name == "empty_entries")
            {
                Assert.True(Flag(parsed, "ok"), name);
                Assert.Empty(parsed.GetProperty("entries").EnumerateArray());
            }
            else
            {
                Assert.False(Flag(parsed, "ok"), name);
            }
        }
    }

    [Fact]
    public void UsageDetailsSupportsSyncEnvelopeAndMerge()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cremain-doubao-usage-" + Guid.NewGuid().ToString("N"));
        var dir2 = Path.Combine(Path.GetTempPath(), "cremain-doubao-usage-b-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cfg = new AppConfig();
            var (acc, _) = cfg.UpsertDoubaoAccount("sessionid=abc123; uid_tt=87654321", membershipType: "高级", remaining: 80);
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var incoming = new List<DoubaoUsageRecord>
            {
                new() { Id = "img-1", TimestampMs = now - 60_000, Model = "Seedream 5.5", Title = "生成一张蓝色图标",
                    Kind = "image", SourceCode = "activity", SourceName = "活动赠送", CostText = "28.07", Category = 7 },
                new() { Id = "chat-1", TimestampMs = now - 120_000, Model = "DeepSeek V4.1 Flash", Title = "润色文字",
                    Kind = "chat", SourceCode = "task_order_free", SourceName = "豆包订阅", CostText = "0.5",
                    OriginalCostText = "12.95", DiscountText = "小额免费", Category = 3 },
            };
            Assert.True(DoubaoUsageStore.MergeIntoFile(incoming, acc.Id, dir, now));
            Assert.Equal(2, DoubaoUsageStore.Load(acc.Id, dir).Count);
            // 重复合并不改变文件与返回值。
            Assert.False(DoubaoUsageStore.MergeIntoFile(incoming, acc.Id, dir, now));

            var snap = AccountSync.SnapshotFromConfig(cfg, dir);
            Assert.Empty(snap.Accounts);
            Assert.NotNull(snap.DoubaoUsage);
            Assert.Single(snap.DoubaoUsage!);
            Assert.Equal(2, snap.DoubaoUsage![0].Records.Count);
            Assert.Equal(2, AccountSync.UsageRecordCount(snap));
            Assert.Contains("doubao_usage", AccountSync.CanonicalJson(snap), StringComparison.Ordinal);
            Assert.False(string.IsNullOrEmpty(AccountSync.SnapshotIdentity(snap)));

            var envelope = AccountSync.EncryptEnvelope(snap, "a-very-long-sync-passphrase-123");
            Assert.Equal(AccountSync.FormatV2, envelope["format"]);
            using var envDoc = JsonDocument.Parse(JsonSerializer.Serialize(envelope));
            var remote = AccountSync.DecryptEnvelope(envDoc.RootElement, "a-very-long-sync-passphrase-123");
            Assert.Single(remote.DoubaoUsage!);
            Assert.Equal("Seedream 5.5", remote.DoubaoUsage![0].Records.Single(r => r.Id == "img-1").Model);
            Assert.Equal("image", remote.DoubaoUsage![0].Records.Single(r => r.Id == "img-1").Kind);

            var merged = AccountSync.MergeSnapshots(snap, remote);
            Assert.Single(merged.DoubaoUsage!);
            Assert.Equal(2, merged.DoubaoUsage![0].Records.Count);

            var cfg2 = new AppConfig();
            var (_, _) = cfg2.UpsertDoubaoAccount("sessionid=abc123; uid_tt=87654321", membershipType: "高级", remaining: 80);
            Assert.True(AccountSync.ApplySnapshotToConfig(cfg2, remote, dir2));
            Assert.Equal(2, DoubaoUsageStore.Load(acc.Id, dir2).Count);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            try { if (Directory.Exists(dir2)) Directory.Delete(dir2, true); } catch { }
        }
    }

    [Fact]
    public void UsageDetailsTrimDropsOldestAndKeepsNewest()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var records = Enumerable.Range(0, 30).Select(i => new DoubaoUsageRecord
        {
            Id = $"r{i}",
            TimestampMs = now - i * 60_000,
            Model = "Seedream 5.5",
            Title = "生成图片 " + i,
            Kind = "image",
            SourceName = "活动赠送",
            CostText = "28.07",
            Category = 7,
        }).ToList();
        var snap = new SyncSnapshot { DoubaoUsage = [new SyncDoubaoUsage { AccountId = "doubao_test", Label = "测试", Records = records }] };
        var trimmed = AccountSync.TrimSnapshotForUpload(snap, budget: 3000);
        Assert.NotNull(trimmed.DoubaoUsage);
        var kept = trimmed.DoubaoUsage!.Sum(r => r.Records.Count);
        Assert.InRange(kept, 1, 29);
        Assert.Contains(trimmed.DoubaoUsage![0].Records, r => r.Id == "r0");
        Assert.DoesNotContain(trimmed.DoubaoUsage![0].Records, r => r.Id == "r29");
    }
}
