using CursorTokenCore;

namespace CursorRemain;

public sealed record CursorAccountSwitchResult(bool Ok, string Message, AppConfig? Config = null, bool Cancelled = false);

static class CursorLoginUi
{
    /// <summary>兼容入口：统一走完整登录态快照切换，不再用单个 Token 拼半套 cursorAuth 键。</summary>
    public static async Task<CursorAuthApplyResult> Run(Account? acc, AppConfig cfg, IWin32Window? owner = null)
    {
        if (acc is null)
            return new CursorAuthApplyResult(false, "请先选择账号");
        var target = cfg.CursorAccounts.FirstOrDefault(a => a.Id == acc.Id) ?? acc;
        var install = CursorAuth.ResolveTarget();
        if (install is null)
            return new CursorAuthApplyResult(false, "未找到 Gork Build 状态库，请先至少启动并登录过一次 Gork Build。");
        if (CursorAuth.IsRunning(install))
        {
            var answer = owner is null
                ? MessageBox.Show(CursorAuth.ConfirmCloseMessage, "让 Gork Build 使用此账号", MessageBoxButtons.OKCancel, MessageBoxIcon.Question)
                : MessageBox.Show(owner, CursorAuth.ConfirmCloseMessage, "让 Gork Build 使用此账号", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (answer != DialogResult.OK)
                return new CursorAuthApplyResult(false, "已取消");
        }
        var outcome = await Task.Run(async () => await CursorSwitchService.SwitchAsync(
            target,
            cfg,
            closeIfRunning: true,
            relaunch: true,
            installs: [install],
            persist: saved =>
            {
                var src = saved.CursorAccounts.FirstOrDefault(a => a.Id == target.Id);
                if (src is null) return;
                ConfigStore.Update(live =>
                {
                    foreach (var src in saved.CursorAccounts)
                    {
                        var dst = live.CursorAccounts.FirstOrDefault(a => a.Id == src.Id);
                        if (dst is null) continue;
                        dst.AuthSnapshot = src.AuthSnapshot;
                        dst.AuthSnapshotDecryptFailed = src.AuthSnapshotDecryptFailed;
                        dst.StoredAuthSnapshot = src.StoredAuthSnapshot;
                        dst.Token = src.Token;
                        dst.TokenDecryptFailed = src.TokenDecryptFailed;
                        dst.StoredToken = src.StoredToken;
                        dst.WebToken = src.WebToken;
                        if (src.Id == target.Id)
                        {
                            dst.Email = src.Email;
                            dst.AuthFailed = src.AuthFailed;
                            dst.LastError = src.LastError;
                        }
                    }
                    live.SyncLegacyFields();
                });
            }));
        ConfigStore.Update(live =>
        {
            if (!string.IsNullOrEmpty(outcome.PreviousSnapshot))
            {
                var previous = CursorAuth.DecodeSnapshot(outcome.PreviousSnapshot);
                if (previous is not null) CursorAuth.SyncSnapshotToConfig(live, previous, install.StateDb);
            }
            if (!outcome.Ok) return;
            if (!string.IsNullOrEmpty(outcome.FinalSnapshot))
            {
                var final = CursorAuth.DecodeSnapshot(outcome.FinalSnapshot);
                if (final is not null) CursorAuth.SyncSnapshotToConfig(live, final, install.StateDb);
            }
            var dst = live.CursorAccounts.FirstOrDefault(a => a.Id == target.Id);
            if (dst is not null)
            {
                if (live.ActiveAccountId != target.Id) AccountSync.TouchActiveAccount(live);
                live.ActiveAccountId = target.Id;
                live.SessionActiveAccountId = target.Id;
                live.SyncLegacyFields();
            }
        });
        return new CursorAuthApplyResult(outcome.Ok, outcome.Message, InstallName: outcome.InstallName,
            Relaunched: outcome.Relaunched, PreviousSnapshot: outcome.PreviousSnapshot, FinalSnapshot: outcome.FinalSnapshot);
    }
}