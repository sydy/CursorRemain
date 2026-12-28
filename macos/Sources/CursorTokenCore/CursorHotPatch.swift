import Foundation

/// Cursor「无感换号」热切补丁（main.js）的检测与升级。
/// v2（旧「无感换号」面板注入的版本）只更新 4 个登录键；v3 支持逐键写入服务端下发的完整
/// `cursorAuth/*` 快照（外加 `glass.lastSignedInAuthId`），内存与磁盘状态一致。
public enum CursorHotPatch {
    public enum Mode: String, Equatable, Sendable {
        /// 主进程补丁支持全量 keys（v3）。
        case full
        /// 旧版补丁（只认 accessToken/refreshToken/email/signUpType）。
        case basic
        case none
    }

    public struct InstallResult: Equatable, Sendable {
        public var ok: Bool
        public var changed: Bool
        public var message: String
        public var backupPath: String?
    }

    static let mainMarkV3 = "__CRA_MAIN_HOT_AUTH__v3"
    static let mainMarkV2 = "__CRA_MAIN_HOT_AUTH__v2"
    static let mainEnd = "/*__CRA_MAIN_HOT_AUTH_END__*/"

    static let mainAnchors = [
        "constructor(e,t,n,r){super(),this.storage=e,this.server=t,this.spaceXMode=n,this.xaiSession=r,this.read=s=>this.storage.get(s);",
        "constructor(e,t,n,r){super(),this.storage=e,this.server=t,this.spaceXMode=n,this.xaiSession=r,this.read=s=>this.storage.get(s),this.listeners=new Set,this.deliveryPending=!1,this.storageListenerRegistered=!1;",
    ]

