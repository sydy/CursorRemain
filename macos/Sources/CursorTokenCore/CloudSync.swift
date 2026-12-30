import Foundation

public enum CloudSyncApi {
    public static var baseUrl: String {
        if let override = ProcessInfo.processInfo.environment["CURSORREMAIN_SYNC_URL"]?
            .trimmingCharacters(in: .whitespacesAndNewlines), !override.isEmpty {
            return override
        }
        return "https://sync.harker.cn"
    }
}

public enum CloudSync {
    public static func applySession(_ cfg: inout AppConfig, email: String, dataPassphrase: String, access: String, refresh: String) {
        cfg.cloudEmail = email.trimmingCharacters(in: .whitespaces).lowercased()
        cfg.cloudAccessToken = access
        cfg.cloudRefreshToken = refresh
        cfg.syncSecret = dataPassphrase
        cfg.syncEnabled = cfg.cloudLoggedIn
        cfg.syncLastError = ""
        cfg.syncSecretDecryptFailed = false
    }

    public static func clearSession(_ cfg: inout AppConfig, keepEmail: Bool = true) {
        if !keepEmail { cfg.cloudEmail = "" }
        cfg.cloudAccessToken = ""
        cfg.cloudRefreshToken = ""
        cfg.syncSecret = ""
        cfg.cloudRevision = 0
        cfg.syncEnabled = false
        CloudUsageCache.shared.reset()
    }

    public static func register(email: String, password: String) throws {
        _ = try send(method: "POST", path: "/v1/auth/register", access: nil, body: ["email": email, "password": password])
    }

    public static func verifyEmail(email: String, code: String) throws {
        _ = try send(method: "POST", path: "/v1/auth/verify-email", access: nil, body: ["email": email, "code": code])
    }

    public static func resendVerification(email: String, password: String) throws {
        _ = try send(method: "POST", path: "/v1/auth/verification-email", access: nil, body: ["email": email, "password": password])
    }

    public static func requestPasswordReset(email: String) throws {
        _ = try send(method: "POST", path: "/v1/auth/password-reset/request", access: nil, body: ["email": email])
    }

    public static func confirmPasswordReset(email: String, code: String, newPassword: String) throws {
        _ = try send(method: "POST", path: "/v1/auth/password-reset/confirm", access: nil, body: ["email": email, "code": code, "new_password": newPassword])
    }

    public static func login(email: String, password: String) throws -> (email: String, access: String, refresh: String, storage: String) {
        let payload = try send(method: "POST", path: "/v1/auth/login", access: nil, body: ["email": email, "password": password])
        return try readAuth(payload)
    }

    public static func setStorage(_ cfg: inout AppConfig, mode: String) throws {
        let value = AccountSync.normalizeSyncStorage(mode)
        if cfg.cloudLoggedIn {
            _ = try authed(&cfg, method: "PUT", path: "/v1/me/storage", body: ["mode": value])
        }
        cfg.syncStorage = value
    }

    public static func changePassword(_ cfg: inout AppConfig, oldPassword: String, newPassword: String) throws {
        let old = oldPassword.trimmingCharacters(in: .whitespaces)
        let next = newPassword.trimmingCharacters(in: .whitespaces)
        let dataKey = cfg.syncSecret
        if next.count < 8 { throw CursorAPIError("密码至少 8 位") }
        if old == next { throw CursorAPIError("新密码不能与当前密码相同") }
        let got = try authed(&cfg, method: "GET", path: "/v1/sync", body: nil)
        var revision = intValue(got["revision"]) ?? 0
        var body: [String: Any] = [
            "old_password": old,
            "new_password": next,
            "revision": revision,
        ]
        if !AccountSync.usesServerStore(cfg), let envelope = got["envelope"] as? [String: Any] {
            let remote = try AccountSync.decryptEnvelope(envelope, passphrase: dataKey)
            body["envelope"] = try AccountSync.encryptEnvelope(remote, passphrase: dataKey)
        }
        do {
            let put = try authed(&cfg, method: "POST", path: "/v1/auth/password", body: body)
            applyPasswordResult(&cfg, password: dataKey, payload: put, fallbackRevision: revision)
        } catch let err as CursorAPIError where err.statusCode == 409 {
            let retry = try authed(&cfg, method: "GET", path: "/v1/sync", body: nil)
            revision = intValue(retry["revision"]) ?? 0
            body["revision"] = revision
            if !AccountSync.usesServerStore(cfg), let envelope = retry["envelope"] as? [String: Any] {
                let remote = try AccountSync.decryptEnvelope(envelope, passphrase: dataKey)
                body["envelope"] = try AccountSync.encryptEnvelope(remote, passphrase: dataKey)
            }
            let put = try authed(&cfg, method: "POST", path: "/v1/auth/password", body: body)
            applyPasswordResult(&cfg, password: dataKey, payload: put, fallbackRevision: revision)
        }
    }

