using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CursorTokenCore;

public sealed class UsageEvent
{
    public string Id { get; set; } = "";
    public long TimestampMs { get; set; }
    public string Model { get; set; } = "";
    public string Kind { get; set; } = UsageEvents.KindOther;
    public string UserEmail { get; set; } = "";
    public string OwningUser { get; set; } = "";
    public int Tokens { get; set; }
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public int CacheWriteTokens { get; set; }
    public int CacheReadTokens { get; set; }
    public double? ChargedCents { get; set; }
    public double? TotalCents { get; set; }
    public bool IsHeadless { get; set; }
    public bool IsChargeable { get; set; }
    [JsonIgnore]
    public double AllocatedCny { get; set; }
}

public sealed record DailyUsageRow(string Date, long Tokens, double Cents, int Count, double Cny = 0);
public sealed record ModelUsageRow(string Name, long Tokens, double Cents, int Count, int HeadlessCount, double Cny = 0);
public sealed record ChartSlice(string Model, long Tokens, double Cents, int Count);
public sealed record ChartBucket(string Key, string Label, long Tokens, double Cents, int Count, List<ChartSlice> Slices);
public sealed class UsageChartSeries
{
    public bool Hourly { get; init; }
    public string Caption { get; init; } = "";
    public List<string> Models { get; init; } = [];
    public List<ChartBucket> Buckets { get; init; } = [];
}

public sealed class UsageReportFilter
{
    public string Kind { get; set; } = "";
    public string Category { get; set; } = "";
    public string Model { get; set; } = "";
    public bool? Headless { get; set; }
    public string OwningUser { get; set; } = "";
    public string StartDate { get; set; } = "";
    public string EndDate { get; set; } = "";
}

public sealed class UsageReport
{
    public int EventCount { get; init; }
    /// <summary>只计次、没有 token 也没有费用的记录（grok-4.7 基础档、bot 自动化等路由）。
    /// 已经不算进 <see cref="EventCount"/>，这里单独报个数给明细开关用。</summary>
    public int EmptyCount { get; init; }
    public long TotalTokens { get; init; }
    public double TotalCents { get; init; }
    public bool HasCost { get; init; }
    public int IncludedCount { get; init; }
    public int FreeCount { get; init; }
    public int OnDemandCount { get; init; }
    public int OtherCount { get; init; }
    public int HeadlessCount { get; init; }
    public int FirstPartyCount { get; init; }
    public int ApiCount { get; init; }
    public int GrokBotCount { get; init; }
    public List<DailyUsageRow> Daily { get; init; } = [];
    public List<ModelUsageRow> Models { get; init; } = [];
    public List<UsageEvent> Events { get; init; } = [];
    public double TotalCny { get; init; }
    public double PlanCny { get; init; }
    public double OnDemandCny { get; init; }
    public double UsdCnyRate { get; init; }
    public double MonthlyPlanUsd { get; init; }
    public double ActualCny { get; init; }
    public bool UsesActualCny { get; init; }
    public double WindowPlanCny { get; init; }
    public double? CnyPerMillion => UsageEvents.UnitCny(TotalCny, TotalTokens > 0 ? TotalTokens / 1_000_000.0 : 0);
}

public readonly record struct CnySpendSettings(double MonthlyPlanUsd, double UsdCnyRate, string MembershipType, double ActualCny = 0)
{
    public static CnySpendSettings Default => new(0, UsageEvents.DefaultUsdCnyRate, "");
}

public readonly record struct ReportAllocationWindow(
    string AccountKind = "",
    string TempStartAt = "",
    int TempValidDays = 0,
    int TempValidHours = 0,
    string BillingCycleStart = "",
    string BillingCycleEnd = "",
    long? NowMs = null)
{
    public bool HasWindow
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(BillingCycleStart) || !string.IsNullOrWhiteSpace(BillingCycleEnd))
                return true;
            return AccountValidity.SanitizeKind(AccountKind) == AccountValidity.Temporary
                && (!string.IsNullOrWhiteSpace(TempStartAt) || TempValidDays > 0 || TempValidHours > 0);
        }
    }

    public static ReportAllocationWindow FromAccount(Account? acc, UsageSnapshot? usage, long? nowMs = null) =>
        new(
            acc?.AccountKind ?? "",
            acc?.TempStartAt ?? "",
            acc?.TempValidDays ?? 0,
            acc?.TempValidHours ?? 0,
            FirstNonEmpty(usage?.BillingCycleStart, acc?.BillingCycleStart),
            FirstNonEmpty(usage?.BillingCycleEnd, acc?.BillingCycleEnd),
            nowMs);

    static string FirstNonEmpty(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left) ? left.Trim() : (right ?? "").Trim();
}

public sealed class AccountCompareCategory
{
    public string Category { get; init; } = "";
    public int Count { get; init; }
    public long Tokens { get; init; }
    public double Cny { get; init; }
    public double? CnyPerMillion => UsageEvents.UnitCny(Cny, Tokens > 0 ? Tokens / 1_000_000.0 : 0);
    public double? CnyPerRequest => UsageEvents.UnitCny(Cny, Count);
}

public sealed class AccountCompareInput
{
    public string AccountId { get; set; } = "";
    public string Label { get; set; } = "";
    public string Channel { get; set; } = "";
    public string MembershipType { get; set; } = "";
    public string AccountKind { get; set; } = "long_term";
    public string TempStartAt { get; set; } = "";
    public int TempValidDays { get; set; }
    public int TempValidHours { get; set; }
    public string BillingCycleStart { get; set; } = "";
    public string BillingCycleEnd { get; set; } = "";
    public double? LastRemaining { get; set; }
    public List<UsageEvent> Events { get; set; } = [];
    public CnySpendSettings? Spend { get; set; }
}

