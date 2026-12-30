using System.Globalization;

namespace CursorTokenCore;

/// <summary>
/// 云端明细的轻量内存缓存。客户端只保留界面趋势（近 8 天）与增量采集所需水位；
/// 全量 events/豆包记录不再保留，采集到的增量进入 pending 队列上传后即释放。
/// </summary>
public static class CloudUsageCache
{
    public const int CacheHistoryDays = 8;
    public const int RecentHistoryDays = 7;

    public readonly record struct EventState(long WatermarkMs, string OwningUser);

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
    static Dictionary<string, UsageEventMeta> _eventMeta = new(StringComparer.Ordinal);
    static Dictionary<string, UsageRow> _pendingUsage = new(StringComparer.Ordinal);
    static Dictionary<string, DoubaoRow> _pendingDoubao = new(StringComparer.Ordinal);
    static int _pendingGeneration;
    static string _todayKey = "";
    static Dictionary<string, HashSet<string>> _todayCursor = new(StringComparer.Ordinal);
    static Dictionary<string, HashSet<string>> _todayDoubao = new(StringComparer.Ordinal);
    static Dictionary<string, int> _remoteTodayCursor = new(StringComparer.Ordinal);
    static Dictionary<string, int> _remoteTodayDoubao = new(StringComparer.Ordinal);

    static double CutoffTimestamp(int days = CacheHistoryDays) =>
        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - days * 86400.0;

    static (long StartMs, long EndMs) LocalTodayRange()
    {
        var start = DateTime.Today;
        return (new DateTimeOffset(start).ToUnixTimeMilliseconds(),
            new DateTimeOffset(start.AddDays(1)).ToUnixTimeMilliseconds());
    }

    static void EnsureTodayLocked()
    {
        var key = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (key == _todayKey) return;
        _todayKey = key;
        _todayCursor = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        _todayDoubao = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        _remoteTodayCursor = new Dictionary<string, int>(StringComparer.Ordinal);
        _remoteTodayDoubao = new Dictionary<string, int>(StringComparer.Ordinal);
    }

    static string EventDedupKey(UsageEvent ev) =>
        string.IsNullOrEmpty(ev.Id) ? $"{ev.TimestampMs}|{ev.Model}|{ev.Kind}|{ev.Tokens}" : ev.Id;

    static string DoubaoDedupKey(DoubaoUsageRecord rec) =>
        string.IsNullOrEmpty(rec.Id) ? $"{rec.TimestampMs}|{rec.Model}|{rec.Title}|{rec.CostText}" : rec.Id;

    static void AddTodayCursorDay(Dictionary<string, HashSet<string>> target, string accountId, IEnumerable<UsageEvent>? events, long startMs, long endMs)
    {
        if (string.IsNullOrEmpty(accountId) || events is null) return;
        foreach (var ev in events)
        {
            if (ev.TimestampMs < startMs || ev.TimestampMs >= endMs) continue;
            if (!target.TryGetValue(accountId, out var ids))
            {
                ids = new HashSet<string>(StringComparer.Ordinal);
                target[accountId] = ids;
            }
            ids.Add(EventDedupKey(ev));
        }
    }

    static void AddTodayDoubaoDay(Dictionary<string, HashSet<string>> target, string accountId, IEnumerable<DoubaoUsageRecord>? records, long startMs, long endMs)
    {
        if (string.IsNullOrEmpty(accountId) || records is null) return;
        foreach (var rec in records)
        {
            if (rec.TimestampMs < startMs || rec.TimestampMs >= endMs) continue;
            if (!target.TryGetValue(accountId, out var ids))
            {
                ids = new HashSet<string>(StringComparer.Ordinal);
                target[accountId] = ids;
            }
            ids.Add(DoubaoDedupKey(rec));
        }
    }

