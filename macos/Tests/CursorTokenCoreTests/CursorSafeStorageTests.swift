import XCTest
@testable import CursorTokenCore

final class CursorSafeStorageTests: XCTestCase {
    // openssl 对照向量：明文 hello-cursor-token，密码 cursor-test-password，
    // key = PBKDF2-HMAC-SHA1("saltysalt", 1003 轮, 16 字节)，IV = 16 个 0x20。
    private let password = "cursor-test-password"
    // base64 前三位是 Chromium 的版本串 v10，后面才是密文
    private let vector = "djEwLNDBzqblu9gI+ssQPsnzprJQ5WnCEdQQMVc3V/Ijba4="

    func testDecryptsChromiumV10Blob() {
        let stored = CursorSafeStorage.valuePrefix + vector
        XCTAssertTrue(CursorSafeStorage.isEncrypted(stored))
        let detailed = CursorSafeStorage.decryptDetailed(stored, password: password)
        XCTAssertEqual(detailed.text, "hello-cursor-token", "失败原因: \(detailed.reason)")
    }

    func testWrongPasswordFails() {
        let stored = CursorSafeStorage.valuePrefix + vector
        XCTAssertNil(CursorSafeStorage.decrypt(stored, password: "wrong-password"))
    }

    func testPlaintextPassThrough() {
        XCTAssertEqual(CursorSafeStorage.plaintext("eyJhbGciOi.payload.sig"), "eyJhbGciOi.payload.sig")
        XCTAssertFalse(CursorSafeStorage.isEncrypted("eyJhbGciOi.payload.sig"))
    }

    func testGarbageCipherReturnsNil() {
        XCTAssertNil(CursorSafeStorage.plaintext(CursorSafeStorage.valuePrefix + "not-base64!!"))
        XCTAssertNil(CursorSafeStorage.plaintext(""))
    }
}

final class AccountWebTokenTests: XCTestCase {
    private func jwt(_ payload: [String: String]) throws -> String {
        func enc(_ obj: [String: String]) throws -> String {
            let data = try JSONSerialization.data(withJSONObject: obj, options: [.sortedKeys])
            return data.base64EncodedString()
                .replacingOccurrences(of: "+", with: "-")
                .replacingOccurrences(of: "/", with: "_")
                .replacingOccurrences(of: "=", with: "")
        }
        return try enc(["alg": "none", "typ": "JWT"]) + "." + enc(payload) + ".sig"
    }

    /// 网页会话与「token 失效」标记要能落盘再读回来。
    func testWebTokenAndAuthFailedPersist() throws {
        let session = try jwt(["sub": "auth0|user_01WEBSYNC", "type": "session"])
        let web = try jwt(["sub": "auth0|user_01WEBSYNC", "type": "web"])
        var cfg = AppConfig.default
        _ = try cfg.upsertAccount(token: session, webToken: web, activate: true)
        XCTAssertEqual(cfg.accounts.first?.webToken, web)

        var round = ConfigStore.normalize(try ConfigStore.toDictionary(cfg))
        XCTAssertEqual(round.accounts.first?.webToken, web, "web_token 应加密落盘后解回")
        XCTAssertFalse(round.accounts.first?.authFailed ?? true)

        round.accounts[0].lastRemaining = 100
        round.applySnapshot(to: round.accounts[0].id, error: "Token 已过期或无效", authFailed: true)
        let reloaded = ConfigStore.normalize(try ConfigStore.toDictionary(round))
        XCTAssertTrue(reloaded.accounts[0].authFailed)
        XCTAssertNil(reloaded.accounts[0].lastRemaining, "失效时不能留上次的百分比")
        XCTAssertEqual(reloaded.accounts[0].webToken, web, "失效不影响网页会话")

        // 刷新成功要清掉失效标记
        round.applySnapshot(to: round.accounts[0].id, remaining: 88, error: "", authFailed: false)
        XCTAssertFalse(round.accounts[0].authFailed)
        XCTAssertEqual(round.accounts[0].lastRemaining, 88)
    }
}
