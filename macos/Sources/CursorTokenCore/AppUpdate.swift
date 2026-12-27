import Foundation

public struct AppReleaseAsset: Equatable, Sendable {
    public var id: Int64
    public var name: String
    public var url: String
    public var size: Int64
    public var updatedAt: String

    public init(id: Int64 = 0, name: String = "", url: String = "", size: Int64 = 0, updatedAt: String = "") {
        self.id = id
        self.name = name
        self.url = url
        self.size = size
        self.updatedAt = updatedAt
    }
}

public struct AppRelease: Equatable, Sendable {
    public var tag: String
    public var version: String
    public var body: String
    public var commitSha: String
    public var pageUrl: String
    public var publishedAt: String
    public var assets: [AppReleaseAsset]

    public init(
        tag: String = "",
        version: String = "",
        body: String = "",
        commitSha: String = "",
        pageUrl: String = "",
        publishedAt: String = "",
        assets: [AppReleaseAsset] = []
    ) {
        self.tag = tag
        self.version = version
        self.body = body
        self.commitSha = commitSha
        self.pageUrl = pageUrl
        self.publishedAt = publishedAt
        self.assets = assets
    }
}

public struct UpdateDecision: Equatable, Sendable {
    public var upToDate: Bool
    public var available: Bool
    public var message: String
    public var release: AppRelease?
    public var asset: AppReleaseAsset?

    public init(
        upToDate: Bool = false,
        available: Bool = false,
        message: String = "",
        release: AppRelease? = nil,
        asset: AppReleaseAsset? = nil
    ) {
        self.upToDate = upToDate
        self.available = available
        self.message = message
        self.release = release
        self.asset = asset
    }
}

public enum AppUpdate {
    public static let repoOwner = "sydy"
    public static let repoName = "CursorRemain"
    public static let latestTag = "latest"
    public static let windowsAssetName = "CursorRemain-windows.zip"
    public static let windowsLightAssetName = "CursorRemain-windows-light.zip"
    public static let macosAssetName = "CursorRemain-macos.zip"
    public static let legacyWindowsAssetName = "CursorTokenTray-windows.zip"
    public static let legacyMacosAssetName = "CursorTokenTray-macos.zip"
    public static let windowsExeName = "CursorRemain.exe"
    public static let legacyWindowsExeName = "CursorTokenTray.exe"
    public static let macAppName = "CursorRemain.app"
    public static let legacyMacAppName = "CursorTokenTray.app"
    public static let productVersion = "2.2.9"

    /// 发版时打进 Info.plist 的时间戳（`YYYY.MM.DD.HHMM`，北京时间）。
    /// 每次构建都不同；开发态（`swift test` / 直跑二进制）没有这个键，回退产品版本。
    public static var buildVersion: String {
        let raw = (Bundle.main.object(forInfoDictionaryKey: "BuildVersion") as? String ?? "").trimmingCharacters(in: .whitespaces)
        return raw.isEmpty ? productVersion : raw
    }
    public static let maxZipBytes: Int64 = 140 * 1024 * 1024
    public static let maxLightZipBytes: Int64 = 40 * 1024 * 1024
    public static let autoCheckInterval: TimeInterval = 12 * 60 * 60
    public static let startupDelay: TimeInterval = 20

    /// CP-1 发版中心托管的自动更新清单；客户端优先读取这里，失败时才回退 GitHub Releases。
    public static let cp1UpdateURLString = "https://cp-1.harker.cn/cursorremain/update.json"
    public static let cp1ReleasePageURLString = "https://cp-1.harker.cn/cursorremain/"

    public static var cp1UpdateURL: URL {
        URL(string: cp1UpdateURLString)!
    }

    public static var cp1ReleasePageURL: URL {
        URL(string: cp1ReleasePageURLString)!
    }

    public static var officialLatestPageURL: URL {
        URL(string: "https://github.com/\(repoOwner)/\(repoName)/releases/latest")!
    }