public sealed class AccountCompareRow
{
    public string AccountId { get; init; } = "";
    public string Label { get; init; } = "";
    public string Channel { get; init; } = "";
    public string MembershipType { get; init; } = "";
    public string WindowSource { get; init; } = "";
    public long WindowStartMs { get; init; }
    public long WindowEndMs { get; init; }
    public double WindowDays { get; init; }
    public double PlanCny { get; init; }
    public double DailyHoldingCny { get; init; }
    public double WindowPlanCny { get; init; }
    public double OnDemandCny { get; init; }
    public double TotalCny { get; init; }
    public int EventCount { get; init; }
    public long TotalTokens { get; init; }
    public AccountCompareCategory FirstParty { get; init; } = new() { Category = UsageEvents.CategoryFirstParty };
    public AccountCompareCategory Api { get; init; } = new() { Category = UsageEvents.CategoryApi };
    public AccountCompareCategory GrokBot { get; init; } = new() { Category = UsageEvents.CategoryGrokBot };
    public double? LastRemaining { get; init; }
    public bool UsesActualCny { get; init; }
    public string ChannelLabel => UsageEvents.ChannelLabel(Channel);
    public string WindowLabel => UsageEvents.WindowLabel(WindowSource);
    public double? CnyPerMillion => UsageEvents.UnitCny(TotalCny, TotalTokens > 0 ? TotalTokens / 1_000_000.0 : 0);
    public double? CnyPerRequest => UsageEvents.UnitCny(TotalCny, EventCount);
}

public sealed class AccountCompareGroup
{
    public string Channel { get; init; } = "";
    public List<AccountCompareRow> Rows { get; init; } = [];
    public double DailyHoldingCny { get; init; }
    public double TotalCny { get; init; }
    public int EventCount { get; init; }
    public long TotalTokens { get; init; }
    public AccountCompareCategory FirstParty { get; init; } = new() { Category = UsageEvents.CategoryFirstParty };
    public AccountCompareCategory Api { get; init; } = new() { Category = UsageEvents.CategoryApi };
    public AccountCompareCategory GrokBot { get; init; } = new() { Category = UsageEvents.CategoryGrokBot };
    public string ChannelLabel => UsageEvents.ChannelLabel(Channel);
    public double? CnyPerMillion => UsageEvents.UnitCny(TotalCny, TotalTokens > 0 ? TotalTokens / 1_000_000.0 : 0);
    public double? CnyPerRequest => UsageEvents.UnitCny(TotalCny, EventCount);
}

public sealed class AccountCompareReport
{
    public List<AccountCompareRow> Rows { get; init; } = [];
    public List<AccountCompareGroup> Groups { get; init; } = [];
    public double HoldingDays { get; init; } = UsageEvents.HoldingDays;
}

public sealed record UsageEventsSyncResult(List<UsageEvent> Events, int Fetched, int TotalAvailable, bool Truncated, string Note = "");

public readonly record struct UsageEventsWindow(long StartMs, long EndMs, long? StopAtMs);

public static partial class UsageEvents
{
    public const string NoteTeamPersonal = "team_personal";
    public const string KindIncluded = "included";
    public const string KindFree = "free";
    public const string KindOnDemand = "on_demand";
    public const string KindOther = "other";
    public const string CategoryFirstParty = "first_party";
    public const string CategoryApi = "api";
    public const string CategoryGrokBot = "grok_bot";
    public const string ChannelSelfPay = "self_pay";
    public const string ChannelThirdParty = "third_party";
    public const double HoldingDays = 30;
    /// <summary>本地明细缓存保留天数：拉取和云同步回写都用它，两边不能各用各的数字。</summary>
    public const int RetentionDays = 120;
    public const string WindowCycle = "cycle";
    public const string WindowValidity = "validity";
    public const string WindowFallback = "fallback";
    static readonly string[] ChannelOrder = [ChannelSelfPay, ChannelThirdParty, ""];
    public const string TzLabel = "本地时间";
    public const string CsvHeader = "日期(本地时间),用户,类型,模型,Token,费用,实付,折扣,云端Agent,空记录";
    public const double DefaultUsdCnyRate = 7.50;
    public const int HourlyChartWindowHours = 48;
    const long MsHour = 3_600_000;
    const long MsDay = 86_400_000;
    public static TimeZoneInfo DisplayTimeZone { get; set; } = TimeZoneInfo.Local;

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public static string KindLabel(string? kind) =>
        RustCore.String("kind_label", new { kind = kind ?? "" });

    public static string ClassifyCategory(string? model) =>
        RustCore.String("classify_category", new { model = model ?? "" });

    public static string CategoryLabel(string? category) =>
        RustCore.String("category_label", new { category = category ?? "" });

    public static double ClampActualCny(double amount)
    {
        if (double.IsNaN(amount) || double.IsInfinity(amount) || amount < 0) return 0;
        return Math.Min(amount, 1_000_000);
    }

    public static (double planCny, double monthly, double rate, double actual, bool usesActual) ResolvePlanCny(CnySpendSettings spend)
    {
        var rate = ClampUsdCnyRate(spend.UsdCnyRate);
        var monthly = ResolveMonthlyPlanUsd(spend.MonthlyPlanUsd, spend.MembershipType);
        var actual = ClampActualCny(spend.ActualCny);
        return actual > 0 ? (actual, monthly, rate, actual, true) : (monthly * rate, monthly, rate, 0, false);
    }

    public static string ClassifyKind(string? kind, string? usageBasedCosts = null, bool isChargeable = false) =>
        RustCore.String("classify_kind", new { kind = kind ?? "", costs = usageBasedCosts ?? "", chargeable = isChargeable });

    public static double CostCents(UsageEvent ev)
    {
        if (ev.ChargedCents is { } charged) return Math.Max(0, charged);
        if (ev.TotalCents is { } total) return Math.Max(0, total);
        return 0;
    }