    public static func changeDataPassphrase(_ cfg: inout AppConfig, newPassphrase: String) throws {
        let next = newPassphrase.trimmingCharacters(in: .whitespaces)
        guard next.count >= AccountSync.minimumDataPassphraseLength else { throw CursorAPIError("数据加密口令至少 16 位") }
        let current = cfg.syncSecret
        guard !current.isEmpty else { throw CursorAPIError("当前设备没有解锁数据加密口令") }
        let got = try authed(&cfg, method: "GET", path: "/v1/sync", body: nil)
        var revision = intValue(got["revision"]) ?? 0
        var remote = try parseRemote(got, passphrase: current)
        var local = AccountSync.snapshotFromConfig(cfg)
        local.deviceId = cfg.syncDeviceId
        var merged = AccountSync.mergeSnapshots(local, remote)
        var envelope = try AccountSync.encryptEnvelope(merged, passphrase: next)
        do {
            let put = try authed(&cfg, method: "PUT", path: "/v1/sync", body: ["revision": revision, "envelope": envelope])
            cfg.cloudRevision = intValue(put["revision"]) ?? (revision + 1)
        } catch let err as CursorAPIError where err.statusCode == 409 {
            let retry = try authed(&cfg, method: "GET", path: "/v1/sync", body: nil)
            revision = intValue(retry["revision"]) ?? 0
            remote = try parseRemote(retry, passphrase: current)
            local = AccountSync.snapshotFromConfig(cfg)
            local.deviceId = cfg.syncDeviceId
            merged = AccountSync.mergeSnapshots(local, remote)
            envelope = try AccountSync.encryptEnvelope(merged, passphrase: next)
            let put = try authed(&cfg, method: "PUT", path: "/v1/sync", body: ["revision": revision, "envelope": envelope])
            cfg.cloudRevision = intValue(put["revision"]) ?? (revision + 1)
        }
        cfg.syncSecret = next
    }

    static func applyPasswordResult(_ cfg: inout AppConfig, password: String, payload: [String: Any], fallbackRevision: Int) {
        let access = str(payload["access_token"])
        let refresh = str(payload["refresh_token"])
        let email = str(payload["email"]).isEmpty ? cfg.cloudEmail : str(payload["email"])
        applySession(&cfg, email: email, dataPassphrase: password, access: access, refresh: refresh)
        cfg.cloudRevision = intValue(payload["revision"]) ?? fallbackRevision
    }

    public static func deleteAccount(_ cfg: inout AppConfig, password: String) throws {
        let secret = password.trimmingCharacters(in: .whitespaces)
        if secret.isEmpty { throw CursorAPIError("请输入密码以确认注销") }
        _ = try authed(&cfg, method: "DELETE", path: "/v1/me", body: ["password": secret])
        clearSession(&cfg, keepEmail: false)
    }

    public static func logout(_ cfg: inout AppConfig) {
        let refresh = cfg.cloudRefreshToken
        if !refresh.isEmpty {
            _ = try? send(method: "POST", path: "/v1/auth/logout", access: nil, body: ["refresh_token": refresh])
        }
        clearSession(&cfg)
    }

