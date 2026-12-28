using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CursorTokenCore;

public sealed record CursorIdeSession(
    string AccessToken,
    string RefreshToken,
    string AuthId,
    string AccountId,
    string Email);

public sealed class CursorSessionExchangeException : Exception
{
    public bool IsAuthFailure { get; }

    public CursorSessionExchangeException(string message, bool authFailure) : base(message)
    {
        IsAuthFailure = authFailure;
    }
}

/// <summary>
/// 把网页/号池里的 WorkosCursorSessionToken 兑换成 Gork Build 客户端可用的完整 IDE 会话：
/// CSRF → loginDeepCallbackControl → auth/poll，再生成整份 cursorAuth/* 快照。
/// </summary>
public static class CursorSessionExchange
{
    const string CsrfUrl = "https://cursor.com/api/csrf-token";
    const string CallbackUrl = "https://cursor.com/api/auth/loginDeepCallbackControl";
    const string PollBaseUrl = "https://api2.cursor.sh/auth/poll";
    const string BrowserUa =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) "
        + "Chrome/137.0.0.0 Safari/537.36";
    const string PollUa =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) "
        + "Cursor/0.48.6 Chrome/132.0.6834.210 Electron/34.3.4 Safari/537.36";

    public static string SessionCookieValue(string? rawToken)
    {
        var text = (rawToken ?? "").Trim();
        const string cookieName = "WorkosCursorSessionToken=";
        var marker = text.IndexOf(cookieName, StringComparison.Ordinal);
        if (marker >= 0)
        {
            text = text[(marker + cookieName.Length)..];
            var semi = text.IndexOf(';');
            if (semi >= 0) text = text[..semi];
        }
        text = text.Replace("%3A%3A", "::", StringComparison.Ordinal)
            .Replace("%3a%3a", "::", StringComparison.Ordinal)
            .Trim();
        string jwt;
        try { jwt = Token.ExtractJwt(text); } catch { return ""; }
        if (!Token.LooksLikeJwt(jwt)) return "";
        var uid = "";
        try { uid = Token.AccountId(text); } catch { }
        if (string.IsNullOrWhiteSpace(uid) || uid.StartsWith("tok_", StringComparison.Ordinal)) return "";
        return text.Contains("::", StringComparison.Ordinal) ? text : $"{uid}::{jwt}";
    }

    public static async Task<CursorIdeSession> ExchangeAsync(
        string sessionToken,
        string? email = null,
        HttpClient? httpClient = null,
        double timeoutSeconds = 20,
        int maxAttempts = 14,
        double retryIntervalSeconds = 1.0,
        CancellationToken ct = default)
    {
        var cookieValue = SessionCookieValue(sessionToken);
        if (cookieValue.Length == 0)
            throw new CursorSessionExchangeException("该账号的 Token 不是有效的 Gork Build 登录会话，无法兑换 IDE 登录态。", false);

        var verifier = RandomVerifier();
        var challenge = Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(verifier)));
        var pollUuid = Guid.NewGuid().ToString("D");
        var referer = $"https://cursor.com/cn/loginDeepControl?challenge={Uri.EscapeDataString(challenge)}&uuid={pollUuid}&mode=login";
        var baseCookie = $"WorkosCursorSessionToken={cookieValue}; NEXT_LOCALE=cn";

        using var ownedHttp = httpClient is null ? new HttpClient() : null;
        var http = httpClient ?? ownedHttp!;
        var timeout = Math.Max(1, timeoutSeconds);

        // 1) CSRF
        var csrfResp = await HttpAsync(http, HttpMethod.Get, CsrfUrl, new Dictionary<string, string>
        {
            ["accept"] = "application/json, text/plain, */*",
            ["origin"] = "https://cursor.com",
            ["referer"] = "https://cursor.com/",
            ["user-agent"] = BrowserUa,
            ["Cookie"] = baseCookie,
        }, null, timeout, ct);
        if (csrfResp.Status == 0)
            throw new CursorSessionExchangeException("连接 Gork Build 失败：" + csrfResp.Error, false);
        if (csrfResp.Status is 401 or 403)
            throw new CursorSessionExchangeException($"Gork Build 拒绝了这个账号的登录态（HTTP {csrfResp.Status}），请重新登录该账号。", true);
        if (csrfResp.Status != 200)
            throw new CursorSessionExchangeException($"获取 CSRF 失败（HTTP {csrfResp.Status}）", false);

        var csrf = JsonString(csrfResp.Text, "token");
        if (csrf.Length == 0) csrf = JsonString(csrfResp.Text, "csrfToken");
        if (csrf.Length == 0)
            throw new CursorSessionExchangeException("Gork Build 没有返回 CSRF token，账号登录态可能已失效，请重新登录。", true);

        // 2) loginDeepCallbackControl
        var callbackBody = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["uuid"] = pollUuid,
            ["challenge"] = challenge,
        });
        var callbackResp = await HttpAsync(http, HttpMethod.Post, CallbackUrl, new Dictionary<string, string>
        {
            ["accept"] = "*/*",
            ["origin"] = "https://cursor.com",
            ["referer"] = referer,
            ["user-agent"] = BrowserUa,
            ["x-csrf-token"] = csrf,
            ["Cookie"] = $"{baseCookie}; csrf-token={csrf}",
        }, callbackBody, timeout, ct);
        if (callbackResp.Status == 0)
            throw new CursorSessionExchangeException("连接 Gork Build 失败：" + callbackResp.Error, false);
        if (callbackResp.Status is 401 or 403)
        {
            if (callbackResp.Text.Contains("FRESH_SIGN_IN_REQUIRED", StringComparison.Ordinal))
                throw new CursorSessionExchangeException("该账号的 Gork Build 网页登录态已过期，需要重新登录该账号一次才能取得 IDE 登录态。", true);
            throw new CursorSessionExchangeException($"Gork Build 拒绝兑换 IDE 登录态（HTTP {callbackResp.Status}），请重新登录该账号。", true);
        }
        if (callbackResp.Status is not (200 or 204))
            throw new CursorSessionExchangeException($"loginDeepCallbackControl 失败（HTTP {callbackResp.Status}）", false);

        // 3) auth/poll
        var pollUrl = $"{PollBaseUrl}?uuid={Uri.EscapeDataString(pollUuid)}&verifier={Uri.EscapeDataString(verifier)}";
        var lastBody = "";
        for (var attempt = 0; attempt <= maxAttempts; attempt++)
        {
            var resp = await HttpAsync(http, HttpMethod.Get, pollUrl, new Dictionary<string, string>
            {
                ["User-Agent"] = PollUa,
                ["origin"] = "vscode-file://vscode-app",
                ["x-ghost-mode"] = "true",
                ["accept"] = "*/*",
            }, null, timeout, ct);
            lastBody = resp.Text;
            if (resp.Status is 401 or 403)
                throw new CursorSessionExchangeException($"兑换结果被 Gork Build 拒绝（HTTP {resp.Status}），请重新登录该账号。", true);
            if (resp.Status == 200 && !string.IsNullOrWhiteSpace(resp.Text))
            {
                var access = JsonString(resp.Text, "accessToken").Trim();
                var authId = JsonString(resp.Text, "authId").Trim();
                if (access.Length > 0 && authId.Length > 0)
                {
                    var refreshRaw = JsonString(resp.Text, "refreshToken").Trim();
                    var refresh = refreshRaw.Contains("::", StringComparison.Ordinal)
                        ? refreshRaw[(refreshRaw.LastIndexOf("::", StringComparison.Ordinal) + 2)..]
                        : refreshRaw;
                    var jwt = SafeExtractJwt(access);
                    var uid = "";
                    try { uid = Token.AccountId(jwt); } catch { }
                    var shortId = uid.Length > 0 ? uid : authId[(authId.LastIndexOf('|') + 1)..];
                    var claimEmail = "";
                    try { claimEmail = Token.JwtClaim(jwt, "email").Trim(); } catch { }
                    var resolvedEmail = CursorAuth.LooksLikeEmail(claimEmail)
                        ? claimEmail
                        : (CursorAuth.LooksLikeEmail(email) ? email!.Trim() : "");
                    return new CursorIdeSession(
                        string.IsNullOrEmpty(jwt) ? access : jwt,
                        refresh.Length == 0 ? (string.IsNullOrEmpty(jwt) ? access : jwt) : refresh,
                        authId,
                        shortId,
                        resolvedEmail);
                }
            }
            if (attempt < maxAttempts)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(0.05, retryIntervalSeconds)), ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            }
        }
        var snippet = lastBody.Length > 80 ? lastBody[..80].Replace("\n", " ") : lastBody.Replace("\n", " ");
        throw new CursorSessionExchangeException(
            "兑换 IDE 登录态超时（auth/poll 未返回 accessToken）" + (snippet.Length == 0 ? "" : "：" + snippet), false);
    }

    /// <summary>用兑换到的 IDE 会话生成一份完整快照；Windows 下优先按 Cursor safeStorage 格式加密 token。</summary>
    public static Dictionary<string, string> BuildSnapshot(
        CursorIdeSession session,
        Account account,
        string? displayName = null,
        string? membershipType = null,
        string? stateDbPath = null)
    {
        var jwt = SafeExtractJwt(session.AccessToken);
        if (!Token.LooksLikeJwt(jwt)) jwt = session.AccessToken.Trim();
        var claimsEmail = "";
        try { claimsEmail = Token.JwtClaim(jwt, "email").Trim(); } catch { }
        var resolvedEmail = CursorAuth.LooksLikeEmail(claimsEmail)
            ? claimsEmail
            : (CursorAuth.LooksLikeEmail(session.Email)
                ? session.Email.Trim()
                : (CursorAuth.LooksLikeEmail(account.Email) ? account.Email.Trim() : ""));
        var authId = session.AuthId.Trim();
        if (authId.Length == 0)
        {
            try { authId = Token.JwtSubject(jwt).Trim(); } catch { }
        }
        var name = new[] { displayName ?? "", account.Label, resolvedEmail, "Gork Build" }
            .Select(s => (s ?? "").Trim())
            .FirstOrDefault(s => s.Length > 0) ?? "Gork Build";
        var (plan, status) = CursorAuth.StripePlan(membershipType ?? account.MembershipType);
        var refresh = string.IsNullOrWhiteSpace(session.RefreshToken) ? jwt : session.RefreshToken.Trim();
        var snapshot = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["cursorAuth/accessToken"] = CursorSafeStorage.ProtectIfPossible(jwt, stateDbPath),
            ["cursorAuth/refreshToken"] = CursorSafeStorage.ProtectIfPossible(refresh, stateDbPath),
            ["cursorAuth/cachedSignUpType"] = "Auth_0",
            ["cursorAuth/hasInvalidatedMembershipForUnifiedSemanticsV2"] = "true",
            ["cursorAuth/onboardingDate"] = "2025-10-20T00:54:35.932Z",
            ["cursorAuth/storedServerBackendUrl"] = "https://api2.cursor.sh",
            ["cursorAuth/stripeMembershipAuthId"] = authId,
            ["cursorAuth/stripeMembershipType"] = plan,
            ["cursorAuth/stripeSubscriptionStatus"] = plan.Length == 0 ? "" : status,
            ["cursorAuth/userId"] = authId.StartsWith("auth0|", StringComparison.Ordinal) ? authId : "auth0|" + authId,
        };
        if (resolvedEmail.Length > 0) snapshot["cursorAuth/cachedEmail"] = resolvedEmail;
        if (authId.Length > 0)
        {
            snapshot["glass.lastSignedInAuthId"] = authId;
            snapshot["cursorAuth/cachedScopedProfile"] = JsonSerializer.Serialize(
                new SortedDictionary<string, string>(StringComparer.Ordinal)
                {
                    ["authId"] = authId,
                    ["displayName"] = name,
                },
                new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }
        return snapshot;
    }

    public static Dictionary<string, string> BuildSnapshotFromSessionToken(string sessionJwt, Account account, string? stateDbPath = null)
    {
        var jwt = SafeExtractJwt(sessionJwt);
        if (!Token.LooksLikeJwt(jwt)) jwt = sessionJwt.Trim();
        var authId = "";
        try { authId = Token.JwtSubject(jwt); } catch { }
        var email = "";
        try { email = Token.JwtClaim(jwt, "email"); } catch { }
        return BuildSnapshot(new CursorIdeSession(jwt, jwt, authId, account.Id, email), account, stateDbPath: stateDbPath);
    }

    static string SafeExtractJwt(string token)
    {
        try { return Token.ExtractJwt(token ?? ""); } catch { return ""; }
    }

    static string RandomVerifier()
    {
        var bytes = RandomNumberGenerator.GetBytes(48);
        var b64 = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return b64[..Math.Min(64, b64.Length)];
    }

    static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static string JsonString(string json, string key)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(key, out var value)
                && value.ValueKind == JsonValueKind.String)
                return value.GetString() ?? "";
        }
        catch { }
        return "";
    }

    static async Task<(int Status, string Text, string Error)> HttpAsync(
        HttpClient http,
        HttpMethod method,
        string url,
        Dictionary<string, string> headers,
        string? body,
        double timeoutSeconds,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Version = HttpVersion.Version11;
        request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        foreach (var (key, value) in headers)
            request.Headers.TryAddWithoutValidation(key, value);
        if (body is not null)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutCts.Token);
            var text = await response.Content.ReadAsStringAsync(timeoutCts.Token);
            return ((int)response.StatusCode, text, "");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (0, "", "请求超时");
        }
        catch (Exception ex)
        {
            return (0, "", ex.Message);
        }
    }
}