    /// <summary>空记录：Cursor 只记了这次请求，既没 token 也没费用（与 Rust 侧 is_empty_event 同一口径）。</summary>
    public static bool IsEmptyEvent(UsageEvent ev) =>
        ev.Tokens <= 0
        && CostCents(ev) <= 0
        && string.Equals(ev.Kind, KindIncluded, StringComparison.OrdinalIgnoreCase);

    public static string FormatCost(UsageEvent ev) =>
        RustCore.String("format_event_cost", new { @event = EventJson(ev) });

    static Dictionary<string, object?> EventJson(UsageEvent ev) => new()
    {
        ["id"] = ev.Id,
        ["timestamp_ms"] = ev.TimestampMs,
        ["model"] = ev.Model,
        ["kind"] = ev.Kind,
        ["user_email"] = ev.UserEmail,
        ["owning_user"] = ev.OwningUser,
        ["tokens"] = ev.Tokens,
        ["charged_cents"] = ev.ChargedCents,
        ["total_cents"] = ev.TotalCents,
        ["is_headless"] = ev.IsHeadless,
        ["is_chargeable"] = ev.IsChargeable,
    };

    public static double ClampUsdCnyRate(double rate)
    {
        if (double.IsNaN(rate) || double.IsInfinity(rate)) return DefaultUsdCnyRate;
        return Math.Clamp(rate, 0.01, 100);
    }

    public static double ClampMonthlyPlanUsd(double usd)
    {
        if (double.IsNaN(usd) || double.IsInfinity(usd) || usd < 0) return 0;
        return Math.Min(usd, 10_000);
    }

    public static double DefaultMonthlyPlanUsd(string? membership) =>
        RustCore.Call("default_monthly_plan_usd", new { membership = membership ?? "" }).GetDouble();

    public static double ResolveMonthlyPlanUsd(double monthlyPlanUsd, string? membership = null)
    {
        var stored = ClampMonthlyPlanUsd(monthlyPlanUsd);
        return stored > 0 ? stored : DefaultMonthlyPlanUsd(membership);
    }

    public static bool IsPlanCovered(string? kind)
    {
        var key = (kind ?? "").Trim().ToLowerInvariant();
        return key is not KindOnDemand and not KindFree;
    }

    public static bool IsCostPoolKind(string? kind, bool usesActual)
    {
        var key = (kind ?? "").Trim().ToLowerInvariant();
        if (key == KindFree) return false;
        return usesActual || IsPlanCovered(key);
    }

    public static string SanitizeChannel(string? raw) =>
        RustCore.String("sanitize_channel", new { input = raw ?? "" });

    public static string ChannelLabel(string? channel) => SanitizeChannel(channel) switch
    {
        ChannelSelfPay => "自费",
        ChannelThirdParty => "第三方",
        _ => "未标",
    };

    public static string WindowLabel(string? source) => (source ?? "").Trim().ToLowerInvariant() switch
    {
        WindowCycle => "本周期",
        WindowValidity => "有效期",
        _ => "近30天",
    };

    public static double? UnitCny(double amount, double denom)
    {
        if (denom <= 1e-12) return null;
        return Math.Max(0, amount) / denom;
    }

    public static bool CompareRowHasCost(AccountCompareRow row) =>
        row.PlanCny > 0 || row.WindowPlanCny > 0;

    public static bool CompareBestEligible(AccountCompareRow row) =>
        row.CnyPerMillion is not null && CompareRowHasCost(row);

    public static double? CompareBestPerMillion(IEnumerable<AccountCompareRow> rows)
    {
        var result = RustCore.Call("compare_best_per_million", new { rows = rows.Select(CompareMetricJson) });
        return result.ValueKind == JsonValueKind.Number ? result.GetDouble() : null;
    }

    static object CompareMetricJson(AccountCompareRow row) => new
    {
        plan_cny = row.PlanCny,
        window_plan_cny = row.WindowPlanCny,
        cny_per_million = row.CnyPerMillion,
        window_source = row.WindowSource,
    };

    public static bool CompareWindowsMixed(IEnumerable<AccountCompareRow> rows) =>
        RustCore.Bool("compare_windows_mixed", new { rows = rows.Select(CompareMetricJson) });

    public static string CompareRowNote(AccountCompareRow row, bool hasToken = true, string lastError = "") =>
        RustCore.String("compare_row_note", new { plan_cny = row.PlanCny, window_plan_cny = row.WindowPlanCny, has_token = hasToken, last_error = lastError ?? "" });

    public static string FormatCnyUnit(double? amount, string suffix) =>
        amount is null ? "—" : FormatCny(amount) + suffix;

    public static (long startMs, long endMs, string source) ResolveCompareWindow(
        string accountKind = "",
        string tempStartAt = "",
        int tempValidDays = 0,
        int tempValidHours = 0,
        string billingCycleStart = "",
        string billingCycleEnd = "",
        long? nowMs = null)
    {
        var now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var kind = (accountKind ?? "").Trim().ToLowerInvariant().Replace("-", "_");
        if (kind is "temporary" or "temp" or "short")
        {
            var start = UsageParser.IsoToMs(tempStartAt);
            if (start is not null)
            {
                var end = TempEndMs(tempStartAt, tempValidDays, tempValidHours) ?? now;
                return (start.Value, Math.Min(end, now), WindowValidity);
            }
        }
        var cycleStart = UsageParser.IsoToMs(billingCycleStart);
        if (cycleStart is not null)
        {
            var end = UsageParser.IsoToMs(billingCycleEnd) ?? now;
            return (cycleStart.Value, Math.Min(end, now), WindowCycle);
        }
        return (now - 30 * MsDay, now, WindowFallback);
    }

    static long? TempEndMs(string startAt, int days, int hours)
    {
        var iso = AccountValidity.ComputeEndIso(startAt, days, hours);
        return UsageParser.IsoToMs(iso);
    }

