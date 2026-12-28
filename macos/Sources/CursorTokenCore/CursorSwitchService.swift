import Foundation

public struct CursorSwitchOutcome: Equatable, Sendable {
    public var ok: Bool
    /// "hot"（无感热切，无需重启）/ "restart"（关-写-开）/ "restored"（失败且已回滚原登录态）/ "none"
    public var mode: String
    public var message: String
    /// 目标账号登录态被 Cursor 判定失效（需要重新登录）。
    public var authFailed: Bool
    public var hotPatchNote: String
    public var backupPath: String?
    /// 切换完成后从 Gork Build 状态库实时捕获的最终登录态（含 Cursor 自己补充的字段），用于回存账号。
    public var finalSnapshot: String
    /// 切换前（热切为切换前、冷切为关闭 Gork Build 后）捕获的上一份本机登录态，用于回写当前账号。
    public var previousSnapshot: String

    public init(
        ok: Bool,
        mode: String,
        message: String,
        authFailed: Bool = false,
        hotPatchNote: String = "",
        backupPath: String? = nil,
        finalSnapshot: String = "",
        previousSnapshot: String = ""
    ) {
        self.ok = ok
        self.mode = mode
        self.message = message
        self.authFailed = authFailed
        self.hotPatchNote = hotPatchNote
        self.backupPath = backupPath
        self.finalSnapshot = finalSnapshot
        self.previousSnapshot = previousSnapshot
    }
}

