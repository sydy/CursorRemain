import Foundation
import SQLite3
import XCTest
@testable import CursorTokenCore

final class CursorSwitchTests: XCTestCase {
    private func jwt(_ payload: [String: String]) throws -> String {
        func b64(_ obj: [String: String]) throws -> String {
            let data = try JSONSerialization.data(withJSONObject: obj)
            return data.base64EncodedString()
                .replacingOccurrences(of: "+", with: "-")
                .replacingOccurrences(of: "/", with: "_")
                .replacingOccurrences(of: "=", with: "")
        }
        return "\(try b64(["alg": "HS256", "typ": "JWT"])).\(try b64(payload)).sig"
    }

    private func sessionJWT(sub: String, user: String, email: String = "user@example.com") throws -> String {
        try jwt([
            "sub": sub,
            "type": "session",
            "email": email,
            "exp": String(Int(Date().timeIntervalSince1970) + 86400 * 20),
        ])
    }

    private func tempDir() throws -> URL {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("cremain-switch-" + UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir
    }

    private let sqliteTransient = unsafeBitCast(-1, to: sqlite3_destructor_type.self)

    private func seedDb(_ path: URL, items: [String: String], kv: (String, String)? = nil) throws {
        var db: OpaquePointer?
        XCTAssertEqual(sqlite3_open(path.path, &db), SQLITE_OK)
        defer { sqlite3_close(db) }
        XCTAssertEqual(sqlite3_exec(db, "CREATE TABLE ItemTable (key TEXT UNIQUE ON CONFLICT REPLACE, value BLOB);", nil, nil, nil), SQLITE_OK)
        XCTAssertEqual(sqlite3_exec(db, "CREATE TABLE cursorDiskKV (key TEXT, value BLOB);", nil, nil, nil), SQLITE_OK)
        var stmt: OpaquePointer?
        XCTAssertEqual(sqlite3_prepare_v2(db, "INSERT INTO ItemTable(key, value) VALUES (?, ?)", -1, &stmt, nil), SQLITE_OK)
        defer { sqlite3_finalize(stmt) }
        for (k, v) in items {
            sqlite3_reset(stmt)
            sqlite3_clear_bindings(stmt)
            k.withCString { _ = sqlite3_bind_text(stmt, 1, $0, -1, sqliteTransient) }
            v.withCString { _ = sqlite3_bind_text(stmt, 2, $0, -1, sqliteTransient) }
            XCTAssertEqual(sqlite3_step(stmt), SQLITE_DONE)
        }
        if let kv {
            XCTAssertEqual(sqlite3_exec(db, "INSERT INTO cursorDiskKV(key, value) VALUES ('\(kv.0)', '\(kv.1)');", nil, nil, nil), SQLITE_OK)
        }
    }

    private func readAll(_ path: URL) -> [String: String] {
        var found: [String: String] = [:]
        var db: OpaquePointer?
        guard sqlite3_open_v2(path.path, &db, SQLITE_OPEN_READONLY, nil) == SQLITE_OK else { return found }
        defer { sqlite3_close(db) }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT key, value FROM ItemTable", -1, &stmt, nil) == SQLITE_OK else { return found }
        defer { sqlite3_finalize(stmt) }
        while sqlite3_step(stmt) == SQLITE_ROW {
            let key = sqlite3_column_text(stmt, 0).map { String(cString: $0) } ?? ""
            let value = sqlite3_column_text(stmt, 1).map { String(cString: $0) } ?? ""
            found[key] = value
        }
        return found
    }

    private func fakeSnapshot(sub: String, accountId: String, email: String, membership: String = "Pro", name: String = "工作号") throws -> [String: String] {
        let session = try sessionJWT(sub: sub, user: accountId, email: email)
        let account = Account(id: accountId, label: name, token: "web", membershipType: membership)
        let ide = CursorIdeSession(accessToken: session, refreshToken: "rt_" + accountId, authId: sub, accountId: accountId, email: email)
        return CursorSessionExchange.buildSnapshot(session: ide, account: account)
    }

    // MARK: - Snapshot replace

    func testReplaceSnapshotRewritesWholeAuthAndKeepsOtherData() throws {
        let dir = try tempDir()
        defer { try? FileManager.default.removeItem(at: dir) }
        let db = dir.appendingPathComponent("state.vscdb")
        try seedDb(db, items: [
            "cursorAuth/accessToken": "old-token",
            "cursorAuth/cachedEmail": "old@example.com",
            "cursorAuth/cachedAccessToken": "old-cached",
            "cursorAuth/onboardingDate": "2024-01-01T00:00:00.000Z",
            "mcpOAuth.secret.demo": "keep-secret",
            "theme": "dark",
        ], kv: ("chat-1", "transcript"))

        let snapshot = try fakeSnapshot(sub: "auth0|user_01NEW", accountId: "user_01NEW", email: "new@example.com")
        let backups = dir.appendingPathComponent("backups", isDirectory: true)
        let result = CursorAuth.replaceSnapshot(dbPath: db, snapshot: snapshot, backupDirectory: backups)
        XCTAssertTrue(result.ok, result.message)

        let got = readAll(db)
        // 旧登录态的字段被整份替换，不残留
        XCTAssertEqual(got["cursorAuth/accessToken"], snapshot["cursorAuth/accessToken"])
        XCTAssertEqual(got["cursorAuth/cachedEmail"], "new@example.com")
        XCTAssertNil(got["cursorAuth/cachedAccessToken"])
        XCTAssertEqual(got["cursorAuth/onboardingDate"], snapshot["cursorAuth/onboardingDate"])
        XCTAssertEqual(got["glass.lastSignedInAuthId"], "auth0|user_01NEW")
        XCTAssertEqual(got["cursorAuth/userId"], "auth0|auth0|user_01NEW")
        XCTAssertEqual(got["mcpOAuth.secret.demo"], "keep-secret")
        XCTAssertEqual(got["theme"], "dark")
        // 非 cursorAuth 表不受影响
        var dbPtr: OpaquePointer?
        XCTAssertEqual(sqlite3_open_v2(db.path, &dbPtr, SQLITE_OPEN_READONLY, nil), SQLITE_OK)
        var stmt: OpaquePointer?
        XCTAssertEqual(sqlite3_prepare_v2(dbPtr, "SELECT value FROM cursorDiskKV WHERE key='chat-1'", -1, &stmt, nil), SQLITE_OK)
        XCTAssertEqual(sqlite3_step(stmt), SQLITE_ROW)
        XCTAssertEqual(sqlite3_column_text(stmt, 0).map { String(cString: $0) }, "transcript")
        sqlite3_finalize(stmt)
        sqlite3_close(dbPtr)

        // 轻量备份只保存旧的 cursorAuth/* JSON
        let backupPath = try XCTUnwrap(result.backupPath)
        let old = try XCTUnwrap(CursorAuth.readSnapshotBackup(backupPath))
        XCTAssertEqual(old["cursorAuth/accessToken"], "old-token")
        XCTAssertEqual(old["cursorAuth/cachedEmail"], "old@example.com")
        XCTAssertNil(old["mcpOAuth.secret.demo"])
        let attrs = try FileManager.default.attributesOfItem(atPath: backupPath)
        XCTAssertEqual((attrs[.posixPermissions] as? NSNumber)?.intValue, 0o600)

        // 快照编解码
        let encoded = CursorAuth.encodeSnapshot(snapshot)
        let decoded = try XCTUnwrap(CursorAuth.decodeSnapshot(encoded))
        XCTAssertEqual(decoded, snapshot)
        XCTAssertEqual(CursorAuth.snapshotAccountId(decoded), "user_01NEW")
        XCTAssertEqual(CursorAuth.snapshotEmail(decoded), "new@example.com")
        XCTAssertNil(CursorAuth.decodeSnapshot("{\"theme\":\"dark\"}"))
    }

    // MARK: - Hot auth server

    func testHotAuthServerServesPayloadAndRecordsAck() async throws {
        let server = CursorHotAuthServer()
        defer { server.stop() }
        XCTAssertTrue(server.start(port: 0))
        let port = server.port
        XCTAssertGreaterThan(port, 0)

        func get(_ path: String) async throws -> (Int, String) {
            let url = try XCTUnwrap(URL(string: "http://127.0.0.1:\(port)\(path)"))
            let (data, response) = try await URLSession.shared.data(from: url)
            return ((response as? HTTPURLResponse)?.statusCode ?? 0, String(data: data, encoding: .utf8) ?? "")
        }

        // 没有 pending 时返回 {}
        let empty = try await get("/hot-auth")
        XCTAssertEqual(empty.0, 200)
        XCTAssertEqual(empty.1, "{}")

        let payload = CursorHotAuthServer.Payload(
            nonce: "nonce-1",
            accessToken: "acc-jwt",
            refreshToken: "ref-token",
            email: "new@example.com",
            signUpType: "Auth_0",
            keys: ["cursorAuth/accessToken": "acc-jwt", "cursorAuth/userId": "auth0|user_x"],
            authId: "auth0|user_x"
        )
        server.publish(payload, ttl: 5)
        let got = try await get("/hot-auth")
        XCTAssertEqual(got.0, 200)
        let decoded = try JSONDecoder().decode(CursorHotAuthServer.Payload.self, from: Data(got.1.utf8))
        XCTAssertEqual(decoded, payload)
        XCTAssertNil(server.waitForAck(nonce: "nonce-1", timeout: 0.15))

        let wrong = try await get("/hot-auth/ack?nonce=other&source=main")
        XCTAssertEqual(wrong.0, 409)
        let ack = try await get("/hot-auth/ack?nonce=nonce-1&source=main")
        XCTAssertEqual(ack.0, 200)
        let recorded = try XCTUnwrap(server.waitForAck(nonce: "nonce-1", timeout: 0.5))
        XCTAssertEqual(recorded.source, "main")
        XCTAssertEqual(server.acks, 1)

        // 过期后不再下发
        let expired = CursorHotAuthServer.Payload(nonce: "nonce-2", accessToken: "a", refreshToken: "r")
        server.publish(expired, ttl: 0.05)
        try await Task.sleep(nanoseconds: 180_000_000)
        let afterExpiry = try await get("/hot-auth")
        XCTAssertEqual(afterExpiry.1, "{}")
    }

    // MARK: - Switch pipeline

    func testSwitchServiceHotPathSendsFullKeysAndWritesDb() throws {
        let dir = try tempDir()
        defer { try? FileManager.default.removeItem(at: dir) }
        let db = dir.appendingPathComponent("state.vscdb")
        try seedDb(db, items: ["cursorAuth/accessToken": "old", "cursorAuth/cachedEmail": "old@example.com"])
        let snapshot = try fakeSnapshot(sub: "auth0|user_01HOT", accountId: "user_01HOT", email: "hot@example.com")
        let install = CursorInstall(name: "Cursor", stateDb: db, launchPath: nil)
        let backups = dir.appendingPathComponent("backups", isDirectory: true)
        var hotPayload: CursorHotAuthServer.Payload?
        var events: [String] = []

        let outcome = CursorSwitchService.perform(
            snapshot: snapshot,
            install: install,
            hotTimeout: 0.2,
            hotVerifyTimeout: 0.3,
            isRunning: { _ in true },
            requestClose: { _ in events.append("close"); return true },
            waitGone: { _ in events.append("gone"); return true },
            launch: { _ in events.append("launch"); return true },
            replace: { path, snap in
                events.append("replace")
                return CursorAuth.replaceSnapshot(dbPath: path, snapshot: snap, backupDirectory: backups)
            },
            verify: { path, expected, _ in
                events.append("verify")
                let live = CursorAuth.captureSnapshot(dbPath: path)
                return live["cursorAuth/accessToken"] == snapshot["cursorAuth/accessToken"]
                    && expected == "user_01HOT"
            },
            hotMode: { _ in .basic },
            attemptHot: { payload, _ in
                events.append("hot")
                hotPayload = payload
                return CursorHotAuthServer.Ack(nonce: payload.nonce, source: "main")
            }
        )
        XCTAssertTrue(outcome.ok, outcome.message)
        XCTAssertEqual(outcome.mode, "hot")
        XCTAssertEqual(events, ["hot", "replace", "verify"])
        XCTAssertEqual(hotPayload?.accessToken, snapshot["cursorAuth/accessToken"])
        XCTAssertEqual(hotPayload?.refreshToken, snapshot["cursorAuth/refreshToken"])
        XCTAssertEqual(hotPayload?.keys?["cursorAuth/accessToken"], hotPayload?.accessToken, "热切 keys 里的 token 必须是明文")
        XCTAssertEqual(hotPayload?.keys?["cursorAuth/refreshToken"], hotPayload?.refreshToken, "热切 keys 里的 refreshToken 必须是明文")
        XCTAssertEqual(hotPayload?.keys?["cursorAuth/cachedEmail"], "hot@example.com")
        XCTAssertEqual(hotPayload?.keys?["glass.lastSignedInAuthId"], "auth0|user_01HOT")
        for (key, value) in snapshot {
            XCTAssertEqual(hotPayload?.keys?[key], value, "热切必须保留完整 cursorAuth 键：\(key)")
        }
        XCTAssertEqual(hotPayload?.email, "hot@example.com")
        XCTAssertEqual(outcome.previousSnapshot.isEmpty, false, "冷热切都要带回切换前快照，便于回写当前账号")
        let previous = try XCTUnwrap(CursorAuth.decodeSnapshot(outcome.previousSnapshot))
        XCTAssertEqual(previous["cursorAuth/cachedEmail"], "old@example.com")
        let live = readAll(db)
        XCTAssertEqual(live["cursorAuth/accessToken"], snapshot["cursorAuth/accessToken"])
        XCTAssertEqual(live["glass.lastSignedInAuthId"], "auth0|user_01HOT")
        XCTAssertFalse(outcome.finalSnapshot.isEmpty)
    }

    func testSwitchServiceFallsBackToRestartWhenHotNotPatchedAndRollsBackOnAuthFailure() throws {
        let dir = try tempDir()
        defer { try? FileManager.default.removeItem(at: dir) }
        let db = dir.appendingPathComponent("state.vscdb")
        let oldJWT = try sessionJWT(sub: "auth0|user_01OLD", user: "user_01OLD", email: "old@example.com")
        try seedDb(db, items: [
            "cursorAuth/accessToken": oldJWT,
            "cursorAuth/cachedEmail": "old@example.com",
        ])
        let snapshot = try fakeSnapshot(sub: "auth0|user_01NEW", accountId: "user_01NEW", email: "new@example.com")
        let install = CursorInstall(name: "Cursor", stateDb: db, launchPath: nil)
        let backups = dir.appendingPathComponent("backups", isDirectory: true)
        var running = false
        var events: [String] = []
        var verifyCalls = 0

        let outcome = CursorSwitchService.perform(
            snapshot: snapshot,
            install: install,
            hotTimeout: 0.1,
            verifyTimeout: 0.2,
            hotVerifyTimeout: 0.1,
            waitAfterLaunch: 0,
            isRunning: { _ in running },
            requestClose: { _ in events.append("close"); running = false; return true },
            waitGone: { _ in events.append("gone"); return true },
            launch: { _ in events.append("launch"); running = true; return true },
            replace: { path, snap in
                events.append("replace")
                return CursorAuth.replaceSnapshot(dbPath: path, snapshot: snap, backupDirectory: backups)
            },
            verify: { path, expected, _ in
                events.append("verify")
                verifyCalls += 1
                if verifyCalls == 1 {
                    // 模拟 Cursor 启动后发现 token 失效，把 cursorAuth 清空
                    var dbPtr: OpaquePointer?
                    XCTAssertEqual(sqlite3_open(path.path, &dbPtr), SQLITE_OK)
                    XCTAssertEqual(sqlite3_exec(dbPtr, "DELETE FROM ItemTable WHERE key LIKE 'cursorAuth/%'", nil, nil, nil), SQLITE_OK)
                    sqlite3_close(dbPtr)
                    return false
                }
                return CursorAuth.captureSnapshot(dbPath: path)["cursorAuth/accessToken"] == oldJWT
            },
            hotMode: { _ in .none },
            attemptHot: { _, _ in events.append("hot"); return nil }
        )
        XCTAssertFalse(outcome.ok)
        XCTAssertTrue(outcome.authFailed)
        XCTAssertEqual(outcome.mode, "restored")
        // 第一次写入新 token 后校验失败 → 关闭 → 恢复旧登录态 → 重新打开
        XCTAssertEqual(events.filter { $0 == "replace" }.count, 2)
        XCTAssertEqual(events.filter { $0 == "launch" }.count, 2)
        XCTAssertTrue(running)
        XCTAssertEqual(readAll(db)["cursorAuth/accessToken"], oldJWT)
        XCTAssertEqual(readAll(db)["glass.lastSignedInAuthId"], "auth0|user_01OLD")
        XCTAssertEqual(outcome.message.contains("已恢复"), true)
    }

    // MARK: - Hot patch

    func testHotPatchUpgradeReplacesOldBlockAndKeepsOtherCode() throws {
        let dir = try tempDir()
        defer { try? FileManager.default.removeItem(at: dir) }
        let app = dir.appendingPathComponent("Cursor.app", isDirectory: true)
        let out = app.appendingPathComponent("Contents/Resources/app/out", isDirectory: true)
        try FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)
        let mainJS = out.appendingPathComponent("main.js")
        let anchor = "constructor(e,t,n,r){super(),this.storage=e,this.server=t,this.spaceXMode=n,this.xaiSession=r,this.read=s=>this.storage.get(s),this.listeners=new Set,this.deliveryPending=!1,this.storageListenerRegistered=!1;"
        let old = """
        const BEFORE=1;class A{\(anchor)}class B{}/*__CRA_MAIN_HOT_AUTH__v3*/old-block/*__CRA_MAIN_HOT_AUTH_END__*/const AFTER=2;
        """
        try old.write(to: mainJS, atomically: true, encoding: .utf8)
        let db = dir.appendingPathComponent("state.vscdb")
        let install = CursorInstall(name: "Cursor", stateDb: db, launchPath: app)
        XCTAssertEqual(CursorHotPatch.mode(for: install), .basic, "旧 v3 需要升级，不能继续当 full")

        let backups = dir.appendingPathComponent("patch-backups", isDirectory: true)
        let result = CursorHotPatch.ensureFullPatch(for: install, nodePath: "", backupDirectory: backups)
        XCTAssertTrue(result.ok, result.message)
        XCTAssertTrue(result.changed)
        XCTAssertEqual(CursorHotPatch.mode(for: install), .full)
        let updated = try String(contentsOf: mainJS, encoding: .utf8)
        XCTAssertFalse(updated.contains("old-block"))
        XCTAssertTrue(updated.contains("const BEFORE=1;class A{\(anchor)}class B{}"))
        XCTAssertTrue(updated.contains("const AFTER=2;"))
        XCTAssertTrue(updated.contains("__CRA_MAIN_HOT_AUTH__v4"))
        XCTAssertTrue(updated.contains("d.keys"))
        XCTAssertTrue(updated.contains("k!==\"cursorAuth/accessToken\"&&k!==\"cursorAuth/refreshToken\""))
        let backupPath = try XCTUnwrap(result.backupPath)
        XCTAssertEqual(try String(contentsOfFile: backupPath, encoding: .utf8), old)

        // 已是最新再调用不改文件
        let again = CursorHotPatch.ensureFullPatch(for: install, nodePath: "", backupDirectory: backups)
        XCTAssertTrue(again.ok)
        XCTAssertFalse(again.changed)
        XCTAssertEqual(try String(contentsOf: mainJS, encoding: .utf8), updated)
    }