    public static double CompareWindowDays(long startMs, long endMs)
    {
        var span = Math.Max(0, endMs - startMs);
        return Math.Max(span / (double)MsDay, 1.0 / 24.0);
    }

    public static AccountCompareInput CompareInputFromAccount(Account account, IEnumerable<UsageEvent> events, double monthlyPlanUsd, double usdCnyRate) =>
        new()
        {
            AccountId = account.Id,
            Label = account.Label,
            Channel = account.Channel,
            MembershipType = account.MembershipType,
            AccountKind = account.AccountKind,
            TempStartAt = account.TempStartAt,
            TempValidDays = account.TempValidDays,
            TempValidHours = account.TempValidHours,
            BillingCycleStart = account.BillingCycleStart,
            BillingCycleEnd = account.BillingCycleEnd,
            LastRemaining = account.LastRemaining,
            Events = events.ToList(),
            Spend = new CnySpendSettings(monthlyPlanUsd, usdCnyRate, account.MembershipType, account.ActualCny),
        };

    public static AccountCompareRow BuildAccountCompareRow(AccountCompareInput item, long? nowMs = null)
    {
        var (startMs, endMs, source) = ResolveCompareWindow(
            item.AccountKind, item.TempStartAt, item.TempValidDays, item.TempValidHours,
            item.BillingCycleStart, item.BillingCycleEnd, nowMs);
        var windowDays = CompareWindowDays(startMs, endMs);
        var windowEvents = item.Events.Where(ev => ev.TimestampMs >= startMs && ev.TimestampMs <= endMs).ToList();
        var spend = item.Spend ?? CnySpendSettings.Default;
        var resolved = ResolvePlanCny(spend);
        var dailyHolding = resolved.planCny > 0 ? resolved.planCny / HoldingDays : 0;
        var windowPlan = dailyHolding * windowDays;
        if (resolved.usesActual && resolved.actual > 0)
            windowPlan = Math.Min(windowPlan, resolved.actual);
        var pool = windowEvents.Where(ev => IsCostPoolKind(ev.Kind, resolved.usesActual)).ToList();
        var includedCostSum = pool.Sum(CostCents);
        var includedCount = pool.Count;
        var cats = new Dictionary<string, (int count, long tokens, double cny)>(StringComparer.Ordinal)
        {
            [CategoryFirstParty] = (0, 0, 0),
            [CategoryApi] = (0, 0, 0),
            [CategoryGrokBot] = (0, 0, 0),
        };
        var onDemandCny = 0.0;
        var totalCny = 0.0;
        var totalTokens = 0L;
        foreach (var ev in windowEvents)
        {
            var amount = AllocateEventCny(ev, includedCostSum, includedCount, windowPlan, resolved.rate, resolved.usesActual);
            totalCny += amount;
            totalTokens += ev.Tokens;
            if (ev.Kind == KindOnDemand) onDemandCny += amount;
            var bucket = ClassifyCategory(ev.Model);
            var row = cats.GetValueOrDefault(bucket);
            cats[bucket] = (row.count + 1, row.tokens + ev.Tokens, row.cny + amount);
        }
        AccountCompareCategory Cat(string name)
        {
            var row = cats.GetValueOrDefault(name);
            return new AccountCompareCategory { Category = name, Count = row.count, Tokens = row.tokens, Cny = row.cny };
        }
        return new AccountCompareRow
        {
            AccountId = item.AccountId,
            Label = string.IsNullOrWhiteSpace(item.Label) ? item.AccountId : item.Label,
            Channel = SanitizeChannel(item.Channel),
            MembershipType = item.MembershipType,
            WindowSource = source,
            WindowStartMs = startMs,
            WindowEndMs = endMs,
            WindowDays = windowDays,
            PlanCny = resolved.planCny,
            DailyHoldingCny = dailyHolding,
            WindowPlanCny = windowPlan,
            OnDemandCny = onDemandCny,
            TotalCny = totalCny,
            EventCount = windowEvents.Count,
            TotalTokens = totalTokens,
            FirstParty = Cat(CategoryFirstParty),
            Api = Cat(CategoryApi),
            GrokBot = Cat(CategoryGrokBot),
            LastRemaining = item.LastRemaining,
            UsesActualCny = resolved.usesActual,
        };
    }

    public static AccountCompareReport BuildAccountCompareReport(IEnumerable<AccountCompareInput> items, long? nowMs = null)
    {
        var result = RustCore.Call("build_account_compare", new
        {
            now_ms = nowMs,
            items = items.Select(item => new
            {
                account_id = item.AccountId,
                label = item.Label,
                channel = item.Channel,
                membership_type = item.MembershipType,
                account_kind = item.AccountKind,
                temp_start_at = item.TempStartAt,
                temp_valid_days = item.TempValidDays,
                temp_valid_hours = item.TempValidHours,
                billing_cycle_start = item.BillingCycleStart,
                billing_cycle_end = item.BillingCycleEnd,
                spend = item.Spend is { } spend ? new { monthly_plan_usd = spend.MonthlyPlanUsd, usd_cny_rate = spend.UsdCnyRate, membership_type = spend.MembershipType, actual_cny = spend.ActualCny } : null,
                events = item.Events.Select(EventJson).ToList(),
            }).ToList(),
        });
        AccountCompareCategory Cat(JsonElement row, string name) => new()
        {
            Category = name,
            Count = row.GetProperty(name).GetProperty("count").GetInt32(),
            Tokens = row.GetProperty(name).GetProperty("tokens").GetInt64(),
            Cny = row.GetProperty(name).GetProperty("cny").GetDouble(),
        };
        var rows = result.GetProperty("rows").EnumerateArray().Select(row => new AccountCompareRow
        {
            AccountId = row.GetProperty("account_id").GetString() ?? "",
            Label = row.GetProperty("label").GetString() ?? "",
            Channel = row.GetProperty("channel").GetString() ?? "",
            MembershipType = row.GetProperty("membership_type").GetString() ?? "",
            WindowSource = row.GetProperty("window_source").GetString() ?? "",
            WindowDays = row.GetProperty("window_days").GetDouble(),
            PlanCny = row.GetProperty("plan_cny").GetDouble(),
            DailyHoldingCny = row.GetProperty("daily_holding_cny").GetDouble(),
            WindowPlanCny = row.GetProperty("window_plan_cny").GetDouble(),
            OnDemandCny = row.GetProperty("on_demand_cny").GetDouble(),
            TotalCny = row.GetProperty("total_cny").GetDouble(),
            EventCount = row.GetProperty("event_count").GetInt32(),
            TotalTokens = row.GetProperty("total_tokens").GetInt64(),
            FirstParty = Cat(row, "first_party"),
            Api = Cat(row, "api"),
            GrokBot = Cat(row, "grok_bot"),
        }).ToList();
        var groups = result.GetProperty("groups").EnumerateArray().Select(row => new AccountCompareGroup
        {
            Channel = row.GetProperty("channel").GetString() ?? "",
            DailyHoldingCny = row.GetProperty("daily_holding_cny").GetDouble(),
            TotalCny = row.GetProperty("total_cny").GetDouble(),
            EventCount = row.GetProperty("event_count").GetInt32(),
            TotalTokens = row.GetProperty("total_tokens").GetInt64(),
            FirstParty = Cat(row, "first_party"),
            Api = Cat(row, "api"),
            GrokBot = Cat(row, "grok_bot"),
        }).ToList();
        return new AccountCompareReport { Rows = rows, Groups = groups, HoldingDays = 30 };
    }

