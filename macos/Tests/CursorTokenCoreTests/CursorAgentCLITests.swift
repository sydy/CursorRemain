import XCTest
@testable import CursorTokenCore

final class CursorAgentCLITests: XCTestCase {
    func testLoginLinkParsing() {
        let line = "Open a browser and navigate to this link: "
            + "https://cursor.com/loginDeepControl?challenge=abc_DEF-1&uuid=1111-2222&mode=login"
            + "&redirectTarget=cli&supportsSelectedTeamLogin=true"
        XCTAssertEqual(
            CursorAgentCLI.loginLink(in: line),
            "https://cursor.com/loginDeepControl?challenge=abc_DEF-1&uuid=1111-2222&mode=login"
                + "&redirectTarget=cli&supportsSelectedTeamLogin=true"
        )
    }

    func testLoginLinkStripsColorCodes() {
        let line = "\u{1B}[2mOpen a browser and navigate to this link: "
            + "https://cursor.com/loginDeepControl?challenge=x&uuid=y\u{1B}[22m"
        XCTAssertEqual(CursorAgentCLI.loginLink(in: line), "https://cursor.com/loginDeepControl?challenge=x&uuid=y")
    }

    func testLoginLinkRejectsOtherHosts() {
        XCTAssertNil(CursorAgentCLI.loginLink(in: "https://example.com/loginDeepControl?uuid=1"))
        XCTAssertNil(CursorAgentCLI.loginLink(in: "Starting login process..."))
    }

    func testMatchingCodeParsing() {
        XCTAssertEqual(CursorAgentCLI.matchingCode(in: "Matching code: 123 456\n"), "123 456")
        XCTAssertEqual(CursorAgentCLI.matchingCode(in: "Waiting for browser authentication..."), "")
    }

    func testEmailParsing() {
        XCTAssertEqual(CursorAgentCLI.email(in: "\u{1B}[32m✓\u{1B}[39m Logged in as i@harker.cn"), "i@harker.cn")
        XCTAssertEqual(CursorAgentCLI.email(in: "Login successful!"), "")
        XCTAssertEqual(CursorAgentCLI.email(in: "✓ Logged in as user id 127913661"), "")
    }

    func testBinaryDiscoveryHandlesMissingInstall() {
        // 只校验返回值形态：要么是绝对路径，要么为空，绝不抛错。
        let path = CursorAgentCLI.binaryPath()
        if let path {
            XCTAssertTrue(path.hasPrefix("/"))
            XCTAssertTrue(FileManager.default.isExecutableFile(atPath: path))
        }
    }

    func testKeychainTokenShape() {
        let token = CursorAgentCLI.keychainToken()
        if token.isEmpty { return }
        XCTAssertTrue(CursorAuth.canWrite(token), "钥匙串里的会话必须能直接写回客户端")
        XCTAssertEqual(Token.jwtType(Token.extractJWT(token)), "session")
    }
}
