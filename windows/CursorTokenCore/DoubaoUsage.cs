using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CursorTokenCore;

/// <summary>一条豆包「额度消耗明细」。只保留列表展示需要的字段，不包含账号凭证。</summary>
public sealed class DoubaoUsageRecord
{
    public string Id { get; set; } = "";
    public long TimestampMs { get; set; }
    public string Model { get; set; } = "";
    public string Title { get; set; } = "";
    public string Kind { get; set; } = "chat";
    public string SourceCode { get; set; } = "";
    public string SourceName { get; set; } = "";
    public string CostText { get; set; } = "";
    public string OriginalCostText { get; set; } = "";
    public string DiscountText { get; set; } = "";
    public int Category { get; set; }

    public static DoubaoUsageRecord? FromJson(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        var id = Str(item, "id").Trim();
        var ts = Long(item, "timestamp_ms") ?? 0;
        if (id.Length == 0 || ts <= 0) return null;
        var kind = Str(item, "kind").Trim();
        return new DoubaoUsageRecord
        {
            Id = id,
            TimestampMs = ts,
            Model = Str(item, "model").Trim(),
            Title = Str(item, "title").Trim(),
            Kind = kind.Length == 0 ? "chat" : kind,
            SourceCode = Str(item, "source_code").Trim(),
            SourceName = Str(item, "source_name").Trim(),
            CostText = Str(item, "cost_text").Trim(),
            OriginalCostText = Str(item, "original_cost_text").Trim(),
            DiscountText = Str(item, "discount_text").Trim(),
            Category = (int)(Long(item, "category") ?? 0),
        };
    }

    public Dictionary<string, object?> ToDict() => new()
    {
        ["id"] = Id,
        ["timestamp_ms"] = TimestampMs,
        ["model"] = Model,
        ["title"] = Title,
        ["kind"] = Kind,
        ["source_code"] = SourceCode,
        ["source_name"] = SourceName,
        ["cost_text"] = CostText,
        ["original_cost_text"] = OriginalCostText,
        ["discount_text"] = DiscountText,
        ["category"] = Category,
    };

    public bool SameAs(DoubaoUsageRecord other) =>
        Id == other.Id && TimestampMs == other.TimestampMs && Model == other.Model
        && Title == other.Title && Kind == other.Kind && SourceCode == other.SourceCode
        && SourceName == other.SourceName && CostText == other.CostText
        && OriginalCostText == other.OriginalCostText && DiscountText == other.DiscountText
        && Category == other.Category;

    static string Str(JsonElement raw, string key)
    {
        if (!raw.TryGetProperty(key, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.ToString(),
            _ => "",
        };
    }

    static long? Long(JsonElement raw, string key)
    {
        if (!raw.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)) return n;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d))
            return (long)Math.Round(d);
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var parsed)) return parsed;
        return null;
    }
}

public sealed class SyncDoubaoUsage
{
    public string AccountId { get; set; } = "";
    public string Label { get; set; } = "";
    public List<DoubaoUsageRecord> Records { get; set; } = [];
}

/// <summary>豆包账号的额度元数据（不含 Cookie），用于云端额度总览。</summary>
public sealed class SyncDoubaoAccount
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string MembershipType { get; set; } = "";
    public double? LastRemaining { get; set; }
    public double? AvailablePoints { get; set; }
    public List<DoubaoQuotaDetail> QuotaDetails { get; set; } = [];
    public string UsageUpdatedAt { get; set; } = "";
    public string LastError { get; set; } = "";
    public bool HasToken { get; set; }
}

/// <summary>豆包「可用额度」页里一笔未到期的积分来源（如活动赠送、会员额度）。</summary>
public sealed class DoubaoQuotaDetail
{
    public int Category { get; set; }
    public string Group { get; set; } = "";
    public string Name { get; set; } = "";
    public double? Total { get; set; }
    public double? Used { get; set; }
    public double? Remaining { get; set; }
    public double? UsedPercent { get; set; }
    public long? EndTime { get; set; }
    public int TimeType { get; set; }

