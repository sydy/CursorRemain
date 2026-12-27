using System.Text;
using System.Text.Json;

namespace CursorTokenCore;

public sealed class LegacyDetailsBatch
{
    public List<SyncUsage> Usage { get; } = [];
    public List<SyncDoubaoUsage> DoubaoUsage { get; } = [];
    public List<string> Files { get; } = [];
    public bool IsEmpty => Files.Count == 0 || (Usage.All(r => r.History.Count == 0 && r.Events.Count == 0 && r.TeamEvents.Count == 0)
        && DoubaoUsage.All(r => r.Records.Count == 0));
}

/// <summary>
/// 把旧版本地明细文件收拢成一次增量上传批次；上传成功后由调用方删除这些文件。
/// 新版本不再把明细写入本机磁盘。
/// </summary>
public static class LegacyUsageMigration
{
    public static LegacyDetailsBatch Collect(AppConfig cfg, string? directory = null)
    {
        var batch = new LegacyDetailsBatch();
        var dir = AppPaths.ConfigDirectory(directory);
        if (!Directory.Exists(dir)) return batch;

        var cursorBySafe = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var acc in cfg.CursorAccounts)
        {
            var safe = Token.SafeAccountId(acc.Id);
            if (safe.Length > 0) cursorBySafe[safe] = acc.Id;
        }
        var doubaoBySafe = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var acc in cfg.DoubaoAccounts)
        {
            var safe = Token.SafeAccountId(acc.Id);
            if (safe.Length > 0) doubaoBySafe[safe] = acc.Id;
        }

        var usage = new Dictionary<string, SyncUsage>(StringComparer.Ordinal);
        var doubao = new Dictionary<string, SyncDoubaoUsage>(StringComparer.Ordinal);

        SyncUsage UsageRow(string aid)
        {
            if (!usage.TryGetValue(aid, out var row))
            {
                row = new SyncUsage { AccountId = aid };
                usage[aid] = row;
            }
            return row;
        }

        SyncDoubaoUsage DoubaoRow(string aid)
        {
            if (!doubao.TryGetValue(aid, out var row))
            {
                row = new SyncDoubaoUsage { AccountId = aid, Label = "" };
                doubao[aid] = row;
            }
            return row;
        }

        string? MapCursor(string rawName)
        {
            var name = rawName.Trim();
            if (name.Length == 0) return null;
            if (cursorBySafe.TryGetValue(name, out var mapped)) return mapped;
            if (cfg.CursorAccounts.Any(a => string.Equals(a.Id, name, StringComparison.Ordinal))) return name;
            return null;
        }

        string? MapDoubao(string rawName)
        {
            var name = rawName.Trim();
            if (name.Length == 0) return null;
            if (doubaoBySafe.TryGetValue(name, out var mapped)) return mapped;
            if (cfg.DoubaoAccounts.Any(a => string.Equals(a.Id, name, StringComparison.Ordinal))) return name;
            return null;
        }

        try
        {
            foreach (var path in Directory.GetFiles(dir))
            {
                var name = Path.GetFileName(path);
                if (name.StartsWith("usage_history", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
                {
                    string? aid;
                    if (name.Equals("usage_history.jsonl", StringComparison.OrdinalIgnoreCase))
                        aid = cfg.ActiveAccount?.Id;
                    else
                    {
                        var raw = name["usage_history.".Length..^".jsonl".Length];
                        aid = MapCursor(raw);
                    }
                    if (!string.IsNullOrWhiteSpace(aid))
                    {
                        var row = UsageRow(aid);
                        foreach (var line in UsageHistory.EnumerateFileLinesSafe(path))
                        {
                            var point = UsageHistory.ParseLine(line);
                            if (point is not null) row.History.Add(point);
                        }
                    }
                    batch.Files.Add(path);
                    continue;
                }
                if (name.StartsWith("usage_events.", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
                {
                    var team = name.EndsWith(".team.jsonl", StringComparison.OrdinalIgnoreCase);
                    var raw = name["usage_events.".Length..^(team ? ".team.jsonl".Length : ".jsonl".Length)];
                    var aid = MapCursor(raw);
                    if (!string.IsNullOrWhiteSpace(aid))
                    {
                        var row = UsageRow(aid);
                        foreach (var line in UsageHistory.EnumerateFileLinesSafe(path))
                        {
                            if (string.IsNullOrWhiteSpace(line)) continue;
                            try
                            {
                                var ev = UsageEvents.FromDict(JsonBag.Parse(line));
                                if (ev is null) continue;
                                if (team) row.TeamEvents.Add(ev);
                                else row.Events.Add(ev);
                            }
                            catch { }
                        }
                    }
                    batch.Files.Add(path);
                    continue;
                }
                if (name.StartsWith("doubao_usage", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    string? aid;
                    if (name.Equals("doubao_usage.json", StringComparison.OrdinalIgnoreCase))
                        aid = cfg.ActiveDoubaoAccount?.Id;
                    else
                    {
                        var raw = name["doubao_usage.".Length..^".json".Length];
                        aid = MapDoubao(raw) ?? (raw.Length > 0 ? raw : null);
                    }
                    if (!string.IsNullOrWhiteSpace(aid))
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                            if (doc.RootElement.ValueKind == JsonValueKind.Array)
                            {
                                var row = DoubaoRow(aid);
                                foreach (var item in doc.RootElement.EnumerateArray())
                                {
                                    var rec = DoubaoUsageRecord.FromJson(item);
                                    if (rec is not null) row.Records.Add(rec);
                                }
                            }
                        }
                        catch { }
                    }
                    batch.Files.Add(path);
                }
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }

        foreach (var row in usage.Values)
        {
            row.History = AccountSync.MergeHistory([], row.History);
            row.Events = UsageEvents.Merge([], row.Events);
            row.TeamEvents = UsageEvents.Merge([], row.TeamEvents);
            if (row.History.Count > 0 || row.Events.Count > 0 || row.TeamEvents.Count > 0)
                batch.Usage.Add(row);
        }
        foreach (var row in doubao.Values)
        {
            row.Records = DoubaoUsageStore.MergeAllRecords([], row.Records);
            if (row.Records.Count > 0) batch.DoubaoUsage.Add(row);
        }
        batch.Usage.Sort((a, b) => string.CompareOrdinal(a.AccountId, b.AccountId));
        batch.DoubaoUsage.Sort((a, b) => string.CompareOrdinal(a.AccountId, b.AccountId));
        return batch;
    }

    public static void DeleteFiles(IEnumerable<string> files)
    {
        foreach (var path in files)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception ex) { CrashLog.Write(ex); }
        }
    }
}
