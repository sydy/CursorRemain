import Foundation
import XCTest
import SQLite3
@testable import CursorTokenCore

enum Fixtures {
    static func data(_ name: String) throws -> Data {
        var dir = URL(fileURLWithPath: #filePath)
        var candidates: [URL] = []
        for _ in 0..<12 {
            dir.deleteLastPathComponent()
            candidates.append(dir.appendingPathComponent("fixtures").appendingPathComponent(name))
        }
        let cwd = URL(fileURLWithPath: FileManager.default.currentDirectoryPath, isDirectory: true)
        candidates.append(cwd.appendingPathComponent("fixtures").appendingPathComponent(name))
        candidates.append(cwd.appendingPathComponent("../fixtures").appendingPathComponent(name))
        for candidate in candidates where FileManager.default.fileExists(atPath: candidate.path) {
            return try Data(contentsOf: candidate)
        }
        throw NSError(domain: "Fixtures", code: 1, userInfo: [NSLocalizedDescriptionKey: "missing \(name)"])
    }

    static func json(_ name: String) throws -> Any {
        try JSONSerialization.jsonObject(with: data(name))
    }
}

private func json(_ name: String) throws -> Any {
    try Fixtures.json(name)
}

final class UsageParserFixtureTests: XCTestCase {
    func testUsageSummaryCases() throws {
        let root = try XCTUnwrap(try json("usage_summary_cases.json") as? [[String: Any]])
        for cse in root {
            let name = cse["name"] as? String ?? "?"
            let payloadData = try JSONSerialization.data(withJSONObject: cse["payload"] as Any)
            let payload = try JSONValue.parse(payloadData)
            let snap = UsageParser.parseUsageSummary(payload)
            let expected = cse["expected"] as! [String: Any]
            XCTAssertEqual(snap.usedPercent, try XCTUnwrap(num(expected["used_percent"])), accuracy: 0.0001, name)
            XCTAssertEqual(snap.remainingPercent, try XCTUnwrap(num(expected["remaining_percent"])), accuracy: 0.0001, name)
            XCTAssertEqual(opt(snap.autoPercentUsed), opt(num(expected["auto_percent_used"])), name)
            XCTAssertEqual(opt(snap.apiPercentUsed), opt(num(expected["api_percent_used"])), name)
            XCTAssertEqual(opt(snap.totalPercentUsed), opt(num(expected["total_percent_used"])), name)
            XCTAssertEqual(snap.membershipType, str(expected["membership_type"]), name)
            XCTAssertEqual(snap.billingMode, str(expected["billing_mode"]), name)
            XCTAssertEqual(opt(snap.usedCents), opt(num(expected["used_cents"])), name)
            XCTAssertEqual(opt(snap.limitCents), opt(num(expected["limit_cents"])), name)
            XCTAssertEqual(opt(snap.pooledUsedCents), opt(num(expected["pooled_used_cents"])), name)
            XCTAssertEqual(opt(snap.pooledLimitCents), opt(num(expected["pooled_limit_cents"])), name)
            XCTAssertEqual(opt(snap.onDemandUsedCents), opt(num(expected["on_demand_used_cents"])), name)
            XCTAssertEqual(opt(snap.onDemandLimitCents), opt(num(expected["on_demand_limit_cents"])), name)
            XCTAssertEqual(snap.limitType, str(expected["limit_type"]), name)
            XCTAssertEqual(snap.isUnlimited, bool(expected["is_unlimited"]), name)
            XCTAssertEqual(snap.isTeamAccount, bool(expected["is_team_account"]), name)
            XCTAssertEqual(snap.showsAmount, bool(expected["shows_amount"]), name)
            XCTAssertEqual(snap.dashboardURL, str(expected["dashboard_url"]), name)
            XCTAssertEqual(UsageParser.dashboardButtonLabel(snap), str(expected["dashboard_button_label"]), name)
            XCTAssertEqual(UsageParser.dashboardMenuLabel(snap), str(expected["dashboard_menu_label"]), name)
            XCTAssertEqual(UsageParser.dashboardLinkLabel(snap), str(expected["dashboard_link_label"]), name)
            XCTAssertEqual(snap.isXSubscription, (expected["is_x_subscription"] as? Bool) ?? false, name)
            if let reset = expected["usage_reset_at"] as? String {
                XCTAssertEqual(snap.usageResetAt, reset, name)
            }
            if let prepaid = num(expected["prepaid_remaining_cents"]) {
                XCTAssertEqual(snap.prepaidRemainingCents ?? -1, prepaid, accuracy: 0.001, name)
            }
        }
    }

    func testTokenCases() throws {
        let root = try XCTUnwrap(try json("token_cases.json") as? [String: Any])
        for row in root["account_ids"] as! [[String: Any]] {
            XCTAssertEqual(Token.accountId(from: str(row["token"])), str(row["id"]))
        }
        let variants = root["variants_jwt"] as! [String: Any]
        let got = Token.variants(str(variants["input"]))
        XCTAssertEqual(got, stringArray(variants["variants"]))
        for row in root["normalize"] as! [[String: Any]] {
            XCTAssertEqual(try Token.normalize(str(row["input"])), str(row["output"]))
        }
        for row in root["normalize_errors"] as! [[String: Any]] {
            XCTAssertThrowsError(try Token.normalize(str(row["input"]))) { err in
                let msg = (err as? CursorAPIError)?.message ?? ""
                XCTAssertTrue(msg.contains(str(row["message_contains"])), msg)
            }
        }
    }

    func testFormatCases() throws {
        let root = try XCTUnwrap(try json("format_cases.json") as? [String: Any])
        for row in root["membership"] as! [[String: Any]] {
            XCTAssertEqual(UsageParser.formatMembershipType(row["input"] as? String), str(row["output"]))
        }
        for row in root["usd"] as! [[String: Any]] {
            XCTAssertEqual(UsageParser.formatUSDCents(num(row["cents"])), str(row["output"]))
        }
        for row in root["spend_range"] as! [[String: Any]] {
            XCTAssertEqual(
                UsageParser.formatSpendRange(used: num(row["used"]), limit: num(row["limit"])),
                str(row["output"])
            )
        }
        for row in root["token_count"] as! [[String: Any]] {
            XCTAssertEqual(UsageParser.formatTokenCount(num(row["n"])), str(row["output"]))
        }
        for row in root["plan_caption"] as! [[String: Any]] {
            XCTAssertEqual(
                StatusText.formatPlanCaption(row["membership"] as? String, accountLabel: row["label"] as? String),
                str(row["output"])
            )
        }
        for row in root["status_pill"] as! [[String: Any]] {
            XCTAssertEqual(
                StatusText.statusPillText(num(row["remaining"]), error: bool(row["error"])),
                str(row["output"])
            )
        }
        let usageRoot = try XCTUnwrap(try json("usage_summary_cases.json") as? [[String: Any]])
        let enterprise = usageRoot.first { ($0["name"] as? String) == "enterprise_overall" }!
        let payload = try JSONValue.parse(JSONSerialization.data(withJSONObject: enterprise["payload"] as Any))
        let snap = UsageParser.parseUsageSummary(payload)
        let lines = Dictionary(uniqueKeysWithValues: StatusText.buildStatusLines(snap, errorMessage: nil, updatedAt: "12:00"))
        XCTAssertTrue(lines["剩余"]?.contains("$73.84 / $100") == true)
        XCTAssertEqual(lines["金额"], "$73.84 / $100")
        XCTAssertTrue(lines["团队额度"]?.contains("$") == true)
        XCTAssertEqual(lines["计划"], "Enterprise")
    }

    func testTrayTemplateStateAndPercentLabel() {
        let idle = StatusText.trayTemplateState(errorMessage: "未配置 Token，请打开设置粘贴", remainingPercent: nil)
        XCTAssertNil(idle.remaining)
        XCTAssertFalse(idle.error)
        let fail = StatusText.trayTemplateState(errorMessage: "HTTP 401", remainingPercent: 40)
        XCTAssertNil(fail.remaining)
        XCTAssertTrue(fail.error)
        let ok = StatusText.trayTemplateState(errorMessage: nil, remainingPercent: 87.4)
        XCTAssertEqual(ok.remaining ?? -1, 87.4, accuracy: 0.0001)
        XCTAssertFalse(ok.error)
        XCTAssertEqual(StatusText.trayPercentLabel(nil, error: false), "–")
        XCTAssertEqual(StatusText.trayPercentLabel(nil, error: true), "!")
        XCTAssertEqual(StatusText.trayPercentLabel(12.4, error: false), "12")
        XCTAssertEqual(StatusText.trayPercentLabel(99.5, error: false), "100")
        XCTAssertEqual(StatusText.trayPercentLabel(0, error: false), "0")
    }

    func testAggregatedUsage() throws {
        let root = try XCTUnwrap(try json("aggregated_usage_cases.json") as? [[String: Any]])
        for cse in root {
            let payload = try JSONValue.parse(JSONSerialization.data(withJSONObject: cse["payload"] as Any))
            let parsed = UsageParser.parseAggregatedUsage(
                payload,
                autoPercent: num(cse["auto_percent"]),
                apiPercent: num(cse["api_percent"])
            )
            XCTAssertEqual(parsed.total, int(cse["total"]) ?? -1)
            let models = cse["models"] as! [[String: Any]]
            XCTAssertEqual(parsed.models.count, models.count)
            for (got, exp) in zip(parsed.models, models) {
                XCTAssertEqual(got.name, str(exp["name"]))
                XCTAssertEqual(got.tokens, int(exp["tokens"]) ?? -1)
                XCTAssertEqual(got.tier, int(exp["tier"]) ?? -1)
                XCTAssertEqual(opt(got.usagePercent), opt(num(exp["usage_percent"])))
            }
        }
    }

    func testSandMergeKeepsQuotaFields() throws {
        // Grok Bot 合并会把快照经 Rust 往返一次：回传的 JSON 必须带上
        // auto/api/cents 等字段，否则会被清成 nil，悬浮窗只剩一条 Grok 进度条。
        let payload = try JSONValue.parse(JSONSerialization.data(withJSONObject: [
            "currentPeriodStart": "2026-08-17T07:57:50.647Z",
            "nextResetTimestampUtc": "2026-08-24T07:57:50.647Z",
            "usagePercent": 0,
            "hasAvailableUsage": true,
            "hasNonZeroIncludedLimit": true,
        ]))
        var snap = UsageSnapshot(usedPercent: 25.4, remainingPercent: 74.6, membershipType: "Pro")
        snap.autoPercentUsed = 28.0
        snap.apiPercentUsed = 0.0
        snap.totalPercentUsed = 25.4
        snap.billingMode = "percent"
        snap.usedCents = 2000
        snap.limitCents = 2000
        snap.remainingCents = 0
        snap.limitType = "user"
        UsageParser.applySandUsage(&snap, payload, now: AccountSync.parseIso("2026-08-19T00:00:00Z") ?? Date())
        XCTAssertEqual(snap.autoPercentUsed, 28.0)
        XCTAssertEqual(snap.apiPercentUsed, 0.0)
        XCTAssertEqual(snap.totalPercentUsed, 25.4)
        XCTAssertEqual(snap.usedCents, 2000)
        XCTAssertEqual(snap.limitCents, 2000)
        XCTAssertEqual(snap.limitType, "user")
        XCTAssertEqual(snap.grokBotPercentUsed, 0.0)
        XCTAssertEqual(snap.remainingPercent, 74.6)
    }

    func testSandUsageCases() throws {
        let root = try XCTUnwrap(try json("sand_usage_cases.json") as? [[String: Any]])
        for cse in root {
            let name = str(cse["name"])
            var now = Date()
            if let nowText = cse["now"] as? String {
                now = AccountSync.parseIso(nowText) ?? now
            }
            let payload = try JSONValue.parse(JSONSerialization.data(withJSONObject: cse["payload"] as Any))
            let got = UsageParser.parseSandUsageStatus(payload, now: now)
            let exp = cse["expected"] as! [String: Any]
            if bool(exp["shows_grok_bot"]) == false {
                XCTAssertNil(got, name)
                if let ring = num(exp["ring_percent_used"]) {
                    var snap = UsageSnapshot(usedPercent: 0, remainingPercent: 100, membershipType: "Premium", isXSubscription: true)
                    UsageParser.applySandUsage(&snap, payload, now: now)
                    XCTAssertEqual(snap.usedPercent, ring, accuracy: 0.001, name)
                    XCTAssertEqual(snap.remainingPercent, try XCTUnwrap(num(exp["ring_remaining_percent"])), accuracy: 0.001, name)
                    XCTAssertEqual(snap.usageResetAt, exp["usage_reset_at"] as? String, name)
                    XCTAssertNil(snap.grokBotPercentUsed, name)
                    XCTAssertTrue(snap.isXSubscription, name)
                }
                continue
            }
            let parsed = try XCTUnwrap(got, name)
            XCTAssertEqual(parsed.percentUsed, try XCTUnwrap(num(exp["percent_used"])), accuracy: 0.0001, name)
            XCTAssertEqual(parsed.remainingPercent, try XCTUnwrap(num(exp["remaining_percent"])), accuracy: 0.0001, name)
            XCTAssertEqual(parsed.periodStart, exp["period_start"] as? String, name)
            XCTAssertEqual(parsed.resetAt, exp["reset_at"] as? String, name)
            XCTAssertEqual(parsed.daysRemaining, int(exp["days_remaining"]), name)
        }
    }