    public static var latestReleasePageURL: URL {
        URL(string: "https://github.com/\(repoOwner)/\(repoName)/releases/tag/\(latestTag)")!
    }

    public static var apiOfficialLatestURL: URL {
        URL(string: "https://api.github.com/repos/\(repoOwner)/\(repoName)/releases/latest")!
    }

    public static var apiLatestReleaseURL: URL {
        URL(string: "https://api.github.com/repos/\(repoOwner)/\(repoName)/releases/tags/\(latestTag)")!
    }

    public static var apiLatestRefURL: URL {
        URL(string: "https://api.github.com/repos/\(repoOwner)/\(repoName)/git/refs/tags/\(latestTag)")!
    }

    public static var userAgent: String {
        "CursorRemain/\(productVersion) (+https://github.com/\(repoOwner)/\(repoName))"
    }

    public static func assetDownloadURL(_ assetName: String, tag: String? = nil) -> String {
        let releaseTag = (tag ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        let used = releaseTag.isEmpty ? latestTag : releaseTag
        return "https://github.com/\(repoOwner)/\(repoName)/releases/download/\(used)/\(assetName)"
    }

    public static func shouldFallbackFromApi(_ statusCode: Int) -> Bool {
        RustCore.bool("should_fallback_from_api", ["status_code": statusCode])
    }

    public static var platformAssetName: String {
        #if os(Windows)
        windowsAssetName
        #else
        macosAssetName
        #endif
    }

    public static func isWindowsLightAssetName(_ name: String?) -> Bool {
        RustCore.bool("is_windows_light_asset_name", ["name": name ?? ""])
    }

    public static func preferredWindowsAssetName(preferLight: Bool) -> String {
        RustCore.string("preferred_windows_asset_name", ["prefer_light": preferLight])
    }

    public static func maxBytesForAsset(_ name: String?) -> Int64 {
        isWindowsLightAssetName(name) ? maxLightZipBytes : maxZipBytes
    }

    /// 每个平台把自己的「提交号 + 发版时间戳」写成一个小附件，和 zip 在同一次发布里一起上传。
    /// Windows 与 macOS 各自独立覆盖 `latest` 里的包，只靠发布说明里的提交号会出现
    /// 「说明写着 A、包其实是 B」的错位，更新就会被误判成不一致而取消。
    public static let windowsStampAssetName = "windows.sha"
    public static let macosStampAssetName = "macos.sha"

    public static func stampAssetName(for assetName: String?) -> String {
        let name = (assetName ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if name.isEmpty { return "" }
        if name.caseInsensitiveCompare(windowsAssetName) == .orderedSame
            || name.caseInsensitiveCompare(windowsLightAssetName) == .orderedSame {
            return windowsStampAssetName
        }
        if name.caseInsensitiveCompare(macosAssetName) == .orderedSame { return macosStampAssetName }
        return ""
    }

    public struct BuildStamp: Equatable, Sendable {
        public var sha: String
        public var version: String

        public init(sha: String = "", version: String = "") {
            self.sha = sha
            self.version = version
        }
    }

    /// 附件内容形如「提交号 + 换行 + 发版时间戳」，两行都可缺省，认不出的部分留空。
    public static func parseStamp(_ text: String?) -> BuildStamp {
        var sha = ""
        var version = ""
        let tokens = (text ?? "").components(separatedBy: CharacterSet(charactersIn: " \t\r\n"))
        for token in tokens where !token.isEmpty {
            if version.isEmpty,
               token.range(of: #"^\d{4}\.\d{2}\.\d{2}\.\d{4}$"#, options: .regularExpression) != nil {
                version = token
                continue
            }
            if sha.isEmpty {
                let candidate = normalizeSha(token)
                if candidate.count >= 7 { sha = candidate }
            }
        }
        return BuildStamp(sha: sha, version: version)
    }

    public static func normalizeSha(_ raw: String?) -> String {
        RustCore.string("normalize_sha", ["input": raw ?? ""])
    }

    public static func extractSha(_ text: String?) -> String {
        RustCore.string("extract_sha", ["text": text ?? ""])
    }

    public static func sameSha(_ left: String?, _ right: String?) -> Bool {
        RustCore.bool("same_sha", ["left": left ?? "", "right": right ?? ""])
    }

    /// The rolling release notes can move to a new commit while the macOS zip is still
    /// the previous build. Quitting in that case leaves no process running, because the
    /// helper refuses to relaunch when the bundle hash does not match the notes.
    public static func stagedBundleMatchesRelease(expectedSha: String, stagedSha: String) -> Bool {
        let expected = normalizeSha(expectedSha)
        if expected.isEmpty { return true }
        return sameSha(stagedSha, expected)
    }

    public static func gitCommitFromInfoPlist(_ data: Data) -> String {
        guard let obj = try? PropertyListSerialization.propertyList(from: data, options: [], format: nil) as? [String: Any]
        else { return "" }
        let commit = normalizeSha(stringValue(obj["GitCommit"]))
        if !commit.isEmpty { return commit }
        return normalizeSha(stringValue(obj["SourceRevision"]))
    }

    public static func shaFromInformationalVersion(_ informational: String?) -> String {
        RustCore.string("sha_from_informational_version", ["input": informational ?? ""])
    }

    public static func versionFromInformational(_ informational: String?) -> String {
        var info = (informational ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if info.isEmpty { return "" }
        if let plus = info.firstIndex(of: "+") {
            info = String(info[..<plus])
        }
        return normalizeProductVersion(info)
    }

    public static func normalizeProductVersion(_ raw: String?) -> String {
        RustCore.string("normalize_product_version", ["input": raw ?? ""])
    }

    public static func extractProductVersion(_ text: String?) -> String {
        let raw = text ?? ""
        if let match = firstMatch(raw, pattern: #"(?i)\bv?(\d+\.\d+\.\d+)\b"#) {
            return match
        }
        return normalizeProductVersion(raw)
    }

    public static func productVersionFromRelease(_ tag: String?, body: String? = nil) -> String {
        RustCore.string("product_version_from_release", ["tag": tag ?? "", "body": body ?? ""])
    }

    public static func compareProductVersions(_ left: String?, _ right: String?) -> Int {
        RustCore.intValue("compare_product_versions", ["left": left ?? "", "right": right ?? ""])
    }

    public static func parseProductVersion(_ raw: String?) -> [Int]? {
        let version = normalizeProductVersion(raw)
        if version.isEmpty { return nil }
        let core = version.split(separator: "-", maxSplits: 1, omittingEmptySubsequences: false).first.map(String.init) ?? version
        let bits = core.split(separator: ".")
        guard bits.count == 3 else { return nil }
        var parts: [Int] = []
        for bit in bits {
            guard let n = Int(bit), n >= 0 else { return nil }
            parts.append(n)
        }
        return parts
    }

    public static func formatReleaseLabel(version: String?, sha: String?) -> String {
        let ver = normalizeProductVersion(version)
        let short = shortSha(sha)
        if !ver.isEmpty && !short.isEmpty && short != latestTag {
            return "\(ver) (\(short))"
        }
        if !ver.isEmpty { return ver }
        return short.isEmpty ? latestTag : short
    }

    /// Picks the newest of the two channels, never the next one above the local build: a single
    /// check must jump straight to the newest release instead of climbing version by version.
    public static func chooseRelease(official: AppRelease?, rolling: AppRelease?, currentVersion: String? = nil) -> AppRelease? {
        guard let official else { return rolling }
        guard let rolling else { return official }
        return newestRelease(official: official, rolling: rolling)
    }

    /// Highest version wins. A tie, or a channel without a readable version, keeps the rolling build,
    /// which is the tag rewritten on every release and therefore the freshest one.
    static func newestRelease(official: AppRelease, rolling: AppRelease) -> AppRelease {
        let officialVer = releaseVersion(official)
        let rollingVer = releaseVersion(rolling)
        if !officialVer.isEmpty, !rollingVer.isEmpty, compareProductVersions(officialVer, rollingVer) > 0 {
            return official
        }
        return rolling
    }

    static func releaseVersion(_ release: AppRelease) -> String {
        let normalized = normalizeProductVersion(release.version)
        return normalized.isEmpty
            ? productVersionFromRelease(release.tag, body: release.body)
            : normalized
    }

    public static var currentCommitSha: String {
        for key in ["GitCommit", "SourceRevision"] {
            if let raw = Bundle.main.object(forInfoDictionaryKey: key) as? String {
                let sha = normalizeSha(raw)
                if !sha.isEmpty { return sha }
            }
        }
        return ""
    }

    public static func displayVersion(_ sha: String? = nil) -> String {
        var value = normalizeSha(sha ?? currentCommitSha)
        if value.count > 7 { value = String(value.prefix(7)) }
        return value.isEmpty ? buildVersion : "\(buildVersion) (\(value))"
    }

    public static func isAllowedDownloadURL(_ raw: String?) -> Bool {
        RustCore.bool("is_allowed_download_url", ["url": raw ?? ""])
    }

    public static func looksPackagedWindows(_ processPath: String?) -> Bool {
        RustCore.bool("looks_packaged_windows", ["path": processPath ?? ""])
    }

    public static func looksPackagedMacos(_ bundleOrExePath: String?) -> Bool {
        RustCore.bool("looks_packaged_macos", ["path": bundleOrExePath ?? ""])
    }

    public static func appBundlePath(_ path: String) -> String {
        let value = path.replacingOccurrences(of: "\\", with: "/").trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        let withSlash = "/" + value.trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        if let range = withSlash.range(of: ".app/", options: .caseInsensitive) {
            return String(withSlash[..<range.upperBound].dropLast())
        }
        if withSlash.lowercased().hasSuffix(".app") { return withSlash }
        return path
    }

    public static func canSelfUpdate(processPath: String? = nil, macosBundlePath: String? = nil) -> Bool {
        #if os(Windows)
        return looksPackagedWindows(processPath)
        #elseif os(macOS)
        let path = macosBundlePath ?? processPath ?? Bundle.main.bundlePath
        return looksPackagedMacos(path)
        #else
        return false
        #endif
    }

    public static func parseRelease(_ json: String) throws -> AppRelease {
        guard let data = json.data(using: .utf8),
              let obj = try JSONSerialization.jsonObject(with: data) as? [String: Any]
        else { throw CursorAPIError("更新信息格式异常") }
        return parseRelease(obj)
    }

    public static func parseRelease(_ raw: [String: Any]) -> AppRelease {
        let tag = stringValue(raw["tag_name"])
        let body = stringValue(raw["body"])
        var page = stringValue(raw["html_url"])
        if page.isEmpty {
            page = !tag.isEmpty && tag != latestTag
                ? "https://github.com/\(repoOwner)/\(repoName)/releases/tag/\(tag)"
                : latestReleasePageURL.absoluteString
        }
        var sha = extractSha(body)
        if sha.isEmpty { sha = normalizeSha(stringValue(raw["target_commitish"])) }
        var assets: [AppReleaseAsset] = []
        if let rows = raw["assets"] as? [[String: Any]] {
            for item in rows {
                let name = stringValue(item["name"])
                let url = stringValue(item["browser_download_url"])
                if name.isEmpty || url.isEmpty { continue }
                assets.append(AppReleaseAsset(
                    id: int64Value(item["id"]),
                    name: name,
                    url: url,
                    size: int64Value(item["size"]),
                    updatedAt: stringValue(item["updated_at"])
                ))
            }
        }
        return AppRelease(
            tag: tag.isEmpty ? latestTag : tag,
            version: productVersionFromRelease(tag, body: body),
            body: body,
            commitSha: sha,
            pageUrl: page,
            publishedAt: stringValue(raw["published_at"]),
            assets: assets
        )
    }

    public static func knownAssets(_ tag: String? = nil) -> [AppReleaseAsset] {
        [
            AppReleaseAsset(name: windowsAssetName, url: assetDownloadURL(windowsAssetName, tag: tag)),
            AppReleaseAsset(name: macosAssetName, url: assetDownloadURL(macosAssetName, tag: tag)),
        ]
    }

    public static func parseReleasePage(_ html: String) throws -> AppRelease {
        var sha = extractSha(html)
        if sha.isEmpty, let match = firstMatch(html, pattern: #"(?i)/commit/([0-9a-f]{7,40})"#) {
            sha = normalizeSha(match)
        }
        if sha.isEmpty { throw CursorAPIError("发布页里找不到提交哈希") }
        return AppRelease(
            tag: latestTag,
            version: productVersionFromRelease("", body: html),
            body: html,
            commitSha: sha,
            pageUrl: latestReleasePageURL.absoluteString,
            assets: knownAssets()
        )
    }

    public static func httpStatusMessage(_ statusCode: Int) -> String {
        switch statusCode {
        case 401, 403: return "GitHub 接口拒绝访问（403）"
        case 404: return "找不到正式版或 Latest 发布"
        case 429: return "GitHub 请求过于频繁，请稍后重试"
        default: return "GitHub \(statusCode)"
        }
    }

    public static func parseTagRefSha(_ json: String) -> String {
        guard let data = json.data(using: .utf8),
              let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
        else { return "" }
        if let nested = obj["object"] as? [String: Any] {
            return normalizeSha(stringValue(nested["sha"]))
        }
        return normalizeSha(stringValue(obj["sha"]))
    }

    public static func findAsset(_ release: AppRelease, name: String) -> AppReleaseAsset? {
        release.assets.first { $0.name.caseInsensitiveCompare(name) == .orderedSame }
    }

    public static func assetNameCandidates(_ preferred: String) -> [String] {
        if preferred.caseInsensitiveCompare(windowsLightAssetName) == .orderedSame
            || preferred.caseInsensitiveCompare(windowsAssetName) == .orderedSame {
            if preferred.caseInsensitiveCompare(windowsLightAssetName) == .orderedSame {
                return [windowsLightAssetName, windowsAssetName]
            }
            return [windowsAssetName]
        }
        if preferred.caseInsensitiveCompare(macosAssetName) == .orderedSame {
            return [macosAssetName]
        }
        return [preferred]
    }

    public static func findPreferredAsset(_ release: AppRelease, name: String) -> AppReleaseAsset? {
        for candidate in assetNameCandidates(name) {
            guard let asset = findAsset(release, name: candidate) else { continue }
            if !isAllowedDownloadURL(asset.url) { continue }
            if asset.size > maxBytesForAsset(candidate) { continue }
            return asset
        }
        return nil
    }

    public static func isOurWindowsExe(_ fileName: String?) -> Bool {
        let name = (fileName ?? "").trimmingCharacters(in: .whitespaces)
        return name.caseInsensitiveCompare(windowsExeName) == .orderedSame
            || name.caseInsensitiveCompare(legacyWindowsExeName) == .orderedSame
    }

    public static func isOurMacApp(_ fileName: String?) -> Bool {
        let name = (fileName ?? "").trimmingCharacters(in: .whitespaces)
        return name.caseInsensitiveCompare(macAppName) == .orderedSame
            || name.caseInsensitiveCompare(legacyMacAppName) == .orderedSame
    }

    public static func evaluate(
        release: AppRelease,
        assetName: String,
        currentSha: String,
        installedSha: String = "",
        installedAssetId: Int64 = 0,
        currentVersion: String? = nil
    ) -> UpdateDecision {
        guard let asset = findPreferredAsset(release, name: assetName) else {
            return UpdateDecision(message: "最新发布没有本平台安装包")
        }
        if !isAllowedDownloadURL(asset.url) {
            return UpdateDecision(message: "更新地址无效")
        }
        if asset.size > maxBytesForAsset(asset.name) {
            return UpdateDecision(message: "安装包过大，已取消更新")
        }
        let localRaw = (currentVersion ?? productVersion).trimmingCharacters(in: .whitespaces)
        if let cmp = compareBuildTimestamps(release.version, localRaw) {
            if cmp < 0 {
                return UpdateDecision(upToDate: true, message: "已是最新版本", release: release, asset: asset)
            }
            if cmp > 0 {
                return available(release, asset)
            }
        } else {
            var remoteVersion = normalizeProductVersion(release.version)
            if remoteVersion.isEmpty {
                remoteVersion = productVersionFromRelease(release.tag, body: release.body)
            }
            let localVersion = normalizeProductVersion(localRaw)
            if !remoteVersion.isEmpty, !localVersion.isEmpty {
                let cmp = compareProductVersions(remoteVersion, localVersion)
                if cmp < 0 {
                    return UpdateDecision(upToDate: true, message: "已是最新版本", release: release, asset: asset)
                }
                if cmp > 0 {
                    return available(release, asset)
                }
            }
        }
        var localSha = normalizeSha(currentSha)
        if localSha.isEmpty { localSha = normalizeSha(installedSha) }
        let remoteSha = normalizeSha(release.commitSha)
        if !remoteSha.isEmpty, sameSha(localSha, remoteSha) {
            return UpdateDecision(upToDate: true, message: "已是最新版本", release: release, asset: asset)
        }
        if remoteSha.isEmpty, installedAssetId > 0, installedAssetId == asset.id {
            return UpdateDecision(upToDate: true, message: "已是最新版本", release: release, asset: asset)
        }
        if !remoteSha.isEmpty, !localSha.isEmpty, !sameSha(localSha, remoteSha) {
            return available(release, asset)
        }
        if localSha.isEmpty {
            return available(release, asset)
        }
        if !remoteSha.isEmpty, !sameSha(localSha, remoteSha) {
            return available(release, asset)
        }
        return UpdateDecision(upToDate: true, message: "已是最新版本", release: release, asset: asset)
    }

    public struct RememberedInstall: Equatable, Sendable {
        public var sha: String
        public var assetId: Int64
        public init(sha: String, assetId: Int64) {
            self.sha = sha
            self.assetId = assetId
        }
    }

    /// Write a pending stamp only after the replace helper actually started.
    /// The installed SHA is recorded later, when the new process confirms its bundle hash.
    public static func rememberedInstallAfterHelper(sha: String, assetId: Int64, helperStarted: Bool) -> RememberedInstall? {
        helperStarted ? RememberedInstall(sha: normalizeSha(sha), assetId: assetId) : nil
    }

    public static let pendingInstallFileName = "update-pending.json"

    public static func pendingInstallPath(directory: URL) -> URL {
        directory.appendingPathComponent(pendingInstallFileName)
    }

    public static func writePendingInstall(directory: URL, sha: String, assetId: Int64) {
        let obj: [String: Any] = ["sha": normalizeSha(sha), "asset_id": assetId]
        guard let data = try? JSONSerialization.data(withJSONObject: obj, options: []) else { return }
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        try? data.write(to: pendingInstallPath(directory: directory), options: .atomic)
    }

    public static func readPendingInstall(directory: URL) -> RememberedInstall? {
        guard let data = try? Data(contentsOf: pendingInstallPath(directory: directory)),
              let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
        else { return nil }
        let sha = normalizeSha(stringValue(obj["sha"]))
        if sha.isEmpty { return nil }
        return RememberedInstall(sha: sha, assetId: int64Value(obj["asset_id"]))
    }

    public static func clearPendingInstall(directory: URL) {
        try? FileManager.default.removeItem(at: pendingInstallPath(directory: directory))
    }

    public static func confirmPendingInstall(currentSha: String, pending: RememberedInstall?) -> RememberedInstall? {
        guard let pending else { return nil }
        let current = normalizeSha(currentSha)
        if current.isEmpty { return nil }
        return sameSha(current, pending.sha) ? pending : nil
    }

    public static func pendingInstallFailed(currentSha: String, pending: RememberedInstall?) -> Bool {
        RustCore.bool("pending_install_failed", ["current_sha": currentSha, "pending": pending.map { ["sha": $0.sha, "asset_id": $0.assetId] } as Any])
    }

    public static func shellQuote(_ value: String) -> String {
        "'" + value.replacingOccurrences(of: "'", with: "'\\''") + "'"
    }

    public static func detachedHelperLaunchCommand(
        script: String,
        pid: String,
        source: String,
        destination: String,
        expectedSha: String,
        log: String
    ) -> String {
        "/usr/bin/nohup \(shellQuote(script)) \(pid) \(shellQuote(source)) \(shellQuote(destination)) \(shellQuote(expectedSha)) >>\(shellQuote(log)) 2>&1 &"
    }

    public static func shortSha(_ sha: String?) -> String {
        var value = normalizeSha(sha)
        if value.isEmpty { return latestTag }
        if value.count > 7 { value = String(value.prefix(7)) }
        return value
    }

    /// 发版时间戳形如 `2026.12.27.0956`，包含日期和时分；
    /// 不能按 semver 截成 `2026.12.27` 比较，否则同一天内的旧构建会被误判为更新。
    public static func compareBuildTimestamps(_ left: String, _ right: String) -> Int? {
        let a = left.trimmingCharacters(in: .whitespaces)
        let b = right.trimmingCharacters(in: .whitespaces)
        guard isBuildTimestamp(a), isBuildTimestamp(b) else { return nil }
        if a == b { return 0 }
        return a < b ? -1 : 1
    }

    public static func isBuildTimestamp(_ raw: String) -> Bool {
        let parts = raw.split(separator: ".", omittingEmptySubsequences: false)
        guard parts.count == 4 else { return false }
        let widths = [4, 2, 2, 4]
        for (part, width) in zip(parts, widths) {
            guard part.count == width, part.allSatisfy({ $0.isASCII && $0.isNumber }) else { return false }
        }
        return true
    }

    public static func shouldAutoCheck(lastCheckAt: String, now: Date = Date(), manual: Bool) -> Bool {
        if manual { return true }
        guard let last = parseIso(lastCheckAt) else { return true }
        return now.timeIntervalSince(last) >= autoCheckInterval
    }

    public static func parseIso(_ raw: String?) -> Date? {
        let s = (raw ?? "").trimmingCharacters(in: .whitespaces)
        if s.isEmpty { return nil }
        let iso = ISO8601DateFormatter()
        iso.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let d = iso.date(from: s) { return d }
        iso.formatOptions = [.withInternetDateTime]
        return iso.date(from: s)
    }

    public static func nowIso(_ date: Date = Date()) -> String {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime]
        return f.string(from: date)
    }

    static func available(_ release: AppRelease, _ asset: AppReleaseAsset) -> UpdateDecision {
        let version = release.version.isEmpty ? productVersionFromRelease(release.tag, body: release.body) : release.version
        return UpdateDecision(
            available: true,
            message: "发现新版本 \(formatReleaseLabel(version: version, sha: release.commitSha))",
            release: release,
            asset: asset
        )
    }

    static func firstMatch(_ text: String, pattern: String) -> String? {
        guard let regex = try? NSRegularExpression(pattern: pattern) else { return nil }
        let range = NSRange(text.startIndex..<text.endIndex, in: text)
        guard let match = regex.firstMatch(in: text, range: range), match.numberOfRanges > 1,
              let swiftRange = Range(match.range(at: 1), in: text)
        else { return nil }
        return String(text[swiftRange])
    }

    static func stringValue(_ raw: Any?) -> String {
        (raw as? String) ?? ""
    }

    static func int64Value(_ raw: Any?) -> Int64 {
        if let n = raw as? NSNumber { return n.int64Value }
        if let i = raw as? Int64 { return i }
        if let i = raw as? Int { return Int64(i) }
        if let s = raw as? String, let v = Int64(s) { return v }
        return 0
    }
}