    public static List<DoubaoQuotaDetail> Clean(IEnumerable<DoubaoQuotaDetail>? rows)
    {
        var list = new List<DoubaoQuotaDetail>();
        if (rows is null) return list;
        static double? Amount(double? value) => value is { } d && double.IsFinite(d) && d >= 0 ? Numbers.Round2(d) : null;
        foreach (var row in rows)
        {
            if (row is null) continue;
            var name = (row.Name ?? "").Trim();
            if (name.Length == 0) continue;
            if (name.Length > 120) name = name[..120];
            var group = (row.Group ?? "").Trim();
            if (group.Length > 60) group = group[..60];
            var total = Amount(row.Total);
            var used = Amount(row.Used);
            var remaining = Amount(row.Remaining) ?? (total is not null && used is not null ? Numbers.Round2(Math.Max(0, total.Value - used.Value)) : null);
            var pct = row.UsedPercent is { } p && double.IsFinite(p)
                ? Math.Round(Math.Clamp(p, 0, 100), 1, MidpointRounding.AwayFromZero)
                : (total is > 0 && used is not null
                    ? Math.Round(Math.Clamp(used.Value / total.Value * 100, 0, 100), 1, MidpointRounding.AwayFromZero)
                    : (double?)null);
            list.Add(new DoubaoQuotaDetail
            {
                Category = Math.Clamp(row.Category, 0, 99),
                Group = group,
                Name = name,
                Total = total,
                Used = used,
                Remaining = remaining,
                UsedPercent = pct,
                EndTime = row.EndTime is > 0 ? row.EndTime : null,
                TimeType = Math.Clamp(row.TimeType, 0, 99),
            });
            if (list.Count >= 200) break;
        }
        return list;
    }

    public static List<DoubaoQuotaDetail> FromJson(JsonElement raw)
    {
        var rows = new List<DoubaoQuotaDetail>();
        if (raw.ValueKind != JsonValueKind.Array) return rows;
        foreach (var item in raw.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var row = new DoubaoQuotaDetail
            {
                Category = (int)(Long(item, "category") ?? 0),
                Group = Str(item, "group").Trim(),
                Name = Str(item, "name").Trim(),
                Total = Num(item, "total"),
                Used = Num(item, "used"),
                Remaining = Num(item, "remaining"),
                UsedPercent = Num(item, "used_percent"),
                EndTime = Long(item, "end_time"),
                TimeType = (int)(Long(item, "time_type") ?? 0),
            };
            if (row.Name.Length > 0) rows.Add(row);
        }
        return Clean(rows);
    }

    public Dictionary<string, object?> ToDict() => new()
    {
        ["category"] = Category,
        ["group"] = Group,
        ["name"] = Name,
        ["total"] = Total,
        ["used"] = Used,
        ["remaining"] = Remaining,
        ["used_percent"] = UsedPercent,
        ["end_time"] = EndTime,
        ["time_type"] = TimeType,
    };

    public static string Signature(IEnumerable<DoubaoQuotaDetail>? rows)
    {
        if (rows is null) return "";
        static string N(double? value) => value is { } d ? d.ToString("0.##", CultureInfo.InvariantCulture) : "-";
        return string.Join(";", rows.Select(row =>
            $"{row.Category}|{row.Group}|{row.Name}|{N(row.Total)}|{N(row.Used)}|{N(row.Remaining)}|{N(row.UsedPercent)}|{row.EndTime?.ToString(CultureInfo.InvariantCulture) ?? "-"}|{row.TimeType}"));
    }

    static string Str(JsonElement raw, string key)
    {
        if (!raw.TryGetProperty(key, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.ToString(),
            _ => "",
        };
    }

    static long? Long(JsonElement raw, string key)
    {
        if (!raw.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)) return n > 0 ? n : null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return d > 0 ? (long)Math.Round(d) : null;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var parsed)) return parsed > 0 ? parsed : null;
        return null;
    }

    static double? Num(JsonElement raw, string key)
    {
        if (!raw.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n)) return double.IsFinite(n) ? n : null;
        if (v.ValueKind == JsonValueKind.String)
        {
            var cleaned = (v.GetString() ?? "").Replace(",", "").Replace("，", "").Trim();
            if (double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed)) return parsed;
        }
        return null;
    }
}

public sealed class DoubaoBalance
{
    public double Points { get; set; }
    public List<DoubaoQuotaDetail> QuotaDetails { get; set; } = [];
}

public sealed class DoubaoUsageSyncResult
{
    public int Fetched { get; set; }
    public int Stored { get; set; }
    public bool AuthError { get; set; }
    public string? Error { get; set; }
}

/// <summary>豆包使用明细的本地缓存与合并。缓存文件按豆包账号独立存放。</summary>
public static class DoubaoUsageStore
{
    public const int KeepDays = 120;
    public const int MaxRecords = 2000;