    func testUsageEventsCases() throws {
        let previous = UsageEvents.displayTimeZone
        UsageEvents.displayTimeZone = TimeZone(secondsFromGMT: 8 * 3600)!
        defer { UsageEvents.displayTimeZone = previous }
        let root = try XCTUnwrap(try json("usage_events_cases.json") as? [String: Any])
        for row in root["kind"] as! [[String: Any]] {
            XCTAssertEqual(
                UsageEvents.classifyKind(str(row["kind"]), usageBasedCosts: str(row["usage_based_costs"]), isChargeable: bool(row["is_chargeable"])),
                str(row["output"])
            )
        }
        let labels = root["labels"] as! [String: Any]
        XCTAssertEqual(UsageEvents.kindLabel("included"), str(labels["included"]))
        XCTAssertEqual(UsageEvents.kindLabel("free"), str(labels["free"]))
        XCTAssertEqual(UsageEvents.kindLabel("on_demand"), str(labels["on_demand"]))
        let categoryLabels = root["category_labels"] as! [String: Any]
        XCTAssertEqual(UsageEvents.categoryLabel("first_party"), str(categoryLabels["first_party"]))
        XCTAssertEqual(UsageEvents.categoryLabel("api"), str(categoryLabels["api"]))
        XCTAssertEqual(UsageEvents.categoryLabel("grok_bot"), str(categoryLabels["grok_bot"]))
        for row in root["category"] as! [[String: Any]] {
            XCTAssertEqual(UsageEvents.classifyCategory(str(row["model"])), str(row["output"]))
        }
        for cse in root["parse"] as! [[String: Any]] {
            let payload = try JSONValue.parse(JSONSerialization.data(withJSONObject: cse["payload"] as Any))
            let parsed = UsageEvents.parsePage(payload)
            XCTAssertEqual(parsed.totalCount, int(cse["total_count"]) ?? -1)
            let expected = cse["events"] as! [[String: Any]]
            XCTAssertEqual(parsed.events.count, expected.count)
            for (got, exp) in zip(parsed.events, expected) {
                XCTAssertEqual(got.id, str(exp["id"]))
                XCTAssertEqual(got.timestampMs, number64(exp["timestamp_ms"]) ?? -1)
                XCTAssertEqual(got.model, str(exp["model"]))
                XCTAssertEqual(got.kind, str(exp["kind"]))
                XCTAssertEqual(got.userEmail, str(exp["user_email"]))
                XCTAssertEqual(got.owningUser, str(exp["owning_user"]))
                XCTAssertEqual(got.tokens, int(exp["tokens"]) ?? -1)
                XCTAssertEqual(opt(got.chargedCents), opt(num(exp["charged_cents"])))
                XCTAssertEqual(opt(got.totalCents), opt(num(exp["total_cents"])))
                XCTAssertEqual(got.isHeadless, bool(exp["is_headless"]))
            }
        }
        for cse in root["report"] as! [[String: Any]] {
            let events = (cse["events"] as! [[String: Any]]).compactMap(UsageEvents.fromDict)
            let filt = cse["filter"] as! [String: Any]
            let report = UsageEvents.buildReport(events, filter: UsageReportFilter(
                kind: str(filt["kind"]),
                category: str(filt["category"]),
                model: str(filt["model"]),
                headless: filt["headless"] is NSNull ? nil : (filt["headless"] as? Bool),
                owningUser: str(filt["owning_user"]),
                startDate: str(filt["start_date"]),
                endDate: str(filt["end_date"])
            ))
            let exp = cse["expected"] as! [String: Any]
            XCTAssertEqual(report.eventCount, int(exp["event_count"]) ?? -1)
            XCTAssertEqual(report.totalTokens, int(exp["total_tokens"]) ?? -1)
            XCTAssertEqual(report.totalCents, try XCTUnwrap(num(exp["total_cents"])), accuracy: 0.001)
            XCTAssertEqual(report.hasCost, bool(exp["has_cost"]))
            XCTAssertEqual(report.includedCount, int(exp["included_count"]) ?? -1)
            XCTAssertEqual(report.freeCount, int(exp["free_count"]) ?? -1)
            XCTAssertEqual(report.onDemandCount, int(exp["on_demand_count"]) ?? -1)
            XCTAssertEqual(report.headlessCount, int(exp["headless_count"]) ?? -1)
            if exp["first_party_count"] != nil {
                XCTAssertEqual(report.firstPartyCount, int(exp["first_party_count"]) ?? -1)
                XCTAssertEqual(report.apiCount, int(exp["api_count"]) ?? -1)
                XCTAssertEqual(report.grokBotCount, int(exp["grok_bot_count"]) ?? -1)
            }
            let daily = exp["daily"] as! [[String: Any]]
            XCTAssertEqual(report.daily.count, daily.count)
            for (got, row) in zip(report.daily, daily) {
                XCTAssertEqual(got.date, str(row["date"]))
                XCTAssertEqual(got.tokens, int(row["tokens"]) ?? -1)
                XCTAssertEqual(got.cents, try XCTUnwrap(num(row["cents"])), accuracy: 0.001)
                XCTAssertEqual(got.count, int(row["count"]) ?? -1)
            }
            let models = exp["models"] as! [[String: Any]]
            XCTAssertEqual(report.models.count, models.count)
            for (got, row) in zip(report.models, models) {
                XCTAssertEqual(got.name, str(row["name"]))
                XCTAssertEqual(got.tokens, int(row["tokens"]) ?? -1)
                XCTAssertEqual(got.cents, try XCTUnwrap(num(row["cents"])), accuracy: 0.001)
                XCTAssertEqual(got.count, int(row["count"]) ?? -1)
                XCTAssertEqual(got.headlessCount, int(row["headless_count"]) ?? -1)
            }
        }
        let cny = root["cny_spend"] as! [String: Any]
        for row in cny["defaults"] as! [[String: Any]] {
            XCTAssertEqual(UsageEvents.defaultMonthlyPlanUsd(str(row["membership"])), try XCTUnwrap(num(row["output"])))
        }
        for row in cny["format"] as! [[String: Any]] {
            XCTAssertEqual(UsageEvents.formatCNY(num(row["cny"])), str(row["output"]))
        }
        for cse in cny["cases"] as! [[String: Any]] {
            let events = (cse["events"] as! [[String: Any]]).compactMap(UsageEvents.fromDict)
            let filt = cse["filter"] as! [String: Any]
            let spendRaw = cse["spend"] as! [String: Any]
            var allocation: ReportAllocationWindow?
            if let allocRaw = cse["allocation"] as? [String: Any] {
                allocation = ReportAllocationWindow(
                    accountKind: str(allocRaw["account_kind"]),
                    tempStartAt: str(allocRaw["temp_start_at"]),
                    tempValidDays: int(allocRaw["temp_valid_days"]) ?? 0,
                    tempValidHours: int(allocRaw["temp_valid_hours"]) ?? 0,
                    billingCycleStart: str(allocRaw["billing_cycle_start"]),
                    billingCycleEnd: str(allocRaw["billing_cycle_end"]),
                    nowMs: num(allocRaw["now_ms"]).map { Int64($0) }
                )
            }
            let report = UsageEvents.buildReport(
                events,
                filter: UsageReportFilter(
                    kind: str(filt["kind"]),
                    category: str(filt["category"]),
                    model: str(filt["model"]),
                    headless: filt["headless"] is NSNull ? nil : (filt["headless"] as? Bool),
                    owningUser: str(filt["owning_user"]),
                    startDate: str(filt["start_date"]),
                    endDate: str(filt["end_date"])
                ),
                spend: CnySpendSettings(
                    monthlyPlanUsd: num(spendRaw["monthly_plan_usd"]) ?? 0,
                    usdCnyRate: num(spendRaw["usd_cny_rate"]) ?? UsageEvents.defaultUsdCnyRate,
                    membershipType: str(spendRaw["membership_type"]),
                    actualCny: num(spendRaw["actual_cny"]) ?? 0
                ),
                allocation: allocation
            )
            let exp = cse["expected"] as! [String: Any]
            XCTAssertEqual(report.monthlyPlanUsd, try XCTUnwrap(num(exp["monthly_plan_usd"])), accuracy: 0.001)
            XCTAssertEqual(report.usdCnyRate, try XCTUnwrap(num(exp["usd_cny_rate"])), accuracy: 0.001)
            XCTAssertEqual(report.planCny, try XCTUnwrap(num(exp["plan_cny"])), accuracy: 0.001)
            XCTAssertEqual(report.onDemandCny, try XCTUnwrap(num(exp["on_demand_cny"])), accuracy: 0.001)
            XCTAssertEqual(report.totalCny, try XCTUnwrap(num(exp["total_cny"])), accuracy: 0.001)
            if let wantWindow = num(exp["window_plan_cny"]) {
                XCTAssertEqual(report.windowPlanCny, wantWindow, accuracy: 0.001)
            }
            if let wantActual = num(exp["actual_cny"]) {
                XCTAssertEqual(report.actualCny, wantActual, accuracy: 0.001)
            }
            if let usesActual = exp["uses_actual_cny"] as? Bool {
                XCTAssertEqual(report.usesActualCny, usesActual)
            }
            let eventCny = (exp["event_cny"] as! [Any]).compactMap { num($0) }
            XCTAssertEqual(report.events.count, eventCny.count)
            for (got, want) in zip(report.events, eventCny) {
                XCTAssertEqual(got.allocatedCny, want, accuracy: 0.001)
            }
            let models = exp["models"] as! [[String: Any]]
            XCTAssertEqual(report.models.count, models.count)
            for (got, row) in zip(report.models, models) {
                XCTAssertEqual(got.name, str(row["name"]))
                XCTAssertEqual(got.cny, try XCTUnwrap(num(row["cny"])), accuracy: 0.001)
            }
        }
        for row in root["cost_format"] as! [[String: Any]] {
            let ev = UsageEvent(
                timestampMs: 1,
                kind: str(row["kind"]),
                chargedCents: num(row["charged_cents"]),
                totalCents: num(row["total_cents"])
            )
            XCTAssertEqual(UsageEvents.formatCost(ev), str(row["output"]))
        }
        for row in root["discount_format"] as! [[String: Any]] {
            XCTAssertEqual(
                UsageEvents.formatDiscount(
                    cny: num(row["cny"]) ?? 0,
                    cents: num(row["cents"]) ?? 0,
                    rate: num(row["rate"]) ?? 0,
                    kind: str(row["kind"])
                ),
                str(row["output"])
            )
        }
        let first = (root["parse"] as! [[String: Any]])[0]
        let payload = try JSONValue.parse(JSONSerialization.data(withJSONObject: first["payload"] as Any))
        let csv = UsageEvents.toCSV(UsageEvents.parsePage(payload).events)
        XCTAssertTrue(csv.hasPrefix("\u{FEFF}"))
        XCTAssertTrue(csv.drop(while: { $0 == "\u{FEFF}" }).hasPrefix(str(root["csv_header"])))
        XCTAssertEqual(UsageEvents.csvHeader, str(root["csv_header"]))
        for row in root["times"] as! [[String: Any]] {
            let ts = number64(row["timestamp_ms"]) ?? 0
            XCTAssertEqual(UsageEvents.formatTime(ts), str(row["time"]))
            XCTAssertEqual(UsageEvents.eventDate(ts), str(row["date"]))
            XCTAssertEqual(UsageEvents.eventHour(ts), str(row["hour"]))
        }
        for row in root["sync_window"] as! [[String: Any]] {
            let window = UsageEvents.resolveSyncWindow(
                billingCycleStart: row["billing_cycle_start"] as? String,
                billingCycleEnd: row["billing_cycle_end"] as? String,
                endOverridden: bool(row["end_overridden"]),
                apiBillingCycleEnd: row["api_billing_cycle_end"] as? String,
                nowMs: number64(row["now_ms"]) ?? 0,
                watermarkMs: number64(row["watermark_ms"]) ?? 0
            )
            XCTAssertEqual(window.startMs, number64(row["start_ms"]) ?? -1, str(row["name"]))
            XCTAssertEqual(window.endMs, number64(row["end_ms"]) ?? -1, str(row["name"]))
            XCTAssertEqual(window.stopAtMs, number64(row["stop_at_ms"]), str(row["name"]))
        }
    }

