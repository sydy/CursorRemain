using System.Diagnostics;
using System.Net.Http.Headers;
using CursorTokenCore;

namespace CursorRemain;

static class AppUpdater
{
    static readonly HttpClient Http = CreateClient();
    static bool _busy;

    static HttpClient CreateClient()
    {
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, UseCookies = false })
        {
            Timeout = TimeSpan.FromMinutes(3),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppUpdate.UserAgent);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    public static bool Busy => _busy;

    public static bool CanSelfUpdate =>
        AppUpdate.LooksPackagedWindows(Environment.ProcessPath ?? Application.ExecutablePath);

    public static async Task<string> RunAsync(
        AppConfig cfg,
        bool manual,
        Func<string, bool>? confirmApply,
        Action? restart,
        Action<string>? onProgress = null,
        CancellationToken ct = default)
    {
        if (_busy) return "正在检查更新…";
        if (!manual && !cfg.AutoUpdateEnabled) return "";
        if (!manual && !CanSelfUpdate) return "";
        if (!manual && !string.IsNullOrWhiteSpace(cfg.UpdateLastError) && cfg.UpdateLastError.Contains("上次更新没有替换成功", StringComparison.Ordinal))
            return cfg.UpdateLastError;
        if (!AppUpdate.ShouldAutoCheck(cfg.UpdateLastCheckAt, DateTimeOffset.UtcNow, manual))
            return string.IsNullOrWhiteSpace(cfg.UpdateLastError) ? "已是最新版本" : cfg.UpdateLastError;

        _busy = true;
        try
        {
            var release = await FetchLatest(ct);
            release = await WithBuildStamp(release, ct);
            var preferLight = AppUpdate.CanUseWindowsLightUpdate();
            var decision = AppUpdate.Evaluate(
                release,
                AppUpdate.PreferredWindowsAssetName(preferLight),
                AppUpdate.CurrentCommitSha(),
                cfg.UpdateInstalledSha,
                cfg.UpdateInstalledAssetId,
                // 比对用发版时间戳（界面上「当前版本」显示的就是它），不能用 2.2.7 这种产品版本：
                // 发布包的版本是 2026.11.30 这类时间戳，和产品版本比一定"更高"，会反复提示同一个版本。
                AppUpdate.BuildVersion);
            RememberCheck(cfg, decision.UpToDate ? "" : (decision.Available ? "" : decision.Message));
            if (decision.UpToDate) return decision.Message;
            if (!decision.Available || decision.Asset is null)
                return string.IsNullOrWhiteSpace(decision.Message) ? "检查更新失败" : decision.Message;

            if (!CanSelfUpdate)
            {
                if (manual) OpenDownloadPage(decision.Release?.PageUrl);
                return decision.Message + "。请从下载页安装";
            }

            if (manual && confirmApply is not null && !confirmApply(decision.Message))
                return "已取消更新";

            var asset = decision.Asset;
            string applied;
            try
            {
                applied = await DownloadAndStage(asset, onProgress, ct);
            }
            catch (Exception ex) when (
                preferLight
                && AppUpdate.IsWindowsLightAssetName(asset.Name)
                && ex is not OperationCanceledException)
            {
                CrashLog.Write(ex);
                var fallback = AppUpdate.FindPreferredAsset(release, AppUpdate.WindowsAssetName);
                if (fallback is null || string.Equals(fallback.Url, asset.Url, StringComparison.OrdinalIgnoreCase))
                    throw;
                applied = await DownloadAndStage(fallback, onProgress, ct);
                asset = fallback;
            }
            onProgress?.Invoke("正在解压并准备安装…");
            var stagedSha = AppUpdate.ShaFromExe(applied);
            var currentSha = AppUpdate.CurrentCommitSha();
            if (stagedSha.Length > 0 && currentSha.Length > 0 && AppUpdate.SameSha(stagedSha, currentSha))
            {
                AppUpdate.ClearPendingInstall(AppPaths.ConfigDirectory());
                RememberInstalled(cfg, stagedSha, asset.Id);
                return "已是最新版本";
            }
            if (release.CommitSha.Length > 0 && stagedSha.Length > 0 && !AppUpdate.SameSha(release.CommitSha, stagedSha))
            {
                var fail = "下载的安装包与发布版本不一致，已取消更新";
                RememberCheck(cfg, fail);
                return fail;
            }
            if (!LaunchHelper(applied))
            {
                var fail = "已下载更新，但无法启动安装脚本";
                RememberCheck(cfg, fail);
                return fail;
            }
            var installSha = stagedSha.Length > 0 ? stagedSha : release.CommitSha;
            if (AppUpdate.RememberedInstallAfterHelper(installSha, asset.Id, true) is { } pending)
                AppUpdate.WritePendingInstall(AppPaths.ConfigDirectory(), pending.Sha, pending.AssetId);
            restart?.Invoke();
            return decision.Message + "，即将重启";
        }
        catch (OperationCanceledException)
        {
            return "已取消更新";
        }
        catch (Exception ex)
        {
            var msg = "检查更新失败：" + ex.Message;
            RememberCheck(cfg, msg);
            if (manual && msg.Contains("无法检查更新", StringComparison.Ordinal))
                OpenDownloadPage();
            return msg;
        }
        finally
        {
            _busy = false;
        }
    }

    public static void OpenDownloadPage(string? url = null)
    {
        var target = string.IsNullOrWhiteSpace(url) ? AppUpdate.OfficialLatestPageUrl : url;
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { CrashLog.Write(ex); }
    }

    static async Task<AppRelease> FetchLatest(CancellationToken ct)
    {
        // CP-1 发版中心是主更新源；清单里没有本平台包（例如只发了 macOS 包）或 CP-1
        // 暂时不可用时，再走原有的 GitHub Releases 检查流程。
        try
        {
            var cp1 = await TryFetchApi(AppUpdate.Cp1UpdateUrl, ct, TimeSpan.FromSeconds(10));
            if (cp1 is not null && AppUpdate.FindPreferredAsset(cp1, AppUpdate.PlatformAssetName) is not null)
                return cp1;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            CrashLog.Write(ex);
        }
        Exception? apiError = null;
        AppRelease? official = null;
        AppRelease? rolling = null;
        try
        {
            official = await TryFetchApi(AppUpdate.ApiOfficialLatestUrl, ct, TimeSpan.FromSeconds(10));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            apiError = ex;
        }
        try
        {
            rolling = await TryFetchApi(AppUpdate.ApiLatestReleaseUrl, ct, TimeSpan.FromSeconds(10));
            if (rolling is { CommitSha.Length: 0 })
            {
                try
                {
                    using var apiCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    apiCts.CancelAfter(TimeSpan.FromSeconds(8));
                    using var refReq = new HttpRequestMessage(HttpMethod.Get, AppUpdate.ApiLatestRefUrl);
                    refReq.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
                    using var refResp = await Http.SendAsync(refReq, apiCts.Token);
                    if (refResp.IsSuccessStatusCode)
                    {
                        var sha = AppUpdate.ParseTagRefSha(await refResp.Content.ReadAsStringAsync(apiCts.Token));
                        if (sha.Length > 0)
                            rolling = WithSha(rolling, sha);
                    }
                }
                catch (Exception ex) { CrashLog.Write(ex); }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            apiError ??= ex;
        }

        var chosen = AppUpdate.ChooseRelease(official, rolling, AppUpdate.ProductVersion);
        if (chosen is not null) return chosen;

        try
        {
            using var pageCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            pageCts.CancelAfter(TimeSpan.FromSeconds(20));
            using var req = new HttpRequestMessage(HttpMethod.Get, AppUpdate.OfficialLatestPageUrl);
            req.Headers.Accept.Clear();
            req.Headers.Accept.ParseAdd("text/html");
            using var resp = await Http.SendAsync(req, pageCts.Token);
            var html = await resp.Content.ReadAsStringAsync(pageCts.Token);
            if (resp.IsSuccessStatusCode)
                return AppUpdate.ParseReleasePage(html);
            using var latestReq = new HttpRequestMessage(HttpMethod.Get, AppUpdate.LatestReleasePageUrl);
            latestReq.Headers.Accept.Clear();
            latestReq.Headers.Accept.ParseAdd("text/html");
            using var latestResp = await Http.SendAsync(latestReq, pageCts.Token);
            html = await latestResp.Content.ReadAsStringAsync(pageCts.Token);
            if (!latestResp.IsSuccessStatusCode)
                throw new InvalidOperationException(AppUpdate.HttpStatusMessage((int)latestResp.StatusCode));
            return AppUpdate.ParseReleasePage(html);
        }
        catch (Exception pageError) when (apiError is not null)
        {
            throw new InvalidOperationException(
                "无法检查更新（" + ShortError(apiError) + "）。也可打开下载页手动安装",
                pageError);
        }
        throw new InvalidOperationException("无法检查更新。也可打开下载页手动安装");
    }

    static async Task<AppRelease?> TryFetchApi(string url, CancellationToken ct, TimeSpan timeout)
    {
        using var apiCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        apiCts.CancelAfter(timeout);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        using var resp = await Http.SendAsync(req, apiCts.Token);
        var body = await resp.Content.ReadAsStringAsync(apiCts.Token);
        if (resp.IsSuccessStatusCode)
            return FillAssets(AppUpdate.ParseRelease(body));
        if ((int)resp.StatusCode == 404) return null;
        if (!AppUpdate.ShouldFallbackFromApi((int)resp.StatusCode))
            throw new InvalidOperationException(AppUpdate.HttpStatusMessage((int)resp.StatusCode));
        throw new InvalidOperationException(AppUpdate.HttpStatusMessage((int)resp.StatusCode));
    }

    static AppRelease FillAssets(AppRelease release)
    {
        if (release.Assets.Count > 0) return release;
        return new AppRelease
        {
            Tag = release.Tag,
            Version = release.Version,
            Body = release.Body,
            CommitSha = release.CommitSha,
            PageUrl = release.PageUrl,
            PublishedAt = release.PublishedAt,
            Assets = AppUpdate.KnownAssets(release.Tag),
        };
    }

    static AppRelease WithSha(AppRelease release, string sha) =>
        new()
        {
            Tag = release.Tag,
            Version = release.Version,
            Body = release.Body,
            CommitSha = sha,
            PageUrl = release.PageUrl,
            PublishedAt = release.PublishedAt,
            Assets = release.Assets,
        };

    /// <summary>
    /// 用本平台自己的发版戳（release 里的 windows.sha / macos.sha）覆盖说明里的提交号。
    /// 说明只由 macOS 那一次构建刷新，Windows 包却会被后续构建单独覆盖，
    /// 两者错位时旧逻辑会把正常更新当成「安装包与发布版本不一致」取消掉。
    /// </summary>
    static async Task<AppRelease> WithBuildStamp(AppRelease release, CancellationToken ct)
    {
        var stampName = AppUpdate.StampAssetNameFor(AppUpdate.PlatformAssetName);
        if (stampName.Length == 0) return release;
        var asset = release.Assets.FirstOrDefault(a => a.Name.Equals(stampName, StringComparison.OrdinalIgnoreCase));
        if (asset is null || !AppUpdate.IsAllowedDownloadUrl(asset.Url)) return release;
        try
        {
            using var stampCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stampCts.CancelAfter(TimeSpan.FromSeconds(8));
            using var req = new HttpRequestMessage(HttpMethod.Get, asset.Url);
            req.Headers.Accept.Clear();
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain"));
            using var resp = await Http.SendAsync(req, stampCts.Token);
            if (!resp.IsSuccessStatusCode) return release;
            if (resp.Content.Headers.ContentLength > 4096) return release;
            var stamp = AppUpdate.ParseStamp(await resp.Content.ReadAsStringAsync(stampCts.Token));
            if (stamp.Sha.Length == 0) return release;
            var version = stamp.Version.Length > 0 ? stamp.Version : release.Version;
            if (AppUpdate.SameSha(stamp.Sha, release.CommitSha) && version == release.Version) return release;
            return new AppRelease
            {
                Tag = release.Tag,
                Version = version,
                Body = release.Body,
                CommitSha = stamp.Sha,
                PageUrl = release.PageUrl,
                PublishedAt = release.PublishedAt,
                Assets = release.Assets,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            CrashLog.Write(ex);
            return release;
        }
    }

    static string ShortError(Exception ex) =>
        ex is OperationCanceledException or TaskCanceledException ? "连接超时" : ex.Message;

    static async Task<string> DownloadAndStage(AppReleaseAsset asset, Action<string>? onProgress, CancellationToken ct)
    {
        if (!AppUpdate.IsAllowedDownloadUrl(asset.Url))
            throw new InvalidOperationException("更新地址无效");
        var root = Path.Combine(Path.GetTempPath(), "CursorRemain-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var zipName = Path.GetFileName(asset.Name);
        if (string.IsNullOrWhiteSpace(zipName) || zipName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            zipName = AppUpdate.WindowsAssetName;
        var zip = Path.Combine(root, zipName);
        using (var req = new HttpRequestMessage(HttpMethod.Get, asset.Url))
        {
            req.Headers.Accept.Clear();
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            if (resp.RequestMessage?.RequestUri is { } final && !AppUpdate.IsAllowedDownloadUrl(final.ToString()))
                throw new InvalidOperationException("更新地址无效");
            var length = resp.Content.Headers.ContentLength;
            if (length > AppUpdate.MaxZipBytes)
                throw new InvalidOperationException("安装包过大，已取消更新");
            await using var input = await resp.Content.ReadAsStreamAsync(ct);
            await using var output = File.Create(zip);
            var buffer = new byte[81920];
            long total = 0;
            var sw = Stopwatch.StartNew();
            long lastReportBytes = 0;
            onProgress?.Invoke(length.HasValue && length.Value > 0
                ? $"正在下载安装包 (0% - 0.0 MB / {length.Value / (1024.0 * 1024.0):F1} MB)…"
                : "正在下载安装包…");

            while (true)
            {
                var n = await input.ReadAsync(buffer, ct);
                if (n == 0) break;
                total += n;
                if (total > AppUpdate.MaxZipBytes)
                    throw new InvalidOperationException("安装包过大，已取消更新");
                await output.WriteAsync(buffer.AsMemory(0, n), ct);

                if (onProgress is not null && (sw.ElapsedMilliseconds > 150 || (total - lastReportBytes) > 1024 * 1024))
                {
                    sw.Restart();
                    lastReportBytes = total;
                    var downloadedMb = total / (1024.0 * 1024.0);
                    if (length.HasValue && length.Value > 0)
                    {
                        var totalMb = length.Value / (1024.0 * 1024.0);
                        var pct = Math.Clamp((int)(total * 100 / length.Value), 0, 100);
                        onProgress($"正在下载安装包 ({pct}% - {downloadedMb:F1} MB / {totalMb:F1} MB)…");
                    }
                    else
                    {
                        onProgress($"正在下载安装包 ({downloadedMb:F1} MB)…");
                    }
                }
            }
        }
        onProgress?.Invoke("下载完成，正在解压校验…");
        var extract = Path.Combine(root, "extract");
        AppUpdate.ExtractZipSafe(zip, extract);
        return AppUpdate.FindExtractedWindowsExe(extract)
            ?? throw new InvalidOperationException("安装包里没有 CursorRemain.exe");
    }

    public static void ConfirmPending(AppConfig cfg)
    {
        var dir = AppPaths.ConfigDirectory();
        var pending = AppUpdate.ReadPendingInstall(dir);
        if (pending is null) return;
        if (AppUpdate.ConfirmPendingInstall(AppUpdate.CurrentCommitSha(), pending) is { } confirmed)
        {
            AppUpdate.ClearPendingInstall(dir);
            RememberInstalled(cfg, confirmed.Sha, confirmed.AssetId);
            return;
        }
        if (AppUpdate.PendingInstallFailed(AppUpdate.CurrentCommitSha(), pending))
        {
            AppUpdate.ClearPendingInstall(dir);
            try
            {
                ConfigStore.Update(live =>
                {
                    live.UpdateLastCheckAt = AppUpdate.NowIso();
                    live.UpdateLastError = "上次更新没有替换成功，请再试一次";
                    cfg.UpdateLastCheckAt = live.UpdateLastCheckAt;
                    cfg.UpdateLastError = live.UpdateLastError;
                    cfg.AutoUpdateEnabled = live.AutoUpdateEnabled;
                    cfg.UpdateInstalledSha = live.UpdateInstalledSha;
                    cfg.UpdateInstalledAssetId = live.UpdateInstalledAssetId;
                }, liveAccountIds: cfg.Accounts.Select(a => a.Id).ToList());
            }
            catch (Exception ex) { CrashLog.Write(ex); }
        }
    }

    static bool LaunchHelper(string newExe)
    {
        var dest = Environment.ProcessPath ?? Application.ExecutablePath;
        if (string.IsNullOrWhiteSpace(dest)) return false;
        var bat = Path.Combine(Path.GetTempPath(), "CursorRemain-apply-" + Guid.NewGuid().ToString("N") + ".cmd");
        var script =
            "@echo off\r\n" +
            "setlocal EnableExtensions\r\n" +
            "set \"PID=%~1\"\r\n" +
            "set \"SRC=%~2\"\r\n" +
            "set \"DST=%~3\"\r\n" +
            "for %%F in (\"%SRC%\") do set \"SRC_DIR=%%~dpF\"\r\n" +
            "for %%F in (\"%DST%\") do set \"DST_DIR=%%~dpF\"\r\n" +
            "set /a _i=0\r\n" +
            ":wait\r\n" +
            "if %_i% GEQ 80 goto kill\r\n" +
            "ping -n 2 127.0.0.1 >nul\r\n" +
            "tasklist /FI \"PID eq %PID%\" 2>nul | findstr /I /C:\" %PID% \" >nul\r\n" +
            "if not errorlevel 1 (\r\n" +
            "  set /a _i+=1\r\n" +
            "  goto wait\r\n" +
            ")\r\n" +
            "goto copy\r\n" +
            ":kill\r\n" +
            "taskkill /F /PID %PID% >nul 2>&1\r\n" +
            "ping -n 2 127.0.0.1 >nul\r\n" +
            ":copy\r\n" +
            "set /a _c=0\r\n" +
            ":retry\r\n" +
            "if exist \"%SRC_DIR%cursor_core.dll\" copy /Y \"%SRC_DIR%cursor_core.dll\" \"%DST_DIR%cursor_core.dll\" >nul 2>&1\r\n" +
            "copy /Y \"%SRC%\" \"%DST%\" >nul\r\n" +
            "if not errorlevel 1 goto start\r\n" +
            "set /a _c+=1\r\n" +
            "if %_c% GEQ 8 goto fail\r\n" +
            "ping -n 2 127.0.0.1 >nul\r\n" +
            "goto retry\r\n" +
            ":fail\r\n" +
            "exit /b 1\r\n" +
            ":start\r\n" +
            "start \"\" \"%DST%\"\r\n" +
            "del \"%~f0\"\r\n";
        File.WriteAllText(bat, script);
        var psi = new ProcessStartInfo
        {
            FileName = bat,
            Arguments = $"{Environment.ProcessId} \"{newExe}\" \"{dest}\"",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetTempPath(),
        };
        return Process.Start(psi) is not null;
    }

    static void RememberCheck(AppConfig cfg, string error)
    {
        try
        {
            ConfigStore.Update(live =>
            {
                live.UpdateLastCheckAt = AppUpdate.NowIso();
                live.UpdateLastError = error;
                cfg.UpdateLastCheckAt = live.UpdateLastCheckAt;
                cfg.UpdateLastError = live.UpdateLastError;
                cfg.AutoUpdateEnabled = live.AutoUpdateEnabled;
                cfg.UpdateInstalledSha = live.UpdateInstalledSha;
                cfg.UpdateInstalledAssetId = live.UpdateInstalledAssetId;
            }, liveAccountIds: cfg.Accounts.Select(a => a.Id).ToList());
        }
        catch (Exception ex) { CrashLog.Write(ex); }
    }

    static void RememberInstalled(AppConfig cfg, string sha, long assetId)
    {
        try
        {
            ConfigStore.Update(live =>
            {
                live.UpdateLastCheckAt = AppUpdate.NowIso();
                live.UpdateLastError = "";
                live.UpdateInstalledSha = AppUpdate.NormalizeSha(sha);
                live.UpdateInstalledAssetId = assetId;
                cfg.UpdateLastCheckAt = live.UpdateLastCheckAt;
                cfg.UpdateLastError = "";
                cfg.UpdateInstalledSha = live.UpdateInstalledSha;
                cfg.UpdateInstalledAssetId = live.UpdateInstalledAssetId;
            }, liveAccountIds: cfg.Accounts.Select(a => a.Id).ToList());
        }
        catch (Exception ex) { CrashLog.Write(ex); }
    }
}
