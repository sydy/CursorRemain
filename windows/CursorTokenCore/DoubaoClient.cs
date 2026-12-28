using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace CursorTokenCore;

public sealed class DoubaoQuotaResult
{
    public UsageSnapshot? Snapshot { get; }
    public string? Error { get; }
    public bool AuthError { get; }

    public DoubaoQuotaResult(UsageSnapshot? snapshot, string? error, bool authError)
    {
        Snapshot = snapshot;
        Error = error;
        AuthError = authError;
    }
}

/// <summary>
/// Doubao quota client (option A: plain HTTP). The endpoint has no public docs:
/// HTTP status is always 200, success is decided by the body's <c>code</c>.
/// </summary>
/// <summary>Identity parsed from Doubao's web SSR (all fields may be empty).</summary>
public sealed record DoubaoIdentity(string Name, string AvatarUrl, string UserId = "");

public sealed class DoubaoClient
{
    public const string QuotaUrl = "https://www.doubao.com/alice/commerce/sale/subscription/quota/summary/";
    /// <summary>Real remaining points (「可用额度」 page). Must keep <c>?aid=497858</c>, otherwise data is null.</summary>
    public const string BalanceUrl = "https://www.doubao.com/alice/commerce/sale/subscription/quota_balance/detail/?aid=497858";
    public const string BalanceReferer = "https://www.doubao.com/member/quota-balance-detail";
    public const string UsageTimelineUrl = "https://www.doubao.com/alice/commerce/usage/timeline/?aid=497858";
    public const string UsageAid = "497858";
    public const int UsagePageSize = 50;
    /// <summary>Chat page. Doubao has no separate subscription page: the SSR payload here also carries the account name.</summary>
    public const string SubscriptionUrl = "https://www.doubao.com/chat/";
    const string BrowserUserAgent = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
    public static readonly string Body = "{\"product_line\":\"membership\"}";

    readonly HttpClient _http;

    public DoubaoClient(HttpClient? http = null)
    {
        _http = http ?? new HttpClient(new HttpClientHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(60) };
    }

    public async Task<UsageSnapshot> FetchQuota(string rawCookie, double timeout = 20, CancellationToken ct = default)
    {
        var cookie = DoubaoCredentials.Normalize(rawCookie);
        if (cookie.Length == 0) throw new CursorApiException("未配置豆包 Cookie", 401);
        var payload = await RequestQuota(cookie, timeout, ct);
        var result = UsageParser.ParseDoubaoQuota(payload);
        if (result.Snapshot is not null) return result.Snapshot;
        throw new CursorApiException(result.Error ?? "查询失败：接口返回格式异常", result.AuthError ? 401 : null);
    }

    /// <summary>Fetch real remaining points and unexpired quota grants from Doubao's quota_balance/detail endpoint (not estimated).</summary>
    public async Task<DoubaoBalance> FetchAvailablePoints(string rawCookie, double timeout = 20, CancellationToken ct = default)
    {
        var cookie = DoubaoCredentials.Normalize(rawCookie);
        if (cookie.Length == 0) throw new CursorApiException("未配置豆包 Cookie", 401);
        var payload = await RequestBalance(cookie, timeout, ct);
        var parsed = RustCore.Call("parse_doubao_balance", new { payload = payload.RawElement });
        if (parsed.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True
            && parsed.TryGetProperty("points", out var pts) && pts.ValueKind == JsonValueKind.Number)
        {
            var details = parsed.TryGetProperty("quota_details", out var qd)
                ? DoubaoQuotaDetail.FromJson(qd)
                : [];
            return new DoubaoBalance { Points = pts.GetDouble(), QuotaDetails = details };
        }
        var error = parsed.TryGetProperty("error", out var ee) && ee.ValueKind == JsonValueKind.String
            ? (ee.GetString() ?? "查询可用积分失败")
            : "查询可用积分失败";
        var auth = parsed.TryGetProperty("auth_error", out var ae) && ae.ValueKind == JsonValueKind.True;
        throw new CursorApiException(error, auth ? 401 : null);
    }