    func testAccountCompareCases() throws {
        let data = try XCTUnwrap(try json("account_compare_cases.json") as? [String: Any])
        XCTAssertEqual(UsageEvents.holdingDays, try XCTUnwrap(num(data["holding_days"])))
        let nowMs = number64(data["now_ms"])
        for row in data["channel"] as! [[String: Any]] {
            XCTAssertEqual(UsageEvents.sanitizeChannel(str(row["input"])), str(row["output"]))
            XCTAssertEqual(UsageEvents.channelLabel(str(row["input"])), str(row["label"]))
        }
        for cse in data["cases"] as! [[String: Any]] {
            let items = (cse["items"] as! [[String: Any]]).map { raw -> AccountCompareInput in
                let events = (raw["events"] as! [[String: Any]]).compactMap(UsageEvents.fromDict)
                let spend = raw["spend"] as! [String: Any]
                return AccountCompareInput(
                    accountId: str(raw["account_id"]),
                    label: str(raw["label"]),
                    channel: str(raw["channel"]),
                    membershipType: str(raw["membership_type"]),
                    accountKind: str(raw["account_kind"]),
                    tempStartAt: str(raw["temp_start_at"]),
                    tempValidDays: int(raw["temp_valid_days"]) ?? 0,
                    tempValidHours: int(raw["temp_valid_hours"]) ?? 0,
                    billingCycleStart: str(raw["billing_cycle_start"]),
                    billingCycleEnd: str(raw["billing_cycle_end"]),
                    events: events,
                    spend: CnySpendSettings(
                        monthlyPlanUsd: num(spend["monthly_plan_usd"]) ?? 0,
                        usdCnyRate: num(spend["usd_cny_rate"]) ?? UsageEvents.defaultUsdCnyRate,
                        membershipType: str(spend["membership_type"]),
                        actualCny: num(spend["actual_cny"]) ?? 0
                    )
                )
            }
            let report = UsageEvents.buildAccountCompareReport(items, nowMs: nowMs)
            let exp = cse["expected"] as! [String: Any]
            let wantRows = exp["rows"] as! [[String: Any]]
            XCTAssertEqual(report.rows.count, wantRows.count, str(cse["name"]))
            for (got, want) in zip(report.rows, wantRows) {
                XCTAssertEqual(got.accountId, str(want["account_id"]))
                XCTAssertEqual(got.channel, str(want["channel"]))
                XCTAssertEqual(got.windowSource, str(want["window_source"]))
                XCTAssertEqual(got.windowDays, try XCTUnwrap(num(want["window_days"])), accuracy: 0.001)
                XCTAssertEqual(got.planCny, try XCTUnwrap(num(want["plan_cny"])), accuracy: 0.001)
                XCTAssertEqual(got.dailyHoldingCny, try XCTUnwrap(num(want["daily_holding_cny"])), accuracy: 0.001)
                XCTAssertEqual(got.windowPlanCny, try XCTUnwrap(num(want["window_plan_cny"])), accuracy: 0.001)
                XCTAssertEqual(got.onDemandCny, try XCTUnwrap(num(want["on_demand_cny"])), accuracy: 0.001)
                XCTAssertEqual(got.totalCny, try XCTUnwrap(num(want["total_cny"])), accuracy: 0.001)
                XCTAssertEqual(got.eventCount, int(want["event_count"]) ?? -1)
                XCTAssertEqual(got.totalTokens, int(want["total_tokens"]) ?? -1)
                XCTAssertEqual(got.cnyPerMillion ?? 0, try XCTUnwrap(num(want["cny_per_million"])), accuracy: 0.001)
                XCTAssertEqual(got.cnyPerRequest ?? 0, try XCTUnwrap(num(want["cny_per_request"])), accuracy: 0.001)
                for (cat, key) in [(got.firstParty, "first_party"), (got.api, "api"), (got.grokBot, "grok_bot")] {
                    let expCat = want[key] as! [String: Any]
                    XCTAssertEqual(cat.count, int(expCat["count"]) ?? -1, key)
                    XCTAssertEqual(cat.tokens, int(expCat["tokens"]) ?? -1, key)
                    XCTAssertEqual(cat.cny, try XCTUnwrap(num(expCat["cny"])), accuracy: 0.001, key)
                }
            }
            let wantGroups = exp["groups"] as! [[String: Any]]
            XCTAssertEqual(report.groups.count, wantGroups.count)
            for (got, want) in zip(report.groups, wantGroups) {
                XCTAssertEqual(got.channel, str(want["channel"]))
                XCTAssertEqual(got.dailyHoldingCny, try XCTUnwrap(num(want["daily_holding_cny"])), accuracy: 0.001)
                XCTAssertEqual(got.totalCny, try XCTUnwrap(num(want["total_cny"])), accuracy: 0.001)
                XCTAssertEqual(got.eventCount, int(want["event_count"]) ?? -1)
                XCTAssertEqual(got.totalTokens, int(want["total_tokens"]) ?? -1)
            }
        }
    }

    func testUsageChartCases() throws {
        let previous = UsageEvents.displayTimeZone
        UsageEvents.displayTimeZone = TimeZone(secondsFromGMT: 8 * 3600)!
        defer { UsageEvents.displayTimeZone = previous }
        let root = try XCTUnwrap(try json("usage_chart_cases.json") as? [String: Any])
        XCTAssertEqual(UsageEvents.hourlyChartWindowHours, int(root["hourly_window_hours"]) ?? -1)
        for row in root["model_labels"] as! [[String: Any]] {
            XCTAssertEqual(UsageEvents.chartModelLabel(str(row["input"])), str(row["output"]))
        }
        for cse in root["legend_wrap"] as! [[String: Any]] {
            let sizes = (cse["sizes"] as! [[Any]]).map { row in
                (width: num(row[0]) ?? -1, height: num(row[1]) ?? -1)
            }
            let packed = UsageChartLayout.wrapChips(
                sizes: sizes,
                containerWidth: num(cse["container"]) ?? -1,
                hSpacing: num(cse["h_spacing"]) ?? -1,
                vSpacing: num(cse["v_spacing"]) ?? -1
            )
            let exp = cse["expected"] as! [String: Any]
            XCTAssertEqual(packed.width, num(exp["width"]) ?? -1, accuracy: 0.001, str(cse["name"]))
            XCTAssertEqual(packed.height, num(exp["height"]) ?? -1, accuracy: 0.001, str(cse["name"]))
            let frames = exp["frames"] as! [[Any]]
            XCTAssertEqual(packed.frames.count, frames.count, str(cse["name"]))
            for (got, row) in zip(packed.frames, frames) {
                XCTAssertEqual(got.x, num(row[0]) ?? -1, accuracy: 0.001, str(cse["name"]))
                XCTAssertEqual(got.y, num(row[1]) ?? -1, accuracy: 0.001, str(cse["name"]))
                XCTAssertEqual(got.width, num(row[2]) ?? -1, accuracy: 0.001, str(cse["name"]))
                XCTAssertEqual(got.height, num(row[3]) ?? -1, accuracy: 0.001, str(cse["name"]))
            }
        }
        for cse in root["cases"] as! [[String: Any]] {
            let events = (cse["events"] as! [[String: Any]]).compactMap(UsageEvents.fromDict)
            let hidden = Set(stringArray(cse["hidden_models"]))
            let series = UsageEvents.buildChart(events, hourly: bool(cse["hourly"]), hiddenModels: hidden)
            let exp = cse["expected"] as! [String: Any]
            XCTAssertEqual(series.hourly, bool(exp["hourly"]), str(cse["name"]))
            XCTAssertEqual(series.caption, str(exp["caption"]), str(cse["name"]))
            XCTAssertEqual(series.models, stringArray(exp["models"]), str(cse["name"]))
            if let buckets = exp["buckets"] as? [[String: Any]] {
                assertBuckets(buckets, series.buckets, str(cse["name"]))
                continue
            }
            XCTAssertEqual(series.buckets.count, int(exp["bucket_count"]) ?? -1, str(cse["name"]))
            XCTAssertEqual(series.buckets.first?.key, str(exp["first_key"]), str(cse["name"]))
            XCTAssertEqual(series.buckets.last?.key, str(exp["last_key"]), str(cse["name"]))
            let nonzero = series.buckets.filter { $0.tokens != 0 || $0.cents != 0 || $0.count != 0 }
            assertBuckets(exp["nonzero"] as! [[String: Any]], nonzero, str(cse["name"]))
        }
    }

    private func assertBuckets(_ expected: [[String: Any]], _ got: [ChartBucket], _ name: String) {
        XCTAssertEqual(got.count, expected.count, name)
        for (row, bucket) in zip(expected, got) {
            XCTAssertEqual(bucket.key, str(row["key"]), name)
            XCTAssertEqual(bucket.label, str(row["label"]), name)
            XCTAssertEqual(bucket.tokens, int(row["tokens"]) ?? -1, name)
            XCTAssertEqual(bucket.cents, try! XCTUnwrap(num(row["cents"])), accuracy: 0.001, name)
            XCTAssertEqual(bucket.count, int(row["count"]) ?? -1, name)
            let slices = row["slices"] as! [[String: Any]]
            XCTAssertEqual(bucket.slices.count, slices.count, name)
            for (srow, slice) in zip(slices, bucket.slices) {
                XCTAssertEqual(slice.model, str(srow["model"]), name)
                XCTAssertEqual(slice.tokens, int(srow["tokens"]) ?? -1, name)
                XCTAssertEqual(slice.cents, try! XCTUnwrap(num(srow["cents"])), accuracy: 0.001, name)
                XCTAssertEqual(slice.count, int(srow["count"]) ?? -1, name)
            }
        }
    }

    private func number64(_ value: Any?) -> Int64? {
        num(value).map { Int64($0.rounded()) }
    }

    func testFormatLocalUsesSystemTimezone() throws {
        let iso = "2026-09-14T12:37:36.998Z"
        let got = AccountSync.formatLocal(iso)
        XCTAssertFalse(got.contains("Z"))
        XCTAssertFalse(got.contains("T"))
        XCTAssertEqual(AccountSync.formatLocal(""), "")
        XCTAssertEqual(AccountSync.formatLocal("not-a-date"), "not-a-date")
        let parsed = try XCTUnwrap(AccountSync.parseIso(iso))
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.timeZone = .current
        f.dateFormat = "yyyy-MM-dd HH:mm:ss"
        XCTAssertEqual(got, f.string(from: parsed))
    }

    func testSafariBinaryCookies() throws {
        var rec = Data(count: 56)
        let host = Data(".cursor.com\0".utf8)
        let name = Data("WorkosCursorSessionToken\0".utf8)
        let path = Data("/\0".utf8)
        let value = Data("cookie-value-abc\0".utf8)
        let strings = host + name + path + value
        rec += strings
        rec.replaceSubrange(0..<4, with: withUnsafeBytes(of: Int32(rec.count).littleEndian) { Data($0) })
        rec.replaceSubrange(16..<20, with: withUnsafeBytes(of: Int32(56).littleEndian) { Data($0) })
        rec.replaceSubrange(20..<24, with: withUnsafeBytes(of: Int32(56 + host.count).littleEndian) { Data($0) })
        rec.replaceSubrange(24..<28, with: withUnsafeBytes(of: Int32(56 + host.count + name.count).littleEndian) { Data($0) })
        rec.replaceSubrange(28..<32, with: withUnsafeBytes(of: Int32(56 + host.count + name.count + path.count).littleEndian) { Data($0) })

        let cookieOff: Int32 = 12
        var page = Data(count: Int(cookieOff) + rec.count)
        page.replaceSubrange(0..<4, with: withUnsafeBytes(of: UInt32(0x00000100).littleEndian) { Data($0) })
        page.replaceSubrange(4..<8, with: withUnsafeBytes(of: UInt32(1).littleEndian) { Data($0) })
        page.replaceSubrange(8..<12, with: withUnsafeBytes(of: UInt32(bitPattern: cookieOff).littleEndian) { Data($0) })
        page.replaceSubrange(Int(cookieOff)..<(Int(cookieOff) + rec.count), with: rec)

        var blob = Data("cook".utf8)
        blob += withUnsafeBytes(of: UInt32(1).bigEndian) { Data($0) }
        blob += withUnsafeBytes(of: UInt32(page.count).bigEndian) { Data($0) }
        blob += page
        let rows = try SessionImporter.parseSafariBinaryCookies(data: blob)
        XCTAssertEqual(rows.count, 1)
        XCTAssertEqual(rows[0].0, ".cursor.com")
        XCTAssertEqual(rows[0].1, "WorkosCursorSessionToken")
        XCTAssertEqual(rows[0].2, "cookie-value-abc")
    }

    func testAccountMigrationAndHistory() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }

        let rows = (try json("token_cases.json") as! [String: Any])["account_ids"] as! [[String: Any]]
        let tokenA = rows[0]["token"] as! String
        let tokenB = rows[1]["token"] as! String
        let idA = rows[0]["id"] as! String
        let idB = rows[1]["id"] as! String

        var cfg = AppConfig.default
        cfg.sessionToken = tokenA
        cfg.alertNotifiedLevels = [20]
        cfg.authErrorNotified = true
        cfg.lowQuotaNotified = true
        cfg = ConfigStore.normalize(try ConfigStore.toDictionary(cfg))
        XCTAssertEqual(cfg.accounts.count, 1)
        XCTAssertEqual(cfg.accounts[0].id, idA)
        XCTAssertEqual(cfg.activeAccountId, idA)
        XCTAssertEqual(cfg.accounts[0].alertNotifiedLevels, [20])

        _ = try cfg.upsertAccount(token: tokenB, label: "公司", activate: true)
        XCTAssertEqual(cfg.activeAccountId, idB)
        XCTAssertTrue(cfg.setActiveAccount(idA))
        XCTAssertTrue(cfg.removeAccount(idA))
        XCTAssertEqual(cfg.accounts.map(\.id), [idB])

        UsageHistory.append(remaining: 80, ts: 1_700_000_000, accountId: "user_01A", directory: dir)
        UsageHistory.append(remaining: 20, ts: 1_700_000_100, accountId: "user_01B", directory: dir)
        XCTAssertEqual(UsageHistory.loadRecent(days: 10_000, accountId: "user_01A", directory: dir).map(\.remaining), [80])
        XCTAssertEqual(UsageHistory.loadRecent(days: 10_000, accountId: "user_01B", directory: dir).map(\.remaining), [20])