    public static func reconcile(_ cfg: inout AppConfig, now: Date? = nil, write: Bool = true, directory: URL? = nil) -> SyncStatus {
        var status = SyncStatus(path: CloudSyncApi.baseUrl)
        let reason = AccountSync.syncReady(cfg)
        if !reason.isEmpty {
            status.message = reason
            cfg.syncLastError = reason
            return status
        }
        if AccountSync.usesServerStore(cfg) {
            return reconcileStore(&cfg, status: &status, now: now, write: write, directory: directory)
        }
        _ = AccountSync.ensureDeviceId(&cfg)
        let stamp = AccountSync.nowIso(now)
        let passphrase = cfg.syncSecret
        var local = AccountSync.snapshotFromConfig(cfg)
        local.deviceId = cfg.syncDeviceId
        do {
            let got = try authed(&cfg, method: "GET", path: "/v1/sync", body: nil)
            var revision = intValue(got["revision"]) ?? 0
            let remote = try parseRemote(got, passphrase: passphrase)
            let merged = AccountSync.mergeSnapshots(local, remote)
            var changed = AccountSync.applySnapshotToConfig(&cfg, merged)
            if write && AccountSync.snapshotIdentity(merged) != AccountSync.snapshotIdentity(remote) {
                let put = try putMerged(
                    &cfg,
                    merged: merged,
                    remote: remote,
                    revision: revision,
                    stamp: stamp,
                    passphrase: passphrase
                )
                changed = put.changed || changed
                revision = put.revision
                if put.pushed {
                    cfg.cloudRevision = put.revision
                    status.pushed = true
                } else {
                    cfg.cloudRevision = revision
                }
            } else {
                cfg.cloudRevision = revision
            }
            cfg.syncLastAt = stamp
            status.ok = true
            status.changed = changed
            if changed && status.pushed { status.message = "已合并并对齐云端" }
            else if changed { status.message = "已从云端导入账号、设置和用量" }
            else if status.pushed { status.message = "已上传到云端" }
            else { status.message = "账号、设置和用量已与云端一致" }
            let note = status.pushed ? AccountSync.trimNote(merged) : ""
            status.message = AccountSync.appendTrimNote(status.message, note)
            cfg.syncLastError = note
            return status
        } catch let err as CursorAPIError where err.statusCode == 401 {
            clearSession(&cfg)
            status.authExpired = true
            status.message = "登录已过期，请重新登录"
            cfg.syncLastError = status.message
            return status
        } catch {
            let message = (error as? CursorAPIError)?.message ?? error.localizedDescription
            AppLog.log("云同步失败: \(message.isEmpty ? "同步失败" : message)")
            cfg.syncLastError = message.isEmpty ? "同步失败" : message
            status.message = cfg.syncLastError
            return status
        }
    }

    static func putMerged(
        _ cfg: inout AppConfig,
        merged: SyncSnapshot,
        remote: SyncSnapshot,
        revision: Int,
        stamp: String,
        passphrase: String
    ) throws -> (pushed: Bool, changed: Bool, revision: Int) {
        var merged = merged
        var remote = remote
        var revision = revision
        merged.updatedAt = stamp
        merged.deviceId = cfg.syncDeviceId
        let envelope = try AccountSync.encryptEnvelope(merged, passphrase: passphrase)
        do {
            let put = try authed(&cfg, method: "PUT", path: "/v1/sync", body: ["revision": revision, "envelope": envelope])
            return (true, false, intValue(put["revision"]) ?? (revision + 1))
        } catch let err as CursorAPIError where err.statusCode == 409 {
            let got = try authed(&cfg, method: "GET", path: "/v1/sync", body: nil)
            revision = intValue(got["revision"]) ?? 0
            remote = try parseRemote(got, passphrase: passphrase)
            var local = AccountSync.snapshotFromConfig(cfg)
            local.deviceId = cfg.syncDeviceId
            merged = AccountSync.mergeSnapshots(local, remote)
            let changed = AccountSync.applySnapshotToConfig(&cfg, merged)
            if AccountSync.snapshotIdentity(merged) == AccountSync.snapshotIdentity(remote) {
                return (false, changed, revision)
            }
            merged.updatedAt = stamp
            merged.deviceId = cfg.syncDeviceId
            let retryEnvelope = try AccountSync.encryptEnvelope(merged, passphrase: passphrase)
            let put = try authed(&cfg, method: "PUT", path: "/v1/sync", body: ["revision": revision, "envelope": retryEnvelope])
            return (true, changed, intValue(put["revision"]) ?? (revision + 1))
        }
    }

