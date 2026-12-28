import Foundation

/// 为桌面端内嵌的「用量明细」Web 页面构建本机快照。
/// 结构与 Web 服务端 `/api/snapshot` 及 `web/build_local_snapshot.py` 保持一致，
/// 额外带 `desktop: true` 让页面进入桌面桥接模式（隐藏登录、显示同步按钮、CSV 交原生保存）。
public enum WebReportSnapshot {
    public static func build(config: AppConfig, directory: URL? = nil, date: Date = Date()) -> [String: Any] {
        let accounts = config.cursorAccounts
        let accountIds = Set(accounts.map(\.id))
        let activeId = accountIds.contains(config.activeAccountId)
            ? config.activeAccountId
            : (accounts.first?.id ?? "")
        let stamp = iso8601(date)

        var usage: [[String: Any]] = []
        for acc in accounts {
            let events = UsageEvents.load(accountId: acc.id, teamScope: false, directory: directory).map(eventDict)
            let teamEvents = UsageEvents.load(accountId: acc.id, teamScope: true, directory: directory).map(eventDict)
            usage.append([
                "account_id": acc.id,
                "events": events,
                "team_events": teamEvents,
            ])
        }

        var settings: [String: Any] = [
            "monthly_plan_usd": config.monthlyPlanUsd,
            "usd_cny_rate": config.usdCnyRate,
            "actual_cny": config.actualCny,
        ]
        // 与旧版本地快照保持一致：缺省字段补 0，避免页面拿到 null
        if config.monthlyPlanUsd == 0 { settings["monthly_plan_usd"] = 0 }
        if config.actualCny == 0 { settings["actual_cny"] = 0 }

        let doubaoUsage: [[String: Any]] = DoubaoUsageStore.rows(config: config, directory: directory).map { row in
            [
                "account_id": row.accountId,
                "label": row.label,
                "records": row.records.map(\.dict),
            ]
        }
        let doubaoAccounts: [[String: Any]] = config.doubaoAccounts.map { acc in
            [
                "id": acc.id,
                "label": acc.displayLabel,
                "membership_type": acc.membershipType,
                "last_remaining": acc.lastRemaining.map { $0 as Any } ?? NSNull(),
                "available_points": acc.availablePoints.map { $0 as Any } ?? NSNull(),
                "quota_details": acc.quotaDetails.map(\.dict),
                "usage_updated_at": acc.usageUpdatedAt,
                "last_error": acc.lastError,
                "has_token": !acc.token.trimmingCharacters(in: .whitespaces).isEmpty,
            ]
        }

        return [
            "revision": 0,
            "updated_at": stamp,
            "fetched_at": stamp,
            "active_account_id": activeId,
            "accounts": accounts.map(accountDict),
            "settings": settings,
            "usage": usage,
            "doubao_usage": doubaoUsage,
            "doubao_accounts": doubaoAccounts,
            "email": "本地数据",
            "storage": "local",
            "desktop": true,
        ]
    }

    private static func accountDict(_ acc: Account) -> [String: Any] {
        var row: [String: Any] = [
            "id": acc.id,
            "label": acc.displayLabel,
            "account_kind": acc.accountKind,
            "actual_cny": acc.actualCny,
            "membership_type": acc.membershipType,
            "channel": acc.channel,
            "billing_cycle_start": acc.billingCycleStart,
            "billing_cycle_end": acc.billingCycleEnd,
            "temp_start_at": acc.tempStartAt,
            "temp_valid_days": acc.tempValidDays,
            "temp_valid_hours": acc.tempValidHours,
            "has_token": !acc.token.trimmingCharacters(in: .whitespaces).isEmpty,
            "last_error": acc.lastError,
            "usage_updated_at": acc.usageUpdatedAt,
        ]
        if let remaining = acc.lastRemaining {
            row["last_remaining"] = remaining
        } else {
            row["last_remaining"] = NSNull()
        }
        return row
    }

    private static func eventDict(_ ev: UsageEvent) -> [String: Any] {
        var obj: [String: Any] = [
            "id": ev.id,
            "timestamp_ms": NSNumber(value: ev.timestampMs),
            "model": ev.model,
            "kind": ev.kind,
            "user_email": ev.userEmail,
            "owning_user": ev.owningUser,
            "tokens": ev.tokens,
            "input_tokens": ev.inputTokens,
            "output_tokens": ev.outputTokens,
            "cache_write_tokens": ev.cacheWriteTokens,
            "cache_read_tokens": ev.cacheReadTokens,
            "is_headless": ev.isHeadless,
            "is_chargeable": ev.isChargeable,
        ]
        if let v = ev.chargedCents { obj["charged_cents"] = v } else { obj["charged_cents"] = NSNull() }
        if let v = ev.totalCents { obj["total_cents"] = v } else { obj["total_cents"] = NSNull() }
        return obj
    }

    private static func iso8601(_ date: Date) -> String {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        formatter.timeZone = TimeZone(secondsFromGMT: 0)
        return formatter.string(from: date)
    }
}