        let legacyDir = dir.appendingPathComponent("legacy", isDirectory: true)
        try FileManager.default.createDirectory(at: legacyDir, withIntermediateDirectories: true)
        let legacy = legacyDir.appendingPathComponent("usage_history.jsonl")
        try "{\"ts\":1700000000,\"remaining\":55,\"auto\":null,\"api\":null}\n".write(to: legacy, atomically: true, encoding: .utf8)
        UsageHistory.adoptLegacyHistory(accountId: "user_01LEG", directory: legacyDir)
        XCTAssertTrue(FileManager.default.fileExists(atPath: legacyDir.appendingPathComponent("usage_history.user_01LEG.jsonl").path))
        XCTAssertFalse(FileManager.default.fileExists(atPath: legacy.path))

        let skipDir = dir.appendingPathComponent("skip", isDirectory: true)
        try FileManager.default.createDirectory(at: skipDir, withIntermediateDirectories: true)
        let skipLegacy = skipDir.appendingPathComponent("usage_history.jsonl")
        try "{\"ts\":1700000000,\"remaining\":40,\"auto\":null,\"api\":null}\n".write(to: skipLegacy, atomically: true, encoding: .utf8)
        try "{\"ts\":1700000100,\"remaining\":10,\"auto\":null,\"api\":null}\n".write(
            to: skipDir.appendingPathComponent("usage_history.user_01A.jsonl"),
            atomically: true,
            encoding: .utf8
        )
        UsageHistory.adoptLegacyHistory(accountId: "user_01LEG", directory: skipDir)
        XCTAssertTrue(FileManager.default.fileExists(atPath: skipLegacy.path), "legacy file stays when another account already has history")
        XCTAssertFalse(FileManager.default.fileExists(atPath: skipDir.appendingPathComponent("usage_history.user_01LEG.jsonl").path))
    }

    func testConfigRoundtrip() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let header = Data("{\"alg\":\"none\"}".utf8).base64EncodedString()
            .replacingOccurrences(of: "=", with: "")
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
        let payload = try JSONSerialization.data(withJSONObject: ["sub": "github|user_01SAVE"])
        let p = payload.base64EncodedString().replacingOccurrences(of: "=", with: "").replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_")
        let token = "user_01SAVE%3A%3A\(header).\(p).sig"
        var cfg = AppConfig.default
        _ = try cfg.upsertAccount(token: token, label: "工作", email: "Name@Example.COM", password: "s3cret", activate: true)
        XCTAssertTrue(cfg.setActualCny("user_01SAVE", 79))
        XCTAssertTrue(cfg.setChannel("user_01SAVE", "自费"))
        XCTAssertTrue(cfg.setReportRange("user_01SAVE", start: "2026-09-08", end: "2026-09-14"))
        ConfigStore.save(cfg, to: dir)
        let loaded = ConfigStore.load(from: dir)
        XCTAssertEqual(loaded.accounts.count, 1)
        XCTAssertEqual(loaded.accounts[0].label, "工作")
        XCTAssertEqual(loaded.accounts[0].email, "name@example.com")
        XCTAssertEqual(loaded.accounts[0].password, "s3cret")
        XCTAssertEqual(loaded.accounts[0].actualCny, 79, accuracy: 0.001)
        XCTAssertEqual(loaded.accounts[0].channel, "self_pay")
        XCTAssertEqual(loaded.accounts[0].reportStartDate, "2026-09-08")
        XCTAssertEqual(loaded.accounts[0].reportEndDate, "2026-09-14")
        XCTAssertEqual(loaded.actualCny, 79, accuracy: 0.001)
        XCTAssertEqual(loaded.activeAccountId, "user_01SAVE")
        XCTAssertEqual(loaded.spendSettings().actualCny, 79, accuracy: 0.001)
    }

    func testPerAccountActualCnyAndLegacyMigration() throws {
        let header = Data("{\"alg\":\"none\"}".utf8).base64EncodedString()
            .replacingOccurrences(of: "=", with: "")
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
        func token(for user: String) throws -> String {
            let payload = try JSONSerialization.data(withJSONObject: ["sub": "github|\(user)"])
            let p = payload.base64EncodedString().replacingOccurrences(of: "=", with: "").replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_")
            return "\(user)%3A%3A\(header).\(p).sig"
        }
        let tokenA = try token(for: "user_01A")
        let tokenB = try token(for: "user_01B")
        var cfg = AppConfig.default
        _ = try cfg.upsertAccount(token: tokenA, label: "个人", activate: true)
        _ = try cfg.upsertAccount(token: tokenB, label: "企业", activate: false)
        XCTAssertTrue(cfg.setActualCny("user_01A", 79))
        XCTAssertTrue(cfg.setActualCny("user_01B", 128))
        XCTAssertEqual(cfg.accounts.first { $0.id == "user_01A" }?.actualCny ?? 0, 79, accuracy: 0.001)
        XCTAssertEqual(cfg.accounts.first { $0.id == "user_01B" }?.actualCny ?? 0, 128, accuracy: 0.001)
        XCTAssertTrue(cfg.setActiveAccount("user_01B"))
        XCTAssertEqual(cfg.actualCny, 128, accuracy: 0.001)
        XCTAssertEqual(cfg.spendSettings().actualCny, 128, accuracy: 0.001)

        let raw: [String: Any] = [
            "actual_cny": 66,
            "accounts": [
                ["id": "user_01A", "token": tokenA, "label": "旧号"],
                ["id": "user_01C", "token": try token(for: "user_01C"), "label": "已填", "actual_cny": 12],
            ],
            "active_account_id": "user_01A",
        ]
        let migrated = ConfigStore.normalize(raw)
        XCTAssertEqual(migrated.accounts.first { $0.id == "user_01A" }?.actualCny ?? 0, 66, accuracy: 0.001)
        XCTAssertEqual(migrated.accounts.first { $0.id == "user_01C" }?.actualCny ?? 0, 12, accuracy: 0.001)
        XCTAssertEqual(migrated.actualCny, 66, accuracy: 0.001)
    }

    func testAlertMarksAllNewlyCrossedLevels() {
        var cfg = AppConfig.default
        cfg.notifyEnabled = true
        cfg.alertThresholds = [50, 20, 5]
        var acc = Account(label: "工作")
        var snap = UsageSnapshot(
            usedPercent: 96,
            remainingPercent: 4,
            membershipType: "Pro",
            raw: JSONValue([:]),
            billingMode: "percent",
            limitType: "",
            isUnlimited: false
        )
        var notices = AlertLogic.evaluate(config: cfg, account: &acc, snapshot: snap)
        XCTAssertEqual(notices.count, 1)
        XCTAssertTrue(notices[0].body.contains("5%"))
        XCTAssertEqual(acc.alertNotifiedLevels, [5, 20, 50])
        XCTAssertTrue(AlertLogic.evaluate(config: cfg, account: &acc, snapshot: snap).isEmpty)
    }

    func testCorruptConfigIsNotOverwritten() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let path = AppPaths.configPath(in: dir)
        try "{not-json".write(to: path, atomically: true, encoding: .utf8)
        let loaded = ConfigStore.load(from: dir)
        XCTAssertTrue(loaded.loadError)
        XCTAssertTrue(loaded.accounts.isEmpty)
        XCTAssertEqual(try String(contentsOf: path, encoding: .utf8), "{not-json")
        XCTAssertTrue(FileManager.default.fileExists(atPath: path.appendingPathExtension("corrupt").path))
        ConfigStore.save(loaded, to: dir)
        XCTAssertEqual(try String(contentsOf: path, encoding: .utf8), "{not-json")
    }

    func testHistoryPruneDropsOldPoints() {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let old = Date().timeIntervalSince1970 - 100 * 86_400
        UsageHistory.append(remaining: 10, ts: old, accountId: "user_p", directory: dir)
        UsageHistory.append(remaining: 20, accountId: "user_p", directory: dir)
        let recent = UsageHistory.loadRecent(days: 200, accountId: "user_p", directory: dir)
        XCTAssertFalse(recent.contains { abs($0.remaining - 10) < 0.01 })
        XCTAssertTrue(recent.contains { abs($0.remaining - 20) < 0.01 })
    }

    func testDailyAvgBurn() {
        let start = Date().timeIntervalSince1970 - 4 * 86_400
        let points = [
            HistoryPoint(ts: start, remaining: 80),
            HistoryPoint(ts: start + 2 * 86_400, remaining: 60),
        ]
        XCTAssertEqual(UsageHistory.dailyAvgBurn(points: points), 10.0)
        XCTAssertNil(UsageHistory.dailyAvgBurn(points: [HistoryPoint(ts: start, remaining: 80)]))
        XCTAssertEqual(
            UsageHistory.dailyAvgBurn(points: [
                HistoryPoint(ts: start, remaining: 50),
                HistoryPoint(ts: start + 86_400, remaining: 60),
            ]),
            0.0
        )
    }

    func testTokenProtectorRoundtrip() throws {
        let token = "user_01PROT%3A%3Aaaa.bbb.ccc"
        XCTAssertEqual(TokenProtector.unprotect(try TokenProtector.protect(token)), token)
        XCTAssertEqual(TokenProtector.unprotect("plain"), "plain")
        XCTAssertEqual(try TokenProtector.protect(""), "")
        let blob = TokenProtector.prefix + Data([1, 2, 3, 4, 5, 6, 7, 8]).base64EncodedString()
        let unpacked = TokenProtector.tryUnprotect(blob)
        XCTAssertFalse(unpacked.ok)
        XCTAssertEqual(unpacked.value, "")
        XCTAssertEqual(TokenProtector.unprotect(blob), "")
    }

    func testEncryptedBlobIsNotUsedAsTokenAndIsPreserved() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let blob = TokenProtector.prefix + Data("not-a-real-aes-payload".utf8).base64EncodedString()
        let json = """
        {
          "session_token": "\(blob)",
          "accounts": [{ "id": "user_01X", "token": "\(blob)", "label": "坏" }],
          "active_account_id": "user_01X",
          "refresh_interval_minutes": 10
        }
        """
        try json.write(to: AppPaths.configPath(in: dir), atomically: true, encoding: .utf8)
        let loaded = ConfigStore.load(from: dir)
        XCTAssertTrue(loaded.decryptError)
        XCTAssertEqual(loaded.accounts.count, 1)
        XCTAssertTrue(loaded.accounts[0].tokenDecryptFailed)
        XCTAssertEqual(loaded.accounts[0].token, "")
        XCTAssertEqual(loaded.accounts[0].label, "坏")
        XCTAssertEqual(loaded.accounts[0].lastError, TokenProtector.decryptFailedMessage)
        ConfigStore.save(loaded, to: dir)
        let disk = try String(contentsOf: AppPaths.configPath(in: dir), encoding: .utf8)
        XCTAssertTrue(disk.contains(blob))
    }

    func testUpdateMergesOntoLatestDiskConfig() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let header = Data("{\"alg\":\"none\"}".utf8).base64EncodedString()
            .replacingOccurrences(of: "=", with: "")
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
        let payload = try JSONSerialization.data(withJSONObject: ["sub": "github|user_01SAVE"])
        let p = payload.base64EncodedString().replacingOccurrences(of: "=", with: "").replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_")
        let token = "user_01SAVE%3A%3A\(header).\(p).sig"
        var cfg = AppConfig.default
        cfg.refreshIntervalMinutes = 10
        _ = try cfg.upsertAccount(token: token, label: "工作", activate: true)
        ConfigStore.save(cfg, to: dir)

        var settings = ConfigStore.load(from: dir)
        settings.refreshIntervalMinutes = 15
        ConfigStore.save(settings, to: dir)

        let merged = ConfigStore.update(from: dir) { live in
            XCTAssertEqual(live.refreshIntervalMinutes, 15)
            live.applySnapshot(to: live.activeAccountId, remaining: 42)
        }
        XCTAssertEqual(merged.refreshIntervalMinutes, 15)
        XCTAssertEqual(merged.activeAccount?.lastRemaining, 42)
        let reloaded = ConfigStore.load(from: dir)
        XCTAssertEqual(reloaded.refreshIntervalMinutes, 15)
        XCTAssertEqual(reloaded.activeAccount?.lastRemaining, 42)
    }

    func testAccountValidityCases() throws {
        let root = try XCTUnwrap(try json("account_validity_cases.json") as? [String: Any])
        for row in root["kind"] as! [[String: Any]] {
            XCTAssertEqual(AccountValidity.sanitizeKind(row["input"] as? String), str(row["output"]))
        }
        for row in root["compute_end"] as! [[String: Any]] {
            let got = AccountValidity.computeEndIso(
                startAt: str(row["start"]),
                days: int(row["days"]) ?? 0,
                hours: int(row["hours"]) ?? 0
            )
            if let end = row["end"] as? String {
                XCTAssertEqual(got, end, str(row["name"]))
            } else {
                XCTAssertNil(got, str(row["name"]))
            }
        }
        for row in root["override"] as! [[String: Any]] {
            let accRaw = row["account"] as! [String: Any]
            let acc = Account(
                accountKind: str(accRaw["account_kind"]),
                tempStartAt: str(accRaw["temp_start_at"]),
                tempValidDays: int(accRaw["temp_valid_days"]) ?? 0,
                tempValidHours: int(accRaw["temp_valid_hours"]) ?? 0
            )
            var snap = UsageSnapshot(
                usedPercent: 10,
                remainingPercent: 90,
                membershipType: "Pro",
                billingCycleEnd: str(row["api_end"]),
                daysRemaining: 26
            )
            let now = AccountSync.parseIso(str(row["now"])) ?? Date()
            AccountValidity.applyEndOverride(&snap, account: acc, now: now)
            XCTAssertEqual(snap.billingCycleEnd, str(row["expected_end"]), str(row["name"]))
            XCTAssertEqual(snap.daysRemaining, int(row["expected_days_remaining"]), str(row["name"]))
            XCTAssertEqual(snap.billingCycleEndOverridden, bool(row["overridden"]), str(row["name"]))
            XCTAssertEqual(AccountValidity.storedCycleEnd(snap), str(row["api_end"]), str(row["name"]))
            if bool(row["overridden"]) {
                XCTAssertEqual(snap.apiBillingCycleEnd, str(row["api_end"]), str(row["name"]))
            } else {
                XCTAssertNil(snap.apiBillingCycleEnd, str(row["name"]))
            }
        }
        let tmp = Account(label: "租号", accountKind: AccountValidity.temporary)
        XCTAssertTrue(tmp.caption(isActive: false).contains("临时"))
    }

    private func num(_ value: Any?) -> Double? {
        if value == nil || value is NSNull { return nil }
        if let n = value as? NSNumber { return n.doubleValue }
        if let d = value as? Double { return d }
        if let i = value as? Int { return Double(i) }
        return nil
    }

    private func int(_ value: Any?) -> Int? {
        num(value).map { Int($0.rounded()) }
    }

    private func bool(_ value: Any?) -> Bool {
        if let b = value as? Bool { return b }
        if let n = value as? NSNumber { return n.boolValue }
        return false
    }

    private func str(_ value: Any?) -> String {
        value as? String ?? ""
    }

    private func stringArray(_ value: Any?) -> [String] {
        if let arr = value as? [String] { return arr }
        if let arr = value as? [Any] { return arr.compactMap { $0 as? String } }
        return []
    }

    private func opt(_ value: Double?) -> String {
        value.map { String($0) } ?? "nil"
    }
}

