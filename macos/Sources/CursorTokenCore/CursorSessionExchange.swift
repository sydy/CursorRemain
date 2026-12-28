import CryptoKit
import Foundation
import Security

public struct CursorIdeSession: Equatable, Sendable {
    /// Cursor IDE 会话 JWT（type=session），不带 `user_xxx::` 前缀。
    public var accessToken: String
    public var refreshToken: String
    /// 完整 sub，如 `auth0|user_x` / `grok|user_x`。
    public var authId: String
    /// CursorRemain 账号 id（`user_x`）。
    public var accountId: String
    public var email: String

    public init(accessToken: String, refreshToken: String, authId: String, accountId: String, email: String) {
        self.accessToken = accessToken
        self.refreshToken = refreshToken
        self.authId = authId
        self.accountId = accountId
        self.email = email
    }
}

public enum CursorSessionExchangeError: Error, LocalizedError, Equatable, Sendable {
    case invalidToken(String)
    /// 服务端明确拒绝（Cookie/登录态已失效）。
    case rejected(String)
    /// 网络/超时等可重试错误。
    case transient(String)

    public var errorDescription: String? {
        switch self {
        case .invalidToken(let msg), .rejected(let msg), .transient(let msg): return msg
        }
    }

    public var isAuthFailure: Bool {
        if case .rejected = self { return true }
        return false
    }
}