    public static string FormatCny(double? yuan) =>
        RustCore.String("format_cny", new { cny = yuan });

    public static string FormatEventCny(UsageEvent ev, double? amount = null)
    {
        if (ev.Kind == KindFree) return "—";
        return FormatCny(amount ?? ev.AllocatedCny);
    }

    public static string FormatDiscount(double cny, double cents, double rate, string? kind = "") =>
        RustCore.String("format_discount", new { cny, cents, rate, kind = kind ?? "" });

    public static string FormatEventDiscount(UsageEvent ev, double? amount, double rate)
    {
        return FormatDiscount(amount ?? ev.AllocatedCny, CostCents(ev), rate, ev.Kind);
    }

    public static double AllocateEventCny(UsageEvent ev, double includedCostSum, int includedCount, double planCny, double rate, bool usesActual = false)
    {
        if (ev.Kind == KindFree) return 0;
        if (ev.Kind == KindOnDemand && !usesActual) return CostCents(ev) / 100.0 * rate;
        var cents = CostCents(ev);
        if (includedCostSum > 1e-9) return planCny * (cents / includedCostSum);
        if (includedCount > 0 && planCny > 0) return planCny / includedCount;
        return 0;
    }

    static (Dictionary<string, double> byId, double planCny, double onDemandCny, double monthly, double rate, double actual, bool usesActual, double windowPlan) CnyById(
        IList<UsageEvent> events, CnySpendSettings? spend, ReportAllocationWindow? allocation = null)
    {
        if (spend is null) return ([], 0, 0, 0, 0, 0, false, 0);
        var resolved = ResolvePlanCny(spend.Value);
        var rate = resolved.rate;
        var monthly = resolved.monthly;
        var planCny = resolved.planCny;
        var windowPlan = planCny;
        long? startMs = null;
        long? endMs = null;
        if (allocation is { HasWindow: true } win)
        {
            var (start, end, _) = ResolveCompareWindow(
                win.AccountKind, win.TempStartAt, win.TempValidDays, win.TempValidHours,
                win.BillingCycleStart, win.BillingCycleEnd, win.NowMs);
            startMs = start;
            endMs = end;
            var daily = planCny > 0 ? planCny / HoldingDays : 0;
            windowPlan = daily * CompareWindowDays(start, end);
            if (resolved.usesActual && resolved.actual > 0)
                windowPlan = Math.Min(windowPlan, resolved.actual);
        }
        var allocEvents = events.Where(ev => startMs is null || endMs is null || (ev.TimestampMs >= startMs && ev.TimestampMs <= endMs)).ToList();
        var pool = allocEvents.Where(ev => IsCostPoolKind(ev.Kind, resolved.usesActual)).ToList();
        var includedCostSum = pool.Sum(CostCents);
        var includedCount = pool.Count;
        var byId = new Dictionary<string, double>(StringComparer.Ordinal);
        var onDemandCny = 0.0;
        for (var i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            var inWindow = startMs is null || endMs is null || (ev.TimestampMs >= startMs && ev.TimestampMs <= endMs);
            var amount = inWindow
                ? AllocateEventCny(ev, includedCostSum, includedCount, windowPlan, rate, resolved.usesActual)
                : 0;
            var key = ev.Id.Length > 0 ? ev.Id : $"#{i}";
            byId[key] = amount;
            if (ev.Kind == KindOnDemand) onDemandCny += amount;
        }
        return (byId, planCny, onDemandCny, monthly, rate, resolved.actual, resolved.usesActual, windowPlan);
    }

    public static string FormatTime(long timestampMs) =>
        RustCore.String("format_event_time", new { timestamp_ms = timestampMs });

    public static string EventDate(long timestampMs) =>
        RustCore.String("event_date", new { timestamp_ms = timestampMs });

    public static string SanitizeReportDate(string? raw)
    {
        var text = (raw ?? "").Trim();
        if (text.Length == 0) return "";
        return DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
            ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "";
    }

    public static (string Start, string End, bool Swapped) NormalizeReportRange(string? start, string? end)
    {
        var result = RustCore.Call("normalize_report_range", new { start = start ?? "", end = end ?? "" });
        return (result.GetProperty("start").GetString() ?? "", result.GetProperty("end").GetString() ?? "", result.GetProperty("swapped").GetBoolean());
    }