final class AccountSyncFixtureTests: XCTestCase {
    func testAccountSyncCases() throws {
        let root = try XCTUnwrap(try json("account_sync_cases.json") as? [String: Any])
        XCTAssertEqual(str(root["format"]), AccountSync.format)
        XCTAssertEqual(str(root["filename"]), AccountSync.filename)
        for row in root["resolve_path"] as! [[String: Any]] {
            let got = AccountSync.resolveSyncPath(str(row["input"]))
            let suffix = str(row["output_suffix"])
            if suffix.isEmpty { XCTAssertEqual(got, "") }
            else { XCTAssertTrue(got.hasSuffix(suffix), "\(got) vs \(suffix)") }
        }
        for cse in root["merge"] as! [[String: Any]] {
            if bool(cse["apply"]) {
                var cfg = AppConfig.default
                let raw = cse["config"] as! [String: Any]
                if let rows = raw["accounts"] as? [[String: Any]] {
                    cfg.accounts = rows.map { row in
                        var acc = Account(
                            id: str(row["id"]),
                            label: str(row["label"]),
                            token: str(row["token"]),
                            membershipType: str(row["membership_type"])
                        )
                        acc.syncUpdatedAt = str(row["sync_updated_at"])
                        acc.lastRemaining = num(row["last_remaining"])
                        acc.alertNotifiedLevels = (row["alert_notified_levels"] as? [Int]) ?? []
                        acc.authErrorNotified = bool(row["auth_error_notified"])
                        acc.lowQuotaNotified = bool(row["low_quota_notified"])
                        return acc
                    }
                }
                cfg.activeAccountId = str(raw["active_account_id"])
                let snap = AccountSync.parseSnapshot(cse["snapshot"] as! [String: Any])
                _ = AccountSync.applySnapshotToConfig(&cfg, snap)
                let acc = cfg.accounts[0]
                let exp = cse["expected"] as! [String: Any]
                XCTAssertEqual(acc.label, str(exp["label"]))
                XCTAssertEqual(acc.token, str(exp["token"]))
                XCTAssertEqual(acc.membershipType, str(exp["membership_type"]))
                XCTAssertEqual(acc.lastRemaining ?? -1, num(exp["last_remaining"]) ?? -2, accuracy: 0.001)
                XCTAssertEqual(acc.alertNotifiedLevels, exp["alert_notified_levels"] as? [Int] ?? [])
                XCTAssertTrue(acc.authErrorNotified)
                XCTAssertTrue(acc.lowQuotaNotified)
                continue
            }
            let merged = AccountSync.mergeSnapshots(
                AccountSync.parseSnapshot(cse["local"] as! [String: Any]),
                AccountSync.parseSnapshot(cse["remote"] as! [String: Any])
            )
            let exp = cse["expected"] as! [String: Any]
            XCTAssertEqual(merged.activeAccountId, str(exp["active_account_id"]), str(cse["name"]))
            XCTAssertEqual(merged.accounts.map(\.id), stringArray(exp["ids"]), str(cse["name"]))
            let labels = exp["labels"] as! [String: Any]
            let tokens = exp["tokens"] as! [String: Any]
            for acc in merged.accounts {
                XCTAssertEqual(acc.label, str(labels[acc.id]))
                XCTAssertEqual(acc.token, str(tokens[acc.id]))
            }
            if let emails = exp["emails"] as? [String: Any] {
                for acc in merged.accounts { XCTAssertEqual(acc.email, str(emails[acc.id])) }
            }
            if let passwords = exp["passwords"] as? [String: Any] {
                for acc in merged.accounts { XCTAssertEqual(acc.password, str(passwords[acc.id])) }
            }
            XCTAssertEqual(merged.deleted.map(\.id), stringArray(exp["deleted_ids"]))
            if let expSettings = exp["settings"] as? [String: Any] {
                XCTAssertNotNil(merged.settings)
                XCTAssertEqual(merged.settings?.refreshIntervalMinutes, int(expSettings["refresh_interval_minutes"]))
                XCTAssertEqual(merged.settings?.trayDisplayMode, str(expSettings["tray_display_mode"]))
                XCTAssertEqual(merged.settings?.notifyEnabled, expSettings["notify_enabled"] as? Bool)
                XCTAssertEqual(merged.settings?.monthlyPlanUsd ?? -1, num(expSettings["monthly_plan_usd"]) ?? -2, accuracy: 0.001)
                if let th = expSettings["alert_thresholds"] as? [Int] {
                    XCTAssertEqual(merged.settings?.alertThresholds, th)
                }
                if let ner = expSettings["notify_exhaustion_risk"] as? Bool {
                    XCTAssertEqual(merged.settings?.notifyExhaustionRisk, ner)
                }
                if let rate = num(expSettings["usd_cny_rate"]) {
                    XCTAssertEqual(merged.settings?.usdCnyRate ?? -1, rate, accuracy: 0.001)
                }
            }
            if let remaining = exp["remaining"] as? [String: Any] {
                for acc in merged.accounts {
                    XCTAssertEqual(acc.lastRemaining ?? -1, num(remaining[acc.id]) ?? -2, accuracy: 0.001, str(cse["name"]))
                }
            }
            if let ends = exp["billing_cycle_end"] as? [String: Any] {
                for acc in merged.accounts {
                    XCTAssertEqual(acc.billingCycleEnd, str(ends[acc.id]), str(cse["name"]))
                }
            }
            if let hist = exp["usage_history_ts"] as? [String: Any] {
                for (aid, raw) in hist {
                    let want = (raw as? [Any] ?? []).compactMap { num($0) }
                    let got = merged.usage?.first(where: { $0.accountId == aid })?.history.map(\.ts) ?? []
                    XCTAssertEqual(got, want, str(cse["name"]))
                }
            }
            if let evs = exp["usage_event_ids"] as? [String: Any] {
                for (aid, raw) in evs {
                    let want = ((raw as? [Any]) ?? []).map { str($0) }.sorted()
                    let got = (merged.usage?.first(where: { $0.accountId == aid })?.events.map(\.id) ?? []).sorted()
                    XCTAssertEqual(got, want, str(cse["name"]))
                }
            }
            if let team = exp["usage_team_event_ids"] as? [String: Any] {
                for (aid, raw) in team {
                    let want = ((raw as? [Any]) ?? []).map { str($0) }.sorted()
                    let got = (merged.usage?.first(where: { $0.accountId == aid })?.teamEvents.map(\.id) ?? []).sorted()
                    XCTAssertEqual(got, want, str(cse["name"]))
                }
            }
        }
        let crypto = root["crypto"] as! [String: Any]
        let payload = AccountSync.parseSnapshot(crypto["plaintext"] as! [String: Any])
        let env = try AccountSync.encryptEnvelope(
            payload,
            passphrase: str(crypto["passphrase"]),
            salt: Data(base64Encoded: str(crypto["salt"])),
            nonce: Data(base64Encoded: str(crypto["nonce"])),
            iterations: int(root["iterations"]) ?? 0
        )
        XCTAssertEqual(str(env["ciphertext"]), str(crypto["ciphertext"]))
        let opened = try AccountSync.decryptEnvelope([
            "format": str(root["format"]),
            "kdf": str(root["kdf"]),
            "iterations": int(root["iterations"]) ?? 0,
            "salt": str(crypto["salt"]),
            "nonce": str(crypto["nonce"]),
            "ciphertext": str(crypto["ciphertext"]),
        ], passphrase: str(crypto["passphrase"]))
        XCTAssertEqual(opened.accounts[0].id, "user_01A")
        XCTAssertThrowsError(try AccountSync.decryptEnvelope([
            "format": str(root["format"]),
            "kdf": str(root["kdf"]),
            "iterations": int(root["iterations"]) ?? 0,
            "salt": str(crypto["salt"]),
            "nonce": str(crypto["nonce"]),
            "ciphertext": str(crypto["ciphertext"]),
        ], passphrase: "wrong-pass"))
    }

    func testGzipEnvelopeSniffsMagicWithoutCompressionField() throws {
        let raw = Data((0..<3000).map { UInt8($0 % 251) })
        let gz = try GzipCodec.compress(raw)
        XCTAssertEqual(Array(gz.prefix(2)), [0x1f, 0x8b])
        XCTAssertEqual(try GzipCodec.decompress(gz), raw)
        XCTAssertTrue(AccountSync.looksLikeGzip(gz))
        XCTAssertEqual(try AccountSync.maybeGunzip(gz, compression: ""), raw)
        XCTAssertEqual(try AccountSync.maybeGunzip(gz, compression: "gzip"), raw)
    }

    func testKeepLiveActiveAccountRestoresSwitchDuringMerge() {
        var cfg = AppConfig.default
        cfg.accounts = [
            Account(id: "user_01A", label: "A", token: "tok-a"),
            Account(id: "user_01B", label: "B", token: "tok-b"),
        ]
        cfg.activeAccountId = "user_01A"
        cfg.syncLegacyFields()
        var snap = AccountSync.snapshotFromConfig(cfg)
        snap.activeAccountId = "user_01A"
        XCTAssertTrue(cfg.setActiveAccount("user_01B"))
        _ = AccountSync.applySnapshotToConfig(&cfg, snap)
        XCTAssertEqual(cfg.activeAccountId, "user_01A")
        XCTAssertTrue(AccountSync.keepLiveActiveAccount(&cfg, startedActive: "user_01A", liveActive: "user_01B"))
        XCTAssertEqual(cfg.activeAccountId, "user_01B")
        XCTAssertEqual(cfg.sessionToken, "tok-b")
    }

    func testKeepLiveActiveAccountLeavesMergedActiveWhenUserDidNotSwitch() {
        var cfg = AppConfig.default
        cfg.accounts = [
            Account(id: "user_01A", label: "A", token: "tok-a"),
            Account(id: "user_01B", label: "B", token: "tok-b"),
        ]
        cfg.activeAccountId = "user_01A"
        cfg.syncLegacyFields()
        var snap = AccountSync.snapshotFromConfig(cfg)
        snap.activeAccountId = "user_01B"
        _ = AccountSync.applySnapshotToConfig(&cfg, snap)
        XCTAssertFalse(AccountSync.keepLiveActiveAccount(&cfg, startedActive: "user_01A", liveActive: "user_01A"))
        XCTAssertEqual(cfg.activeAccountId, "user_01B")
        XCTAssertFalse(AccountSync.keepLiveActiveAccount(&cfg, startedActive: "user_01A", liveActive: "user_missing"))
        XCTAssertEqual(cfg.activeAccountId, "user_01B")
    }

    func testAdoptReconciledKeepsAccountImportedDuringSync() {
        var old = Account(id: "user_01OLD", label: "Old", token: "user_01OLD%3A%3Atok-old")
        old.syncUpdatedAt = "2026-10-17T12:00:00.000Z"
        var live = AppConfig.default
        live.accounts = [old]
        live.activeAccountId = "user_01OLD"
        live.activeAccountUpdatedAt = "2026-10-17T12:00:00.000Z"
        live.syncLegacyFields()
        var reconciled = live
        reconciled.syncLastAt = "2026-10-17T12:06:00.000Z"
        reconciled.cloudRevision = 4
        var added = Account(id: "user_01NEW", label: "New", token: "user_01NEW%3A%3Atok-new")
        added.syncUpdatedAt = "2026-10-17T12:06:40.000Z"
        added.lastRemaining = 29.8
        live.accounts.append(added)
        live.activeAccountId = "user_01NEW"
        live.activeAccountUpdatedAt = "2026-10-17T12:06:40.000Z"
        live.syncLegacyFields()
        XCTAssertTrue(AccountSync.adoptReconciled(&live, reconciled))
        XCTAssertEqual(Set(live.accounts.map(\.id)), ["user_01OLD", "user_01NEW"])
        XCTAssertEqual(live.activeAccountId, "user_01NEW")
        XCTAssertEqual(live.accounts.first { $0.id == "user_01NEW" }?.lastRemaining, 29.8)
        XCTAssertEqual(live.syncLastAt, "2026-10-17T12:06:00.000Z")
        XCTAssertEqual(live.cloudRevision, 4)
    }

