import Foundation
import XCTest
@testable import CursorTokenCore

final class DoubaoCheckinPolicyTests: XCTestCase {
    private func date(_ year: Int, _ month: Int, _ day: Int, _ hour: Int, _ minute: Int, _ second: Int = 0) -> Date {
        var comps = DateComponents()
        comps.year = year; comps.month = month; comps.day = day
        comps.hour = hour; comps.minute = minute; comps.second = second
        return Calendar.current.date(from: comps)!
    }

    private func iso(_ date: Date) -> String {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return formatter.string(from: date)
    }

    private func failedConfig(attempts: Int, at: Date) -> AppConfig {
        var cfg = AppConfig.default
        cfg.doubaoCheckinEnabled = true
        cfg.doubaoCheckinTime = "09:00"
        cfg.doubaoCheckinLastAttemptDate = DoubaoCheckinPolicy.dayString(at)
        cfg.doubaoCheckinAttempts = attempts
        cfg.doubaoCheckinLastResult = "failed"
        cfg.doubaoCheckinLastMessage = "失败原因"
        cfg.doubaoCheckinLastAt = iso(at)
        return cfg
    }

    func testTimeNormalization() {
        XCTAssertEqual(AppConfig.normalizeDoubaoCheckinTime("09:00"), "09:00")
        XCTAssertEqual(AppConfig.normalizeDoubaoCheckinTime("9:05"), "09:05")
        XCTAssertEqual(AppConfig.normalizeDoubaoCheckinTime(" 23:59 "), "23:59")
        XCTAssertEqual(AppConfig.normalizeDoubaoCheckinTime("0:0"), "00:00")
        XCTAssertEqual(AppConfig.normalizeDoubaoCheckinTime("9：30"), "09:30")
        XCTAssertEqual(AppConfig.normalizeDoubaoCheckinTime("24:00"), "09:00")
        XCTAssertEqual(AppConfig.normalizeDoubaoCheckinTime("12:60"), "09:00")
        XCTAssertEqual(AppConfig.normalizeDoubaoCheckinTime("abc"), "09:00")
        XCTAssertEqual(AppConfig.normalizeDoubaoCheckinTime(""), "09:00")
    }

    func testDefaultConfig() {
        let cfg = AppConfig.default
        XCTAssertFalse(cfg.doubaoCheckinEnabled)
        XCTAssertEqual(cfg.doubaoCheckinTime, "09:00")
        XCTAssertEqual(cfg.doubaoCheckinLastAttemptDate, "")
        XCTAssertEqual(cfg.doubaoCheckinAttempts, 0)
        XCTAssertEqual(cfg.doubaoCheckinLastResult, "")
        XCTAssertEqual(cfg.doubaoCheckinLastMessage, "")
        XCTAssertEqual(cfg.doubaoCheckinLastAt, "")
    }

    func testDisabledIsNeverDue() {
        var cfg = AppConfig.default
        cfg.doubaoCheckinEnabled = false
        XCTAssertFalse(DoubaoCheckinPolicy.isDue(cfg, now: date(2026, 12, 30, 23, 59)))
    }

    func testNotDueBeforeScheduledTime() {
        var cfg = AppConfig.default
        cfg.doubaoCheckinEnabled = true
        cfg.doubaoCheckinTime = "09:00"
        XCTAssertFalse(DoubaoCheckinPolicy.isDue(cfg, now: date(2026, 12, 30, 8, 59, 59)))
    }

    func testDueAtScheduledTime() {
        var cfg = AppConfig.default
        cfg.doubaoCheckinEnabled = true
        cfg.doubaoCheckinTime = "09:00"
        XCTAssertTrue(DoubaoCheckinPolicy.isDue(cfg, now: date(2026, 12, 30, 9, 0, 0)))
    }

    func testCatchUpAfterScheduledTime() {
        var cfg = AppConfig.default
        cfg.doubaoCheckinEnabled = true
        cfg.doubaoCheckinTime = "09:00"
        XCTAssertTrue(DoubaoCheckinPolicy.isDue(cfg, now: date(2026, 12, 30, 22, 30)))
    }

    func testSuccessTodayBlocksFurtherRuns() {
        var cfg = AppConfig.default
        cfg.doubaoCheckinEnabled = true
        cfg.doubaoCheckinLastAttemptDate = "2026-12-30"
        cfg.doubaoCheckinAttempts = 1
        cfg.doubaoCheckinLastResult = "success"
        cfg.doubaoCheckinLastAt = iso(date(2026, 12, 30, 9, 0))
        XCTAssertFalse(DoubaoCheckinPolicy.isDue(cfg, now: date(2026, 12, 30, 23, 59)))
    }

    func testAlreadyTodayBlocksFurtherRuns() {
        var cfg = AppConfig.default
        cfg.doubaoCheckinEnabled = true
        cfg.doubaoCheckinLastAttemptDate = "2026-12-30"
        cfg.doubaoCheckinAttempts = 1
        cfg.doubaoCheckinLastResult = "already"
        cfg.doubaoCheckinLastAt = iso(date(2026, 12, 30, 9, 0))
        XCTAssertFalse(DoubaoCheckinPolicy.isDue(cfg, now: date(2026, 12, 30, 23, 59)))
    }

    func testFailedFirstAttemptWaitsFifteenMinutes() {
        let at = date(2026, 12, 30, 9, 0)
        let cfg = failedConfig(attempts: 1, at: at)
        XCTAssertFalse(DoubaoCheckinPolicy.isDue(cfg, now: at.addingTimeInterval(14 * 60 + 59)))
        XCTAssertTrue(DoubaoCheckinPolicy.isDue(cfg, now: at.addingTimeInterval(15 * 60)))
    }