    public static List<DoubaoUsageRecord> Load(string accountId, string? directory = null)
    {
        var path = AppPaths.DoubaoUsagePath(accountId, directory);
        if (!File.Exists(path)) return [];
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            return ParseRecords(doc.RootElement);
        }
        catch
        {
            return [];
        }
    }

    public static void Save(IReadOnlyList<DoubaoUsageRecord> records, string accountId, string? directory = null)
    {
        var path = AppPaths.DoubaoUsagePath(accountId, directory);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        var payload = records.Select(r => r.ToDict()).ToList();
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = false });
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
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

    public static List<DoubaoUsageRecord> MergeRecords(
        IReadOnlyList<DoubaoUsageRecord>? existing,
        IReadOnlyList<DoubaoUsageRecord>? incoming,
        long? nowMs = null)
    {
        var now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var minTs = now - (long)Math.Max(1, KeepDays) * 86_400_000L;
        var result = RustCore.Call("merge_doubao_usage_records", new
        {
            existing = (existing ?? []).Select(r => r.ToDict()).ToList(),
            incoming = (incoming ?? []).Select(r => r.ToDict()).ToList(),
            min_timestamp_ms = minTs,
            max_records = MaxRecords,
        });
        return ParseRecords(result);
    }

    internal static List<DoubaoUsageRecord> MergeAllRecords(
        IReadOnlyList<DoubaoUsageRecord>? existing,
        IReadOnlyList<DoubaoUsageRecord>? incoming)
    {
        var result = RustCore.Call("merge_doubao_usage_records", new
        {
            existing = (existing ?? []).Select(r => r.ToDict()).ToList(),
            incoming = (incoming ?? []).Select(r => r.ToDict()).ToList(),
            min_timestamp_ms = 0L,
            max_records = 10000,
        });
        return ParseRecords(result);
    }

    public static bool MergeIntoFile(
        IReadOnlyList<DoubaoUsageRecord> incoming,
        string accountId,
        string? directory = null,
        long? nowMs = null)
    {
        var aid = (accountId ?? "").Trim();
        if (aid.Length == 0 || incoming.Count == 0) return false;
        var existing = Load(aid, directory);
        var merged = MergeRecords(existing, incoming, nowMs);
        if (RecordsEqual(existing, merged)) return false;
        Save(merged, aid, directory);
        return merged.Count > 0;
    }

    public static List<SyncDoubaoUsage> Rows(AppConfig cfg, string? directory = null)
    {
        var rows = new List<SyncDoubaoUsage>();
        foreach (var acc in cfg.DoubaoAccounts)
        {
            var records = Load(acc.Id, directory);
            if (records.Count == 0) continue;
            rows.Add(new SyncDoubaoUsage { AccountId = acc.Id, Label = acc.DisplayLabel, Records = records });
        }
        return rows;
    }

    public static bool ApplyToFiles(IEnumerable<SyncDoubaoUsage>? rows, ISet<string> knownIds, string? directory = null)
    {
        if (rows is null) return false;
        var changed = false;
        foreach (var row in rows)
        {
            var aid = (row.AccountId ?? "").Trim();
            if (aid.Length == 0 || !knownIds.Contains(aid) || row.Records.Count == 0) continue;
            if (MergeIntoFile(row.Records, aid, directory)) changed = true;
        }
        return changed;
    }

    public static string Identity(IEnumerable<SyncDoubaoUsage>? rows)
    {
        if (rows is null) return "";
        var list = rows.Where(r => r.AccountId.Length > 0).OrderBy(r => r.AccountId, StringComparer.Ordinal).ToList();
        if (list.Count == 0) return "";
        return string.Join("|", list.Select(row =>
        {
            var recs = string.Join(",", row.Records
                .OrderByDescending(r => r.TimestampMs).ThenBy(r => r.Id, StringComparer.Ordinal)
                .Select(r => $"{r.Id}:{r.TimestampMs}:{r.Model}:{r.Title}"));
            return $"{row.AccountId}\n{row.Label}\n{recs}";
        }));
    }

    public static bool RecordsEqual(IReadOnlyList<DoubaoUsageRecord> left, IReadOnlyList<DoubaoUsageRecord> right)
    {
        if (left.Count != right.Count) return false;
        for (var i = 0; i < left.Count; i++)
            if (!left[i].SameAs(right[i])) return false;
        return true;
    }

    internal static List<DoubaoUsageRecord> ParseRecords(JsonElement array)
    {
        var records = new List<DoubaoUsageRecord>();
        if (array.ValueKind != JsonValueKind.Array) return records;
        foreach (var item in array.EnumerateArray())
        {
            var rec = DoubaoUsageRecord.FromJson(item);
            if (rec is not null) records.Add(rec);
        }
        return records;
    }
}