/// 把浏览器/号池里的 `WorkosCursorSessionToken`（含 type=web 的 JWT）兑换成 Gork Build 客户端可用的 IDE 会话。
/// 流程与「无感换号」一致：CSRF → loginDeepCallbackControl → auth/poll。
public enum CursorSessionExchange {
    static let csrfURL = "https://cursor.com/api/csrf-token"
    static let callbackURL = "https://cursor.com/api/auth/loginDeepCallbackControl"
    static let pollBaseURL = "https://api2.cursor.sh/auth/poll"
    static let browserUA =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) "
        + "Chrome/137.0.0.0 Safari/537.36"
    static let pollUA =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) "
        + "Cursor/0.48.6 Chrome/132.0.6834.210 Electron/34.3.4 Safari/537.36"

    /// 把账号里存的 token 规范成 `WorkosCursorSessionToken` 的值（`user_x::jwt`）。
    public static func sessionCookieValue(from rawToken: String) -> String {
        var text = rawToken.trimmingCharacters(in: .whitespacesAndNewlines)
        if text.contains("WorkosCursorSessionToken=") {
            if let eq = text.range(of: "WorkosCursorSessionToken=") {
                text = String(text[eq.upperBound...])
            }
            if let semi = text.firstIndex(of: ";") {
                text = String(text[..<semi])
            }
        }
        text = text.replacingOccurrences(of: "%3A%3A", with: "::")
            .replacingOccurrences(of: "%3a%3a", with: "::")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        if text.contains("::") { return text }
        let jwt = Token.extractJWT(text)
        guard Token.looksLikeJWT(jwt) else { return "" }
        let uid = Token.accountId(from: text)
        guard !uid.isEmpty, !uid.hasPrefix("tok_") else { return "" }
        return "\(uid)::\(jwt)"
    }

    static func randomVerifier() -> String {
        var bytes = [UInt8](repeating: 0, count: 48)
        let status = SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes)
        if status != errSecSuccess {
            bytes = (0..<48).map { _ in UInt8.random(in: 0...255) }
        }
        let b64 = Data(bytes).base64EncodedString()
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
        return String(b64.prefix(64))
    }

    static func challenge(for verifier: String) -> String {
        let digest = SHA256.hash(data: Data(verifier.utf8))
        return Data(digest).base64EncodedString()
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
    }

    static func http(
        method: String,
        url: URL,
        headers: [String: String],
        body: Data? = nil,
        session: URLSession,
        timeout: TimeInterval
    ) async -> (status: Int, text: String, transportError: String) {
        var request = URLRequest(url: url)
        request.httpMethod = method
        request.timeoutInterval = timeout
        request.httpBody = body
        for (key, value) in headers { request.setValue(value, forHTTPHeaderField: key) }
        do {
            let (data, response) = try await session.data(for: request)
            let code = (response as? HTTPURLResponse)?.statusCode ?? 0
            return (code, String(data: data, encoding: .utf8) ?? "", "")
        } catch {
            return (0, "", error.localizedDescription)
        }
    }

    public static func exchange(
        sessionToken: String,
        email: String = "",
        session: URLSession = .shared,
        requestTimeout: TimeInterval = 20,
        maxAttempts: Int = 14,
        retryInterval: TimeInterval = 1.0
    ) async throws -> CursorIdeSession {
        let cookieValue = sessionCookieValue(from: sessionToken)
        guard !cookieValue.isEmpty else {
            throw CursorSessionExchangeError.invalidToken("该账号的 Token 不是有效的 Gork Build 登录会话，无法兑换 IDE 登录态。")
        }
        let verifier = randomVerifier()
        let challenge = challenge(for: verifier)
        let pollUUID = UUID().uuidString.lowercased()
        let referer = "https://cursor.com/cn/loginDeepControl?challenge=\(challenge)&uuid=\(pollUUID)&mode=login"
        let baseCookie = "WorkosCursorSessionToken=\(cookieValue); NEXT_LOCALE=cn"

        // 1) CSRF
        guard let csrfURL = URL(string: csrfURL) else {
            throw CursorSessionExchangeError.transient("兑换地址配置错误")
        }
        let csrfResp = await http(
            method: "GET",
            url: csrfURL,
            headers: [
                "accept": "application/json, text/plain, */*",
                "origin": "https://cursor.com",
                "referer": "https://cursor.com/",
                "user-agent": browserUA,
                "Cookie": baseCookie,
            ],
            session: session,
            timeout: requestTimeout
        )
        if csrfResp.status == 0 {
            throw CursorSessionExchangeError.transient("连接 Gork Build 失败：\(csrfResp.transportError)")
        }
        if csrfResp.status == 401 || csrfResp.status == 403 {
            throw CursorSessionExchangeError.rejected("Gork Build 拒绝了这个账号的登录态（HTTP \(csrfResp.status)），请重新登录该账号。")
        }
        guard csrfResp.status == 200 else {
            throw CursorSessionExchangeError.transient("获取 CSRF 失败（HTTP \(csrfResp.status)）")
        }
        let csrfPayload = (try? JSONSerialization.jsonObject(with: Data(csrfResp.text.utf8))) as? [String: Any] ?? [:]
        let csrf = ((csrfPayload["token"] as? String) ?? (csrfPayload["csrfToken"] as? String) ?? "")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        guard !csrf.isEmpty else {
            throw CursorSessionExchangeError.rejected("Gork Build 没有返回 CSRF token，账号登录态可能已失效，请重新登录。")
        }

        // 2) loginDeepCallbackControl
        guard let callbackURL = URL(string: callbackURL),
              let body = try? JSONSerialization.data(withJSONObject: ["uuid": pollUUID, "challenge": challenge])
        else {
            throw CursorSessionExchangeError.transient("兑换请求构造失败")
        }
        let callbackResp = await http(
            method: "POST",
            url: callbackURL,
            headers: [
                "accept": "*/*",
                "content-type": "application/json",
                "origin": "https://cursor.com",
                "referer": referer,
                "user-agent": browserUA,
                "x-csrf-token": csrf,
                "Cookie": "\(baseCookie); csrf-token=\(csrf)",
            ],
            body: body,
            session: session,
            timeout: requestTimeout
        )
        if callbackResp.status == 0 {
            throw CursorSessionExchangeError.transient("连接 Gork Build 失败：\(callbackResp.transportError)")
        }
        if callbackResp.status == 401 || callbackResp.status == 403 {
            if callbackResp.text.contains("FRESH_SIGN_IN_REQUIRED") {
                throw CursorSessionExchangeError.rejected("该账号的 Gork Build 网页登录态已过期，需要重新登录该账号一次才能取得 IDE 登录态。")
            }
            throw CursorSessionExchangeError.rejected("Gork Build 拒绝兑换 IDE 登录态（HTTP \(callbackResp.status)），请重新登录该账号。")
        }
        guard callbackResp.status == 200 || callbackResp.status == 204 else {
            throw CursorSessionExchangeError.transient("loginDeepCallbackControl 失败（HTTP \(callbackResp.status)）")
        }

        // 3) auth/poll
        var components = URLComponents(string: pollBaseURL)
        components?.queryItems = [
            URLQueryItem(name: "uuid", value: pollUUID),
            URLQueryItem(name: "verifier", value: verifier),
        ]
        guard let pollURL = components?.url else {
            throw CursorSessionExchangeError.transient("兑换地址配置错误")
        }
        let pollHeaders = [
            "User-Agent": pollUA,
            "origin": "vscode-file://vscode-app",
            "x-ghost-mode": "true",
            "accept": "*/*",
        ]
        var lastBody = ""
        for attempt in 0...maxAttempts {
            let resp = await http(method: "GET", url: pollURL, headers: pollHeaders, session: session, timeout: requestTimeout)
            lastBody = resp.text
            if resp.status == 401 || resp.status == 403 {
                throw CursorSessionExchangeError.rejected("兑换结果被 Gork Build 拒绝（HTTP \(resp.status)），请重新登录该账号。")
            }
            if resp.status == 200, !resp.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
               let obj = (try? JSONSerialization.jsonObject(with: Data(resp.text.utf8))) as? [String: Any]
            {
                let access = ((obj["accessToken"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
                let authId = ((obj["authId"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
                if !access.isEmpty, !authId.isEmpty {
                    let refreshRaw = ((obj["refreshToken"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
                    let refresh = refreshRaw.contains("::") ? String(refreshRaw.split(separator: "::").last.map(String.init) ?? refreshRaw) : refreshRaw
                    let jwt = Token.extractJWT(access)
                    let uid = Token.accountId(from: jwt)
                    let short = uid.isEmpty ? (authId.split(separator: "|").last.map(String.init) ?? authId) : uid
                    let claimEmail = Token.jwtClaim(jwt, "email").trimmingCharacters(in: .whitespaces)
                    let resolvedEmail = CursorAuth.looksLikeEmail(claimEmail)
                        ? claimEmail
                        : (CursorAuth.looksLikeEmail(email) ? email.trimmingCharacters(in: .whitespaces) : "")
                    return CursorIdeSession(
                        accessToken: jwt.isEmpty ? access : jwt,
                        refreshToken: refresh.isEmpty ? jwt : refresh,
                        authId: authId,
                        accountId: short,
                        email: resolvedEmail
                    )
                }
            }
            if attempt < maxAttempts {
                try? await Task.sleep(nanoseconds: UInt64(max(0.05, retryInterval) * 1_000_000_000))
            }
        }
        let snippet = String(lastBody.prefix(80)).replacingOccurrences(of: "\n", with: " ")
        throw CursorSessionExchangeError.transient("兑换 IDE 登录态超时（auth/poll 未返回 accessToken）\(snippet.isEmpty ? "" : "：\(snippet)")")
    }

    // MARK: - 已存登录态快照续期（DPoP + session_rt_ refreshToken）

    /// accessToken 快过期/已过期时，用快照里的 `session_rt_` refreshToken + DPoP 私钥走官方 `/oauth/token` 续期。
    /// 返回更新后的快照；仍在有效期内直接返回原快照；无法续期（缺 refreshToken/硬件密钥/被注销/网络错误）返回 nil。
    public static func refreshSnapshot(
        _ snapshot: [String: String],
        now: Date = Date(),
        margin: TimeInterval = 600,
        session: URLSession = .shared,
        timeout: TimeInterval = 20
    ) async -> [String: String]? {
        guard let cleaned = CursorAuth.cleanedSnapshot(snapshot) else { return nil }
        if let exp = CursorAuth.snapshotTokenExpiry(cleaned), exp > now.timeIntervalSince1970 + margin {
            return cleaned
        }
        guard let rawRefresh = cleaned["cursorAuth/refreshToken"],
              let refresh = CursorSafeStorage.plaintext(rawRefresh),
              refresh.hasPrefix("session_rt_")
        else { return nil }
        guard let rawKey = cleaned["cursorAuth/dpopKey"],
              let keyText = CursorSafeStorage.plaintext(rawKey),
              let keyData = keyText.data(using: .utf8),
              let keyObj = (try? JSONSerialization.jsonObject(with: keyData)) as? [String: Any],
              (keyObj["kind"] as? String) == "webcrypto-p256",
              let privateD = keyObj["privateKeyD"] as? String,
              let jwk = keyObj["publicJwk"] as? [String: Any],
              let jwkX = jwk["x"] as? String, !jwkX.isEmpty,
              let jwkY = jwk["y"] as? String, !jwkY.isEmpty,
              let dData = base64URLDecode(privateD), dData.count == 32,
              let privateKey = try? P256.Signing.PrivateKey(rawRepresentation: dData)
        else { return nil }

        let backend = (cleaned["cursorAuth/storedServerBackendUrl"] ?? "https://api2.cursor.sh")
            .trimmingCharacters(in: CharacterSet(charactersIn: "/ "))
        let base = backend.isEmpty ? "https://api2.cursor.sh" : backend
        guard let url = URL(string: base + "/oauth/token") else { return nil }

        let header: [String: Any] = [
            "typ": "dpop+jwt",
            "alg": "ES256",
            "jwk": ["kty": "EC", "crv": "P-256", "x": jwkX, "y": jwkY],
        ]
        let payload: [String: Any] = [
            "jti": UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased(),
            "htm": "POST",
            "htu": url.absoluteString,
            "iat": Int(now.timeIntervalSince1970),
        ]
        guard let headerData = try? JSONSerialization.data(withJSONObject: header, options: [.sortedKeys]),
              let payloadData = try? JSONSerialization.data(withJSONObject: payload, options: [.sortedKeys]),
              let signingInput = (base64URLEncode(headerData) + "." + base64URLEncode(payloadData)).data(using: .ascii),
              let signature = try? privateKey.signature(for: signingInput)
        else { return nil }
        let proof = base64URLEncode(headerData) + "." + base64URLEncode(payloadData) + "." + base64URLEncode(signature.rawRepresentation)

        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.timeoutInterval = timeout
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue(proof, forHTTPHeaderField: "DPoP")
        request.setValue("Cursor/2.0 (CursorRemain)", forHTTPHeaderField: "User-Agent")
        if let jkt = cleaned["cursorAuth/dpopJkt"], !jkt.isEmpty,
           let canonical = try? JSONSerialization.data(withJSONObject: ["crv": "P-256", "kty": "EC", "x": jwkX, "y": jwkY], options: [.sortedKeys]),
           base64URLEncode(SHA256.hash(data: canonical)) == jkt
        {
            request.setValue("1", forHTTPHeaderField: "x-cursor-key-mint-proof")
        }
        request.httpBody = try? JSONSerialization.data(withJSONObject: [
            "grant_type": "refresh_token",
            "refresh_token": refresh,
        ])
        guard let (data, response) = try? await session.data(for: request),
              let http = response as? HTTPURLResponse, http.statusCode == 200,
              let obj = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
              (obj["shouldLogout"] as? Bool) != true
        else { return nil }
        let rawAccess = ((obj["access_token"] as? String) ?? (obj["accessToken"] as? String) ?? "")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        guard !rawAccess.isEmpty else { return nil }
        let jwt = Token.extractJWT(rawAccess)
        guard Token.looksLikeJWT(jwt) else { return nil }
        let oldOwner = CursorAuth.snapshotAccountId(cleaned)
        let oldAuth = CursorAuth.snapshotAuthId(cleaned)
        let newAuth = Token.jwtSubject(jwt)
        if let oldAuth, !oldAuth.isEmpty, !newAuth.isEmpty, oldAuth != newAuth { return nil }
        if let oldOwner, !oldOwner.isEmpty, Token.accountId(from: jwt) != oldOwner { return nil }
        let newRefreshRaw = ((obj["refresh_token"] as? String) ?? (obj["refreshToken"] as? String) ?? "")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        let newRefresh = newRefreshRaw.contains("::")
            ? (newRefreshRaw.split(separator: "::").last.map(String.init) ?? newRefreshRaw)
            : newRefreshRaw
        var updated = cleaned
        updated["cursorAuth/accessToken"] = jwt
        if !newRefresh.isEmpty { updated["cursorAuth/refreshToken"] = newRefresh }
        return CursorAuth.cleanedSnapshot(updated)
    }

    static func base64URLEncode(_ data: Data) -> String {
        data.base64EncodedString()
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
    }

    static func base64URLEncode(_ digest: SHA256.Digest) -> String {
        base64URLEncode(Data(digest))
    }

    static func base64URLDecode(_ text: String) -> Data? {
        var value = text.replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        while value.count % 4 != 0 { value += "=" }
        return Data(base64Encoded: value)
    }

    /// 用兑换到的 IDE 会话生成一份完整的 `cursorAuth/*` 快照（与无感换号一致）。
    public static func buildSnapshot(
        session: CursorIdeSession,
        account: Account,
        displayName: String? = nil,
        membershipType: String? = nil
    ) -> [String: String] {
        let jwt = Token.extractJWT(session.accessToken)
        let claimsEmail = Token.jwtClaim(jwt, "email").trimmingCharacters(in: .whitespaces)
        let email = CursorAuth.looksLikeEmail(claimsEmail)
            ? claimsEmail
            : (CursorAuth.looksLikeEmail(session.email)
                ? session.email.trimmingCharacters(in: .whitespaces)
                : (CursorAuth.looksLikeEmail(account.email) ? account.email.trimmingCharacters(in: .whitespaces) : ""))
        var authId = session.authId.trimmingCharacters(in: .whitespaces)
        if authId.isEmpty { authId = Token.jwtSubject(jwt) }
        let name = [displayName ?? "", account.label, email, "Gork Build"]
            .map { $0.trimmingCharacters(in: .whitespaces) }
            .first { !$0.isEmpty } ?? "Gork Build"
        let plan = CursorAuth.stripePlan(membershipType ?? account.membershipType)
        var snapshot: [String: String] = [
            "cursorAuth/accessToken": jwt,
            "cursorAuth/refreshToken": session.refreshToken.isEmpty ? jwt : session.refreshToken,
            "cursorAuth/cachedSignUpType": "Auth_0",
            "cursorAuth/hasInvalidatedMembershipForUnifiedSemanticsV2": "true",
            "cursorAuth/onboardingDate": "2025-10-20T00:54:35.932Z",
            "cursorAuth/storedServerBackendUrl": "https://api2.cursor.sh",
            "cursorAuth/stripeMembershipAuthId": authId,
            "cursorAuth/stripeMembershipType": plan.membership,
            "cursorAuth/stripeSubscriptionStatus": "",
            "cursorAuth/userId": "auth0|\(authId)",
        ]
        if !email.isEmpty { snapshot["cursorAuth/cachedEmail"] = email }
        if !authId.isEmpty {
            if let data = try? JSONSerialization.data(
                withJSONObject: ["authId": authId, "displayName": name],
                options: [.sortedKeys]
            ), let json = String(data: data, encoding: .utf8) {
                snapshot["cursorAuth/cachedScopedProfile"] = json
            }
        }
        return snapshot
    }
}