    /// <summary>抓取「豆包使用明细」并合并到云端内存缓存。分别拉取订阅(3)与活动赠送(7)两类额度来源。</summary>
    public async Task<DoubaoUsageSyncResult> FetchUsageDetails(
        string rawCookie,
        string accountId,
        double timeout = 20,
        CancellationToken ct = default,
        string label = "")
    {
        var cookie = DoubaoCredentials.Normalize(rawCookie);
        if (cookie.Length == 0)
            return new DoubaoUsageSyncResult { AuthError = true, Error = "未配置豆包 Cookie" };
        var all = new List<DoubaoUsageRecord>();
        var errors = new List<string>();
        var authError = false;
        var fetched = 0;
        foreach (var category in new[] { 3, 7 })
        {
            var cursor = "";
            var pages = 0;
            while (pages < 60)
            {
                pages++;
                JsonBag payload;
                try
                {
                    payload = await RequestUsageTimeline(cookie, category, cursor, timeout, ct);
                }
                catch (CursorApiException err)
                {
                    if (err.IsAuthError) authError = true;
                    errors.Add(err.Message);
                    break;
                }
                catch (Exception ex)
                {
                    errors.Add(ex.Message);
                    break;
                }
                if (payload.IsEmpty)
                {
                    errors.Add("查询失败：接口返回格式异常");
                    break;
                }
                var parsed = RustCore.Call("parse_doubao_usage_timeline", new
                {
                    payload = payload.RawElement,
                    category,
                });
                var ok = parsed.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                if (!ok)
                {
                    if (parsed.TryGetProperty("auth_error", out var ae) && ae.ValueKind == JsonValueKind.True) authError = true;
                    var err = parsed.TryGetProperty("error", out var ee) && ee.ValueKind == JsonValueKind.String
                        ? (ee.GetString() ?? "查询失败")
                        : "查询失败";
                    errors.Add(err);
                    break;
                }
                if (parsed.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in entries.EnumerateArray())
                    {
                        var rec = DoubaoUsageRecord.FromJson(item);
                        if (rec is not null) { all.Add(rec); fetched++; }
                    }
                }
                var hasMore = parsed.TryGetProperty("has_more", out var hm) && hm.ValueKind == JsonValueKind.True;
                if (!hasMore) break;
                var next = parsed.TryGetProperty("next_cursor", out var nc) && nc.ValueKind == JsonValueKind.String
                    ? (nc.GetString() ?? "").Trim()
                    : "";
                if (next.Length == 0 || next == cursor) break;
                cursor = next;
            }
        }
        var stored = all.Count;
        var aid = (accountId ?? "").Trim();
        if (aid.Length > 0 && all.Count > 0)
            stored = CloudUsageCache.RecordDoubao(aid, label ?? "", all);
        else if (aid.Length > 0)
            stored = CloudUsageCache.DoubaoRecordCount(aid);
        return new DoubaoUsageSyncResult
        {
            Fetched = fetched,
            Stored = stored,
            AuthError = authError && all.Count == 0,
            Error = errors.Count > 0 ? string.Join("；", errors.Distinct().Take(3)) : null,
        };
    }

    internal async Task<JsonBag> RequestUsageTimeline(
        string cookie, int category, string cursor, double timeout, CancellationToken ct)
    {
        var body = new Dictionary<string, object> { ["page_size"] = UsagePageSize, ["category"] = category };
        if (!string.IsNullOrEmpty(cursor)) body["cursor"] = cursor;
        var bodyJson = JsonSerializer.Serialize(body);
        CursorApiException? last = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, UsageTimelineUrl);
                req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
                req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
                req.Headers.TryAddWithoutValidation("Origin", "https://www.doubao.com");
                req.Headers.TryAddWithoutValidation("Referer", "https://www.doubao.com/member/quota-usage-detail");
                req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
                req.Headers.TryAddWithoutValidation("Cookie", cookie);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(timeout));
                using var resp = await _http.SendAsync(req, cts.Token);
                var status = (int)resp.StatusCode;
                var text = await resp.Content.ReadAsStringAsync(cts.Token);
                if (status is 429 or >= 500)
                {
                    last = new CursorApiException($"HTTP {status}", status);
                    await Task.Delay(250 * (1 << attempt), ct);
                    continue;
                }
                if (status >= 400)
                    throw new CursorApiException($"HTTP {status}: {SafePrefix(text, 200)}", status);
                if (string.IsNullOrWhiteSpace(text)) return JsonBag.Null;
                try { return JsonBag.Parse(text); }
                catch { throw new CursorApiException("接口返回非 JSON"); }
            }
            catch (CursorApiException err)
            {
                if (err.Message.StartsWith("HTTP 4")) throw;
                last = err;
                if (attempt == 2) throw;
            }
            catch (Exception err) when (err is HttpRequestException or TaskCanceledException)
            {
                last = new CursorApiException(err is TaskCanceledException ? "请求超时" : "网络错误");
                if (attempt == 2) throw last;
                await Task.Delay(250 * (1 << attempt), ct);
            }
        }
        throw last ?? new CursorApiException("网络错误");
    }

    /// <summary>取账号真实用户名 + 头像：`/chat` 页面的 SSR 数据里带昵称与头像，取不到返回空值。</summary>
    public async Task<DoubaoIdentity> FetchAccountIdentity(string rawCookie, double timeout = 20, CancellationToken ct = default)
    {
        var cookie = DoubaoCredentials.Normalize(rawCookie);
        if (cookie.Length == 0) throw new CursorApiException("未配置豆包 Cookie", 401);
        using var req = new HttpRequestMessage(HttpMethod.Get, SubscriptionUrl);
        req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml");
        req.Headers.TryAddWithoutValidation("Origin", "https://www.doubao.com");
        req.Headers.TryAddWithoutValidation("Referer", "https://www.doubao.com/chat/");
        req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        req.Headers.TryAddWithoutValidation("Cookie", cookie);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeout));
        using var resp = await _http.SendAsync(req, cts.Token);
        var status = (int)resp.StatusCode;
        if (status is 401 or 403) throw new CursorApiException(DoubaoCredentials.AuthMessage, 401);
        if (status >= 400) throw new CursorApiException($"HTTP {status}", status);
        var html = await resp.Content.ReadAsStringAsync(cts.Token);
        if (html.Length == 0) return new DoubaoIdentity("", "", "");
        return new DoubaoIdentity(
            UsageParser.DoubaoAccountName(html),
            Account.SanitizeAvatarUrl(UsageParser.DoubaoAccountAvatar(html)),
            UsageParser.DoubaoAccountUserId(html));
    }

    /// <summary>Back-compat: name only.</summary>
    public async Task<string> FetchAccountName(string rawCookie, double timeout = 20, CancellationToken ct = default) =>
        (await FetchAccountIdentity(rawCookie, timeout, ct)).Name;

    /// <summary>
    /// Resolves the stable cross-device Doubao account id from SSR user_id.
    /// Returns null when the identity cannot be fetched or has no user id.
    /// </summary>
    public static string? ResolveCanonicalAccountId(string rawCookie, double timeout = 12)
    {
        try
        {
            var identity = Task.Run(() => new DoubaoClient().FetchAccountIdentity(rawCookie, timeout))
                .GetAwaiter().GetResult();
            var userId = (identity.UserId ?? "").Trim();
            if (userId.Length == 0) return null;
            var accountId = DoubaoCredentials.AccountIdFromUserId(userId);
            return DoubaoCredentials.IsValidAccountId(accountId) ? accountId : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Login probe only: any code other than 710012001 counts as logged in.</summary>
    public static async Task<bool> CookieIsLoggedIn(string cookie, double timeout = 12, CancellationToken ct = default)
    {
        var client = new DoubaoClient();
        try
        {
            var payload = await client.RequestQuota(DoubaoCredentials.Normalize(cookie), timeout, ct);
            return !UsageParser.ParseDoubaoQuota(payload).AuthError;
        }
        catch
        {
            return false;
        }
    }

    internal Task<JsonBag> RequestQuota(string cookie, double timeout, CancellationToken ct) =>
        RequestJsonPost(QuotaUrl, "https://www.doubao.com/chat/", "Mozilla/5.0 CursorRemain/1.0", cookie, timeout, ct);

    internal Task<JsonBag> RequestBalance(string cookie, double timeout, CancellationToken ct) =>
        RequestJsonPost(BalanceUrl, BalanceReferer, BrowserUserAgent, cookie, timeout, ct);

    internal async Task<JsonBag> RequestJsonPost(string url, string referer, string userAgent, string cookie, double timeout, CancellationToken ct)
    {
        CursorApiException? last = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, url);
                req.Content = new StringContent(Body, Encoding.UTF8, "application/json");
                req.Headers.TryAddWithoutValidation("Accept", "application/json");
                req.Headers.TryAddWithoutValidation("Origin", "https://www.doubao.com");
                req.Headers.TryAddWithoutValidation("Referer", referer);
                req.Headers.TryAddWithoutValidation("User-Agent", userAgent);
                req.Headers.TryAddWithoutValidation("Cookie", cookie);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(timeout));
                using var resp = await _http.SendAsync(req, cts.Token);
                var status = (int)resp.StatusCode;
                var text = await resp.Content.ReadAsStringAsync(cts.Token);
                if (status is 429 or >= 500)
                {
                    last = new CursorApiException($"HTTP {status}", status);
                    await Task.Delay(250 * (1 << attempt), ct);
                    continue;
                }
                if (status >= 400)
                    throw new CursorApiException($"HTTP {status}: {SafePrefix(text, 200)}", status);
                if (string.IsNullOrWhiteSpace(text)) return JsonBag.Null;
                try { return JsonBag.Parse(text); }
                catch { throw new CursorApiException("接口返回非 JSON"); }
            }
            catch (CursorApiException err)
            {
                if (err.Message.StartsWith("HTTP 4")) throw;
                last = err;
                if (attempt == 2) throw;
            }
            catch (Exception err) when (err is HttpRequestException or TaskCanceledException)
            {
                last = new CursorApiException(err is TaskCanceledException ? "请求超时" : "网络错误");
                if (attempt == 2) throw last;
                await Task.Delay(250 * (1 << attempt), ct);
            }
        }
        throw last ?? new CursorApiException("网络错误");
    }

    static string SafePrefix(string? text, int max)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var safe = new StringBuilder();
        foreach (var ch in text)
        {
            if (safe.Length >= max) break;
            safe.Append(ch < 128 && !char.IsControl(ch) ? ch : '?');
        }
        return safe.ToString();
    }
}
