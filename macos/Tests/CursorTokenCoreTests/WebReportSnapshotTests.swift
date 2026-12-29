import Foundation
import XCTest
@testable import CursorTokenCore

final class WebReportSnapshotTests: XCTestCase {
    private func makeDir() throws -> URL {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("cremain-webreport-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir
    }

    func testBuildOnlyCursorAccountsAndMatchesWebShape() throws {
        let dir = try makeDir()
        defer { try? FileManager.default.removeItem(at: dir) }

        var cfg = AppConfig.default
        var pro = Account(id: "user_01ABC", label: "年付主账号", membershipType: "Pro", accountKind: AccountValidity.longTerm)
        pro.actualCny = 23
        pro.channel = "first_party"
        pro.billingCycleStart = "2026-12-08T00:00:00Z"
        pro.billingCycleEnd = "2027-01-08T00:00:00Z"
        pro.lastRemaining = 41.5
        var free = Account(id: "user_01XYZ", label: "X账号", membershipType: "Free")
        free.lastRemaining = nil
        var doubao = Account(id: "doubao_7761", label: "豆包账号", provider: AccountProvider.doubao)

        cfg.accounts = [pro, free, doubao]
        cfg.activeAccountId = "user_01ABC"
        cfg.monthlyPlanUsd = 16
        cfg.usdCnyRate = 7
        cfg.actualCny = 99
        cfg.sessionToken = "secret-session"

        let e1 = UsageEvent(
            id: "ev1",
            timestampMs: 1_796_000_000_000,
            model: "claude-4.5-sonnet",
            kind: UsageEvents.kindIncluded,
            userEmail: "i@example.com",
            tokens: 1200,
            inputTokens: 1000,
            outputTokens: 200,
            chargedCents: 12.5,
            totalCents: nil,
            isHeadless: false,
            isChargeable: true
        )
        let e2 = UsageEvent(
            id: "ev2",
            timestampMs: 1_796_000_100_000,
            model: "gpt-5",
            kind: UsageEvents.kindFree,
            tokens: 300,
            chargedCents: nil,
            totalCents: 0,
            isHeadless: true
        )
        UsageEvents.save([e1, e2], accountId: "user_01ABC", teamScope: false, directory: dir)
        UsageEvents.save([e2], accountId: "user_01ABC", teamScope: true, directory: dir)
        UsageEvents.save([e1], accountId: "doubao_7761", teamScope: false, directory: dir)

        let fixedDate = Date(timeIntervalSince1970: 1_796_000_000.123)
        let snap = WebReportSnapshot.build(config: cfg, directory: dir, date: fixedDate)

        XCTAssertEqual(snap["revision"] as? Int, 0)
        XCTAssertEqual(snap["desktop"] as? Bool, true)
        XCTAssertEqual(snap["storage"] as? String, "local")
        XCTAssertEqual(snap["email"] as? String, "本地数据")
        XCTAssertEqual(snap["active_account_id"] as? String, "user_01ABC")
        XCTAssertEqual(snap["updated_at"] as? String, "2026-11-30T00:53:20.123Z")
        XCTAssertEqual(snap["fetched_at"] as? String, "2026-11-30T00:53:20.123Z")

        let accounts = try XCTUnwrap(snap["accounts"] as? [[String: Any]])
        XCTAssertEqual(accounts.map { $0["id"] as? String }, ["user_01ABC", "user_01XYZ"])
        XCTAssertEqual(accounts[0]["label"] as? String, "年付主账号")
        XCTAssertEqual(accounts[0]["actual_cny"] as? Double, 23)
        XCTAssertEqual(accounts[0]["membership_type"] as? String, "Pro")
        XCTAssertEqual(accounts[0]["billing_cycle_start"] as? String, "2026-12-08T00:00:00Z")
        XCTAssertEqual(accounts[0]["last_remaining"] as? Double, 41.5)
        XCTAssertTrue(accounts[1]["last_remaining"] is NSNull)
        XCTAssertEqual(accounts[1]["label"] as? String, "X账号")
        XCTAssertFalse((accounts.description).contains("secret-session"))
        XCTAssertFalse((accounts.description).contains("doubao"))

        let settings = try XCTUnwrap(snap["settings"] as? [String: Any])
        XCTAssertEqual(settings["monthly_plan_usd"] as? Double, 16)
        XCTAssertEqual(settings["usd_cny_rate"] as? Double, 7)
        XCTAssertEqual(settings["actual_cny"] as? Double, 99)

        let usage = try XCTUnwrap(snap["usage"] as? [[String: Any]])
        XCTAssertEqual(usage.count, 2)
        XCTAssertEqual(usage[0]["account_id"] as? String, "user_01ABC")
        let events = try XCTUnwrap(usage[0]["events"] as? [[String: Any]])
        XCTAssertEqual(events.count, 2)
        // UsageEvents.load 按时间倒序返回
        XCTAssertEqual(events[0]["id"] as? String, "ev2")
        XCTAssertTrue(events[0]["charged_cents"] is NSNull)
        XCTAssertEqual(events[0]["is_headless"] as? Bool, true)
        XCTAssertEqual(events[1]["id"] as? String, "ev1")
        XCTAssertEqual(events[1]["timestamp_ms"] as? Int64, 1_796_000_000_000)
        XCTAssertEqual(events[1]["tokens"] as? Int, 1200)
        XCTAssertEqual(events[1]["charged_cents"] as? Double, 12.5)
        XCTAssertTrue(events[1]["total_cents"] is NSNull)
        XCTAssertEqual(events[1]["user_email"] as? String, "i@example.com")

        let team = try XCTUnwrap(usage[0]["team_events"] as? [[String: Any]])
        XCTAssertEqual(team.map { $0["id"] as? String }, ["ev2"])
        let emptyEvents = try XCTUnwrap(usage[1]["events"] as? [[String: Any]])
        XCTAssertTrue(emptyEvents.isEmpty)

        // 必须能直接交给 JSONSerialization（WKWebView 的 callAsyncJavaScript 用）
        let data = try JSONSerialization.data(withJSONObject: snap)
        XCTAssertGreaterThan(data.count, 100)
        let text = try XCTUnwrap(String(data: data, encoding: .utf8))
        XCTAssertFalse(text.contains("secret-session"))
        // 快照顶层会带 doubao_usage / doubao_accounts；Cursor 账号、设置与用量分区中不能混入豆包账号
        let cursorSections: [String: Any] = [
            "accounts": snap["accounts"] as Any,
            "settings": snap["settings"] as Any,
            "usage": snap["usage"] as Any,
        ]
        let cursorData = try JSONSerialization.data(withJSONObject: cursorSections)
        let cursorText = try XCTUnwrap(String(data: cursorData, encoding: .utf8))
        XCTAssertFalse(cursorText.contains("secret-session"))
        XCTAssertFalse(cursorText.contains("doubao"))
    }

    func testActiveAccountFallsBackToFirstCursorAccount() throws {
        let dir = try makeDir()
        defer { try? FileManager.default.removeItem(at: dir) }

        var cfg = AppConfig.default
        cfg.accounts = [
            Account(id: "doubao_1", label: "豆包", provider: AccountProvider.doubao),
            Account(id: "user_A", label: "A"),
            Account(id: "user_B", label: "B"),
        ]
        cfg.activeAccountId = "doubao_1"
        let snap = WebReportSnapshot.build(config: cfg, directory: dir, date: Date(timeIntervalSince1970: 0))
        XCTAssertEqual(snap["active_account_id"] as? String, "user_A")

        cfg.activeAccountId = "user_B"
        let snap2 = WebReportSnapshot.build(config: cfg, directory: dir, date: Date(timeIntervalSince1970: 0))
        XCTAssertEqual(snap2["active_account_id"] as? String, "user_B")

        cfg.accounts = []
        let empty = WebReportSnapshot.build(config: cfg, directory: dir, date: Date(timeIntervalSince1970: 0))
        XCTAssertEqual(empty["active_account_id"] as? String, "")
        XCTAssertEqual((empty["usage"] as? [[String: Any]])?.count, 0)
    }
}