    static let mainInjectV3 = #"""
/*__CRA_MAIN_HOT_AUTH__v3*/
try{(function(){if(globalThis.__CRA_MAIN_HOT_AUTH__)return;globalThis.__CRA_MAIN_HOT_AUTH__=1;const B="http://127.0.0.1:8613";let nonce="",busy=false;const apply=d=>{if(!d||!d.accessToken||!d.nonce||d.nonce===nonce)return;try{const ks=d.keys&&typeof d.keys==="object"?d.keys:null;if(ks){for(const k in ks){if(typeof k==="string"&&(k.indexOf("cursorAuth/")===0||k==="glass.lastSignedInAuthId")&&typeof ks[k]==="string"&&ks[k]){this.storage.store(k,ks[k])}}}else{this.storage.store("cursorAuth/refreshToken",d.refreshToken||d.accessToken);if(d.email)this.storage.store("cursorAuth/cachedEmail",d.email);this.storage.store("cursorAuth/cachedSignUpType",d.signUpType||"unknown");this.storage.store("cursorAuth/accessToken",d.accessToken)}nonce=d.nonce;try{console.log("[CursorRemain] main hot auth applied:",d.email||"")}catch(_){};fetch(B+"/hot-auth/ack?nonce="+encodeURIComponent(d.nonce)+"&source=main").catch(()=>{})}catch(err){try{console.log("[CursorRemain] main hot auth failed:",String(err))}catch(_){}}};const tick=()=>{if(busy)return;busy=true;fetch(B+"/hot-auth?t="+Date.now(),{cache:"no-store"}).then(r=>r.ok?r.json():null).then(d=>{if(d)apply(d)}).catch(()=>{}).finally(()=>{busy=false})};setInterval(tick,150);tick()}).call(this)}catch(_){}
/*__CRA_MAIN_HOT_AUTH_END__*/
"""#

    /// 定位 Cursor.app 里的 `out/main.js`。
    public static func mainScriptURL(for install: CursorInstall) -> URL? {
        var candidates: [URL] = []
        if let launch = install.launchPath {
            var appURL = URL(fileURLWithPath: launch.path)
            if appURL.pathExtension != "app" {
                appURL = appURL.deletingLastPathComponent()
            }
            candidates.append(appURL.appendingPathComponent("Contents/Resources/app/out/main.js"))
        }
        for root in ["/Applications", "\(NSHomeDirectory())/Applications"] {
            candidates.append(URL(fileURLWithPath: "\(root)/\(install.name).app/Contents/Resources/app/out/main.js"))
        }
        for candidate in candidates where FileManager.default.fileExists(atPath: candidate.path) {
            return candidate
        }
        return nil
    }

    public static func mode(for install: CursorInstall) -> Mode {
        guard let url = mainScriptURL(for: install),
              let text = try? String(contentsOf: url, encoding: .utf8)
        else { return .none }
        if text.contains(mainMarkV3) { return .full }
        if text.contains(mainMarkV2) || text.contains("__CRA_MAIN_HOT_AUTH__v") { return .basic }
        return .none
    }

    public static func isPatched(for install: CursorInstall) -> Bool {
        mode(for: install) != .none
    }

    /// 把 main.js 的旧补丁块升级/替换为 v3（支持全量 keys）。已打 v3 时直接返回成功。
    /// 修改前备份原文件到配置目录，写入后用 `node --check` 校验，失败自动还原。
    public static func ensureFullPatch(
        for install: CursorInstall,
        nodePath: String? = nil,
        backupDirectory: URL? = nil
    ) -> InstallResult {
        guard let url = mainScriptURL(for: install) else {
            return InstallResult(ok: false, changed: false, message: "找不到 Gork Build 主程序脚本，无法升级热切补丁。")
        }
        guard let original = try? String(contentsOf: url, encoding: .utf8), !original.isEmpty else {
            return InstallResult(ok: false, changed: false, message: "无法读取 Gork Build 主程序脚本。")
        }
        if original.contains(mainMarkV3) {
            return InstallResult(ok: true, changed: false, message: "热切补丁已是 v3")
        }
        let block = mainInjectV3.trimmingCharacters(in: .whitespacesAndNewlines)
        var updated: String?
        if let regex = try? NSRegularExpression(pattern: #"/\*__CRA_MAIN_HOT_AUTH__v\d+\*/[\s\S]*?/\*__CRA_MAIN_HOT_AUTH_END__\*/"#),
           let match = regex.firstMatch(in: original, range: NSRange(original.startIndex..., in: original)),
           let range = Range(match.range, in: original)
        {
            updated = original.replacingCharacters(in: range, with: block)
        } else if let anchor = mainAnchors.first(where: { original.components(separatedBy: $0).count == 2 }) {
            if let anchorRange = original.range(of: anchor) {
                updated = original.replacingCharacters(in: anchorRange, with: anchor + "\n" + block + "\n")
            }
        }
        guard let updated, updated != original else {
            return InstallResult(ok: false, changed: false, message: "当前 Gork Build 版本的补丁锚点不匹配，暂不自动升级热切补丁。")
        }
        var backupPath: String?
        do {
            backupPath = try backupScript(url, directory: backupDirectory)
        } catch {
            return InstallResult(ok: false, changed: false, message: "备份 Gork Build 主程序脚本失败：\(error.localizedDescription)")
        }
        do {
            try writeAtomically(updated, to: url)
        } catch {
            return InstallResult(ok: false, changed: false, message: "写入热切补丁失败：\(error.localizedDescription)", backupPath: backupPath)
        }
        if let node = nodePath ?? findNode(), !node.isEmpty {
            let check = runNodeCheck(node: node, script: url)
            if !check.ok {
                try? writeAtomically(original, to: url)
                return InstallResult(ok: false, changed: false, message: "热切补丁语法校验失败，已还原 Gork Build 主程序脚本。", backupPath: backupPath)
            }
        }
        return InstallResult(ok: true, changed: true, message: "已升级热切补丁到 v3（完整登录态热切）", backupPath: backupPath)
    }

    static func backupScript(_ url: URL, directory: URL? = nil) throws -> String {
        let dir = directory ?? AppPaths.configDirectory().appendingPathComponent("cursor-hot-patch-backups", isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "yyyyMMdd-HHmmss"
        let dest = dir.appendingPathComponent("main.js.\(formatter.string(from: Date())).bak")
        if FileManager.default.fileExists(atPath: dest.path) {
            try? FileManager.default.removeItem(at: dest)
        }
        try FileManager.default.copyItem(at: url, to: dest)
        if let files = try? FileManager.default.contentsOfDirectory(at: dir, includingPropertiesForKeys: nil) {
            let backups = files.filter { $0.lastPathComponent.hasPrefix("main.js.") && $0.pathExtension == "bak" }
                .sorted { $0.lastPathComponent > $1.lastPathComponent }
            for old in backups.dropFirst(2) {
                try? FileManager.default.removeItem(at: old)
            }
        }
        return dest.path
    }

    static func writeAtomically(_ text: String, to url: URL) throws {
        let dir = url.deletingLastPathComponent()
        let temp = dir.appendingPathComponent(".\(url.lastPathComponent).cra-tmp")
        let attrs = (try? FileManager.default.attributesOfItem(atPath: url.path)) ?? [:]
        guard let data = text.data(using: .utf8) else {
            throw NSError(domain: "CursorHotPatch", code: 1, userInfo: [NSLocalizedDescriptionKey: "无法编码脚本内容"])
        }
        try data.write(to: temp, options: [.atomic])
        if let permissions = attrs[.posixPermissions] {
            try? FileManager.default.setAttributes([.posixPermissions: permissions], ofItemAtPath: temp.path)
        }
        let result = temp.path.withCString { src in
            url.path.withCString { dst in
                rename(src, dst)
            }
        }
        if result != 0 {
            try? FileManager.default.removeItem(at: temp)
            throw NSError(domain: "CursorHotPatch", code: 2, userInfo: [NSLocalizedDescriptionKey: "替换脚本文件失败"])
        }
    }

    /// 找可用的 node 做语法校验（找不到就跳过校验，只靠固定模板与锚点）。
    static func findNode() -> String? {
        var candidates = ["/opt/homebrew/bin/node", "/usr/local/bin/node", "/usr/bin/node"]
        if let envPath = ProcessInfo.processInfo.environment["PATH"] {
            for dir in envPath.split(separator: ":") {
                candidates.append("\(dir)/node")
            }
        }
        for path in candidates where FileManager.default.isExecutableFile(atPath: path) {
            return path
        }
        return nil
    }

    static func runNodeCheck(node: String, script: URL) -> (ok: Bool, output: String) {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: node)
        process.arguments = ["--check", script.path]
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = pipe
        do {
            try process.run()
        } catch {
            return (true, "")
        }
        let deadline = Date().addingTimeInterval(60)
        while process.isRunning && Date() < deadline {
            Thread.sleep(forTimeInterval: 0.1)
        }
        if process.isRunning {
            process.terminate()
            return (false, "node --check 超时")
        }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        let text = String(data: data, encoding: .utf8) ?? ""
        return (process.terminationStatus == 0, text)
    }
}