    func testAdoptReconciledDropsAccountWhenTombstoneIsNewer() {
        var old = Account(id: "user_01OLD", label: "Old", token: "user_01OLD%3A%3Atok-old")
        old.syncUpdatedAt = "2026-10-17T12:00:00.000Z"
        var live = AppConfig.default
        live.accounts = [old]
        live.activeAccountId = "user_01OLD"
        live.syncLegacyFields()
        var reconciled = live
        reconciled.accounts = []
        reconciled.activeAccountId = ""
        reconciled.deletedAccounts = [DeletedAccount(id: "user_01OLD", deletedAt: "2026-10-17T12:08:00.000Z")]
        XCTAssertFalse(AccountSync.adoptReconciled(&live, reconciled))
        XCTAssertTrue(live.accounts.isEmpty)
        XCTAssertEqual(live.deletedAccounts.map(\.id), ["user_01OLD"])
    }

    func testTrimSnapshotKeepsNewestEvents() {
        let events = (0..<800).map { i in
            UsageEvent(id: "e\(i)", timestampMs: Int64((i + 1) * 1000), model: "opus", kind: "included", tokens: 1)
        }
        let snap = SyncSnapshot(
            version: 1,
            updatedAt: "2026-09-09T00:00:00.000Z",
            activeAccountId: "user_01A",
            usage: [SyncUsage(accountId: "user_01A", events: events)]
        )
        let trimmed = AccountSync.trimSnapshotForUpload(snap, budget: 4000)
        let kept = trimmed.usage?.first?.events ?? []
        XCTAssertFalse(kept.isEmpty)
        XCTAssertLessThan(AccountSync.usageRecordCount(trimmed), AccountSync.usageRecordCount(snap))
        XCTAssertEqual(kept.last?.id, "e799")
    }

    private func json(_ name: String) throws -> Any { try Fixtures.json(name) }
    private func num(_ value: Any?) -> Double? {
        if value == nil || value is NSNull { return nil }
        if let n = value as? NSNumber { return n.doubleValue }
        if let d = value as? Double { return d }
        return nil
    }
    private func int(_ value: Any?) -> Int? { num(value).map { Int($0.rounded()) } }
    private func bool(_ value: Any?) -> Bool {
        if let b = value as? Bool { return b }
        if let n = value as? NSNumber { return n.boolValue }
        return false
    }
    private func str(_ value: Any?) -> String { value as? String ?? "" }
    private func stringArray(_ value: Any?) -> [String] {
        if let arr = value as? [String] { return arr }
        if let arr = value as? [Any] { return arr.compactMap { $0 as? String } }
        return []
    }
}

final class PasswordLoginFixtureTests: XCTestCase {
    func testPasswordLoginCases() throws {
        let root = try json("password_login_cases.json") as! [String: Any]
        XCTAssertEqual(CursorPasswordLogin.loginURL, str(root["login_url"]))
        XCTAssertEqual(CursorPasswordLogin.timeoutSeconds, int(root["timeout_seconds"]))
        for row in root["sanitize_email"] as? [[String: Any]] ?? [] {
            XCTAssertEqual(CursorPasswordLogin.sanitizeEmail(str(row["input"])), str(row["output"]))
        }
        for row in root["default_label"] as? [[String: Any]] ?? [] {
            XCTAssertEqual(CursorPasswordLogin.defaultLabel(str(row["email"]), existing: str(row["existing"])), str(row["output"]))
        }
        for row in root["cookies"] as? [[String: Any]] ?? [] {
            let cookies = (row["cookies"] as? [[String: Any]] ?? []).map {
                (str($0["name"]), str($0["value"]))
            }
            XCTAssertEqual(CursorPasswordLogin.tokenFromCookies(cookies) ?? "", str(row["token"]), str(row["name"]))
        }
        let auto = root["autofill"] as! [String: Any]
        let script = CursorPasswordLogin.autofillScript(email: str(auto["email"]), password: str(auto["password"]))
        for needle in auto["script_contains"] as? [String] ?? [] {
            XCTAssertTrue(script.contains(needle), needle)
        }
        for row in root["parse_paste"] as? [[String: Any]] ?? [] {
            let name = str(row["name"])
            let got = CursorAccountPaste.parse(str(row["text"]))
            let expected = row["items"] as? [[String: Any]] ?? []
            XCTAssertEqual(got.count, expected.count, name)
            for (actual, want) in zip(got, expected) {
                XCTAssertEqual(actual.kind, str(want["kind"]), name)
                if want["email"] != nil {
                    XCTAssertEqual(actual.email, str(want["email"]), name)
                }
                if want["password"] != nil {
                    XCTAssertEqual(actual.password, str(want["password"]), name)
                }
                if want["token"] != nil {
                    XCTAssertEqual(actual.token, str(want["token"]), name)
                }
                if want["message"] != nil {
                    XCTAssertEqual(actual.message, str(want["message"]), name)
                }
            }
        }
        let link = root["login_link"] as! [String: Any]
        XCTAssertEqual(CursorPasswordLogin.codeChallenge(str(link["verifier"])), str(link["challenge"]))
        XCTAssertEqual(CursorPasswordLogin.loginDeepURL(uuid: str(link["uuid"]), verifier: str(link["verifier"])), str(link["login_url"]))
        XCTAssertFalse(str(link["login_url"]).contains(str(link["verifier"])))
        XCTAssertEqual(CursorPasswordLogin.pollURL, str(link["poll_url"]))
        for row in root["callback"] as? [[String: Any]] ?? [] {
            XCTAssertEqual(CursorPasswordLogin.tokenFromCallback(str(row["input"])), str(row["token"]), str(row["name"]))
        }
        for row in root["poll"] as? [[String: Any]] ?? [] {
            var payload: [String: Any] = [:]
            if let access = row["accessToken"] as? String { payload["accessToken"] = access }
            if let access = row["access_token"] as? String { payload["access_token"] = access }
            XCTAssertEqual(CursorPasswordLogin.tokenFromPoll(payload), str(row["token"]), str(row["name"]))
        }
        for row in root["profiles"] as? [[String: Any]] ?? [] {
            let name = str(row["name"])
            if row["email"] != nil || row["account_id"] != nil {
                XCTAssertEqual(
                    CursorPasswordLogin.profileKey(email: str(row["email"]), accountId: str(row["account_id"])),
                    str(row["key"]),
                    name
                )
            }
            if row["new_id"] == nil { continue }
            var index: [String: String] = [:]
            if let raw = row["index"] as? [String: Any] {
                for (key, value) in raw { index[key] = str(value) }
            }
            let assigned = CursorPasswordLogin.assignProfile(index, key: str(row["key"]), newId: str(row["new_id"]))
            XCTAssertEqual(assigned.profileId, str(row["profile_id"]), name)
            XCTAssertEqual(assigned.index[str(row["key"])] ?? "", str(row["stored"]), name)
        }
    }

    private func json(_ name: String) throws -> Any { try Fixtures.json(name) }
    private func int(_ value: Any?) -> Int? {
        if let n = value as? NSNumber { return n.intValue }
        if let d = value as? Double { return Int(d) }
        return nil
    }
    private func str(_ value: Any?) -> String { value as? String ?? "" }
}

final class InstanceLockTests: XCTestCase {
    func testLooksLikeOurExecutable() {
        XCTAssertTrue(InstanceLock.looksLikeOurExecutable("/Applications/CursorRemain.app/Contents/MacOS/CursorRemain"))
        XCTAssertTrue(InstanceLock.looksLikeOurExecutable("/Users/me/Downloads/CursorRemain.app/Contents/MacOS/CursorRemain"))
        XCTAssertTrue(InstanceLock.looksLikeOurExecutable("/tmp/CursorRemain"))
        XCTAssertTrue(InstanceLock.looksLikeOurExecutable("/Applications/CursorTokenTray.app/Contents/MacOS/CursorTokenTray"))
        XCTAssertTrue(InstanceLock.looksLikeOurExecutable("/Users/me/Downloads/CursorTokenTray.app/Contents/MacOS/CursorTokenTray"))
        XCTAssertTrue(InstanceLock.looksLikeOurExecutable("/tmp/CursorTokenTray"))
        XCTAssertFalse(InstanceLock.looksLikeOurExecutable("/usr/bin/python3"))
        XCTAssertFalse(InstanceLock.looksLikeOurExecutable("/Applications/Safari.app/Contents/MacOS/Safari"))
        XCTAssertFalse(InstanceLock.looksLikeOurExecutable(""))
    }

    func testAcquireReplacingStaleWhenUnlocked() {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer {
            InstanceLock.release(directory: dir)
            try? FileManager.default.removeItem(at: dir)
        }
        XCTAssertTrue(InstanceLock.acquireReplacingStale(directory: dir))
    }
}

final class InstanceIpcTests: XCTestCase {
    func testLaunchActionPrefersReportThenSettings() {
        XCTAssertEqual(InstanceIpc.launchAction(from: ["CursorRemain", "--report"]), .report)
        XCTAssertEqual(InstanceIpc.launchAction(from: ["CursorRemain", "--settings"]), .settings)
        XCTAssertEqual(InstanceIpc.launchAction(from: ["--Report", "--settings"]), .report)
        XCTAssertEqual(InstanceIpc.launchAction(from: ["--SETTINGS"]), .settings)
        XCTAssertNil(InstanceIpc.launchAction(from: ["CursorRemain"]))
        XCTAssertNil(InstanceIpc.launchAction(from: ["--compare"]))
        XCTAssertEqual(InstanceIpc.notificationName, "cn.harker.CursorRemain.open")
        XCTAssertEqual(InstanceIpc.actionKey, "action")
    }
}

final class CursorAuthTests: XCTestCase {
    func testJwtTypeDistinguishesSessionAndWeb() throws {
        let session = try jwt(["sub": "auth0|user_01SESS", "type": "session"])
        let web = try jwt(["sub": "auth0|user_01WEB", "type": "web", "workosSessionId": "wos_x"])
        XCTAssertEqual(Token.jwtType(session), "session")
        XCTAssertEqual(Token.jwtType(web), "web")
        XCTAssertTrue(Token.canWriteToCursor(session))
        XCTAssertFalse(Token.canWriteToCursor(web))
        XCTAssertTrue(Token.canWriteToCursor("user_01SESS%3A%3A" + session))
        XCTAssertFalse(Token.canWriteToCursor("not-a-jwt-token-value"))
    }

    func testBuildValuesRefusesWebAndWritesSessionKeys() throws {
        let web = try jwt(["sub": "auth0|user_01WEB", "type": "web"])
        let refused = CursorAuth.buildValues(token: web)
        XCTAssertNil(refused.values)
        XCTAssertTrue(refused.error.contains("浏览器 Cookie"))

        let session = try jwt(["sub": "auth0|user_01SESS", "type": "session"])
        let built = CursorAuth.buildValues(
            token: "user_01SESS::" + session,
            email: "work@example.com",
            membershipType: "Pro",
            displayName: "工作号"
        )
        let values = try XCTUnwrap(built.values)
        XCTAssertEqual(values["cursorAuth/accessToken"], session)
        XCTAssertEqual(values["cursorAuth/refreshToken"], session)
        XCTAssertEqual(values["glass.lastSignedInAuthId"], "auth0|user_01SESS")
        XCTAssertEqual(values["cursorAuth/cachedEmail"], "work@example.com")
        XCTAssertEqual(values["cursorAuth/cachedSignUpType"], "Auth_0")
        XCTAssertEqual(values["cursorAuth/stripeMembershipType"], "pro")
        XCTAssertEqual(values["cursorAuth/stripeSubscriptionStatus"], "active")
        XCTAssertTrue(values["cursorAuth/cachedScopedProfile"]?.contains("工作号") == true)
    }

    func testStripePlanMapsLabels() {
        XCTAssertEqual(CursorAuth.stripePlan("Free").membership, "free")
        XCTAssertEqual(CursorAuth.stripePlan("Free").status, "unpaid")
        XCTAssertEqual(CursorAuth.stripePlan("Pro+").membership, "pro_plus")
        XCTAssertEqual(CursorAuth.stripePlan("Ultra").status, "active")
    }

    func testWriteIsSurgicalAndBacksUp() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let db = dir.appendingPathComponent("state.vscdb")
        try seedDb(db, items: [
            "cursorAuth/accessToken": "old-token",
            "cursorAuth/cachedEmail": "old@example.com",
            "cursorAuth/onboardingDate": "2024-01-01T00:00:00.000Z",
            "cursorAuth/cachedAccessToken": "old-cached",
            "mcpOAuth.secret.demo": "keep-secret",
            "theme": "dark",
        ], kv: ("chat-1", "transcript"))
        XCTAssertEqual(readKv(db), "transcript", "seed must keep cursorDiskKV")