    public static long? ReportDateStartMs(string? raw)
    {
        var date = SanitizeReportDate(raw);
        if (date.Length == 0) return null;
        var parts = date.Split('-');
        var year = int.Parse(parts[0], CultureInfo.InvariantCulture);
        var month = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var day = int.Parse(parts[2], CultureInfo.InvariantCulture);
        var local = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified);
        var offset = DisplayTimeZone.GetUtcOffset(local);
        return new DateTimeOffset(year, month, day, 0, 0, 0, offset).ToUnixTimeMilliseconds();
    }

    public static long? ReportDateEndMs(string? raw)
    {
        var date = SanitizeReportDate(raw);
        if (date.Length == 0) return null;
        var parts = date.Split('-');
        var year = int.Parse(parts[0], CultureInfo.InvariantCulture);
        var month = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var day = int.Parse(parts[2], CultureInfo.InvariantCulture);
        var local = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified);
        var offset = DisplayTimeZone.GetUtcOffset(local);
        return new DateTimeOffset(year, month, day, 0, 0, 0, offset).AddDays(1).ToUnixTimeMilliseconds();
    }

    public static string EventHour(long timestampMs) =>
        RustCore.String("event_hour", new { timestamp_ms = timestampMs });

    public static (List<UsageEvent> events, int totalCount) ParsePage(JsonBag payload)
    {
        var result = RustCore.Call("parse_usage_page", new { payload = payload.RawElement });
        var events = result.GetProperty("events").EnumerateArray().Select(EventFromRust).ToList();
        return (events, result.GetProperty("total_count").GetInt32());
    }

    internal static List<UsageEvent> EventsFromRust(JsonElement row, string key) =>
        row.TryGetProperty(key, out var events) && events.ValueKind == JsonValueKind.Array
            ? events.EnumerateArray().Select(EventFromRust).ToList()
            : [];

    static UsageEvent EventFromRust(JsonElement row) => new()
    {
        Id = row.GetProperty("id").GetString() ?? "",
        TimestampMs = row.GetProperty("timestamp_ms").GetInt64(),
        Model = row.GetProperty("model").GetString() ?? "",
        Kind = row.GetProperty("kind").GetString() ?? KindOther,
        UserEmail = row.GetProperty("user_email").GetString() ?? "",
        OwningUser = row.GetProperty("owning_user").GetString() ?? "",
        Tokens = row.GetProperty("tokens").GetInt32(),
        InputTokens = row.TryGetProperty("input_tokens", out var input) ? input.GetInt32() : 0,
        OutputTokens = row.TryGetProperty("output_tokens", out var output) ? output.GetInt32() : 0,
        CacheWriteTokens = row.TryGetProperty("cache_write_tokens", out var write) ? write.GetInt32() : 0,
        CacheReadTokens = row.TryGetProperty("cache_read_tokens", out var read) ? read.GetInt32() : 0,
        ChargedCents = row.TryGetProperty("charged_cents", out var charged) && charged.ValueKind == JsonValueKind.Number ? charged.GetDouble() : null,
        TotalCents = row.TryGetProperty("total_cents", out var total) && total.ValueKind == JsonValueKind.Number ? total.GetDouble() : null,
        IsHeadless = row.GetProperty("is_headless").GetBoolean(),
        IsChargeable = row.TryGetProperty("is_chargeable", out var charge) && charge.ValueKind == JsonValueKind.True,
    };

    public static UsageEvent? ParseEvent(JsonBag item)
    {
        if (!item.IsObject) return null;
        var ts = item["timestamp"].AsLong() ?? item["timestampMs"].AsLong() ?? item["createdAt"].AsLong();
        if (ts is null or <= 0) return null;
        var tokenUsage = item["tokenUsage"].IsObject ? item["tokenUsage"] : JsonBag.Null;
        var model = DisplayModel(item["model"].AsString() ?? item["modelIntent"].AsString() ?? "");
        var kindRaw = item["kind"].AsString() ?? item["type"].AsString() ?? "";
        var costsRaw = item["usageBasedCosts"].AsString() ?? item["cost"].AsString() ?? "";
        var isChargeable = item["isChargeable"].AsBool();
        var kind = ClassifyKind(kindRaw, costsRaw, isChargeable);
        var input = Math.Max(0, tokenUsage["inputTokens"].AsInt() ?? item["inputTokens"].AsInt() ?? 0);
        var output = Math.Max(0, tokenUsage["outputTokens"].AsInt() ?? item["outputTokens"].AsInt() ?? 0);
        var cacheWrite = Math.Max(0, tokenUsage["cacheWriteTokens"].AsInt() ?? item["cacheWriteTokens"].AsInt() ?? 0);
        var cacheRead = Math.Max(0, tokenUsage["cacheReadTokens"].AsInt() ?? item["cacheReadTokens"].AsInt() ?? 0);
        var tokens = SumTokens(tokenUsage);
        if (tokens <= 0) tokens = SumTokens(item);
        if (tokens <= 0) tokens = input + output + cacheWrite + cacheRead;
        var charged = item["chargedCents"].AsDouble() ?? ParseMoneyCents(item["usageBasedCosts"]);
        var totalCents = tokenUsage["totalCents"].AsDouble() ?? item["totalCents"].AsDouble();
        var email = (item["email"].AsString() ?? item["userEmail"].AsString() ?? item["user"].AsString()
            ?? (item["user"].IsObject ? item["user"]["email"].AsString() : null) ?? "").Trim();
        var owning = (item["owningUser"].AsString() ?? item["userId"].AsString() ?? "").Trim();
        var givenId = (item["id"].AsString() ?? item["eventId"].AsString() ?? "").Trim();
        var id = givenId.Length > 0 ? givenId : string.Join("|", ts.Value, owning, model, input, output, cacheWrite, cacheRead, kindRaw);
        return new UsageEvent
        {
            Id = id,
            TimestampMs = ts.Value,
            Model = model,
            Kind = kind,
            UserEmail = email,
            OwningUser = owning,
            Tokens = Math.Max(0, tokens),
            InputTokens = input,
            OutputTokens = output,
            CacheWriteTokens = cacheWrite,
            CacheReadTokens = cacheRead,
            ChargedCents = charged,
            TotalCents = totalCents,
            IsHeadless = item["isHeadless"].AsBool() || item["isCloudAgent"].AsBool(),
            IsChargeable = isChargeable,
        };
    }

    public static double? ParseMoneyCents(JsonBag value)
    {
        if (value.AsDouble() is { } n && value.AsString() is null) return n;
        var text = (value.AsString() ?? "").Trim();
        if (text.Length == 0) return null;
        var lower = text.ToLowerInvariant();
        if (lower is "included" or "free" or "n/a" or "—" or "-" or "none") return null;
        if (!lower.Contains("us$") && !text.Contains('$')) return null;
        var cleaned = text.Replace("US$", "", StringComparison.OrdinalIgnoreCase)
            .Replace("$", "")
            .Replace(",", "")
            .Replace("Included", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Free", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
        return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var dollars)
            ? dollars * 100.0 : null;
    }

    public static UsageEvent? FromDict(JsonBag raw)
    {
        long? ts = raw["timestamp_ms"].AsLong() ?? raw["timestampMs"].AsLong();
        if (ts is null)
        {
            var stamp = raw["timestamp"].AsString();
            if (!string.IsNullOrEmpty(stamp) && stamp.Contains('T'))
                ts = UsageParser.IsoToMs(stamp);
            else
                ts = raw["timestamp"].AsLong();
        }
        if (ts is null) return null;
        return new UsageEvent
        {
            Id = raw["id"].AsString() ?? "",
            TimestampMs = ts.Value,
            Model = raw["model"].AsString() ?? "",
            Kind = raw["kind"].AsString() ?? KindOther,
            UserEmail = raw["user_email"].AsString() ?? "",
            OwningUser = raw["owning_user"].AsString() ?? "",
            Tokens = Math.Max(0, raw["tokens"].AsInt() ?? 0),
            InputTokens = Math.Max(0, raw["input_tokens"].AsInt() ?? 0),
            OutputTokens = Math.Max(0, raw["output_tokens"].AsInt() ?? 0),
            CacheWriteTokens = Math.Max(0, raw["cache_write_tokens"].AsInt() ?? 0),
            CacheReadTokens = Math.Max(0, raw["cache_read_tokens"].AsInt() ?? 0),
            ChargedCents = raw["charged_cents"].AsDouble() ?? raw["chargedCents"].AsDouble(),
            TotalCents = raw["total_cents"].AsDouble() ?? raw["totalCents"].AsDouble(),
            IsHeadless = raw["is_headless"].AsBool(),
            IsChargeable = raw["is_chargeable"].AsBool(),
        };
    }

    public static List<UsageEvent> Merge(IEnumerable<UsageEvent> existing, IEnumerable<UsageEvent> incoming)
    {
        var result = RustCore.Call("merge_usage_events", new
        {
            existing = existing.Select(EventJson).ToList(),
            incoming = incoming.Select(EventJson).ToList(),
        });
        return result.EnumerateArray().Select(EventFromRust).ToList();
    }

    public static List<UsageEvent> Prune(IEnumerable<UsageEvent> events, long minTimestampMs)
    {
        var result = RustCore.Call("prune_usage_events", new { events = events.Select(EventJson).ToList(), min_timestamp_ms = minTimestampMs });
        return result.EnumerateArray().Select(EventFromRust).ToList();
    }

    public static List<UsageEvent> Load(string accountId, bool teamScope, string? directory = null)
    {
        var path = AppPaths.UsageEventsPath(accountId, teamScope, directory);
        var events = new List<UsageEvent>();
        if (!File.Exists(path)) return events;
        foreach (var line in UsageHistory.EnumerateFileLinesSafe(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                var ev = FromDict(JsonBag.Parse(line));
                if (ev is not null) events.Add(ev);
            }
            catch { }
        }
        return Merge(events, []);
    }

    /// <summary>
    /// 明细文件是"读-改-写"，轮询线程、手动同步、云同步回写三方都会写；不串行化时
    /// 后写的一方会用自己早先读到的旧快照覆盖，把别人刚加的行悄悄冲掉（拉取是增量的，
    /// 冲掉就补不回来了）。所有落盘走这把锁。
    /// </summary>
    static readonly object FileGate = new();

    public static void Save(IEnumerable<UsageEvent> events, string accountId, bool teamScope, string? directory = null)
    {
        var dir = AppPaths.ConfigDirectory(directory);
        Directory.CreateDirectory(dir);
        var path = AppPaths.UsageEventsPath(accountId, teamScope, dir);
        var materialized = events.ToList();
        var lines = materialized.Select(ev => JsonSerializer.Serialize(ev, JsonOpts));
        var text = string.Join("\n", lines) + (materialized.Count > 0 ? "\n" : "");
        // 轮询每几分钟重写一次，直接覆盖写一旦中途崩掉就是半个文件；先写临时文件再原子替换。
        // 临时名带随机后缀：拉取线程和云同步线程可能同时落盘，共用一个 .tmp 会互相踩。
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        lock (FileGate)
        {
            try
            {
                File.WriteAllText(temp, text);
                File.Move(temp, path, true);
            }
            catch
            {
                try { File.Delete(temp); } catch { }
                throw;
            }
        }
    }

    /// <summary>云同步回写：远端只带近 21 天，落到本地要和已有明细合并，不能把更早的历史冲掉。</summary>
    public static bool MergeIntoFile(IEnumerable<UsageEvent> incoming, string accountId, bool teamScope, string? directory = null, long? nowMs = null)
    {
        var cutoff = (nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) - RetentionDays * 86400L * 1000;
        lock (FileGate)
        {
            var merged = Merge(Load(accountId, teamScope, directory), incoming);
            var pruned = Prune(merged, cutoff);
            var path = AppPaths.UsageEventsPath(accountId, teamScope, directory);
            var text = string.Join("\n", pruned.Select(ev => JsonSerializer.Serialize(ev, JsonOpts)))
                + (pruned.Count > 0 ? "\n" : "");
            try
            {
                if (File.Exists(path) && string.Equals(File.ReadAllText(path), text, StringComparison.Ordinal))
                    return false;
            }
            catch { }
            Save(pruned, accountId, teamScope, directory);
            return true;
        }
    }

    /// <summary>
    /// 拉取结果落盘：落盘前重新读一次磁盘，和这次拉到的合并，而不是拿开始拉取前的旧快照覆盖。
    /// 一次分页拉取要几秒，这期间云同步可能刚把别的设备的历史写进来。
    /// </summary>
    public static List<UsageEvent> MergeNewEventsIntoFile(
        IEnumerable<UsageEvent> incoming,
        string accountId,
        bool teamScope,
        string? directory,
        int? userId,
        long minTimestampMs)
    {
        lock (FileGate)
        {
            var merged = Merge(Load(accountId, teamScope, directory), incoming);
            if (!teamScope && userId is > 0)
            {
                var uidText = userId.Value.ToString(CultureInfo.InvariantCulture);
                merged = merged.Where(e => e.OwningUser.Length == 0 || e.OwningUser == uidText).ToList();
            }
            var pruned = Prune(merged, minTimestampMs);
            Save(pruned, accountId, teamScope, directory);
            return pruned;
        }
    }

    /// <summary>
    /// 明细查询用 Gork Build 的账单周期。临时账号的展示到期日不作为 endDate；
    /// 若结束时间早于已有明细，则拉到 now，避免 startDate 大于 endDate 后一条都拉不回来。
    /// </summary>
    public static UsageEventsWindow ResolveSyncWindow(
        string? billingCycleStart,
        string? billingCycleEnd,
        bool endOverridden,
        string? apiBillingCycleEnd,
        long nowMs,
        long watermarkMs)
    {
        var result = RustCore.Call("resolve_sync_window", new
        {
            billing_cycle_start = billingCycleStart,
            billing_cycle_end = billingCycleEnd,
            end_overridden = endOverridden,
            api_billing_cycle_end = apiBillingCycleEnd,
            now_ms = nowMs,
            watermark_ms = watermarkMs,
        });
        long? stop = result.GetProperty("stop_at_ms").ValueKind == JsonValueKind.Number ? result.GetProperty("stop_at_ms").GetInt64() : null;
        return new UsageEventsWindow(result.GetProperty("start_ms").GetInt64(), result.GetProperty("end_ms").GetInt64(), stop);
    }

    public static async Task<UsageEventsSyncResult> SyncAsync(
        CursorClient client,
        string token,
        string accountId,
        UsageSnapshot? usage,
        bool teamScope,
        string? directory = null,
        Action<int>? onPage = null,
        CancellationToken ct = default)
    {
        var existing = Load(accountId, teamScope, directory);
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var window = ResolveSyncWindow(
            usage?.BillingCycleStart,
            usage?.BillingCycleEnd,
            usage?.BillingCycleEndOverridden == true,
            usage?.ApiBillingCycleEnd,
            nowMs,
            existing.Count > 0 ? existing.Max(e => e.TimestampMs) : 0L);
        var cycleStart = UsageParser.IsoToMs(usage?.BillingCycleStart) ?? nowMs - 30L * 86400 * 1000;
        var startMs = window.StartMs;
        var cycleEnd = window.EndMs;
        var stopAt = window.StopAtMs;
        var teamId = usage is null ? -1 : UsageParser.TeamId(usage.Raw);
        int? team = teamId > 0 ? teamId : null;
        int? userId = null;
        if (!teamScope)
        {
            var uid = usage is null ? -1 : UsageParser.UserId(usage.Raw);
            if (uid <= 0)
            {
                uid = existing
                    .Select(e => int.TryParse(e.OwningUser, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0)
                    .Where(n => n > 0)
                    .GroupBy(n => n)
                    .OrderByDescending(g => g.Count())
                    .Select(g => g.Key)
                    .FirstOrDefault();
            }
            if (uid > 0) userId = uid;
            else if (teamId > 0)
            {
                // Team feed without userId is the whole org; do not pollute the personal cache.
                return new UsageEventsSyncResult(existing, 0, existing.Count, false, NoteTeamPersonal);
            }
        }
        var fetched = await client.FetchUsageEvents(token, startMs, cycleEnd, team, teamScope ? null : userId, stopAt, onPage: onPage, ct: ct);
        var minTs = Math.Min(cycleStart, nowMs - RetentionDays * 86400L * 1000);
        var pruned = MergeNewEventsIntoFile(fetched.events, accountId, teamScope, directory, teamScope ? null : userId, minTs);
        return new UsageEventsSyncResult(pruned, fetched.events.Count, fetched.totalCount, fetched.truncated);
    }

    static int SumTokens(JsonBag item)
    {
        string[] keys = ["inputTokens", "outputTokens", "cacheWriteTokens", "cacheReadTokens", "totalInputTokens", "totalOutputTokens", "totalCacheWriteTokens", "totalCacheReadTokens"];
        var total = 0;
        var found = false;
        foreach (var key in keys)
        {
            if (item[key].AsInt() is { } n)
            {
                found = true;
                total += Math.Max(0, n);
            }
        }
        if (found) return total;
        return item["totalTokens"].AsInt() is { } t ? Math.Max(0, t) : 0;
    }

    static string DisplayModel(string raw)
    {
        var name = raw.Trim();
        return name is "" ? "" : name is "default" ? "auto" : name;
    }
}
