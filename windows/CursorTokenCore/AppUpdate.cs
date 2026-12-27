using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CursorTokenCore;

public sealed class AppReleaseAsset
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Url { get; init; } = "";
    public long Size { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed class AppRelease
{
    public string Tag { get; init; } = "";
    public string Version { get; init; } = "";
    public string Body { get; init; } = "";
    public string CommitSha { get; init; } = "";
    public string PageUrl { get; init; } = "";
    public string PublishedAt { get; init; } = "";
    public List<AppReleaseAsset> Assets { get; init; } = [];
}

public sealed class UpdateDecision
{
    public bool UpToDate { get; init; }
    public bool Available { get; init; }
    public string Message { get; init; } = "";
    public AppRelease? Release { get; init; }
    public AppReleaseAsset? Asset { get; init; }
}

public static class AppUpdate
{
    public const string RepoOwner = "sydy";
    public const string RepoName = "CursorRemain";
    public const string LatestTag = "latest";
    public const string WindowsAssetName = "CursorRemain-windows.zip";
    public const string WindowsLightAssetName = "CursorRemain-windows-light.zip";
    public const string MacosAssetName = "CursorRemain-macos.zip";
    public const string LegacyWindowsAssetName = "CursorTokenTray-windows.zip";
    public const string LegacyMacosAssetName = "CursorTokenTray-macos.zip";
    public const string WindowsExeName = "CursorRemain.exe";
    public const string LegacyWindowsExeName = "CursorTokenTray.exe";
    public const string MacAppName = "CursorRemain.app";
    public const string LegacyMacAppName = "CursorTokenTray.app";
    public const string WindowsDesktopSharedFramework = "Microsoft.WindowsDesktop.App";
    public const long MaxZipBytes = 140L * 1024 * 1024;
    public const long MaxLightZipBytes = 40L * 1024 * 1024;
    public static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(12);
    public static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(20);

    public static string ProductVersion
    {
        get
        {
            var version = VersionFromInformational(
                typeof(AppUpdate).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
            return version.Length > 0 ? version : "0.0.0";
        }
    }

    /// <summary>Release build version: commit timestamp (YYYY.MM.DD.HHMM, UTC+8) baked in by packaging. Falls back to the product version.</summary>
    public static string BuildVersion
    {
        get
        {
            var value = typeof(AppUpdate).Assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(attr => attr.Key == "BuildVersion")?.Value ?? "";
            value = value.Trim();
            return value.Length > 0 ? value : ProductVersion;
        }
    }

    /// CP-1 发版中心托管的自动更新清单；客户端优先读取这里，失败时回退 GitHub Releases。
    public const string Cp1UpdateUrl = "https://cp-1.harker.cn/cursorremain/update.json";
    public const string Cp1ReleasePageUrl = "https://cp-1.harker.cn/cursorremain/";

    public static string OfficialLatestPageUrl =>
        $"https://github.com/{RepoOwner}/{RepoName}/releases/latest";

    public static string LatestReleasePageUrl =>
        $"https://github.com/{RepoOwner}/{RepoName}/releases/tag/{LatestTag}";

    public static string ApiOfficialLatestUrl =>
        $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    public static string ApiLatestReleaseUrl =>
        $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/tags/{LatestTag}";

    public static string ApiLatestRefUrl =>
        $"https://api.github.com/repos/{RepoOwner}/{RepoName}/git/refs/tags/{LatestTag}";

    public static string UserAgent => $"CursorRemain/{ProductVersion} (+https://github.com/{RepoOwner}/{RepoName})";

    public static string AssetDownloadUrl(string assetName, string? tag = null)
    {
        var releaseTag = string.IsNullOrWhiteSpace(tag) ? LatestTag : tag.Trim();
        return $"https://github.com/{RepoOwner}/{RepoName}/releases/download/{releaseTag}/{assetName}";
    }

    public static bool ShouldFallbackFromApi(int statusCode) =>
        RustCore.Bool("should_fallback_from_api", new { status_code = statusCode });

    public static string PlatformAssetName =>
        OperatingSystem.IsWindows() ? WindowsAssetName : MacosAssetName;

    public static bool IsWindowsLightAssetName(string? name) =>
        RustCore.Bool("is_windows_light_asset_name", new { name = name ?? "" });

    public static string PreferredWindowsAssetName(bool preferLight) =>
        RustCore.String("preferred_windows_asset_name", new { prefer_light = preferLight });

    public static long MaxBytesForAsset(string? name) =>
        IsWindowsLightAssetName(name) ? MaxLightZipBytes : MaxZipBytes;

    /// <summary>
    /// 每个平台把自己的「提交号 + 发版时间戳」写成一个小附件，和 zip 在同一次发布里一起上传。
    /// Windows 与 macOS 各自独立覆盖 `latest` 里的包，只靠发布说明里的提交号会出现
    /// 「说明写着 A、包其实是 B」的错位，更新就会被误判成不一致而取消。
    /// </summary>
    public const string WindowsStampAssetName = "windows.sha";
    public const string MacosStampAssetName = "macos.sha";

    public static string StampAssetNameFor(string? assetName)
    {
        var name = (assetName ?? "").Trim();
        if (name.Length == 0) return "";
        if (name.Equals(WindowsAssetName, StringComparison.OrdinalIgnoreCase)
            || name.Equals(WindowsLightAssetName, StringComparison.OrdinalIgnoreCase))
            return WindowsStampAssetName;
        if (name.Equals(MacosAssetName, StringComparison.OrdinalIgnoreCase))
            return MacosStampAssetName;
        return "";
    }

    public readonly record struct BuildStamp(string Sha, string Version);

    static readonly Regex StampVersionPattern =
        new(@"^\d{4}\.\d{2}\.\d{2}\.\d{4}$", RegexOptions.CultureInvariant);

    /// <summary>附件内容形如「提交号 + 换行 + 发版时间戳」，两行都可缺省，认不出的部分留空。</summary>
    public static BuildStamp ParseStamp(string? text)
    {
        var sha = "";
        var version = "";
        foreach (var line in (text ?? "").Split('\n'))
        {
            foreach (var token in line.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (version.Length == 0 && StampVersionPattern.IsMatch(token))
                {
                    version = token;
                    continue;
                }
                if (sha.Length == 0)
                {
                    var candidate = NormalizeSha(token);
                    if (candidate.Length >= 7) sha = candidate;
                }
            }
        }
        return new BuildStamp(sha, version);
    }

    public static bool RunsOnSharedFramework(string? assemblyPath = null)
    {
        var path = assemblyPath ?? typeof(object).Assembly.Location;
        if (string.IsNullOrWhiteSpace(path)) return false;
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/shared/Microsoft.NETCore.App/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains($"/shared/{WindowsDesktopSharedFramework}/", StringComparison.OrdinalIgnoreCase);
    }

    public static IEnumerable<string> DesktopRuntimeSearchRoots(
        IEnumerable<string>? searchRoots = null,
        string? dotnetRoot = null)
    {
        if (searchRoots is not null)
        {
            foreach (var root in searchRoots)
            {
                if (!string.IsNullOrWhiteSpace(root))
                    yield return root;
            }
            yield break;
        }

        foreach (var key in new[] { "DOTNET_ROOT_X64", "DOTNET_ROOT" })
        {
            var env = dotnetRoot ?? Environment.GetEnvironmentVariable(key);
            if (!string.IsNullOrWhiteSpace(env))
                yield return Path.Combine(env, "shared", WindowsDesktopSharedFramework);
            if (dotnetRoot is not null) break;
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
            yield return Path.Combine(programFiles, "dotnet", "shared", WindowsDesktopSharedFramework);

        var programW6432 = Environment.GetEnvironmentVariable("ProgramW6432");
        if (!string.IsNullOrWhiteSpace(programW6432))
            yield return Path.Combine(programW6432, "dotnet", "shared", WindowsDesktopSharedFramework);
    }

    public static bool HasWindowsDesktopRuntime(
        IEnumerable<string>? searchRoots = null,
        string? dotnetRoot = null)
    {
        foreach (var root in DesktopRuntimeSearchRoots(searchRoots, dotnetRoot))
        {
            if (ContainsDesktopRuntime8(root)) return true;
        }
        return false;
    }

    public static bool ContainsDesktopRuntime8(string? sharedFrameworkDir)
    {
        if (string.IsNullOrWhiteSpace(sharedFrameworkDir) || !Directory.Exists(sharedFrameworkDir))
            return false;
        foreach (var dir in Directory.EnumerateDirectories(sharedFrameworkDir))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith("8.", StringComparison.Ordinal)
                && File.Exists(Path.Combine(dir, "System.Windows.Forms.dll")))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Light (framework-dependent) updates are safe when this process already
    /// runs on the shared Desktop Runtime, or the machine has .NET 8 Desktop.
    /// Self-contained installs without a system runtime keep the full zip.
    /// </summary>
    public static bool CanUseWindowsLightUpdate(
        bool? hasDesktopRuntime = null,
        bool? runsOnSharedFramework = null)
    {
        if (runsOnSharedFramework ?? RunsOnSharedFramework())
            return true;
        return hasDesktopRuntime ?? HasWindowsDesktopRuntime();
    }

    public static string NormalizeSha(string? raw) =>
        RustCore.String("normalize_sha", new { input = raw ?? "" });

    public static string ExtractSha(string? text) =>
        RustCore.String("extract_sha", new { text = text ?? "" });

    public static bool SameSha(string? left, string? right) =>
        RustCore.Bool("same_sha", new { left = left ?? "", right = right ?? "" });

    public static string ShaFromInformationalVersion(string? informational) =>
        RustCore.String("sha_from_informational_version", new { input = informational ?? "" });

    public static string VersionFromInformational(string? informational)
    {
        var info = (informational ?? "").Trim();
        if (info.Length == 0) return "";
        var plus = info.IndexOf('+');
        if (plus >= 0) info = info[..plus];
        return NormalizeProductVersion(info);
    }

    public static string NormalizeProductVersion(string? raw) =>
        RustCore.String("normalize_product_version", new { input = raw ?? "" });

    public static string ExtractProductVersion(string? text)
    {
        var raw = text ?? "";
        var tagged = Regex.Match(raw, @"(?i)\bv?(\d+\.\d+\.\d+)\b");
        if (tagged.Success) return tagged.Groups[1].Value;
        return NormalizeProductVersion(raw);
    }

    public static string ProductVersionFromRelease(string? tag, string? body = null) =>
        RustCore.String("product_version_from_release", new { tag = tag ?? "", body = body ?? "" });

    public static int CompareProductVersions(string? left, string? right) =>
        RustCore.Call("compare_product_versions", new { left = left ?? "", right = right ?? "" }).GetInt32();

    public static bool TryParseProductVersion(string? raw, out int[] parts)
    {
        parts = [0, 0, 0];
        var version = NormalizeProductVersion(raw);
        if (version.Length == 0) return false;
        var core = version.Split('-', 2)[0];
        var bits = core.Split('.');
        if (bits.Length != 3) return false;
        for (var i = 0; i < 3; i++)
        {
            if (!int.TryParse(bits[i], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 0)
                return false;
            parts[i] = n;
        }
        return true;
    }

    public static string FormatReleaseLabel(string? version, string? sha)
    {
        var ver = NormalizeProductVersion(version);
        var shortSha = ShortSha(sha);
        if (ver.Length > 0 && shortSha.Length > 0 && shortSha != LatestTag)
            return $"{ver} ({shortSha})";
        if (ver.Length > 0) return ver;
        return shortSha.Length > 0 ? shortSha : LatestTag;
    }

    /// <summary>
    /// Picks the newest of the two channels, never the next one above the local build: a single
    /// check must jump straight to the newest release instead of climbing version by version.
    /// </summary>
    public static AppRelease? ChooseRelease(AppRelease? official, AppRelease? rolling, string? currentVersion = null)
    {
        if (official is null) return rolling;
        if (rolling is null) return official;
        var officialVer = ReleaseVersion(official);
        var rollingVer = ReleaseVersion(rolling);
        if (officialVer.Length > 0 && rollingVer.Length > 0 && CompareProductVersions(officialVer, rollingVer) > 0)
            return official;
        return rolling;
    }

    /// <summary>
    /// A tie, or a channel without a readable version, keeps the rolling build, which is the tag
    /// rewritten on every release and therefore the freshest one.
    /// </summary>
    private static string ReleaseVersion(AppRelease release)
    {
        var normalized = NormalizeProductVersion(release.Version);
        return normalized.Length > 0 ? normalized : ProductVersionFromRelease(release.Tag, release.Body);
    }

    public static string CurrentCommitSha()
    {
        foreach (var asm in new[] { Assembly.GetEntryAssembly(), Assembly.GetExecutingAssembly() })
        {
            var info = asm?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            var sha = ShaFromInformationalVersion(info);
            if (sha.Length > 0) return sha;
        }
        return "";
    }

    public static string ShaFromExe(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return "";
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exePath).ProductVersion;
            return ShaFromInformationalVersion(info);
        }
        catch
        {
            return "";
        }
    }

    public static string DisplayVersion(string? sha = null)
    {
        var value = NormalizeSha(sha ?? CurrentCommitSha());
        if (value.Length > 7) value = value[..7];
        return value.Length == 0 ? BuildVersion : $"{BuildVersion} ({value})";
    }

    public static bool IsAllowedDownloadUrl(string? url) =>
        RustCore.Bool("is_allowed_download_url", new { url = url ?? "" });

    public static bool LooksPackagedWindows(string? processPath) =>
        RustCore.Bool("looks_packaged_windows", new { path = processPath ?? "" });

    public static bool LooksPackagedMacos(string? bundleOrExePath) =>
        RustCore.Bool("looks_packaged_macos", new { path = bundleOrExePath ?? "" });

    public static string AppBundlePath(string path)
    {
        var value = path.Replace('\\', '/').TrimEnd('/');
        const string marker = ".app/";
        var idx = value.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0) return value[..(idx + 4)];
        return value;
    }

    public static bool CanSelfUpdate(string? processPath = null, string? macosBundlePath = null)
    {
        if (OperatingSystem.IsWindows())
            return LooksPackagedWindows(processPath ?? Environment.ProcessPath);
        if (OperatingSystem.IsMacOS())
            return LooksPackagedMacos(macosBundlePath ?? processPath ?? "");
        return false;
    }

    public static AppRelease ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return ParseRelease(doc.RootElement);
    }

    public static AppRelease ParseRelease(JsonElement raw)
    {
        var tag = Str(raw, "tag_name");
        var page = Str(raw, "html_url");
        if (page.Length == 0)
        {
            page = tag.Length > 0 && tag != LatestTag
                ? $"https://github.com/{RepoOwner}/{RepoName}/releases/tag/{tag}"
                : LatestReleasePageUrl;
        }
        var body = Str(raw, "body");
        var sha = ExtractSha(body);
        if (sha.Length == 0) sha = NormalizeSha(Str(raw, "target_commitish"));
        var assets = new List<AppReleaseAsset>();
        if (raw.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var name = Str(item, "name");
                var url = Str(item, "browser_download_url");
                if (name.Length == 0 || url.Length == 0) continue;
                long id = 0;
                if (item.TryGetProperty("id", out var idEl))
                {
                    if (idEl.ValueKind == JsonValueKind.Number) idEl.TryGetInt64(out id);
                    else if (idEl.ValueKind == JsonValueKind.String) long.TryParse(idEl.GetString(), out id);
                }
                long size = 0;
                if (item.TryGetProperty("size", out var sizeEl) && sizeEl.ValueKind == JsonValueKind.Number)
                    sizeEl.TryGetInt64(out size);
                DateTimeOffset updated = default;
                var updatedRaw = Str(item, "updated_at");
                if (updatedRaw.Length > 0)
                    DateTimeOffset.TryParse(updatedRaw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out updated);
                assets.Add(new AppReleaseAsset
                {
                    Id = id,
                    Name = name,
                    Url = url,
                    Size = size,
                    UpdatedAt = updated,
                });
            }
        }
        return new AppRelease
        {
            Tag = tag.Length == 0 ? LatestTag : tag,
            Version = ProductVersionFromRelease(tag, body),
            Body = body,
            CommitSha = sha,
            PageUrl = page,
            PublishedAt = Str(raw, "published_at"),
            Assets = assets,
        };
    }

    public static List<AppReleaseAsset> KnownAssets(string? tag = null) =>
    [
        new() { Name = WindowsAssetName, Url = AssetDownloadUrl(WindowsAssetName, tag) },
        new() { Name = MacosAssetName, Url = AssetDownloadUrl(MacosAssetName, tag) },
    ];

    public static AppRelease ParseReleasePage(string html)
    {
        var sha = ExtractSha(html);
        if (sha.Length == 0)
        {
            var commit = Regex.Match(html ?? "", @"(?i)/commit/([0-9a-f]{7,40})");
            if (commit.Success) sha = NormalizeSha(commit.Groups[1].Value);
        }
        if (sha.Length == 0)
            throw new InvalidOperationException("发布页里找不到提交哈希");
        var version = ProductVersionFromRelease("", html);
        return new AppRelease
        {
            Tag = LatestTag,
            Version = version,
            Body = html ?? "",
            CommitSha = sha,
            PageUrl = LatestReleasePageUrl,
            Assets = KnownAssets(),
        };
    }

    public static string HttpStatusMessage(int statusCode) => statusCode switch
    {
        401 or 403 => "GitHub 接口拒绝访问（403）",
        404 => "找不到正式版或 Latest 发布",
        429 => "GitHub 请求过于频繁，请稍后重试",
        _ => $"GitHub {statusCode}",
    };

    public static string ParseTagRefSha(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("object", out var obj))
            return NormalizeSha(Str(obj, "sha"));
        return NormalizeSha(Str(doc.RootElement, "sha"));
    }

    public static AppReleaseAsset? FindAsset(AppRelease release, string assetName) =>
        release.Assets.FirstOrDefault(a => a.Name.Equals(assetName, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<string> AssetNameCandidates(string preferred)
    {
        if (preferred.Equals(WindowsLightAssetName, StringComparison.OrdinalIgnoreCase)
            || preferred.Equals(WindowsAssetName, StringComparison.OrdinalIgnoreCase))
        {
            if (preferred.Equals(WindowsLightAssetName, StringComparison.OrdinalIgnoreCase))
                return [WindowsLightAssetName, WindowsAssetName];
            return [WindowsAssetName];
        }
        if (preferred.Equals(MacosAssetName, StringComparison.OrdinalIgnoreCase))
            return [MacosAssetName];
        return [preferred];
    }

    public static AppReleaseAsset? FindPreferredAsset(AppRelease release, string preferredName)
    {
        foreach (var name in AssetNameCandidates(preferredName))
        {
            var asset = FindAsset(release, name);
            if (asset is null) continue;
            if (!IsAllowedDownloadUrl(asset.Url)) continue;
            if (asset.Size > MaxBytesForAsset(name)) continue;
            return asset;
        }
        return null;
    }

    public static bool IsOurWindowsExe(string? fileName)
    {
        var name = (fileName ?? "").Trim();
        return name.Equals(WindowsExeName, StringComparison.OrdinalIgnoreCase)
            || name.Equals(LegacyWindowsExeName, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsOurMacApp(string? fileName)
    {
        var name = (fileName ?? "").Trim();
        return name.Equals(MacAppName, StringComparison.OrdinalIgnoreCase)
            || name.Equals(LegacyMacAppName, StringComparison.OrdinalIgnoreCase);
    }

    /// 发版时间戳形如 `2026.12.27.0956`，包含日期和时分；
    /// 不能按 semver 截成 `2026.12.27` 比较，否则同一天内的旧构建会被误判为更新。
    public static int? CompareBuildTimestamps(string? left, string? right)
    {
        var a = (left ?? "").Trim();
        var b = (right ?? "").Trim();
        if (!IsBuildTimestamp(a) || !IsBuildTimestamp(b)) return null;
        return string.CompareOrdinal(a, b) switch { < 0 => -1, > 0 => 1, _ => 0 };
    }

    public static bool IsBuildTimestamp(string? raw)
    {
        var parts = (raw ?? "").Trim().Split('.');
        if (parts.Length != 4) return false;
        int[] widths = { 4, 2, 2, 4 };
        for (var i = 0; i < 4; i++)
        {
            if (parts[i].Length != widths[i] || !parts[i].All(char.IsDigit)) return false;
        }
        return true;
    }

    public static UpdateDecision Evaluate(
        AppRelease release,
        string assetName,
        string currentSha,
        string installedSha = "",
        long installedAssetId = 0,
        string? currentVersion = null)
    {
        var asset = FindPreferredAsset(release, assetName);
        if (asset is null)
            return new UpdateDecision { Message = "最新发布没有本平台安装包" };
        if (!IsAllowedDownloadUrl(asset.Url))
            return new UpdateDecision { Message = "更新地址无效" };
        if (asset.Size > MaxBytesForAsset(asset.Name))
            return new UpdateDecision { Message = "安装包过大，已取消更新" };

        var localRaw = (currentVersion ?? ProductVersion).Trim();
        var stampCmp = CompareBuildTimestamps(release.Version, localRaw);
        if (stampCmp.HasValue)
        {
            if (stampCmp.Value < 0)
                return new UpdateDecision { UpToDate = true, Message = "已是最新版本", Release = release, Asset = asset };
            if (stampCmp.Value > 0)
                return Available(release, asset);
        }
        else
        {
            var remoteVersion = NormalizeProductVersion(release.Version);
            if (remoteVersion.Length == 0)
                remoteVersion = ProductVersionFromRelease(release.Tag, release.Body);
            var localVersion = NormalizeProductVersion(localRaw);
            if (remoteVersion.Length > 0 && localVersion.Length > 0)
            {
                var cmp = CompareProductVersions(remoteVersion, localVersion);
                if (cmp < 0)
                    return new UpdateDecision { UpToDate = true, Message = "已是最新版本", Release = release, Asset = asset };
                if (cmp > 0)
                    return Available(release, asset);
            }
        }

        var localSha = NormalizeSha(currentSha);
        if (localSha.Length == 0) localSha = NormalizeSha(installedSha);
        var remoteSha = NormalizeSha(release.CommitSha);
        if (remoteSha.Length > 0 && SameSha(localSha, remoteSha))
            return new UpdateDecision { UpToDate = true, Message = "已是最新版本", Release = release, Asset = asset };
        if (remoteSha.Length == 0 && installedAssetId > 0 && installedAssetId == asset.Id)
            return new UpdateDecision { UpToDate = true, Message = "已是最新版本", Release = release, Asset = asset };
        if (remoteSha.Length > 0 && SameSha(localSha, remoteSha) == false && localSha.Length > 0)
            return Available(release, asset);
        if (localSha.Length == 0)
            return Available(release, asset);
        if (remoteSha.Length > 0 && !SameSha(localSha, remoteSha))
            return Available(release, asset);
        return new UpdateDecision { UpToDate = true, Message = "已是最新版本", Release = release, Asset = asset };
    }

    public readonly record struct RememberedInstall(string Sha, long AssetId);

    /// <summary>
    /// Write a pending stamp only after the replace helper actually started.
    /// The installed SHA is recorded later, when the new process confirms its commit hash.
    /// </summary>
    public static RememberedInstall? RememberedInstallAfterHelper(string sha, long assetId, bool helperStarted) =>
        helperStarted ? new RememberedInstall(NormalizeSha(sha), assetId) : null;

    public const string PendingInstallFileName = "update-pending.json";

    public static string PendingInstallPath(string directory) =>
        Path.Combine(directory, PendingInstallFileName);

    public static void WritePendingInstall(string directory, string sha, long assetId)
    {
        Directory.CreateDirectory(directory);
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["sha"] = NormalizeSha(sha),
            ["asset_id"] = assetId,
        });
        File.WriteAllText(PendingInstallPath(directory), json);
    }

    public static RememberedInstall? ReadPendingInstall(string directory)
    {
        var path = PendingInstallPath(directory);
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var sha = NormalizeSha(doc.RootElement.TryGetProperty("sha", out var shaEl) ? shaEl.GetString() : "");
            if (sha.Length == 0) return null;
            long id = 0;
            if (doc.RootElement.TryGetProperty("asset_id", out var idEl) && idEl.TryGetInt64(out var parsed))
                id = parsed;
            return new RememberedInstall(sha, id);
        }
        catch
        {
            return null;
        }
    }

    public static void ClearPendingInstall(string directory)
    {
        try { File.Delete(PendingInstallPath(directory)); }
        catch { }
    }

    public static RememberedInstall? ConfirmPendingInstall(string currentSha, RememberedInstall? pending)
    {
        if (pending is null) return null;
        var current = NormalizeSha(currentSha);
        if (current.Length == 0) return null;
        return SameSha(current, pending.Value.Sha) ? pending : null;
    }

    public static bool PendingInstallFailed(string currentSha, RememberedInstall? pending) =>
        RustCore.Bool("pending_install_failed", new { current_sha = currentSha ?? "", pending = pending is { } item ? new { sha = item.Sha, asset_id = item.AssetId } : null });

    static UpdateDecision Available(AppRelease release, AppReleaseAsset asset) =>
        new()
        {
            Available = true,
            Message = $"发现新版本 {FormatReleaseLabel(release.Version.Length > 0 ? release.Version : ProductVersionFromRelease(release.Tag, release.Body), release.CommitSha)}",
            Release = release,
            Asset = asset,
        };

    public static string ShortSha(string? sha)
    {
        var value = NormalizeSha(sha);
        if (value.Length == 0) return LatestTag;
        return value.Length > 7 ? value[..7] : value;
    }

    public static bool ShouldAutoCheck(string lastCheckAt, DateTimeOffset now, bool manual)
    {
        if (manual) return true;
        var last = ParseIso(lastCheckAt);
        if (last is null) return true;
        return now - last.Value >= AutoCheckInterval;
    }

    public static DateTimeOffset? ParseIso(string? raw)
    {
        var s = (raw ?? "").Trim();
        if (s.Length == 0) return null;
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt))
            return dt;
        return null;
    }

    public static string NowIso(DateTimeOffset? now = null) =>
        (now ?? DateTimeOffset.UtcNow).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    public static void ExtractZipSafe(string zipPath, string destDir)
    {
        Directory.CreateDirectory(destDir);
        var destFull = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/')) continue;
            var relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(relative) || relative.Contains("..", StringComparison.Ordinal))
                throw new InvalidOperationException("安装包路径不安全");
            var dest = Path.GetFullPath(Path.Combine(destDir, relative));
            if (!dest.StartsWith(destFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("安装包路径不安全");
            var parent = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(dest);
                continue;
            }
            entry.ExtractToFile(dest, true);
        }
    }

    public static string? FindExtractedWindowsExe(string destDir)
    {
        foreach (var wanted in new[] { WindowsExeName, LegacyWindowsExeName })
        {
            foreach (var file in Directory.EnumerateFiles(destDir, wanted, SearchOption.AllDirectories))
                return file;
        }
        return null;
    }

    public static string? FindExtractedMacApp(string destDir)
    {
        foreach (var dir in Directory.EnumerateDirectories(destDir, "*.app", SearchOption.AllDirectories))
        {
            if (IsOurMacApp(Path.GetFileName(dir)))
                return dir;
        }
        return null;
    }

    static string Str(JsonElement raw, string key) =>
        raw.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