    static func parseRemote(_ payload: [String: Any], passphrase: String) throws -> SyncSnapshot {
        guard let envelope = payload["envelope"] as? [String: Any] else { return SyncSnapshot() }
        return try AccountSync.decryptEnvelope(envelope, passphrase: passphrase)
    }

    static func configOnlyUpload(_ snap: SyncSnapshot) -> SyncSnapshot {
        var copy = snap
        copy.usage = nil
        copy.doubaoUsage = nil
        copy.eventMeta = nil
        return copy
    }

    static func configOnlyIdentity(_ snap: SyncSnapshot) -> String {
        AccountSync.snapshotIdentity(configOnlyUpload(snap))
    }

    static func deviceName() -> String {
        let raw = ProcessInfo.processInfo.hostName.trimmingCharacters(in: .whitespacesAndNewlines)
        let fallback = "Mac"
        let value = raw.isEmpty ? fallback : raw
        return String(value.prefix(128))
    }

    /// 侧边条「今日次数」：服务端 lite 快照不含明细，用明细查询接口只取今天总数的精确值。
    /// 只拉 page_size=1，单次响应几 KB；某一侧失败保留上一次结果，不影响同步主流程。
    static func fetchTodayCounts(_ cfg: inout AppConfig) {
        guard cfg.cloudLoggedIn else { return }
        let cursorId = (cfg.displayAccount?.id ?? cfg.activeAccountId).trimmingCharacters(in: .whitespaces)
        let doubaoId = (cfg.activeDoubaoAccount?.id ?? cfg.activeDoubaoAccountId).trimmingCharacters(in: .whitespaces)
        guard !cursorId.isEmpty || !doubaoId.isEmpty else { return }
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = .current
        formatter.dateFormat = "yyyy-MM-dd"
        let date = formatter.string(from: Date())
        var gotCursorId: String?
        var gotDoubaoId: String?
        var cursorCount = 0
        var doubaoCount = 0
        if !cursorId.isEmpty, let total = queryTodayTotal(&cfg, date: date, cursorAccountId: cursorId, doubaoAccountId: nil) {
            cursorCount = total
            gotCursorId = cursorId
        }
        if !doubaoId.isEmpty, let total = queryTodayTotal(&cfg, date: date, cursorAccountId: nil, doubaoAccountId: doubaoId) {
            doubaoCount = total
            gotDoubaoId = doubaoId
        }
        if gotCursorId != nil || gotDoubaoId != nil {
            CloudUsageCache.shared.setRemoteTodayCounts(
                cursorAccountId: gotCursorId,
                cursorCount: cursorCount,
                doubaoAccountId: gotDoubaoId,
                doubaoCount: doubaoCount
            )
        }
    }

    static func queryTodayTotal(
        _ cfg: inout AppConfig,
        date: String,
        cursorAccountId: String?,
        doubaoAccountId: String?
    ) -> Int? {
        func encode(_ value: String) -> String {
            value.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? value
        }
        let path: String
        if let cursorAccountId {
            path = "/v1/store/query/cursor?start=\(date)&end=\(date)&account_id=\(encode(cursorAccountId))&scope=mine&page=1&page_size=1"
        } else if let doubaoAccountId {
            path = "/v1/store/query/doubao?start=\(date)&end=\(date)&account_id=\(encode(doubaoAccountId))&page=1&page_size=1"
        } else {
            return nil
        }
        do {
            let res = try authed(&cfg, method: "GET", path: path, body: nil)
            return intValue(res["total"]) ?? 0
        } catch {
            AppLog.log("今日次数查询失败: \((error as? CursorAPIError)?.message ?? error.localizedDescription)")
            return nil
        }
    }