        let session = try jwt(["sub": "auth0|user_01SESS", "type": "session"])
        let built = CursorAuth.buildValues(token: session, email: "new@example.com", membershipType: "free", displayName: "新号")
        let values = try XCTUnwrap(built.values)
        let result = CursorAuth.writeValues(dbPath: db, values: values, backup: true)
        XCTAssertTrue(result.ok, result.message)
        let backup = URL(fileURLWithPath: try XCTUnwrap(result.backupPath))
        XCTAssertEqual(CursorAuth.readValues(dbPath: backup)["cursorAuth/accessToken"], "old-token")

        let got = readAll(db)
        XCTAssertEqual(got["cursorAuth/accessToken"], session)
        XCTAssertEqual(got["cursorAuth/refreshToken"], session)
        XCTAssertEqual(got["cursorAuth/cachedAccessToken"], session)
        XCTAssertEqual(got["cursorAuth/cachedEmail"], "new@example.com")
        XCTAssertEqual(got["cursorAuth/onboardingDate"], "2024-01-01T00:00:00.000Z")
        XCTAssertEqual(got["mcpOAuth.secret.demo"], "keep-secret")
        XCTAssertEqual(got["theme"], "dark")
        XCTAssertEqual(readKv(db), "transcript")
    }

    func testApplyRefusesWhenStillRunningAndWritesWhenClosed() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let db = dir.appendingPathComponent("state.vscdb")
        try seedDb(db, items: ["cursorAuth/accessToken": "old"])
        let install = CursorInstall(name: "Cursor", stateDb: db)
        let session = try jwt(["sub": "auth0|user_01SESS", "type": "session"])

        let stillRunning = CursorAuth.apply(
            token: session,
            closeIfRunning: true,
            relaunch: true,
            installs: [install],
            isRunning: { _ in true },
            requestClose: { _ in true },
            waitGone: { _ in false },
            launch: { _ in XCTFail("must not launch"); return false },
            write: { _, _, _ in
                XCTFail("must not write")
                return CursorAuthApplyResult(ok: false, message: "must not write")
            }
        )
        XCTAssertFalse(stillRunning.ok)
        XCTAssertTrue(stillRunning.message.contains("没有退出"))
        XCTAssertEqual(CursorAuth.readValues(dbPath: db)["cursorAuth/accessToken"], "old")

        let ok = CursorAuth.apply(
            token: session,
            email: "a@b.c",
            membershipType: "Pro",
            displayName: "A",
            closeIfRunning: true,
            relaunch: true,
            installs: [install],
            isRunning: { _ in false },
            requestClose: { _ in XCTFail("must not close"); return false },
            waitGone: { _ in true },
            launch: { _ in true }
        )
        XCTAssertTrue(ok.ok, ok.message)
        XCTAssertTrue(ok.relaunched)
        XCTAssertEqual(CursorAuth.readValues(dbPath: db)["cursorAuth/accessToken"], session)
        XCTAssertTrue(ok.message.contains("已重新打开"))
    }

    private func jwt(_ payload: [String: String]) throws -> String {
        let header = try b64url(["alg": "none"])
        let body = try b64url(payload)
        return "\(header).\(body).sig"
    }

    private func b64url(_ obj: [String: String]) throws -> String {
        let data = try JSONSerialization.data(withJSONObject: obj)
        return data.base64EncodedString()
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
            .trimmingCharacters(in: CharacterSet(charactersIn: "="))
    }

    private let sqliteTransient = unsafeBitCast(-1, to: sqlite3_destructor_type.self)

    private func bindText(_ stmt: OpaquePointer?, _ index: Int32, _ value: String) {
        value.withCString { sqlite3_bind_text(stmt, index, $0, -1, sqliteTransient) }
    }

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
            bindText(stmt, 1, k)
            bindText(stmt, 2, v)
            XCTAssertEqual(sqlite3_step(stmt), SQLITE_DONE)
        }
        if let kv {
            let sql = "INSERT INTO cursorDiskKV(key, value) VALUES ('\(kv.0)', '\(kv.1)');"
            XCTAssertEqual(sqlite3_exec(db, sql, nil, nil, nil), SQLITE_OK, "seed cursorDiskKV")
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

    private func readKv(_ path: URL) -> String {
        var db: OpaquePointer?
        guard sqlite3_open_v2(path.path, &db, SQLITE_OPEN_READONLY, nil) == SQLITE_OK else { return "" }
        defer { sqlite3_close(db) }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT value FROM cursorDiskKV WHERE key = 'chat-1'", -1, &stmt, nil) == SQLITE_OK else { return "" }
        defer { sqlite3_finalize(stmt) }
        if sqlite3_step(stmt) == SQLITE_ROW {
            return sqlite3_column_text(stmt, 0).map { String(cString: $0) } ?? ""
        }
        return ""
    }
}

final class SparklineGeometryTests: XCTestCase {
    func testFixedPercentScale() {
        let range = SparklineGeometry.range([50, 50, 50])
        XCTAssertEqual(range.min, 0)
        XCTAssertEqual(range.max, 100)
        let pts = SparklineGeometry.points([10, 90], width: 100, height: 40)
        XCTAssertEqual(pts.count, 2)
        XCTAssertEqual(pts[0].x, 0, accuracy: 0.001)
        XCTAssertEqual(pts[1].x, 100, accuracy: 0.001)
        XCTAssertEqual(pts[0].y, 36, accuracy: 0.001)
        XCTAssertEqual(pts[1].y, 4, accuracy: 0.001)
        XCTAssertGreaterThan(pts[0].y, pts[1].y)
    }

    func testTimeProportionalLayout() {
        let now = 1_800_000_000.0
        let points = [
            HistoryPoint(ts: now - 7 * 86_400, remaining: 80),
            HistoryPoint(ts: now - 3.5 * 86_400, remaining: 60),
            HistoryPoint(ts: now, remaining: 40),
        ]
        let plot = SparklineGeometry.layout(points, width: 200, height: 40, nowTs: now)
        XCTAssertEqual(plot.points.count, 3)
        XCTAssertEqual(plot.points[0].x, 0, accuracy: 0.001)
        XCTAssertEqual(plot.points[1].x, 100, accuracy: 0.001)
        XCTAssertEqual(plot.points[2].x, 200, accuracy: 0.001)
        XCTAssertEqual(plot.points[0].y, SparklineGeometry.yAt(80, height: 40), accuracy: 0.001)
        XCTAssertEqual(plot.points[2].y, SparklineGeometry.yAt(40, height: 40), accuracy: 0.001)
        XCTAssertGreaterThan(plot.points[2].y, plot.points[0].y)
        XCTAssertNil(plot.reset)
        XCTAssertEqual(SparklineGeometry.hitIndex(plot.points, x: 100), 1)
    }

    func testResetFromJumpAndCycleStart() {
        let now = 1_800_000_000.0
        let dropThenReset = [
            HistoryPoint(ts: now - 5 * 86_400, remaining: 22),
            HistoryPoint(ts: now - 3 * 86_400, remaining: 8),
            HistoryPoint(ts: now - 2 * 86_400, remaining: 95),
            HistoryPoint(ts: now, remaining: 88),
        ]
        let jumped = SparklineGeometry.layout(dropThenReset, width: 140, height: 40, nowTs: now)
        XCTAssertEqual(jumped.reset?.index, 2)
        XCTAssertEqual(jumped.reset?.remaining ?? 0, 95, accuracy: 0.001)

        let cycleStart = now - 2 * 86_400
        let fromCycle = SparklineGeometry.layout(dropThenReset, width: 140, height: 40, nowTs: now, cycleStartTs: cycleStart)
        XCTAssertEqual(fromCycle.reset?.index, -1)
        XCTAssertEqual(fromCycle.reset?.ts ?? 0, cycleStart, accuracy: 0.001)
        XCTAssertEqual(fromCycle.reset?.x ?? 0, 84, accuracy: 0.5)

        let flat = SparklineGeometry.layout(
            [HistoryPoint(ts: now - 86_400, remaining: 81), HistoryPoint(ts: now, remaining: 80)],
            width: 100,
            height: 40,
            nowTs: now
        )
        XCTAssertNil(flat.reset)
        XCTAssertEqual(flat.points[0].x, 0, accuracy: 0.001)
        XCTAssertEqual(flat.points[1].x, 100, accuracy: 0.001)

        let shortSpan = SparklineGeometry.layout(
            [
                HistoryPoint(ts: now - 1.15 * 86_400, remaining: 85.3),
                HistoryPoint(ts: now, remaining: 80.1),
            ],
            width: 200,
            height: 40,
            nowTs: now,
            cycleStartTs: now - 7 * 86_400
        )
        XCTAssertNil(shortSpan.reset)
        XCTAssertEqual(shortSpan.points[0].x, 0, accuracy: 0.001)
        XCTAssertEqual(shortSpan.points[1].x, 200, accuracy: 0.001)
        XCTAssertEqual(
            SparklineGeometry.axisStartLabel(t0: shortSpan.t0, t1: shortSpan.t1),
            SparklineGeometry.formatAxisDay(now - 1.15 * 86_400)
        )
        XCTAssertNotEqual(
            SparklineGeometry.axisStartLabel(t0: shortSpan.t0, t1: shortSpan.t1),
            SparklineCopy.axisStart
        )
        XCTAssertEqual(SparklineGeometry.axisStartLabel(t0: now - 7 * 86_400, t1: now), SparklineCopy.axisStart)
        XCTAssertLessThan(SparklineGeometry.ribbonOffset(40), 40)
    }

    func testCaptionAndHoverCopy() {
        XCTAssertEqual(SparklineGeometry.caption(pointCount: 0, dailyAvg: nil, current: nil), SparklineCopy.emptyHint)
        XCTAssertEqual(SparklineGeometry.caption(pointCount: 1, dailyAvg: nil, current: 80), SparklineCopy.emptyHint)
        XCTAssertEqual(SparklineGeometry.caption(pointCount: 3, dailyAvg: 0, current: 80), SparklineCopy.flat)
        XCTAssertEqual(SparklineGeometry.caption(pointCount: 3, dailyAvg: 0.04, current: 80), SparklineCopy.flat)
        XCTAssertEqual(SparklineGeometry.caption(pointCount: 2, dailyAvg: nil, current: 80), "当前 80%")
        XCTAssertEqual(SparklineGeometry.caption(pointCount: 4, dailyAvg: 1.5, current: 80.7), "日均约 −1.5% · 当前 80.7%")
        XCTAssertEqual(SparklineGeometry.formatPercent(85), "85%")
        XCTAssertEqual(SparklineGeometry.formatPercent(80.74), "80.7%")

        let ts = Date(timeIntervalSince1970: DateComponents(
            calendar: Calendar(identifier: .gregorian),
            timeZone: TimeZone(secondsFromGMT: 0),
            year: 2026, month: 9, day: 12, hour: 14, minute: 20
        ).date!.timeIntervalSince1970)
        let unix = ts.timeIntervalSince1970
        let stamp = SparklineGeometry.formatLocalStamp(unix)
        let cal = Calendar.current
        let expected = String(
            format: "%d月%d日 %02d:%02d",
            cal.component(.month, from: ts),
            cal.component(.day, from: ts),
            cal.component(.hour, from: ts),
            cal.component(.minute, from: ts)
        )
        XCTAssertEqual(stamp, expected)
        XCTAssertEqual(SparklineGeometry.formatHover(ts: unix, remaining: 83.4), "\(stamp) · 剩余 83.4%")
        XCTAssertEqual(SparklineGeometry.formatHover(ts: unix, remaining: 83.4, previous: 84.6), "\(stamp) · 剩余 83.4%（−1.2%）")
        XCTAssertEqual(SparklineGeometry.formatHover(ts: unix, remaining: 95, previous: 25), "\(stamp) · 剩余 95.0%（+70.0%）")

        let now = 1_800_000_000.0
        XCTAssertEqual(SparklineGeometry.trendSummary(points: [], dailyAvg: nil, current: 80, nowTs: now), SparklineCopy.emptyHint)
        XCTAssertEqual(SparklineGeometry.windowLabel(spanSeconds: 1.15 * 86_400), "近 1 日")
        XCTAssertEqual(SparklineGeometry.windowLabel(spanSeconds: 1.6 * 86_400), "近 2 日")
        XCTAssertEqual(SparklineGeometry.windowLabel(spanSeconds: 7 * 86_400), "近 7 日")
        let shortHist = [
            HistoryPoint(ts: now - 1.15 * 86_400, remaining: 85.3),
            HistoryPoint(ts: now, remaining: 80.1),
        ]
        XCTAssertEqual(
            SparklineGeometry.trendSummary(points: shortHist, dailyAvg: 4.6, current: 79.9, nowTs: now),
            "近 1 日用掉 5.4%"
        )
        let weekHist = [
            HistoryPoint(ts: now - 7 * 86_400, remaining: 85),
            HistoryPoint(ts: now, remaining: 80.7),
        ]
        XCTAssertEqual(
            SparklineGeometry.trendSummary(points: weekHist, dailyAvg: 1.5, current: 80.7, nowTs: now),
            "近 7 日用掉 4.3%"
        )
        XCTAssertEqual(
            SparklineGeometry.trendSummary(points: weekHist, dailyAvg: 0.02, current: 84.98, nowTs: now),
            "近 7 日几乎没消耗"
        )
        XCTAssertEqual(
            SparklineGeometry.trendSummary(
                points: [HistoryPoint(ts: now - 86_400, remaining: 70), HistoryPoint(ts: now, remaining: 80)],
                dailyAvg: nil,
                current: 80,
                nowTs: now
            ),
            "近 1 日剩余回升了 10%"
        )
    }
}

