package cn.harker.remain.data

data class AccountInfo(
    val id: String,
    val label: String,
    val remainingPercent: Double?,
    val membershipType: String,
    val channel: String,
    val cycleStart: String,
    val cycleEnd: String,
    val error: String,
    val updatedAt: String,
    val actualCny: Double?,
)

data class QuotaDetail(
    val name: String,
    val group: String,
    val total: Double?,
    val remaining: Double?,
    val usedPercent: Double?,
    val endTime: Long?,
)

data class DoubaoAccount(
    val id: String,
    val label: String,
    val remainingPercent: Double?,
    val availablePoints: Double?,
    val details: List<QuotaDetail>,
    val monthlyCount: Int,
    val monthlyPoints: Double,
    val error: String,
    val updatedAt: String,
)

data class CostSettings(
    val monthlyPlanUsd: Double,
    val usdCnyRate: Double,
)

data class Bootstrap(
    val email: String,
    val updatedAt: String,
    val revision: Long,
    val activeAccountId: String,
    val cursorAccounts: List<AccountInfo>,
    val doubaoAccounts: List<DoubaoAccount>,
    val settings: CostSettings,
)

data class DailyPoint(val date: String, val value: Double, val count: Double)

data class ModelStat(val name: String, val value: Double, val count: Double, val extraText: String)

data class UsageRecord(
    val id: String,
    val timeMs: Long,
    val title: String,
    val model: String,
    val accountLabel: String,
    val amountText: String,
    val metaText: String,
    val isFree: Boolean,
)

data class UsagePage(
    val isDoubao: Boolean,
    val total: Int,
    val page: Int,
    val totalPages: Int,
    val primaryKpi: Double,
    val secondaryKpi: Double,
    val tertiaryKpi: Double,
    val extraKpi: Double,
    val daily: List<DailyPoint>,
    val models: List<ModelStat>,
    val records: List<UsageRecord>,
    val updatedAt: String,
)

data class CompareRow(
    val accountId: String,
    val label: String,
    val channelLabel: String,
    val windowLabel: String,
    val windowDays: Int,
    val remainingPercent: Double?,
    val planCny: Double,
    val totalCny: Double,
    val dailyHoldingCny: Double,
    val eventCount: Long,
    val totalTokens: Double,
    val cnyPerMillion: Double,
    val cnyPerRequest: Double,
    val error: String,
)

data class AppUpdateInfo(
    val versionCode: Int,
    val versionName: String,
    val notes: String,
    val sha256: String,
    val size: Long,
    val apkUrl: String,
    val publishedAt: String,
)