    func testHotPatchInsertsAfterAnchorWhenNoOldBlock() throws {
        let dir = try tempDir()
        defer { try? FileManager.default.removeItem(at: dir) }
        let app = dir.appendingPathComponent("Cursor.app", isDirectory: true)
        let out = app.appendingPathComponent("Contents/Resources/app/out", isDirectory: true)
        try FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)
        let mainJS = out.appendingPathComponent("main.js")
        let anchor = "constructor(e,t,n,r){super(),this.storage=e,this.server=t,this.spaceXMode=n,this.xaiSession=r,this.read=s=>this.storage.get(s);"
        try "var x=0;class L{\(anchor)};var tail=1;".write(to: mainJS, atomically: true, encoding: .utf8)
        let install = CursorInstall(name: "Cursor", stateDb: dir.appendingPathComponent("state.vscdb"), launchPath: app)
        XCTAssertEqual(CursorHotPatch.mode(for: install), .none)
        let result = CursorHotPatch.ensureFullPatch(for: install, nodePath: "", backupDirectory: dir.appendingPathComponent("bk"))
        XCTAssertTrue(result.ok, result.message)
        XCTAssertEqual(CursorHotPatch.mode(for: install), .full)
        let text = try String(contentsOf: mainJS, encoding: .utf8)
        XCTAssertTrue(text.contains(anchor + "\n/*__CRA_MAIN_HOT_AUTH__v4*/"))
        XCTAssertTrue(text.hasSuffix("};var tail=1;"))
    }

    // MARK: - Exchange helpers

    func testSessionCookieValueNormalizesWebTokens() throws {
        let web = try jwt(["sub": "grok|user_01M4X3H", "type": "web"])
        XCTAssertEqual(CursorSessionExchange.sessionCookieValue(from: web), "user_01M4X3H::\(web)")
        XCTAssertEqual(
            CursorSessionExchange.sessionCookieValue(from: "WorkosCursorSessionToken=user_01M4X3H%3A%3A\(web); path=/"),
            "user_01M4X3H::\(web)"
        )
        XCTAssertEqual(
            CursorSessionExchange.sessionCookieValue(from: "user_01M4X3H::\(web)"),
            "user_01M4X3H::\(web)"
        )
        XCTAssertEqual(CursorSessionExchange.sessionCookieValue(from: "not-a-token"), "")
        XCTAssertFalse(CursorSessionExchange.challenge(for: "abc").contains("="))
        XCTAssertEqual(CursorSessionExchange.challenge(for: "abc").count, 43)
    }

    // MARK: - Config persistence

    func testAuthSnapshotPersistsEncryptedLocallyAndNotInCloudAccountSnapshot() throws {
        let dir = try tempDir()
        defer {
            try? FileManager.default.removeItem(at: dir)
            TokenProtector.testDirectory = nil
        }
        TokenProtector.testDirectory = dir
        let keyData = Data((0..<32).map { _ in UInt8.random(in: 0...255) })
        try keyData.write(to: dir.appendingPathComponent(TokenProtector.wrapKeyFileName))
        let snapshot = try fakeSnapshot(sub: "auth0|user_01CFG", accountId: "user_01CFG", email: "cfg@example.com")
        let encoded = CursorAuth.encodeSnapshot(snapshot)
        let webToken = try jwt(["sub": "auth0|user_01CFG", "type": "web"])
        var cfg = AppConfig.default
        let (acc, _) = try cfg.upsertAccount(token: webToken, activate: true)
        XCTAssertEqual(acc.id, "user_01CFG")
        if let idx = cfg.accounts.firstIndex(where: { $0.id == acc.id }) {
            cfg.accounts[idx].authSnapshot = encoded
        }
        XCTAssertTrue(ConfigStore.save(cfg, to: dir))
        let raw = try String(contentsOf: AppPaths.configPath(in: dir), encoding: .utf8)
        XCTAssertFalse(raw.contains("cursorAuth/accessToken"), "快照落盘必须是加密后的形态")
        let loaded = ConfigStore.load(from: dir)
        let got = try XCTUnwrap(loaded.accounts.first(where: { $0.id == acc.id }))
        XCTAssertEqual(got.authSnapshot, encoded)

        // 云同步快照不携带本地登录态
        let sync = AccountSync.snapshotFromConfig(loaded, directory: dir)
        let json = AccountSync.canonicalJSON(sync)
        XCTAssertFalse(json.contains("authSnapshot"))
        XCTAssertFalse(json.contains("cursorAuth/accessToken"))
        var merged = AppConfig.default
        let (macc, _) = try merged.upsertAccount(token: webToken, activate: true)
        if let idx = merged.accounts.firstIndex(where: { $0.id == macc.id }) {
            merged.accounts[idx].authSnapshot = encoded
        }
        XCTAssertTrue(AccountSync.applySnapshotToConfig(&merged, sync, directory: dir))
        XCTAssertEqual(merged.accounts.first(where: { $0.id == acc.id })?.authSnapshot, encoded, "云同步合并后本地登录态不能丢")
    }

    // MARK: - Poll IDE session + refresh fallback

    func testIdeSessionParsedFromPollJSON() throws {
        let session = try jwt([
            "sub": "auth0|user_01POLL",
            "type": "session",
            "email": "poll@example.com",
            "exp": String(Int(Date().timeIntervalSince1970) + 3600),
        ])
        let json = try String(data: JSONSerialization.data(withJSONObject: [
            "accessToken": session,
            "refreshToken": "user_01POLL::session_rt_abc",
            "authId": "auth0|user_01POLL",
        ]), encoding: .utf8) ?? ""
        let parsed = try XCTUnwrap(CursorPasswordLogin.ideSession(fromPollJSON: json))
        XCTAssertEqual(parsed.accessToken, session)
        XCTAssertEqual(parsed.refreshToken, "session_rt_abc")
        XCTAssertEqual(parsed.authId, "auth0|user_01POLL")
        XCTAssertEqual(parsed.email, "poll@example.com")
        XCTAssertNil(CursorPasswordLogin.ideSession(fromPollJSON: "{\"accessToken\":\"\"}"))
    }

    func testRefreshSnapshotKeepsFreshAndRejectsExpiredWithoutDpopKey() async throws {
        let clean = try fakeSnapshot(sub: "auth0|user_01R", accountId: "user_01R", email: "r@example.com")
        let fresh = await CursorSessionExchange.refreshSnapshot(clean)
        XCTAssertEqual(fresh, clean)
        var expired = clean
        expired["cursorAuth/accessToken"] = try jwt([
            "sub": "auth0|user_01R",
            "type": "session",
            "email": "r@example.com",
            "exp": String(Int(Date().timeIntervalSince1970) - 60),
        ])
        expired["cursorAuth/refreshToken"] = "session_rt_abc"
        let refreshed = await CursorSessionExchange.refreshSnapshot(expired)
        XCTAssertNil(refreshed, "缺少 dpopKey 时不能把过期快照当有效快照")
    }
}