final class DoubaoQuotaFixtureTests: XCTestCase {
    private func num(_ value: Any?) -> Double? {
        if let n = value as? NSNumber { return n.doubleValue }
        if let d = value as? Double { return d }
        if let s = value as? String { return Double(s) }
        return nil
    }

    private func text(_ value: Any?) -> String { value as? String ?? "" }

    private func flag(_ value: Any?) -> Bool { value as? Bool ?? false }

    func testQuotaCases() throws {
        let root = try XCTUnwrap(try json("doubao_quota_cases.json") as? [[String: Any]])
        for cse in root {
            let name = cse["name"] as? String ?? "?"
            let payload = try JSONValue.parse(JSONSerialization.data(withJSONObject: cse["payload"] as Any))
            let result = UsageParser.parseDoubaoQuota(payload)
            let expected = cse["expected"] as? [String: Any] ?? [:]
            if let errorText = expected["error_contains"] as? String {
                let message = result.error ?? ""
                XCTAssertTrue(message.contains(errorText), "\(name): \(message)")
                XCTAssertEqual(result.authError, flag(expected["auth_error"]), name)
                XCTAssertNil(result.snapshot, name)
                continue
            }
            let snap = try XCTUnwrap(result.snapshot, name)
            XCTAssertEqual(snap.usedPercent, try XCTUnwrap(num(expected["used_percent"])), accuracy: 0.0001, name)
            XCTAssertEqual(snap.remainingPercent, try XCTUnwrap(num(expected["remaining_percent"])), accuracy: 0.0001, name)
            XCTAssertEqual(snap.membershipType, text(expected["membership_type"]), name)
            XCTAssertEqual(snap.billingMode, "percent", name)
            let wanted = try XCTUnwrap(expected["windows"] as? [[String: Any]], name)
            XCTAssertEqual(snap.windows.count, wanted.count, name)
            for (window, want) in zip(snap.windows, wanted) {
                XCTAssertEqual(window.key, text(want["key"]), name)
                XCTAssertEqual(window.label, text(want["label"]), "\(name).\(window.key)")
                XCTAssertEqual(window.usedPercent, try XCTUnwrap(num(want["used_percent"])), accuracy: 0.0001, name)
                XCTAssertEqual(window.lessThanOnePercent, flag(want["less_than_one_percent"]), name)
                XCTAssertEqual(window.exhausted, flag(want["exhausted"]), name)
                XCTAssertEqual(window.unlimited, flag(want["unlimited"]), name)
                XCTAssertEqual(window.resetAt, want["reset_at"] as? String, "\(name).\(window.key).reset")
                if let count = want["count"] as? Int {
                    XCTAssertEqual(window.count, count, "\(name).\(window.key).count")
                }
            }
        }
    }

    func testFormatCases() throws {
        let root = try XCTUnwrap(try json("doubao_format_cases.json") as? [String: Any])
        for row in try XCTUnwrap(root["window_text"] as? [[String: Any]]) {
            let window = try XCTUnwrap(row["window"] as? [String: Any])
            XCTAssertEqual(
                UsageParser.doubaoWindowText(UsageParser.windowFromRust(window)),
                text(row["output"])
            )
        }
        for row in try XCTUnwrap(root["reset_text"] as? [[String: Any]]) {
            let window = UsageParser.windowFromRust(try XCTUnwrap(row["window"] as? [String: Any]))
            let now = try XCTUnwrap(AccountSync.parseIso(text(row["now"])))
            XCTAssertEqual(UsageParser.doubaoResetText(window, now: now), text(row["output"]))
        }
        for row in try XCTUnwrap(root["cookie_normalize"] as? [[String: Any]]) {
            XCTAssertEqual(DoubaoCredentials.normalize(text(row["input"])), text(row["output"]))
        }
        for row in try XCTUnwrap(root["provider"] as? [[String: Any]]) {
            XCTAssertEqual(AccountProvider.sanitize(text(row["input"])), text(row["output"]))
        }
        for row in try XCTUnwrap(root["identity"] as? [[String: Any]]) {
            let payload = try JSONValue.parse(JSONSerialization.data(withJSONObject: row["payload"] as Any))
            let accountId = DoubaoCredentials.accountId(payload: payload, cookie: text(row["cookie"]))
            XCTAssertEqual(accountId, text(row["account_id"]), text(row["name"]))
        }
    }

    func testDoubaoAccountName() throws {
        let root = try XCTUnwrap(try json("doubao_account_name_cases.json") as? [[String: Any]])
        for cse in root {
            XCTAssertEqual(
                UsageParser.doubaoAccountName(html: text(cse["html"])),
                text(cse["expected"]),
                text(cse["name"])
            )
        }
    }

    func testDoubaoAccountAvatar() throws {
        let root = try XCTUnwrap(try json("doubao_account_avatar_cases.json") as? [[String: Any]])
        for cse in root {
            XCTAssertEqual(
                UsageParser.doubaoAccountAvatar(html: text(cse["html"])),
                text(cse["expected"]),
                text(cse["name"])
            )
        }
    }

    func testDoubaoAccountUserId() throws {
        let root = try XCTUnwrap(try json("doubao_account_user_id_cases.json") as? [[String: Any]])
        for cse in root {
            XCTAssertEqual(
                UsageParser.doubaoAccountUserId(html: text(cse["html"])),
                text(cse["expected"]),
                text(cse["name"])
            )
        }
        XCTAssertEqual(DoubaoCredentials.accountId(userId: "4088413765786299"), "doubao_4ad45098c25b0752")
    }

    func testUpsertDoubaoAccountMigratesLegacyIdToCanonicalId() throws {
        var cfg = AppConfig.default
        let legacy = "doubao_7761cd21c2e98bdc"
        let canonical = "doubao_4ad45098c25b0752"
        _ = try cfg.upsertDoubaoAccount(cookie: "sessionid=old; uid_tt=111", existingId: legacy, activate: true)
        XCTAssertEqual(cfg.accounts.filter(\.isDoubao).map(\.id), [legacy])
        let (acc, created) = try cfg.upsertDoubaoAccount(
            cookie: "sessionid=new; uid_tt=222",
            existingId: legacy,
            canonicalId: canonical,
            activate: true
        )
        XCTAssertFalse(created)
        XCTAssertEqual(acc.id, canonical)
        XCTAssertEqual(acc.token, "sessionid=new; uid_tt=222")
        XCTAssertEqual(cfg.accounts.filter(\.isDoubao).map(\.id), [canonical])
        XCTAssertEqual(cfg.activeDoubaoAccountId, canonical)
    }
}

final class DoubaoUsageFixtureTests: XCTestCase {
    func testUsageTimelineCases() throws {
        let root = try XCTUnwrap(try json("doubao_usage_cases.json") as? [[String: Any]])
        for cse in root {
            let name = cse["name"] as? String ?? "?"
            let category = cse["category"] as? Int ?? 3
            let parsed = try XCTUnwrap(RustCore.call("parse_doubao_usage_timeline", [
                "payload": cse["payload"] as Any,
                "category": category,
            ]) as? [String: Any], name)
            if name == "chat_and_image_entries" {
                XCTAssertEqual(parsed["ok"] as? Bool, true, name)
                XCTAssertEqual(parsed["has_more"] as? Bool, true, name)
                XCTAssertEqual(parsed["next_cursor"] as? String, "v4.next-page", name)
                let entries = try XCTUnwrap(parsed["entries"] as? [[String: Any]], name)
                XCTAssertEqual(entries.count, 2, name)
                XCTAssertEqual(entries[0]["id"] as? String, "D1#chat-1")
                XCTAssertEqual(entries[0]["kind"] as? String, "chat")
                XCTAssertEqual(entries[0]["title"] as? String, "帮我把 这段文字 润色一下")
                XCTAssertEqual(entries[0]["source_name"] as? String, "豆包订阅")
                XCTAssertEqual(entries[1]["kind"] as? String, "image")
                XCTAssertEqual(entries[1]["model"] as? String, "Seedream 5.5")
                XCTAssertEqual(entries[1]["category"] as? Int, 7)
                XCTAssertEqual(entries[1]["source_name"] as? String, "活动赠送")
                XCTAssertEqual(entries[1]["cost_text"] as? String, "28.07")
            } else if name == "login_expired" {
                XCTAssertEqual(parsed["ok"] as? Bool, false, name)
                XCTAssertEqual(parsed["auth_error"] as? Bool, true, name)
            } else if name == "empty_entries" {
                XCTAssertEqual(parsed["ok"] as? Bool, true, name)
                let entries = try XCTUnwrap(parsed["entries"] as? [[String: Any]], name)
                XCTAssertTrue(entries.isEmpty, name)
            } else {
                XCTAssertEqual(parsed["ok"] as? Bool, false, name)
            }
        }
    }

    func testUsageDetailsSyncEnvelopeAndMerge() throws {
        let fm = FileManager.default
        let dir = fm.temporaryDirectory.appendingPathComponent("cremain-doubao-usage-" + UUID().uuidString)
        let dir2 = fm.temporaryDirectory.appendingPathComponent("cremain-doubao-usage-b-" + UUID().uuidString)
        defer {
            try? fm.removeItem(at: dir)
            try? fm.removeItem(at: dir2)
        }
        var cfg = AppConfig.default
        let (acc, _) = try cfg.upsertDoubaoAccount(cookie: "sessionid=abc123; uid_tt=87654321", membershipType: "高级", remaining: 80)
        let now = Int64(Date().timeIntervalSince1970 * 1000)
        let records = [
            DoubaoUsageRecord(id: "img-1", timestampMs: now - 60_000, model: "Seedream 5.5", title: "生成一张蓝色图标",
                              kind: "image", sourceCode: "activity", sourceName: "活动赠送", costText: "28.07", category: 7),
            DoubaoUsageRecord(id: "chat-1", timestampMs: now - 120_000, model: "DeepSeek V4.1 Flash", title: "润色文字",
                              kind: "chat", sourceCode: "task_order_free", sourceName: "豆包订阅", costText: "0.5",
                              originalCostText: "12.95", discountText: "小额免费", category: 3),
        ]
        XCTAssertTrue(DoubaoUsageStore.mergeIntoFile(records.map(\.dict), accountId: acc.id, directory: dir, nowMs: now))
        XCTAssertEqual(DoubaoUsageStore.load(accountId: acc.id, directory: dir).count, 2)
        XCTAssertFalse(DoubaoUsageStore.mergeIntoFile(records.map(\.dict), accountId: acc.id, directory: dir, nowMs: now))

        let snap = AccountSync.snapshotFromConfig(cfg, directory: dir)
        XCTAssertTrue(snap.accounts.isEmpty)
        let rows = try XCTUnwrap(snap.doubaoUsage)
        XCTAssertEqual(rows.count, 1)
        XCTAssertEqual(rows[0].records.count, 2)
        XCTAssertEqual(AccountSync.usageRecordCount(snap), 2)
        XCTAssertTrue(AccountSync.canonicalJSON(snap).contains("doubao_usage"))
        XCTAssertTrue(AccountSync.snapshotIdentity(snap).contains("Seedream 5.5") || !AccountSync.snapshotIdentity(snap).isEmpty)

        let envelope = try AccountSync.encryptEnvelope(snap, passphrase: "a-very-long-sync-passphrase-123")
        XCTAssertEqual(envelope["format"] as? String, AccountSync.formatV2)
        let remote = try AccountSync.decryptEnvelope(envelope, passphrase: "a-very-long-sync-passphrase-123")
        XCTAssertEqual(remote.doubaoUsage?.first?.records.first(where: { $0.id == "img-1" })?.model, "Seedream 5.5")
        XCTAssertEqual(remote.doubaoUsage?.first?.records.first(where: { $0.id == "img-1" })?.kind, "image")

        let merged = AccountSync.mergeSnapshots(snap, remote)
        XCTAssertEqual(merged.doubaoUsage?.first?.records.count, 2)

        var cfg2 = AppConfig.default
        _ = try cfg2.upsertDoubaoAccount(cookie: "sessionid=abc123; uid_tt=87654321", membershipType: "高级", remaining: 80)
        XCTAssertTrue(AccountSync.applySnapshotToConfig(&cfg2, remote, directory: dir2))
        XCTAssertEqual(DoubaoUsageStore.load(accountId: acc.id, directory: dir2).count, 2)
    }

    func testUsageDetailsTrimKeepsNewest() {
        let now = Int64(Date().timeIntervalSince1970 * 1000)
        let records = (0..<30).map { i in
            DoubaoUsageRecord(id: "r\(i)", timestampMs: now - Int64(i) * 60_000, model: "Seedream 5.5",
                              title: "生成图片 \(i)", kind: "image", sourceName: "活动赠送", costText: "28.07", category: 7)
        }
        var snap = SyncSnapshot()
        snap.doubaoUsage = [SyncDoubaoUsage(accountId: "doubao_test", label: "测试", records: records)]
        let trimmed = AccountSync.trimSnapshotForUpload(snap, budget: 3000)
        let rows = trimmed.doubaoUsage ?? []
        let kept = rows.reduce(0) { $0 + $1.records.count }
        XCTAssertGreaterThanOrEqual(kept, 1)
        XCTAssertLessThan(kept, 30)
        XCTAssertTrue(rows.flatMap(\.records).contains { $0.id == "r0" })
        XCTAssertFalse(rows.flatMap(\.records).contains { $0.id == "r29" })
    }
}
