using System.Globalization;

namespace CursorTokenCore;

/// <summary>
/// 云端明细的内存缓存。本机不再把 Cursor history/events 或豆包使用明细落盘：
/// 启动后从云端快照载入内存，新采集明细进入 pending 队列由同步流程增量上传。
/// </summary>
public static class CloudUsageCache
{
    sealed class UsageRow
    {
        public List<HistoryPoint> History { get; set; } = [];
        public List<UsageEvent> Events { get; set; } = [];
        public List<UsageEvent> TeamEvents { get; set; } = [];
        public bool IsEmpty => History.Count == 0 && Events.Count == 0 && TeamEvents.Count == 0;
    }

    sealed class DoubaoRow
    {
        public string Label { get; set; } = "";
        public List<DoubaoUsageRecord> Records { get; set; } = [];
    }

    public readonly record struct PendingState(int Generation, List<SyncUsage> Usage, List<SyncDoubaoUsage> DoubaoUsage);

    static readonly object Gate = new();
    static Dictionary<string, UsageRow> _usage = new(StringComparer.Ordinal);
    static Dictionary<string, DoubaoRow> _doubao = new(StringComparer.Ordinal);
    static Dictionary<string, UsageRow> _pendingUsage = new(StringComparer.Ordinal);
    static Dictionary<string, DoubaoRow> _pendingDoubao = new(StringComparer.Ordinal);
    static int _pendingGeneration;

    public static void Reset()
    {
        lock (Gate)
        {
            _usage.Clear();
            _doubao.Clear();
            _pendingUsage.Clear();
            _pendingDoubao.Clear();
            _pendingGeneration++;
        }
    }