/// 把一份 `cursorAuth/*` 快照真正切换到 Gork Build 客户端：
/// 1. Gork Build 正在运行且带热切补丁（v3 全量 / v2 基础）→ 本地 /hot-auth 下发 → Cursor 自己热切 → 补齐 DB → 校验；
/// 2. 否则（或热切失败）→ 让 Gork Build 正常退出（不强杀）→ 整表替换 cursorAuth/* → 重新打开 → 校验登录态；
/// 3. 校验发现 Gork Build 清除了失效 token → 自动回滚切换前的登录态并重启。
public enum CursorSwitchService {
    public static func perform(
        snapshot: [String: String],
        email: String = "",
        signUpType: String = "Auth_0",
        install: CursorInstall,
        hotTimeout: TimeInterval = 2.6,
        verifyTimeout: TimeInterval = 8,
        hotVerifyTimeout: TimeInterval = 2.5,
        waitAfterLaunch: TimeInterval = 0.6,
        isRunning: ((CursorInstall) -> Bool)? = nil,
        requestClose: ((CursorInstall) -> Bool)? = nil,
        waitGone: ((CursorInstall) -> Bool)? = nil,
        launch: ((CursorInstall) -> Bool)? = nil,
        replace: ((URL, [String: String]) -> CursorAuthApplyResult)? = nil,
        verify: ((URL, String?, TimeInterval) -> Bool)? = nil,
        hotMode: ((CursorInstall) -> CursorHotPatch.Mode)? = nil,
        attemptHot: ((CursorHotAuthServer.Payload, TimeInterval) -> CursorHotAuthServer.Ack?)? = nil
    ) -> CursorSwitchOutcome {
        guard let cleaned = CursorAuth.cleanedSnapshot(snapshot) else {
            return CursorSwitchOutcome(ok: false, mode: "none", message: "登录态快照不完整（缺少 accessToken），无法切换。")
        }
        let runningFn = isRunning ?? CursorAuth.isRunning
        let closeFn = requestClose ?? CursorAuth.requestClose
        let goneFn = waitGone ?? { CursorAuth.waitUntilGone($0, timeout: 10) }
        let launchFn = launch ?? CursorAuth.launch
        let replaceFn = replace ?? { CursorAuth.replaceSnapshot(dbPath: $0, snapshot: $1) }
        let verifyFn = verify ?? { CursorAuth.verifyLoginState(dbPath: $0, expectedAccountId: $1, timeout: $2) }
        let modeFn = hotMode ?? CursorHotPatch.mode
        let hotFn: (CursorHotAuthServer.Payload, TimeInterval) -> CursorHotAuthServer.Ack? = attemptHot ?? { payload, timeout in
            let server = CursorHotAuthServer()
            guard server.start(port: CursorHotAuthServer.defaultPort) else { return nil }
            defer { server.stop() }
            server.publish(payload, ttl: max(5, timeout + 3))
            return server.waitForAck(nonce: payload.nonce, timeout: timeout)
        }
        let expectedAccountId = CursorAuth.snapshotAccountId(cleaned)
        let dbPath = install.stateDb
        /// 热切下发给补丁的 keys 必须把 safeStorage 密文还原为明文；Cursor 的 `storage.store`
        /// 会把值直接交给内存里的会话消费者（Molten 引擎），写密文会导致热切看似 ack 成功但实际登出。
        func hotKeys(from snap: [String: String], access: String, refresh: String, mail: String) -> [String: String] {
            var keys: [String: String] = [:]
            for (key, raw) in snap where key.hasPrefix(CursorAuth.snapshotKeyPrefix) {
                if CursorSafeStorage.isEncrypted(raw) {
                    guard let plain = CursorSafeStorage.plaintext(raw), !plain.isEmpty else { continue }
                    keys[key] = plain
                } else {
                    keys[key] = raw
                }
            }
            keys["cursorAuth/accessToken"] = access
            keys["cursorAuth/refreshToken"] = refresh
            if CursorAuth.looksLikeEmail(mail) { keys["cursorAuth/cachedEmail"] = mail }
            if let authId = CursorAuth.snapshotAuthId(snap), !authId.isEmpty {
                keys["glass.lastSignedInAuthId"] = authId
            }
            return keys
        }
        func payload(from snap: [String: String], emailOverride: String) -> CursorHotAuthServer.Payload? {
            guard let access = CursorAuth.snapshotAccessToken(snap),
                  let refresh = CursorAuth.snapshotRefreshToken(snap),
                  !refresh.isEmpty
            else { return nil }
            let mail = CursorAuth.looksLikeEmail(emailOverride) ? emailOverride : CursorAuth.snapshotEmail(snap)
            return CursorHotAuthServer.Payload(
                nonce: UUID().uuidString.lowercased(),
                accessToken: access,
                refreshToken: refresh,
                email: mail.isEmpty ? nil : mail,
                signUpType: snap["cursorAuth/cachedSignUpType"] ?? signUpType,
                keys: hotKeys(from: snap, access: access, refresh: refresh, mail: mail),
                authId: CursorAuth.snapshotAuthId(snap)
            )
        }
        func captureFinalSnapshot() -> String {
            let live = CursorAuth.captureSnapshot(dbPath: dbPath)
            if let cleanedLive = CursorAuth.cleanedSnapshot(live), live.count >= cleaned.count {
                return CursorAuth.encodeSnapshot(live) ?? CursorAuth.encodeSnapshot(cleanedLive)
            }
            return CursorAuth.encodeSnapshot(cleaned) ?? ""
        }
        func capturePreviousSnapshot(_ snap: [String: String]) -> String {
            guard let cleanedPrev = CursorAuth.cleanedSnapshot(snap) else { return "" }
            return CursorAuth.encodeSnapshot(cleanedPrev) ?? ""
        }

        var hotNote = ""
        let running = runningFn(install)

        // 1) 无感热切（Gork Build 正在运行且带补丁）
        if running {
            let mode = modeFn(install)
            if mode != .none {
                if let hotPayload = payload(from: cleaned, emailOverride: email) {
                    let beforeHot = CursorAuth.captureSnapshot(dbPath: dbPath)
                    let beforeEncoded = capturePreviousSnapshot(beforeHot)
                    if let ack = hotFn(hotPayload, hotTimeout) {
                        hotNote = "热切已确认（来源：\(ack.source)）"
                        // 等 Cursor 自己的 storage.store 落盘，再把完整快照补进 DB（补齐内存未覆盖的键和密文形态）
                        Thread.sleep(forTimeInterval: 0.35)
                        let write = replaceFn(dbPath, cleaned)
                        if write.ok {
                            let verified = verifyFn(dbPath, expectedAccountId, hotVerifyTimeout)
                            if verified {
                                return CursorSwitchOutcome(
                                    ok: true,
                                    mode: "hot",
                                    message: "已无感切换到该账号（无需重启 Gork Build）。",
                                    hotPatchNote: mode == .full ? "热切补丁 v4（明文 token + 完整登录态）" : "热切补丁旧版（已用明文 token，并补齐 DB）",
                                    backupPath: write.backupPath,
                                    finalSnapshot: captureFinalSnapshot(),
                                    previousSnapshot: beforeEncoded
                                )
                            }
                            // 校验失败：尽量热切回原登录态
                            if let prevPayload = payload(from: beforeHot, emailOverride: CursorAuth.snapshotEmail(beforeHot)) {
                                _ = hotFn(prevPayload, 1.5)
                                Thread.sleep(forTimeInterval: 0.25)
                            }
                            if CursorAuth.cleanedSnapshot(beforeHot) != nil {
                                _ = replaceFn(dbPath, beforeHot)
                            }
                            return CursorSwitchOutcome(
                                ok: false,
                                mode: "restored",
                                message: "热切后 Gork Build 清除了该账号的登录态（Token 可能已失效），已尝试恢复原登录态。请重新登录该账号后再试。",
                                authFailed: true,
                                hotPatchNote: hotNote,
                                previousSnapshot: beforeEncoded
                            )
                        }
                        return CursorSwitchOutcome(
                            ok: false,
                            mode: "none",
                            message: "热切已生效但补齐登录态失败：\(write.message)",
                            hotPatchNote: hotNote,
                            previousSnapshot: beforeEncoded
                        )
                    }
                    hotNote = "热切补丁没有响应（Gork Build 可能未加载补丁），改为重启切换"
                }
            }
        }

        // 2) 关闭 → 整表替换 → 重新打开 → 校验
        if runningFn(install) {
            _ = closeFn(install)
            if !goneFn(install) {
                return CursorSwitchOutcome(
                    ok: false,
                    mode: "none",
                    message: "Gork Build 没有退出（可能有未保存的改动）。请先手动关闭后再试，不会强制结束。",
                    hotPatchNote: hotNote
                )
            }
        }
        // 关闭完成后再读 state.vscdb，拿到 Gork Build 落盘后的最新实时登录态，幂等回写号池。
        let before = CursorAuth.captureSnapshot(dbPath: dbPath)
        let beforeEncoded = capturePreviousSnapshot(before)
        let write = replaceFn(dbPath, cleaned)
        if !write.ok {
            return CursorSwitchOutcome(
                ok: false,
                mode: "none",
                message: write.message,
                hotPatchNote: hotNote,
                backupPath: write.backupPath,
                previousSnapshot: beforeEncoded
            )
        }
        let launched = launchFn(install)
        if waitAfterLaunch > 0 { Thread.sleep(forTimeInterval: waitAfterLaunch) }
        if verifyFn(dbPath, expectedAccountId, verifyTimeout) {
            var msg = "已切换到该账号"
            msg += launched ? "，Gork Build 已重新打开。" : "，请手动打开 Gork Build。"
            if !hotNote.isEmpty { msg += "（\(hotNote)）" }
            return CursorSwitchOutcome(
                ok: true,
                mode: "restart",
                message: msg,
                hotPatchNote: hotNote,
                backupPath: write.backupPath,
                finalSnapshot: captureFinalSnapshot(),
                previousSnapshot: beforeEncoded
            )
        }

        // 3) 校验失败：失效 token 被 Cursor 清掉 → 回滚
        if runningFn(install) {
            _ = closeFn(install)
            _ = goneFn(install)
        }
        if CursorAuth.cleanedSnapshot(before) != nil {
            let rollback = replaceFn(dbPath, before)
            if rollback.ok {
                _ = launchFn(install)
                return CursorSwitchOutcome(
                    ok: false,
                    mode: "restored",
                    message: "Gork Build 清除了该账号的登录态（Token 已失效），已恢复切换前的登录态。请重新登录该账号后再切换。",
                    authFailed: true,
                    hotPatchNote: hotNote,
                    backupPath: rollback.backupPath,
                    previousSnapshot: beforeEncoded
                )
            }
        }
        return CursorSwitchOutcome(
            ok: false,
            mode: "none",
            message: "Gork Build 清除了该账号的登录态（Token 已失效），切换未生效。请重新登录该账号后再试。",
            authFailed: true,
            hotPatchNote: hotNote,
            previousSnapshot: beforeEncoded
        )
    }
}