    static UsageEventMeta? MetaFromEvents(IEnumerable<UsageEvent> events)
    {
        long last = 0;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var ev in events)
        {
            if (ev.TimestampMs > last) last = ev.TimestampMs;
            if (!string.IsNullOrEmpty(ev.OwningUser))
                counts[ev.OwningUser] = counts.TryGetValue(ev.OwningUser, out var n) ? n + 1 : 1;
        }
        if (last <= 0 && counts.Count == 0) return null;
        var owner = counts
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key)
            .FirstOrDefault() ?? "";
        return new UsageEventMeta { LastTimestampMs = last, OwningUser = owner };
    }

    public static void Reset()
    {
        lock (Gate)
        {
            _usage.Clear();
            _eventMeta.Clear();
            _pendingUsage.Clear();
            _pendingDoubao.Clear();
            _pendingGeneration++;
            _todayKey = "";
            _todayCursor.Clear();
            _todayDoubao.Clear();
            _remoteTodayCursor.Clear();
            _remoteTodayDoubao.Clear();
        }
    }

    public static void Adopt(SyncSnapshot snapshot)
    {
        lock (Gate)
        {
            var cutoff = CutoffTimestamp();
            var pendingIds = _pendingUsage.Keys.Concat(_pendingDoubao.Keys).ToHashSet(StringComparer.Ordinal);
            var allowedUsage = snapshot.Accounts.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            allowedUsage.UnionWith(pendingIds);

            var nextUsage = new Dictionary<string, UsageRow>(StringComparer.Ordinal);
            var derivedMeta = new Dictionary<string, UsageEventMeta>(StringComparer.Ordinal);
            foreach (var row in snapshot.Usage ?? [])
            {
                var aid = (row.AccountId ?? "").Trim();
                if (aid.Length == 0 || !allowedUsage.Contains(aid)) continue;
                var history = row.History.Where(p => p.Ts >= cutoff).OrderBy(p => p.Ts).ToList();
                if (history.Count > 0)
                    nextUsage[aid] = new UsageRow { History = history };
                var meta = MetaFromEvents(row.Events);
                if (meta is not null) derivedMeta[aid] = meta;
            }
            foreach (var (aid, pending) in _pendingUsage)
            {
                if (!allowedUsage.Contains(aid)) continue;
                var history = pending.History.Where(p => p.Ts >= cutoff).ToList();
                if (history.Count == 0) continue;
                var row = nextUsage.TryGetValue(aid, out var existing) ? existing : new UsageRow();
                row.History = AccountSync.MergeHistory(row.History, history);
                nextUsage[aid] = row;
            }
            _usage = nextUsage;

            var nextMeta = new Dictionary<string, UsageEventMeta>(StringComparer.Ordinal);
            var sourceMeta = snapshot.EventMeta ?? derivedMeta;
            foreach (var (aid, meta) in sourceMeta)
                if (allowedUsage.Contains(aid)) nextMeta[aid] = meta;
            foreach (var aid in pendingIds)
            {
                if (!allowedUsage.Contains(aid) || nextMeta.ContainsKey(aid)) continue;
                if (_eventMeta.TryGetValue(aid, out var old)) nextMeta[aid] = old;
            }
            _eventMeta = nextMeta;

            // 侧边条「今日次数」玩法：全量明细不驻留，只累计当天去重后的计数；
            // lite 快照不含明细时保留已有本地计数，精确总数由明细查询接口补齐。
            EnsureTodayLocked();
            var (todayStart, todayEnd) = LocalTodayRange();
            foreach (var row in snapshot.Usage ?? [])
            {
                var aid = (row.AccountId ?? "").Trim();
                if (aid.Length == 0 || !allowedUsage.Contains(aid)) continue;
                AddTodayCursorDay(_todayCursor, aid, row.Events, todayStart, todayEnd);
            }
            foreach (var (aid, pending) in _pendingUsage)
            {
                if (!allowedUsage.Contains(aid)) continue;
                AddTodayCursorDay(_todayCursor, aid, pending.Events, todayStart, todayEnd);
            }
            foreach (var row in snapshot.DoubaoUsage ?? [])
            {
                var aid = (row.AccountId ?? "").Trim();
                if (aid.Length == 0) continue;
                AddTodayDoubaoDay(_todayDoubao, aid, row.Records, todayStart, todayEnd);
            }
            foreach (var (aid, pending) in _pendingDoubao)
            {
                AddTodayDoubaoDay(_todayDoubao, aid, pending.Records, todayStart, todayEnd);
            }
        }
    }

    /// <summary>用云端明细查询接口返回的当日精确次数更新，和本机已采集的当日计数取较大值。</summary>
    public static void SetRemoteTodayCounts(string? cursorAccountId, int cursorCount, string? doubaoAccountId, int doubaoCount)
    {
        lock (Gate)
        {
            EnsureTodayLocked();
            var cid = (cursorAccountId ?? "").Trim();
            if (cid.Length > 0) _remoteTodayCursor[cid] = Math.Max(0, cursorCount);
            var did = (doubaoAccountId ?? "").Trim();
            if (did.Length > 0) _remoteTodayDoubao[did] = Math.Max(0, doubaoCount);
        }
    }

    public static void RecordHistory(string accountId, HistoryPoint point)
    {
        var aid = (accountId ?? "").Trim();
        if (aid.Length == 0) return;
        var cutoff = CutoffTimestamp();
        lock (Gate)
        {
            var row = _usage.TryGetValue(aid, out var existing) ? existing : new UsageRow();
            row.History = AccountSync.MergeHistory(row.History, [point]).Where(p => p.Ts >= cutoff).ToList();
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
        var uid = userId is > 0 ? userId.Value.ToString(CultureInfo.InvariantCulture) : "";
        var filtered = events.Where(ev =>
            ev.TimestampMs >= minTimestampMs
            && (teamScope || userId is null || ev.OwningUser.Length == 0 || ev.OwningUser == uid)).ToList();
        if (aid.Length == 0 || filtered.Count == 0) return;
        lock (Gate)
        {
            if (!teamScope)
            {
                EnsureTodayLocked();
                var (todayStart, todayEnd) = LocalTodayRange();
                AddTodayCursorDay(_todayCursor, aid, filtered, todayStart, todayEnd);
            }
            if (teamScope)
            {
                var pending = _pendingUsage.TryGetValue(aid, out var p) ? p : new UsageRow();
                var beforeTeam = pending.TeamEvents;
                var mergedTeam = UsageEvents.Merge(beforeTeam, filtered);
                if (mergedTeam.Count == beforeTeam.Count) return;
                pending.TeamEvents = mergedTeam;
                _pendingUsage[aid] = pending;
                _pendingGeneration++;
                return;
            }
            var row = _pendingUsage.TryGetValue(aid, out var existing) ? existing : new UsageRow();
            var before = row.Events;
            var merged = UsageEvents.Merge(before, filtered);
            var pendingChanged = merged.Count != before.Count;
            _eventMeta.TryGetValue(aid, out var oldMeta);
            var meta = oldMeta is null
                ? new UsageEventMeta()
                : new UsageEventMeta { LastTimestampMs = oldMeta.LastTimestampMs, OwningUser = oldMeta.OwningUser };
            var maxTs = filtered.Max(e => e.TimestampMs);
            if (maxTs > meta.LastTimestampMs) meta.LastTimestampMs = maxTs;
            if (uid.Length > 0) meta.OwningUser = uid;
            var metaChanged = oldMeta is null
                || meta.LastTimestampMs != oldMeta.LastTimestampMs
                || meta.OwningUser != oldMeta.OwningUser;
            if (pendingChanged)
            {
                row.Events = merged;
                _pendingUsage[aid] = row;
                _pendingGeneration++;
            }
            if (metaChanged) _eventMeta[aid] = meta;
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
            EnsureTodayLocked();
            var (todayStart, todayEnd) = LocalTodayRange();
            AddTodayDoubaoDay(_todayDoubao, aid, incoming, todayStart, todayEnd);
            var pendingRow = _pendingDoubao.TryGetValue(aid, out var p)
                ? new SyncDoubaoUsage { AccountId = aid, Label = p.Label, Records = p.Records }
                : null;
            var pendingMerged = MergeDoubaoRows(pendingRow is null ? [] : [pendingRow],
                [new SyncDoubaoUsage { AccountId = aid, Label = label, Records = incoming }]).FirstOrDefault()
                ?? new SyncDoubaoUsage { AccountId = aid, Label = label, Records = incoming };
            _pendingDoubao[aid] = new DoubaoRow { Label = pendingMerged.Label, Records = pendingMerged.Records };
            _pendingGeneration++;
            return pendingMerged.Records.Count;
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

    public static EventState GetEventState(string accountId)
    {
        var aid = (accountId ?? "").Trim();
        if (aid.Length == 0) return new EventState(0, "");
        lock (Gate)
            return _eventMeta.TryGetValue(aid, out var meta)
                ? new EventState(meta.LastTimestampMs, meta.OwningUser ?? "")
                : new EventState(0, "");
    }

    public static int TodayCursorCount(string? accountId)
    {
        var aid = (accountId ?? "").Trim();
        if (aid.Length == 0) return 0;
        lock (Gate)
        {
            EnsureTodayLocked();
            var local = _todayCursor.TryGetValue(aid, out var ids) ? ids.Count : 0;
            var remote = _remoteTodayCursor.TryGetValue(aid, out var n) ? n : 0;
            return Math.Max(local, remote);
        }
    }

    public static int TodayDoubaoCount(string? accountId)
    {
        var aid = (accountId ?? "").Trim();
        if (aid.Length == 0) return 0;
        lock (Gate)
        {
            EnsureTodayLocked();
            var local = _todayDoubao.TryGetValue(aid, out var ids) ? ids.Count : 0;
            var remote = _remoteTodayDoubao.TryGetValue(aid, out var n) ? n : 0;
            return Math.Max(local, remote);
        }
    }

    public static List<DoubaoUsageRecord> DoubaoRecords(string accountId)
    {
        var aid = (accountId ?? "").Trim();
        if (aid.Length == 0) return [];
        lock (Gate)
            return _pendingDoubao.TryGetValue(aid, out var row) ? [.. row.Records] : [];
    }

    public static int DoubaoRecordCount(string accountId)
    {
        var aid = (accountId ?? "").Trim();
        if (aid.Length == 0) return 0;
        lock (Gate)
            return _pendingDoubao.TryGetValue(aid, out var row) ? row.Records.Count : 0;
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
                DoubaoUsage = _pendingDoubao.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new SyncDoubaoUsage
                {
                    AccountId = kv.Key,
                    Label = kv.Value.Label,
                    Records = [.. kv.Value.Records],
                }).ToList(),
            };
        }
    }
}