    public static void Adopt(SyncSnapshot snapshot)
    {
        lock (Gate)
        {
            var pendingIds = _pendingUsage.Keys.Concat(_pendingDoubao.Keys).ToHashSet(StringComparer.Ordinal);
            var allowedUsage = snapshot.Accounts.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            allowedUsage.UnionWith(pendingIds);
            var currentUsage = _usage.Select(kv => new SyncUsage
            {
                AccountId = kv.Key,
                History = [.. kv.Value.History],
                Events = [.. kv.Value.Events],
                TeamEvents = [.. kv.Value.TeamEvents],
            }).ToList();
            var mergedUsage = AccountSync.MergeUsage(currentUsage, snapshot.Usage ?? [], new HashSet<string>(StringComparer.Ordinal)) ?? [];
            var nextUsage = new Dictionary<string, UsageRow>(StringComparer.Ordinal);
            foreach (var row in mergedUsage)
            {
                var aid = (row.AccountId ?? "").Trim();
                if (aid.Length == 0 || !allowedUsage.Contains(aid)) continue;
                var target = new UsageRow { History = row.History, Events = row.Events, TeamEvents = row.TeamEvents };
                if (!target.IsEmpty) nextUsage[aid] = target;
            }
            _usage = nextUsage;

            var allowedDoubao = snapshot.DoubaoAccounts?.Select(a => a.Id).ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in snapshot.DoubaoUsage ?? [])
                if (!string.IsNullOrWhiteSpace(row.AccountId)) allowedDoubao.Add(row.AccountId);
            allowedDoubao.UnionWith(pendingIds);
            var currentDoubao = _doubao.Select(kv => new SyncDoubaoUsage
            {
                AccountId = kv.Key,
                Label = kv.Value.Label,
                Records = [.. kv.Value.Records],
            }).ToList();
            var nextDoubao = new Dictionary<string, DoubaoRow>(StringComparer.Ordinal);
            foreach (var row in MergeDoubaoRows(currentDoubao, snapshot.DoubaoUsage ?? []))
            {
                var aid = (row.AccountId ?? "").Trim();
                if (aid.Length == 0 || !allowedDoubao.Contains(aid) || row.Records.Count == 0) continue;
                nextDoubao[aid] = new DoubaoRow { Label = row.Label, Records = row.Records };
            }
            _doubao = nextDoubao;
        }
    }

    public static void RecordHistory(string accountId, HistoryPoint point)
    {
        var aid = (accountId ?? "").Trim();
        if (aid.Length == 0) return;
        lock (Gate)
        {
            var row = _usage.TryGetValue(aid, out var existing) ? existing : new UsageRow();
            row.History = AccountSync.MergeHistory(row.History, [point]);
            _usage[aid] = row;
            var pending = _pendingUsage.TryGetValue(aid, out var p) ? p : new UsageRow();
            pending.History = AccountSync.MergeHistory(pending.History, [point]);
            _pendingUsage[aid] = pending;
            _pendingGeneration++;
        }
    }

    public static void RecordEvents(string accountId, bool teamScope, IEnumerable<UsageEvent> events, int? userId, long minTimestampMs)
    {
        var aid = (accountId ?? "").Trim();
        var incoming = events.ToList();
        if (aid.Length == 0 || incoming.Count == 0) return;
        lock (Gate)
        {
            var row = _usage.TryGetValue(aid, out var existing) ? existing : new UsageRow();
            var before = teamScope ? row.TeamEvents : row.Events;
            var merged = UsageEvents.Merge(before, incoming);
            if (!teamScope && userId is > 0)
            {
                var uid = userId.Value.ToString(CultureInfo.InvariantCulture);
                merged = merged.Where(e => e.OwningUser.Length == 0 || e.OwningUser == uid).ToList();
            }
            var next = UsageEvents.Prune(merged, minTimestampMs);
            var changed = next.Count != before.Count
                || next.Select(e => e.Id).Except(before.Select(e => e.Id), StringComparer.Ordinal).Any();
            if (!changed) return;
            if (teamScope) row.TeamEvents = next;
            else row.Events = next;
            _usage[aid] = row;
            var pending = _pendingUsage.TryGetValue(aid, out var p) ? p : new UsageRow();
            if (teamScope) pending.TeamEvents = UsageEvents.Merge(pending.TeamEvents, incoming);
            else pending.Events = UsageEvents.Merge(pending.Events, incoming);
            _pendingUsage[aid] = pending;
            _pendingGeneration++;
        }
    }

    public static int RecordDoubao(string accountId, string label, IEnumerable<DoubaoUsageRecord> records)
    {
        var aid = (accountId ?? "").Trim();
        var incoming = records.ToList();
        if (aid.Length == 0 || incoming.Count == 0)
            return DoubaoRecordCount(aid);
        lock (Gate)
        {
            var current = _doubao.TryGetValue(aid, out var row)
                ? new SyncDoubaoUsage { AccountId = aid, Label = row.Label, Records = row.Records }
                : null;
            var merged = MergeDoubaoRows(current is null ? [] : [current],
                [new SyncDoubaoUsage { AccountId = aid, Label = label, Records = incoming }]).FirstOrDefault()
                ?? new SyncDoubaoUsage { AccountId = aid, Label = label, Records = incoming };
            _doubao[aid] = new DoubaoRow { Label = string.IsNullOrWhiteSpace(merged.Label) ? (current?.Label ?? label) : merged.Label, Records = merged.Records };

            var pendingRow = _pendingDoubao.TryGetValue(aid, out var p)
                ? new SyncDoubaoUsage { AccountId = aid, Label = p.Label, Records = p.Records }
                : null;
            var pendingMerged = MergeDoubaoRows(pendingRow is null ? [] : [pendingRow],
                [new SyncDoubaoUsage { AccountId = aid, Label = label, Records = incoming }]).FirstOrDefault()
                ?? new SyncDoubaoUsage { AccountId = aid, Label = label, Records = incoming };
            _pendingDoubao[aid] = new DoubaoRow { Label = pendingMerged.Label, Records = pendingMerged.Records };
            _pendingGeneration++;
            return _doubao[aid].Records.Count;
        }
    }

    public static List<HistoryPoint> RecentHistory(int days, string? accountId, int maxPoints = 0)
    {
        var aid = (accountId ?? "").Trim();
        if (aid.Length == 0) return [];
        var cutoff = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - Math.Max(1, days) * 86400.0;
        List<HistoryPoint> points;
        lock (Gate)
            points = _usage.TryGetValue(aid, out var row) ? row.History.Where(p => p.Ts >= cutoff).OrderBy(p => p.Ts).ToList() : [];
        return maxPoints > 0 ? UsageHistory.Downsample(points, maxPoints) : points;
    }

    public static List<UsageEvent> Events(string accountId, bool teamScope = false)
    {
        var aid = (accountId ?? "").Trim();
        if (aid.Length == 0) return [];
        lock (Gate)
        {
            if (!_usage.TryGetValue(aid, out var row)) return [];
            return teamScope ? [.. row.TeamEvents] : [.. row.Events];
        }
    }

    public static List<DoubaoUsageRecord> DoubaoRecords(string accountId)
    {
        var aid = (accountId ?? "").Trim();
        if (aid.Length == 0) return [];
        lock (Gate)
            return _doubao.TryGetValue(aid, out var row) ? [.. row.Records] : [];
    }

    public static int DoubaoRecordCount(string accountId)
    {
        var aid = (accountId ?? "").Trim();
        if (aid.Length == 0) return 0;
        lock (Gate)
            return _doubao.TryGetValue(aid, out var row) ? row.Records.Count : 0;
    }

    public static PendingState PendingBatch()
    {
        lock (Gate)
        {
            var usage = _pendingUsage
                .Where(kv => kv.Value.History.Count > 0 || kv.Value.Events.Count > 0 || kv.Value.TeamEvents.Count > 0)
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new SyncUsage
                {
                    AccountId = kv.Key,
                    History = [.. kv.Value.History],
                    Events = [.. kv.Value.Events],
                    TeamEvents = [.. kv.Value.TeamEvents],
                }).ToList();
            var doubao = _pendingDoubao
                .Where(kv => kv.Value.Records.Count > 0)
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new SyncDoubaoUsage { AccountId = kv.Key, Label = kv.Value.Label, Records = [.. kv.Value.Records] })
                .ToList();
            return new PendingState(_pendingGeneration, usage, doubao);
        }
    }

    public static void AckPending(int generation)
    {
        lock (Gate)
        {
            if (generation != _pendingGeneration) return;
            _pendingUsage.Clear();
            _pendingDoubao.Clear();
        }
    }

    public static List<SyncDoubaoUsage> MergeDoubaoRows(IEnumerable<SyncDoubaoUsage> left, IEnumerable<SyncDoubaoUsage> right)
    {
        var rows = new Dictionary<string, SyncDoubaoUsage>(StringComparer.Ordinal);
        foreach (var src in left.Concat(right))
        {
            var aid = (src.AccountId ?? "").Trim();
            if (aid.Length == 0) continue;
            if (rows.TryGetValue(aid, out var prev))
            {
                var records = DoubaoUsageStore.MergeAllRecords(prev.Records, src.Records);
                var label = string.IsNullOrWhiteSpace(src.Label) ? prev.Label : src.Label;
                rows[aid] = new SyncDoubaoUsage { AccountId = aid, Label = label, Records = records };
            }
            else
            {
                rows[aid] = new SyncDoubaoUsage
                {
                    AccountId = aid,
                    Label = src.Label ?? "",
                    Records = [.. src.Records],
                };
            }
        }
        return rows.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value).ToList();
    }

    public static SyncSnapshot CurrentSnapshotForTests()
    {
        lock (Gate)
        {
            return new SyncSnapshot
            {
                Usage = _usage.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new SyncUsage
                {
                    AccountId = kv.Key,
                    History = [.. kv.Value.History],
                    Events = [.. kv.Value.Events],
                    TeamEvents = [.. kv.Value.TeamEvents],
                }).ToList(),
                DoubaoUsage = _doubao.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new SyncDoubaoUsage
                {
                    AccountId = kv.Key,
                    Label = kv.Value.Label,
                    Records = [.. kv.Value.Records],
                }).ToList(),
            };
        }
    }
}
