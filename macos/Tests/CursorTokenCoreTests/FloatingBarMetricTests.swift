import Foundation
import XCTest
@testable import CursorTokenCore

final class FloatingBarMetricTests: XCTestCase {
    override func setUp() {
        super.setUp()
        CloudUsageCache.shared.reset()
    }

    override func tearDown() {
        CloudUsageCache.shared.reset()
        super.tearDown()
    }

    func testMetricAndTargetNormalization() {
        XCTAssertEqual(AppConfig.normalizeFloatingBarMetric("count"), "count")
        XCTAssertEqual(AppConfig.normalizeFloatingBarMetric(" COUNT "), "count")
        XCTAssertEqual(AppConfig.normalizeFloatingBarMetric("quota"), "quota")
        XCTAssertEqual(AppConfig.normalizeFloatingBarMetric("unknown"), "quota")
        XCTAssertEqual(AppConfig.normalizeFloatingBarDailyTarget(0), 20)
        XCTAssertEqual(AppConfig.normalizeFloatingBarDailyTarget(-5), 20)
        XCTAssertEqual(AppConfig.normalizeFloatingBarDailyTarget(1), 1)
        XCTAssertEqual(AppConfig.normalizeFloatingBarDailyTarget(999), 999)
        XCTAssertEqual(AppConfig.normalizeFloatingBarDailyTarget(5000), 999)
    }

    func testConfigRoundTripKeepsFloatingMetricFields() throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("cr-floating-metric-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }

        var cfg = AppConfig.default
        cfg.floatingBarMetric = "count"
        cfg.floatingBarCursorDailyTarget = 35
        cfg.floatingBarDoubaoDailyTarget = 80
        XCTAssertTrue(ConfigStore.save(cfg, to: directory))
        let loaded = ConfigStore.load(from: directory)
        XCTAssertEqual(loaded.floatingBarMetric, "count")
        XCTAssertEqual(loaded.floatingBarCursorDailyTarget, 35)
        XCTAssertEqual(loaded.floatingBarDoubaoDailyTarget, 80)
    }

    func testTodayCountsDeduplicateExcludeYesterdayAndKeepLocalOnLiteAdopt() {
        let cache = CloudUsageCache.shared
        let account = "test-account-\(UUID().uuidString)"
        let cal = Calendar.current
        let dayStart = cal.startOfDay(for: Date())
        let todayMs = Int64(dayStart.addingTimeInterval(3600).timeIntervalSince1970 * 1000)
        let yesterdayMs = Int64(dayStart.addingTimeInterval(-3600).timeIntervalSince1970 * 1000)

        let events = [
            UsageEvent(id: "e1", timestampMs: todayMs),
            UsageEvent(id: "e1", timestampMs: todayMs),
            UsageEvent(id: "e2", timestampMs: todayMs),
            UsageEvent(id: "old", timestampMs: yesterdayMs),
        ]
        cache.recordEvents(accountId: account, teamScope: false, events: events, userId: nil, minTimestampMs: 0)
        XCTAssertEqual(cache.todayCursorCount(accountId: account), 2)

        // team scope 不计入个人今日次数。
        cache.recordEvents(
            accountId: account,
            teamScope: true,
            events: [UsageEvent(id: "team1", timestampMs: todayMs)],
            userId: nil,
            minTimestampMs: 0
        )
        XCTAssertEqual(cache.todayCursorCount(accountId: account), 2)

        let records = [
            DoubaoUsageRecord(id: "d1", timestampMs: todayMs),
            DoubaoUsageRecord(id: "d1", timestampMs: todayMs),
            DoubaoUsageRecord(id: "d2", timestampMs: todayMs),
            DoubaoUsageRecord(id: "old", timestampMs: yesterdayMs),
        ]
        _ = cache.recordDoubao(accountId: account, label: "test", records: records)
        XCTAssertEqual(cache.todayDoubaoCount(accountId: account), 2)

        // 远端总数更大时取远端；lite 快照没有明细，调用 adopt 后已有本地计数不能被清空。
        cache.setRemoteTodayCounts(cursorAccountId: account, cursorCount: 7, doubaoAccountId: account, doubaoCount: 9)
        XCTAssertEqual(cache.todayCursorCount(accountId: account), 7)
        XCTAssertEqual(cache.todayDoubaoCount(accountId: account), 9)

        let lite = SyncSnapshot(usage: [SyncUsage(accountId: account, history: [], events: [])])
        cache.adopt(lite)
        XCTAssertEqual(cache.todayCursorCount(accountId: account), 7)
        XCTAssertEqual(cache.todayDoubaoCount(accountId: account), 9)
    }
}