    static func reconcileStore(_ cfg: inout AppConfig, status: inout SyncStatus, now: Date?, write: Bool, directory: URL? = nil) -> SyncStatus {
        _ = AccountSync.ensureDeviceId(&cfg)
        let stamp = AccountSync.nowIso(now)
        var local = AccountSync.snapshotConfigOnly(cfg)
        local.deviceId = cfg.syncDeviceId
        do {
            let got = try authed(&cfg, method: "GET", path: "/v1/store", body: nil)
            var revision = intValue(got["revision"]) ?? 0
            let remote = (got["snapshot"] as? [String: Any]).map(AccountSync.parseSnapshot) ?? SyncSnapshot()
            CloudUsageCache.shared.adopt(remote)
            let merged = AccountSync.mergeSnapshots(local, configOnlyUpload(remote))
            var changed = AccountSync.applySnapshotToConfig(&cfg, merged, directory: directory, writeUsageFiles: false)
            let upload = configOnlyUpload(merged)
            if write && configOnlyIdentity(upload) != configOnlyIdentity(remote) {
                var outgoing = upload
                outgoing.updatedAt = stamp
                outgoing.deviceId = cfg.syncDeviceId
                let put = try putStore(&cfg, merged: outgoing, revision: revision, stamp: stamp, directory: directory)
                changed = put.changed || changed
                revision = put.revision
                status.pushed = put.pushed
            }
            if write && testSend == nil && flushDetails(&cfg, directory: directory) {
                if let latest = try? authed(&cfg, method: "GET", path: "/v1/store", body: nil) {
                    revision = intValue(latest["revision"]) ?? revision
                    if let snap = latest["snapshot"] as? [String: Any] {
                        CloudUsageCache.shared.adopt(AccountSync.parseSnapshot(snap))
                    }
                }
            }
            fetchTodayCounts(&cfg)
            cfg.cloudRevision = revision
            cfg.syncLastAt = stamp
            cfg.syncStorage = "server"
            status.ok = true
            status.changed = changed
            if changed && status.pushed { status.message = "已合并并对齐云端" }
            else if changed { status.message = "已从云端导入账号和设置" }
            else if status.pushed { status.message = "已上传到云端" }
            else { status.message = "账号、设置和用量已与云端一致" }
            cfg.syncLastError = ""
            return status
        } catch let err as CursorAPIError where err.statusCode == 401 {
            clearSession(&cfg)
            status.authExpired = true
            status.message = "登录已过期，请重新登录"
            cfg.syncLastError = status.message
            return status
        } catch {
            let message = (error as? CursorAPIError)?.message ?? error.localizedDescription
            AppLog.log("云同步失败: \(message.isEmpty ? "同步失败" : message)")
            cfg.syncLastError = message.isEmpty ? "同步失败" : message
            status.message = cfg.syncLastError
            return status
        }
    }

    static func putStore(_ cfg: inout AppConfig, merged: SyncSnapshot, revision: Int, stamp: String, directory: URL? = nil) throws -> (pushed: Bool, changed: Bool, revision: Int) {
        func bodyData(_ snap: SyncSnapshot, revision: Int) -> Data {
            // 只上传账号/设置/豆包额度概要，明细走 /v1/store/ingest 增量合并。
            let raw = AccountSync.canonicalJSON(snap)
            var data = Data("{\"revision\":\(revision),\"snapshot\":".utf8)
            data.append(contentsOf: raw.utf8)
            data.append(0x7d) // }
            return data
        }
        var outgoing = configOnlyUpload(merged)
        outgoing.updatedAt = stamp
        outgoing.deviceId = cfg.syncDeviceId
        do {
            let put = try authedData(&cfg, method: "PUT", path: "/v1/store", bodyData: bodyData(outgoing, revision: revision))
            if let snap = put["snapshot"] as? [String: Any] {
                CloudUsageCache.shared.adopt(AccountSync.parseSnapshot(snap))
            }
            return (true, false, intValue(put["revision"]) ?? (revision + 1))
        } catch let err as CursorAPIError where err.statusCode == 409 {
            let got = try authed(&cfg, method: "GET", path: "/v1/store", body: nil)
            let nextRevision = intValue(got["revision"]) ?? 0
            let remote = (got["snapshot"] as? [String: Any]).map(AccountSync.parseSnapshot) ?? SyncSnapshot()
            CloudUsageCache.shared.adopt(remote)
            var local = AccountSync.snapshotConfigOnly(cfg)
            local.deviceId = cfg.syncDeviceId
            let combined = AccountSync.mergeSnapshots(local, configOnlyUpload(remote))
            let changed = AccountSync.applySnapshotToConfig(&cfg, combined, directory: directory, writeUsageFiles: false)
            var nextOutgoing = configOnlyUpload(combined)
            if configOnlyIdentity(nextOutgoing) == configOnlyIdentity(remote) {
                return (false, changed, nextRevision)
            }
            nextOutgoing.updatedAt = stamp
            nextOutgoing.deviceId = cfg.syncDeviceId
            let put = try authedData(&cfg, method: "PUT", path: "/v1/store", bodyData: bodyData(nextOutgoing, revision: nextRevision))
            if let snap = put["snapshot"] as? [String: Any] {
                CloudUsageCache.shared.adopt(AccountSync.parseSnapshot(snap))
            }
            return (true, changed, intValue(put["revision"]) ?? (nextRevision + 1))
        }
    }

