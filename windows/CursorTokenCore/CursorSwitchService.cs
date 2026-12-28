using System.Text.Json;

namespace CursorTokenCore;

public sealed record CursorSwitchOutcome(
    bool Ok,
    string Message,
    string? InstallName = null,
    string PreviousSnapshot = "",
    string FinalSnapshot = "",
    bool Relaunched = false,
    bool Cancelled = false);

/// <summary>
/// Windows 端真实切换 Gork Build 登录态：先抓当前实时快照并回写账号，再为目标准备完整快照
/// （已存且新鲜 → 直接用；否则用网页/会话 Token 走 IDE 会话兑换），最后整表替换、校验并按需回滚。
/// </summary>
public static class CursorSwitchService
{
    public static async Task<CursorSwitchOutcome> SwitchAsync(
        Account target,
        AppConfig cfg,
        bool closeIfRunning = true,
        bool relaunch = true,
        TimeSpan? wait = null,
        IEnumerable<CursorInstall>? installs = null,
        HttpClient? httpClient = null,
        Action<AppConfig>? persist = null,
        Func<string?, string?, HttpClient?, CancellationToken, Task<CursorIdeSession>>? exchange = null,
        CancellationToken ct = default)
    {
        if (target is null || !target.IsCursor)
            return new CursorSwitchOutcome(false, "只能切换 Gork Build 账号。");
        var install = CursorAuth.ResolveTarget(installs ?? CursorAuth.FindInstalls());
        if (install is null)
            return new CursorSwitchOutcome(false, "未找到 Gork Build 状态库，请先至少启动并登录过一次 Gork Build。");
        var acc = cfg.Accounts.FirstOrDefault(a => a.Id == target.Id && a.IsCursor);
        if (acc is null)
            return new CursorSwitchOutcome(false, "账号不存在或已被删除。");

        // 1) 先把 Gork Build 当前的实时登录态回写到匹配的账号；匹配不到就不猜测。
        var live = CursorAuth.CaptureSnapshot(install.StateDb);
        if (CursorAuth.SyncSnapshotToConfig(cfg, live, install.StateDb))
            persist?.Invoke(cfg);

        // 2) 目标准备完整快照。
        var stored = CursorAuth.DecodeSnapshot(acc.AuthSnapshot);
        Dictionary<string, string>? snapshot = null;
        var exchangeError = "";
        if (stored is not null && CursorAuth.IsSnapshotFresh(stored, install.StateDb))
            snapshot = stored;

        if (snapshot is null)
        {
            var token = acc.TokenDecryptFailed ? "" : (acc.Token ?? "").Trim();
            if (token.Length > 0 && CursorSessionExchange.SessionCookieValue(token).Length > 0)
            {
                try
                {
                    var email = !string.IsNullOrWhiteSpace(acc.Email) ? acc.Email : CursorAuth.LooksLikeEmail(acc.Label) ? acc.Label : null;
                    var ide = exchange is not null
                        ? await exchange(token, email, httpClient, ct)
                        : await CursorSessionExchange.ExchangeAsync(token, email, httpClient, ct: ct);
                    if (!string.IsNullOrWhiteSpace(ide.AccountId) && !ide.AccountId.Equals(acc.Id, StringComparison.OrdinalIgnoreCase))
                        return new CursorSwitchOutcome(false, "兑换到的 Gork Build 账号与目标账号不一致，已取消切换。", install.Name);
                    var built = CursorSessionExchange.BuildSnapshot(ide, acc, stateDbPath: install.StateDb);
                    snapshot = CursorAuth.CleanSnapshot(built);
                }
                catch (CursorSessionExchangeException ex)
                {
                    exchangeError = ex.Message;
                }
                catch (OperationCanceledException)
                {
                    return new CursorSwitchOutcome(false, "已取消切换。", install.Name, Cancelled: true);
                }
                catch (Exception ex)
                {
                    exchangeError = "兑换 Gork Build 登录态失败：" + ex.Message;
                }
            }

            // 兑换不可用时，仍可用仍在有效期内的 session JWT 生成基础完整快照。
            if (snapshot is null && token.Length > 0 && CursorAuth.CanWrite(token) && TokenUsableNow(token))
                snapshot = CursorAuth.CleanSnapshot(CursorSessionExchange.BuildSnapshotFromSessionToken(token, acc, install.StateDb));

            if (snapshot is null)
            {
                var label = acc.DisplayLabel;
                if (stored is not null)
                {
                    var reason = exchangeError.Length > 0 ? "：" + exchangeError : "。";
                    return new CursorSwitchOutcome(false, $"「{label}」的 Gork Build 登录态已过期，自动续期未成功{reason}请重新登录该账号后再切换。", install.Name);
                }
                var why = exchangeError.Length > 0 ? exchangeError : "请先在 Gork Build 登录该账号，再点「从 Gork Build 导入」保存完整登录态。";
                return new CursorSwitchOutcome(false, $"「{label}」没有可用的 Gork Build 登录态：{why}", install.Name);
            }
        }

        if (!CursorAuth.SnapshotMatchesAccount(snapshot, acc, install.StateDb))
            return new CursorSwitchOutcome(false, $"「{acc.DisplayLabel}」的登录态快照与目标账号不匹配，请重新登录该账号后再切换。", install.Name);

        var encoded = CursorAuth.EncodeSnapshot(snapshot);
        if (encoded.Length == 0)
            return new CursorSwitchOutcome(false, $"「{acc.DisplayLabel}」的登录态快照不完整，无法切换。", install.Name);

        // 网页会话升级前先转存 webToken；同时把快照里的 session JWT 作为账号主 Token。
        var currentToken = (acc.Token ?? "").Trim();
        if (currentToken.Length > 0 && Token.JwtType(currentToken) == "web" && string.IsNullOrWhiteSpace(acc.WebToken))
            acc.WebToken = currentToken;
        acc.AuthSnapshot = encoded;
        acc.AuthSnapshotDecryptFailed = false;
        acc.StoredAuthSnapshot = "";
        var accessJwt = CursorAuth.SnapshotAccessToken(snapshot, install.StateDb);
        if (accessJwt.Length > 0 && CursorAuth.CanWrite(accessJwt))
        {
            try { acc.Token = Token.Normalize(accessJwt); } catch { acc.Token = accessJwt; }
            acc.TokenDecryptFailed = false;
            acc.StoredToken = "";
        }
        else if (CursorAuth.LooksLikeEmail(CursorAuth.SnapshotEmail(snapshot, install.StateDb)) && string.IsNullOrWhiteSpace(acc.Email))
        {
            acc.Email = CursorAuth.SnapshotEmail(snapshot, install.StateDb);
        }
        acc.AuthFailed = false;

        // 先在切换前落盘，确保兑换到的登录态不会因为切换失败而丢失。
        persist?.Invoke(cfg);

        // 3) 关闭 → 整表替换 → 校验 → 重新打开（校验失败自动回滚）。
        var result = CursorAuth.ApplySnapshot(
            snapshot,
            closeIfRunning: closeIfRunning,
            relaunch: relaunch,
            wait: wait,
            installs: [install]);
        return new CursorSwitchOutcome(
            result.Ok,
            result.Message,
            result.InstallName ?? install.Name,
            result.PreviousSnapshot,
            result.FinalSnapshot,
            result.Relaunched);
    }

    static bool TokenUsableNow(string token)
    {
        try
        {
            if (!CursorAuth.CanWrite(token)) return false;
            var jwt = Token.ExtractJwt(token);
            if (!Token.LooksLikeJwt(jwt)) return false;
            var payload = Token.JwtPayload(jwt);
            if (payload is null || !payload.TryGetValue("exp", out var raw) || raw is null) return true;
            long? exp = null;
            if (raw is JsonElement je)
            {
                if (je.ValueKind == JsonValueKind.Number && je.TryGetInt64(out var number)) exp = number;
                else if (je.ValueKind == JsonValueKind.String && long.TryParse(je.GetString(), out number)) exp = number;
            }
            else if (long.TryParse(raw.ToString(), out var parsed)) exp = parsed;
            return exp is null || exp.Value > DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60;
        }
        catch { return false; }
    }
}