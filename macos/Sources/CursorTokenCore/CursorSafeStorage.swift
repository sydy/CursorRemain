import Foundation
#if canImport(CommonCrypto)
import CommonCrypto
#endif

/// 解密 Cursor（Electron）用 Chromium safeStorage 加密后的 token。
///
/// Cursor 3.x 会把 `cursorAuth/accessToken` 存成 `cursor-safe-storage:v1:<base64>`：
/// 密钥来自钥匙串项 “Cursor Safe Storage”（service 与 account 同名），
/// 派生方式与 Chromium 的 v10 方案一致 —— PBKDF2-HMAC-SHA1(password, "saltysalt", 1003 轮) 取 16 字节，
/// 再用 AES-128-CBC（IV 为 16 个 0x20 空格）解密，密文前 3 字节是版本串 `v10`。
///
/// 钥匙串读取会触发系统「允许访问」弹窗，所以拿到密码后缓存在配置目录（用 TokenProtector 加密），
/// 避免每次导入都弹窗。
public enum CursorSafeStorage {
    public static let valuePrefix = "cursor-safe-storage:v1:"
    public static let keychainService = "Cursor Safe Storage"

    static let cacheFileName = "cursor-safe-key"
    static let salt = "saltysalt"
    static let rounds: UInt32 = 1003
    static let keyLength = 16
    static let ivByte: UInt8 = 0x20

    /// 值是否为 Cursor 加密后的形态。
    public static func isEncrypted(_ value: String) -> Bool {
        value.trimmingCharacters(in: .whitespacesAndNewlines).hasPrefix(valuePrefix)
    }

    /// 加密值解密成明文；本来就没加密时原样返回；解不开返回 nil（不能把密文当 token 用）。
    public static func plaintext(_ value: String) -> String? {
        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        guard isEncrypted(trimmed) else { return trimmed }
        return decrypt(trimmed)
    }

    public static func decrypt(_ value: String) -> String? {
        guard let password = storagePassword(), !password.isEmpty else { return nil }
        return decrypt(value, password: password)
    }

    /// 用指定密码解密（钥匙串密码由调用方给），便于单测与离线排查。
    static func decrypt(_ value: String, password: String) -> String? {
        decryptDetailed(value, password: password).text
    }

    /// 解密并给出失败原因，出问题时报给用户/日志，不用靠猜。
    static func decryptDetailed(_ value: String, password: String) -> (text: String?, reason: String) {
        #if canImport(CommonCrypto)
        guard !password.isEmpty else { return (nil, "缺少钥匙串密码") }
        guard let cipher = cipherBytes(value) else { return (nil, "密文格式不认识") }
        guard let key = deriveKey(password) else { return (nil, "派生密钥失败") }
        guard let plain = aesCBCDecrypt(cipher, key: key) else { return (nil, "AES 解密失败") }
        guard let text = String(data: plain, encoding: .utf8) else { return (nil, "解密结果不是文本") }
        return (text, "")
        #else
        return (nil, "当前环境没有 CommonCrypto")
        #endif
    }

    /// 钥匙串原始密码是否已经取到（已缓存或可读取）。
    public static func hasStoragePassword() -> Bool {
        storagePassword(allowPrompt: false) != nil
    }

    // MARK: - 密文形态

    static func cipherBytes(_ value: String) -> Data? {
        var text = value.trimmingCharacters(in: .whitespacesAndNewlines)
        if text.hasPrefix(valuePrefix) {
            text = String(text.dropFirst(valuePrefix.count))
        }
        guard let blob = Data(base64Encoded: text, options: [.ignoreUnknownCharacters]), blob.count > 3 else {
            return nil
        }
        let version = String(decoding: blob.prefix(3), as: UTF8.self)
        // macOS/Electron 只会写 v10；v11 是 Windows/Linux 的 app-bound 方案，这里一并尝试同一把密钥。
        guard version.hasPrefix("v1") else { return nil }
        return blob.dropFirst(3)
    }