    @discardableResult
    static func ingestDetails(_ cfg: inout AppConfig, usage: [SyncUsage], doubao: [SyncDoubaoUsage]) throws -> [String: Any] {
        _ = AccountSync.ensureDeviceId(&cfg)
        let body: [String: Any] = [
            "device_id": cfg.syncDeviceId,
            "device_name": deviceName(),
            "usage": AccountSync.usagePayload(usage),
            "doubao_usage": AccountSync.doubaoUsagePayload(doubao),
        ]
        return try authed(&cfg, method: "POST", path: "/v1/store/ingest", body: body)
    }

    /// 上传旧本机明细（迁移一次后删除）和内存里待上传的新增明细。返回是否上传了内容。
    static func flushDetails(_ cfg: inout AppConfig, directory: URL? = nil) -> Bool {
        var uploaded = false
        _ = AccountSync.ensureDeviceId(&cfg)
        if testSend == nil {
            let dir = directory ?? AppPaths.configDirectory()
            let legacy = LegacyUsageMigration.collect(config: cfg, directory: dir)
            if !legacy.isEmpty {
                if legacy.usage.isEmpty && legacy.doubaoUsage.isEmpty {
                    LegacyUsageMigration.delete(legacy.files)
                    uploaded = true
                } else {
                    do {
                        _ = try ingestDetails(&cfg, usage: legacy.usage, doubao: legacy.doubaoUsage)
                        LegacyUsageMigration.delete(legacy.files)
                        AppLog.log("旧本机明细已迁移到云端并删除本机文件：\(legacy.files.count) 个")
                        uploaded = true
                    } catch {
                        AppLog.log("旧本机明细迁移到云端失败，保留文件下次重试: \(error.localizedDescription)")
                    }
                }
            }
        }
        let batch = CloudUsageCache.shared.pendingBatch()
        if !batch.isEmpty {
            do {
                _ = try ingestDetails(&cfg, usage: batch.usage, doubao: batch.doubaoUsage)
                CloudUsageCache.shared.ackPending(generation: batch.generation)
                uploaded = true
            } catch {
                AppLog.log("用量明细增量上传失败，保留内存待下次重试: \(error.localizedDescription)")
            }
        }
        return uploaded
    }

    public static let collectorLeaseTTL = 120