    func testFailedSecondAttemptWaitsThirtyMinutes() {
        let at = date(2026, 12, 30, 9, 15)
        let cfg = failedConfig(attempts: 2, at: at)
        XCTAssertFalse(DoubaoCheckinPolicy.isDue(cfg, now: at.addingTimeInterval(29 * 60)))
        XCTAssertTrue(DoubaoCheckinPolicy.isDue(cfg, now: at.addingTimeInterval(30 * 60)))
    }

    func testFailedThirdAttemptStopsForToday() {
        let at = date(2026, 12, 30, 9, 45)
        let cfg = failedConfig(attempts: 3, at: at)
        XCTAssertFalse(DoubaoCheckinPolicy.isDue(cfg, now: at.addingTimeInterval(3600)))
        XCTAssertFalse(DoubaoCheckinPolicy.isDue(cfg, now: date(2026, 12, 30, 23, 59)))
        XCTAssertTrue(DoubaoCheckinPolicy.isDue(cfg, now: date(2026, 12, 31, 9, 0)))
    }

    func testFailedWithBrokenTimestampRetriesImmediately() {
        var cfg = failedConfig(attempts: 1, at: date(2026, 12, 30, 9, 0))
        cfg.doubaoCheckinLastAt = "not-a-date"
        XCTAssertTrue(DoubaoCheckinPolicy.isDue(cfg, now: date(2026, 12, 30, 9, 0, 5)))
    }

    func testNextDayAfterSuccessIsDueAgain() {
        var cfg = AppConfig.default
        cfg.doubaoCheckinEnabled = true
        cfg.doubaoCheckinLastAttemptDate = "2026-12-29"
        cfg.doubaoCheckinAttempts = 1
        cfg.doubaoCheckinLastResult = "success"
        cfg.doubaoCheckinLastAt = iso(date(2026, 12, 29, 9, 0))
        XCTAssertFalse(DoubaoCheckinPolicy.isDue(cfg, now: date(2026, 12, 30, 8, 59)))
        XCTAssertTrue(DoubaoCheckinPolicy.isDue(cfg, now: date(2026, 12, 30, 9, 0)))
    }

    func testConfigRoundTripKeepsCheckinFields() throws {
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("cr-doubao-checkin-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }

        var cfg = AppConfig.default
        cfg.doubaoCheckinEnabled = true
        cfg.doubaoCheckinTime = "7:5"
        cfg.doubaoCheckinLastAttemptDate = "2026-12-30"
        cfg.doubaoCheckinAttempts = 2
        cfg.doubaoCheckinLastResult = "failed"
        cfg.doubaoCheckinLastMessage = "未找到签到卡片"
        cfg.doubaoCheckinLastAt = "2026-12-30T09:15:00+08:00"
        XCTAssertTrue(ConfigStore.save(cfg, to: directory))

        let loaded = ConfigStore.load(from: directory)
        XCTAssertTrue(loaded.doubaoCheckinEnabled)
        XCTAssertEqual(loaded.doubaoCheckinTime, "07:05")
        XCTAssertEqual(loaded.doubaoCheckinLastAttemptDate, "2026-12-30")
        XCTAssertEqual(loaded.doubaoCheckinAttempts, 2)
        XCTAssertEqual(loaded.doubaoCheckinLastResult, "failed")
        XCTAssertEqual(loaded.doubaoCheckinLastMessage, "未找到签到卡片")
        XCTAssertEqual(loaded.doubaoCheckinLastAt, "2026-12-30T09:15:00+08:00")
    }

    func testDecodeUsesSnakeCaseKeysAndFallbacks() throws {
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("cr-doubao-checkin-raw-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }

        let raw: [String: Any] = [
            "doubao_checkin_enabled": true,
            "doubao_checkin_time": "25:99",
            "doubao_checkin_attempts": -3,
            "doubao_checkin_last_result": " success ",
        ]
        let data = try JSONSerialization.data(withJSONObject: raw, options: [.prettyPrinted])
        try data.write(to: directory.appendingPathComponent("config.json"))
        let loaded = ConfigStore.load(from: directory)
        XCTAssertTrue(loaded.doubaoCheckinEnabled)
        XCTAssertEqual(loaded.doubaoCheckinTime, "09:00")
        XCTAssertEqual(loaded.doubaoCheckinAttempts, 0)
        XCTAssertEqual(loaded.doubaoCheckinLastResult, "success")
    }

    func testFormatStatusTexts() {
        var cfg = AppConfig.default
        XCTAssertEqual(DoubaoCheckinPolicy.formatStatus(cfg), "尚未签到")

        cfg.doubaoCheckinLastResult = "success"
        cfg.doubaoCheckinLastAt = iso(date(2026, 12, 30, 9, 5))
        XCTAssertTrue(DoubaoCheckinPolicy.formatStatus(cfg).hasSuffix(" 签到成功"))

        cfg.doubaoCheckinLastResult = "already"
        XCTAssertTrue(DoubaoCheckinPolicy.formatStatus(cfg).hasSuffix(" 今日已签到"))

        cfg.doubaoCheckinLastResult = "failed"
        cfg.doubaoCheckinLastMessage = "未找到「每日签到」卡片，活动可能已下线或页面未加载完成"
        let status = DoubaoCheckinPolicy.formatStatus(cfg)
        XCTAssertTrue(status.contains(" 签到失败：未找到「每日签到」卡片"))
    }
}