    static func deriveKey(_ password: String) -> Data? {
        #if canImport(CommonCrypto)
        let passwordBytes = Array(password.utf8)
        let saltBytes = Array(salt.utf8)
        var derived = [UInt8](repeating: 0, count: keyLength)
        let status = passwordBytes.withUnsafeBufferPointer { pwd in
            pwd.baseAddress!.withMemoryRebound(to: Int8.self, capacity: pwd.count) { pwdPtr in
                saltBytes.withUnsafeBufferPointer { saltPtr in
                    CCKeyDerivationPBKDF(
                        CCPBKDFAlgorithm(kCCPBKDF2),
                        pwdPtr, pwd.count,
                        saltPtr.baseAddress, saltPtr.count,
                        CCPseudoRandomAlgorithm(kCCPRFHmacAlgSHA1),
                        rounds,
                        &derived, derived.count
                    )
                }
            }
        }
        guard status == kCCSuccess else { return nil }
        return Data(derived)
        #else
        return nil
        #endif
    }

    static func aesCBCDecrypt(_ cipher: Data, key: Data) -> Data? {
        #if canImport(CommonCrypto)
        guard key.count == keyLength, !cipher.isEmpty, cipher.count % kCCBlockSizeAES128 == 0 else { return nil }
        let iv = Data(repeating: ivByte, count: kCCBlockSizeAES128)
        var out = [UInt8](repeating: 0, count: cipher.count + kCCBlockSizeAES128)
        var moved = 0
        let status = cipher.withUnsafeBytes { cipherPtr in
            key.withUnsafeBytes { keyPtr in
                iv.withUnsafeBytes { ivPtr in
                    CCCrypt(
                        CCOperation(kCCDecrypt),
                        CCAlgorithm(kCCAlgorithmAES),
                        CCOptions(kCCOptionPKCS7Padding),
                        keyPtr.baseAddress, key.count,
                        ivPtr.baseAddress,
                        cipherPtr.baseAddress, cipher.count,
                        &out, out.count,
                        &moved
                    )
                }
            }
        }
        guard status == kCCSuccess, moved > 0 else { return nil }
        return Data(out.prefix(moved))
        #else
        return nil
        #endif
    }

    // MARK: - 钥匙串密码（带缓存）

    static var cacheURL: URL {
        AppPaths.configDirectory().appendingPathComponent(cacheFileName)
    }

    /// `allowPrompt == false` 时只查缓存，不碰钥匙串，避免刷新过程中弹授权框。
    static func storagePassword(allowPrompt: Bool = true) -> String? {
        if let cached = cachedPassword() { return cached }
        guard allowPrompt else { return nil }
        guard let fresh = readKeychainPassword() else { return nil }
        savePassword(fresh)
        return fresh
    }

    static func cachedPassword() -> String? {
        guard let stored = try? String(contentsOf: cacheURL, encoding: .utf8) else { return nil }
        let trimmed = stored.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        let unpacked = TokenProtector.tryUnprotect(trimmed)
        guard unpacked.ok else { return nil }
        return unpacked.value.isEmpty ? nil : unpacked.value
    }

    static func savePassword(_ password: String) {
        guard let sealed = try? TokenProtector.protect(password) else { return }
        let url = cacheURL
        try? sealed.data(using: .utf8)?.write(to: url, options: [.atomic])
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    }

    /// 读钥匙串里的 “Cursor Safe Storage”。第一次会弹系统授权框，超时就当失败。
    static func readKeychainPassword(timeout: TimeInterval = 20) -> String? {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/security")
        process.arguments = ["find-generic-password", "-s", keychainService, "-w"]
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = Pipe()
        do {
            try process.run()
        } catch {
            return nil
        }
        let deadline = Date().addingTimeInterval(timeout)
        while process.isRunning && Date() < deadline {
            Thread.sleep(forTimeInterval: 0.1)
        }
        if process.isRunning {
            process.terminate()
            return nil
        }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        guard process.terminationStatus == 0 else { return nil }
        let value = String(data: data, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return value.isEmpty ? nil : value
    }
}