    public static func claimCollector(_ cfg: inout AppConfig) -> CollectorLease {
        _ = AccountSync.ensureDeviceId(&cfg)
        guard cfg.cloudLoggedIn else {
            return CollectorLease(acquired: false, holderDeviceId: "", holderDeviceName: "", expiresAt: "", message: "未登录")
        }
        do {
            let payload = try authed(&cfg, method: "POST", path: "/v1/store/collector/claim", body: [
                "device_id": cfg.syncDeviceId,
                "device_name": deviceName(),
                "ttl_seconds": collectorLeaseTTL,
            ])
            let acquired = (payload["acquired"] as? Bool) ?? ((payload["acquired"] as? NSNumber)?.boolValue ?? false)
            let holderId = str(payload["holder_device_id"])
            let holderName = str(payload["holder_device_name"])
            let expires = str(payload["expires_at"])
            return CollectorLease(
                acquired: acquired,
                holderDeviceId: holderId,
                holderDeviceName: holderName,
                expiresAt: expires,
                message: acquired ? "" : (holderName.isEmpty ? "其他设备正在采集" : "\(holderName) 正在采集")
            )
        } catch {
            let message = (error as? CursorAPIError)?.message ?? error.localizedDescription
            return CollectorLease(acquired: false, holderDeviceId: "", holderDeviceName: "", expiresAt: "", message: message.isEmpty ? "采集租约检查失败" : message)
        }
    }

    public static func releaseCollector(_ cfg: inout AppConfig) {
        guard cfg.cloudLoggedIn else { return }
        _ = try? authed(&cfg, method: "POST", path: "/v1/store/collector/release", body: ["device_id": cfg.syncDeviceId])
    }

    static func readAuth(_ payload: [String: Any]) throws -> (email: String, access: String, refresh: String, storage: String) {
        let access = str(payload["access_token"])
        let refresh = str(payload["refresh_token"])
        let email = str(payload["email"])
        if access.isEmpty { throw CursorAPIError("登录失败") }
        return (email, access, refresh, str(payload["sync_storage"]))
    }

    static let refreshLock = NSLock()

    static func authed(_ cfg: inout AppConfig, method: String, path: String, body: [String: Any]?) throws -> [String: Any] {
        let data = try body.map { try JSONSerialization.data(withJSONObject: $0) }
        return try authedData(&cfg, method: method, path: path, bodyData: data)
    }

    static func authedData(_ cfg: inout AppConfig, method: String, path: String, bodyData: Data?) throws -> [String: Any] {
        let access = cfg.cloudAccessToken
        do {
            return try sendData(method: method, path: path, access: access, bodyData: bodyData)
        } catch let err as CursorAPIError where err.statusCode == 401 {
            try refresh(&cfg, failedAccess: access)
            return try sendData(method: method, path: path, access: cfg.cloudAccessToken, bodyData: bodyData)
        }
    }

    static func refresh(_ cfg: inout AppConfig, failedAccess: String? = nil) throws {
        let token = cfg.cloudRefreshToken.trimmingCharacters(in: .whitespaces)
        if token.isEmpty { throw CursorAPIError("未登录", statusCode: 401) }

        refreshLock.lock()
        defer { refreshLock.unlock() }

        // If another thread already refreshed the access token, reuse it.
        if let failedAccess, !failedAccess.isEmpty, !cfg.cloudAccessToken.isEmpty, cfg.cloudAccessToken != failedAccess {
            return
        }

        do {
            let payload = try send(method: "POST", path: "/v1/auth/refresh", access: nil, body: ["refresh_token": token])
            cfg.cloudAccessToken = str(payload["access_token"])
            if let next = payload["refresh_token"] as? String, !next.isEmpty {
                cfg.cloudRefreshToken = next
            }
            if cfg.cloudAccessToken.isEmpty {
                throw CursorAPIError("刷新登录失败")
            }
        } catch let err as CursorAPIError where err.statusCode == 401 {
            // Only unambiguous 401 Unauthorized from the refresh endpoint indicates that the session is truly dead.
            AppLog.log("刷新同步登录凭证已失效: \(err.message)")
            clearSession(&cfg)
            throw err
        } catch {
            // Network timeouts, connection failures, temporary server errors must NOT clear the session.
            AppLog.log("刷新同步登录遇到临时网络错误: \(error.localizedDescription)")
            throw error
        }
    }

    static var testSend: ((String, String, String?, [String: Any]?) throws -> [String: Any])?

    static func send(method: String, path: String, access: String?, body: [String: Any]?) throws -> [String: Any] {
        let data = try body.map { try JSONSerialization.data(withJSONObject: $0) }
        return try sendData(method: method, path: path, access: access, bodyData: data)
    }

    static func sendData(method: String, path: String, access: String?, bodyData: Data?) throws -> [String: Any] {
        if let testSend {
            if bodyData == nil {
                return try testSend(method, path, access, nil)
            }
            let obj = (try? JSONSerialization.jsonObject(with: bodyData ?? Data())) as? [String: Any] ?? [:]
            return try testSend(method, path, access, obj)
        }
        guard let url = URL(string: CloudSyncApi.baseUrl.trimmingCharacters(in: CharacterSet(charactersIn: "/")) + path) else {
            throw CursorAPIError("无法连接同步服务器")
        }
        if Thread.isMainThread {
            throw CursorAPIError("同步不能在主线程等待网络")
        }
        var req = URLRequest(url: url, timeoutInterval: 120)
        req.httpMethod = method
        req.setValue("application/json", forHTTPHeaderField: "Accept")
        if path == "/v1/store" {
            req.setValue("lite", forHTTPHeaderField: "X-Store-Mode")
        }
        if let access, !access.isEmpty {
            req.setValue("Bearer \(access)", forHTTPHeaderField: "Authorization")
        }
        if let bodyData {
            req.setValue("application/json", forHTTPHeaderField: "Content-Type")
            let compressedStorePath = (method == "PUT" && path == "/v1/store") || (method == "POST" && path == "/v1/store/ingest")
            if compressedStorePath && bodyData.count > 16_384,
               let compressed = try? GzipCodec.compress(bodyData),
               compressed.count < bodyData.count {
                req.setValue("gzip", forHTTPHeaderField: "Content-Encoding")
                req.httpBody = compressed
            } else {
                req.httpBody = bodyData
            }
        }
        // 网络抖动或 HTTP/2 连接被对端重置时重试；压缩后的整包上传很快，
        // 仍保留 3 次重试兜底。
        let isStorePut = (method == "PUT" && path == "/v1/store") || (method == "POST" && path == "/v1/store/ingest")
        let attempts = isStorePut ? 3 : 2
        for attempt in 1...attempts {
            let box = RequestBox()
            let sem = DispatchSemaphore(value: 0)
            URLSession.shared.dataTask(with: req) { data, response, error in
                box.data = data
                box.response = response
                box.error = error
                sem.signal()
            }.resume()
            _ = sem.wait(timeout: .now() + 130)
            if let error = box.error {
                AppLog.log("同步请求网络错误（第 \(attempt)/\(attempts) 次，\(method) \(path)）: \(error.localizedDescription)")
                if attempt < attempts {
                    Thread.sleep(forTimeInterval: Double(attempt) * 1.5)
                    continue
                }
                break
            }
            let status = (box.response as? HTTPURLResponse)?.statusCode ?? 0
            let obj = (try? JSONSerialization.jsonObject(with: box.data ?? Data())) as? [String: Any] ?? [:]
            if status >= 400 {
                let detail = str(obj["detail"])
                throw CursorAPIError(detail.isEmpty ? "同步失败" : detail, statusCode: status)
            }
            return obj
        }
        throw CursorAPIError("无法连接同步服务器")
    }

    static func str(_ value: Any?) -> String {
        (value as? String) ?? ""
    }

    static func intValue(_ value: Any?) -> Int? {
        if let n = value as? Int { return n }
        if let n = value as? NSNumber { return n.intValue }
        return nil
    }
}

public struct CollectorLease: Equatable, Sendable {
    public var acquired: Bool
    public var holderDeviceId: String
    public var holderDeviceName: String
    public var expiresAt: String
    public var message: String

    public init(acquired: Bool, holderDeviceId: String, holderDeviceName: String, expiresAt: String, message: String) {
        self.acquired = acquired
        self.holderDeviceId = holderDeviceId
        self.holderDeviceName = holderDeviceName
        self.expiresAt = expiresAt
        self.message = message
    }
}

private final class RequestBox: @unchecked Sendable {
    var data: Data?
    var response: URLResponse?
    var error: Error?
}
