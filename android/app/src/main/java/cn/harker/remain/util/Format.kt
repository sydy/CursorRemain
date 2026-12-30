package cn.harker.remain.util

import cn.harker.remain.data.*
import org.json.JSONArray
import org.json.JSONObject
import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Locale
import java.util.TimeZone
import kotlin.math.roundToInt

object Format {
    val cnTz: TimeZone get() = TimeZone.getTimeZone("Asia/Shanghai")

    fun money(v: Double): String = String.format(Locale.CHINA, "¥%.2f", v)
    fun points(v: Double): String = String.format(Locale.CHINA, "%,.0f", v)
    fun int(v: Long): String = String.format(Locale.CHINA, "%,d", v)
    fun percent(v: Double?): String = if (v == null || v.isNaN()) "—" else "${v.roundToInt()}%"
    fun pctBar(v: Double?): Float = if (v == null || v.isNaN()) 0f else (v / 100.0).coerceIn(0.0, 1.0).toFloat()

    fun compact(v: Double): String {
        val a = kotlin.math.abs(v)
        return when {
            a >= 100_000_000 -> String.format(Locale.CHINA, "%.2f亿", v / 100_000_000)
            a >= 10_000 -> String.format(Locale.CHINA, "%.1f万", v / 10_000)
            a >= 1000 -> String.format(Locale.CHINA, "%,.0f", v)
            a == 0.0 -> "0"
            else -> String.format(Locale.CHINA, "%.0f", v)
        }
    }

    fun dateTime(ms: Long): String {
        if (ms <= 0) return "—"
        val sdf = SimpleDateFormat("MM-dd HH:mm", Locale.CHINA)
        sdf.timeZone = cnTz
        return sdf.format(java.util.Date(ms))
    }

    fun fullDateTime(ms: Long): String {
        if (ms <= 0) return "—"
        val sdf = SimpleDateFormat("yyyy-MM-dd HH:mm", Locale.CHINA)
        sdf.timeZone = cnTz
        return sdf.format(java.util.Date(ms))
    }

    fun isoTextToMs(raw: String): Long {
        if (raw.isBlank()) return 0L
        for (pattern in listOf("yyyy-MM-dd'T'HH:mm:ss.SSSXXX", "yyyy-MM-dd'T'HH:mm:ssXXX", "yyyy-MM-dd HH:mm:ss")) {
            try {
                val sdf = SimpleDateFormat(pattern, Locale.US)
                sdf.timeZone = cnTz
                return sdf.parse(raw)?.time ?: 0L
            } catch (_: Exception) {
            }
        }
        return 0L
    }

    fun isoText(raw: String): String {
        val ms = isoTextToMs(raw)
        return if (ms > 0) fullDateTime(ms) else raw.take(16).ifBlank { "—" }
    }

    private fun dayMs(offsetDays: Int): Long {
        val cal = Calendar.getInstance(cnTz)
        cal.set(Calendar.HOUR_OF_DAY, 0)
        cal.set(Calendar.MINUTE, 0)
        cal.set(Calendar.SECOND, 0)
        cal.set(Calendar.MILLISECOND, 0)
        cal.add(Calendar.DAY_OF_MONTH, offsetDays)
        return cal.timeInMillis
    }

    fun dateStr(ms: Long): String {
        val sdf = SimpleDateFormat("yyyy-MM-dd", Locale.US)
        sdf.timeZone = cnTz
        return sdf.format(java.util.Date(ms))
    }

    fun today(): String = dateStr(dayMs(0))
    fun daysAgo(n: Int): String = dateStr(dayMs(-n))
    fun monthStart(): String {
        val cal = Calendar.getInstance(cnTz)
        cal.set(Calendar.DAY_OF_MONTH, 1)
        return dateStr(cal.timeInMillis)
    }

    fun cycleStartMs(raw: String): Long? {
        if (raw.isBlank()) return null
        try {
            val s = if (raw.length >= 10) raw.take(10) else raw
            val sdf = SimpleDateFormat("yyyy-MM-dd", Locale.US)
            sdf.timeZone = cnTz
            return sdf.parse(s)?.time
        } catch (_: Exception) {
            return null
        }
    }
}

private fun optNum(o: JSONObject, key: String): Double? {
    if (!o.has(key) || o.isNull(key)) return null
    val v = o.opt(key)
    return when (v) {
        is Number -> v.toDouble()
        is String -> v.replace(",", "").toDoubleOrNull()
        else -> null
    }
}

private fun optBoolNum(o: JSONObject, key: String): Boolean? {
    val v = o.opt(key)
    return when (v) {
        is Boolean -> v
        is Number -> v.toInt() != 0
        is String -> v.toBooleanStrictOrNull()
        else -> null
    }
}

object Parsers {
    fun bootstrap(json: JSONObject): Bootstrap {
        val monthlyMap = HashMap<String, Pair<Int, Double>>()
        val qm = json.optJSONObject("query_meta")?.optJSONObject("doubao")
        val monthlyArr = qm?.optJSONArray("monthly_by_account") ?: JSONArray()
        for (i in 0 until monthlyArr.length()) {
            val row = monthlyArr.optJSONObject(i) ?: continue
            monthlyMap[row.optString("account_id")] = Pair(row.optInt("count"), row.optDouble("points", 0.0))
        }

        val doubaoList = mutableListOf<DoubaoAccount>()
        val da = json.optJSONArray("doubao_accounts") ?: JSONArray()
        for (i in 0 until da.length()) {
            val o = da.optJSONObject(i) ?: continue
            val id = o.optString("id")
            val details = mutableListOf<QuotaDetail>()
            val qa = o.optJSONArray("quota_details") ?: JSONArray()
            for (j in 0 until qa.length()) {
                val q = qa.optJSONObject(j) ?: continue
                details.add(
                    QuotaDetail(
                        name = q.optString("name"),
                        group = q.optString("group"),
                        total = optNum(q, "total"),
                        remaining = optNum(q, "remaining"),
                        usedPercent = optNum(q, "used_percent"),
                        endTime = optNum(q, "end_time")?.toLong(),
                    )
                )
            }
            val (mc, mp) = monthlyMap[id] ?: Pair(0, 0.0)
            doubaoList.add(
                DoubaoAccount(
                    id = id,
                    label = o.optString("label").ifBlank { "豆包账号" },
                    remainingPercent = optNum(o, "last_remaining"),
                    availablePoints = optNum(o, "available_points"),
                    details = details.sortedByDescending { it.remaining ?: 0.0 }.take(4),
                    monthlyCount = mc,
                    monthlyPoints = mp,
                    error = o.optString("last_error"),
                    updatedAt = o.optString("usage_updated_at"),
                )
            )
        }

        val cursorList = mutableListOf<AccountInfo>()
        val ca = json.optJSONArray("accounts") ?: JSONArray()
        for (i in 0 until ca.length()) {
            val o = ca.optJSONObject(i) ?: continue
            cursorList.add(
                AccountInfo(
                    id = o.optString("id"),
                    label = o.optString("label").ifBlank { "Gork 账号" },
                    remainingPercent = optNum(o, "last_remaining"),
                    membershipType = o.optString("membership_type"),
                    channel = o.optString("channel"),
                    cycleStart = o.optString("billing_cycle_start"),
                    cycleEnd = o.optString("billing_cycle_end"),
                    error = o.optString("last_error"),
                    updatedAt = o.optString("usage_updated_at"),
                    actualCny = optNum(o, "actual_cny"),
                )
            )
        }
        val so = json.optJSONObject("settings") ?: JSONObject()
        return Bootstrap(
            email = json.optString("email"),
            updatedAt = json.optString("updated_at"),
            revision = json.optLong("revision", 0L),
            activeAccountId = json.optString("active_account_id"),
            cursorAccounts = cursorList,
            doubaoAccounts = doubaoList,
            settings = CostSettings(so.optDouble("monthly_plan_usd", 0.0), so.optDouble("usd_cny_rate", 0.0)),
        )
    }

    fun cursorPage(json: JSONObject): UsagePage {
        val r = json.optJSONObject("report") ?: JSONObject()
        val dailyArr = r.optJSONArray("daily") ?: JSONArray()
        val daily = (0 until dailyArr.length()).mapNotNull { i ->
            val o = dailyArr.optJSONObject(i) ?: return@mapNotNull null
            DailyPoint(o.optString("date"), o.optDouble("cny", 0.0), o.optDouble("count", 0.0))
        }
        val modelsArr = r.optJSONArray("models") ?: JSONArray()
        val models = (0 until modelsArr.length()).mapNotNull { i ->
            val o = modelsArr.optJSONObject(i) ?: return@mapNotNull null
            ModelStat(
                name = o.optString("name").ifBlank { "未知模型" },
                value = o.optDouble("cny", 0.0),
                count = o.optDouble("count", 0.0),
                extraText = "${Format.compact(o.optDouble("tokens", 0.0))} Token",
            )
        }
        val evArr = json.optJSONArray("events") ?: JSONArray()
        val records = (0 until evArr.length()).mapNotNull { i ->
            val o = evArr.optJSONObject(i) ?: return@mapNotNull null
            val kind = o.optString("kind")
            val isFree = kind == "free"
            val costText = if (isFree) "免费" else Format.money(optNum(o, "allocated_cny") ?: (o.optDouble("charged_cents", 0.0) / 100.0))
            UsageRecord(
                id = "${o.optLong("timestamp_ms")}-${o.optString("model")}-$i",
                timeMs = o.optLong("timestamp_ms", 0L),
                title = o.optString("_accountLabel").ifBlank { "Gork 账号" },
                model = o.optString("model").ifBlank { kind.ifBlank { "请求" } },
                accountLabel = o.optString("_accountLabel"),
                amountText = costText,
                metaText = "${Format.compact(o.optDouble("tokens", 0.0))} Token",
                isFree = isFree,
            )
        }
        return UsagePage(
            isDoubao = false,
            total = json.optInt("total", 0),
            page = json.optInt("page", 1),
            totalPages = json.optInt("total_pages", 1),
            primaryKpi = r.optDouble("totalCny", 0.0),
            secondaryKpi = r.optDouble("eventCount", 0.0),
            tertiaryKpi = r.optDouble("totalTokens", 0.0),
            extraKpi = r.optDouble("planCny", 0.0),
            daily = daily,
            models = models,
            records = records,
            updatedAt = json.optString("updated_at"),
        )
    }

    fun doubaoPage(json: JSONObject): UsagePage {
        val r = json.optJSONObject("report") ?: JSONObject()
        val dailyArr = r.optJSONArray("daily") ?: JSONArray()
        val daily = (0 until dailyArr.length()).mapNotNull { i ->
            val o = dailyArr.optJSONObject(i) ?: return@mapNotNull null
            DailyPoint(o.optString("date"), o.optDouble("points", 0.0), o.optDouble("count", 0.0))
        }
        val modelsArr = r.optJSONArray("models") ?: JSONArray()
        val models = (0 until modelsArr.length()).mapNotNull { i ->
            val o = modelsArr.optJSONObject(i) ?: return@mapNotNull null
            ModelStat(
                name = o.optString("name").ifBlank { "未知模型" },
                value = o.optDouble("points", 0.0),
                count = o.optDouble("count", 0.0),
                extraText = "${o.optInt("count", 0)} 次 · 免费 ${o.optInt("freeCount", 0)}",
            )
        }
        val evArr = json.optJSONArray("records") ?: JSONArray()
        val records = (0 until evArr.length()).mapNotNull { i ->
            val o = evArr.optJSONObject(i) ?: return@mapNotNull null
            val isFree = o.optBoolean("is_free", false) || o.optDouble("points", 0.0) <= 0.0
            UsageRecord(
                id = o.optString("id").ifBlank { "$i" },
                timeMs = o.optLong("timestamp_ms", 0L),
                title = o.optString("title").ifBlank { o.optString("model") },
                model = o.optString("model").ifBlank { "豆包" },
                accountLabel = o.optString("_accountLabel"),
                amountText = if (isFree) "免费" else "${Format.points(o.optDouble("points", 0.0))} 积分",
                metaText = o.optString("source_name").ifBlank { o.optString("kind") },
                isFree = isFree,
            )
        }
        return UsagePage(
            isDoubao = true,
            total = json.optInt("total", 0),
            page = json.optInt("page", 1),
            totalPages = json.optInt("total_pages", 1),
            primaryKpi = r.optDouble("totalPoints", 0.0),
            secondaryKpi = r.optDouble("eventCount", 0.0),
            tertiaryKpi = r.optDouble("estimatedTokens", 0.0),
            extraKpi = r.optDouble("savedPoints", 0.0),
            daily = daily,
            models = models,
            records = records,
            updatedAt = json.optString("updated_at"),
        )
    }

    fun compare(json: JSONObject): List<CompareRow> {
        val rows = json.optJSONObject("report")?.optJSONArray("rows") ?: JSONArray()
        return (0 until rows.length()).mapNotNull { i ->
            val o = rows.optJSONObject(i) ?: return@mapNotNull null
            CompareRow(
                accountId = o.optString("account_id"),
                label = o.optString("label").ifBlank { "Gork 账号" },
                channelLabel = o.optString("channel_label"),
                windowLabel = o.optString("window_label"),
                windowDays = o.optInt("window_days", 0),
                remainingPercent = optNum(o, "quota_remaining_percent"),
                planCny = o.optDouble("plan_cny", 0.0),
                totalCny = o.optDouble("total_cny", 0.0),
                dailyHoldingCny = o.optDouble("daily_holding_cny", 0.0),
                eventCount = o.optLong("event_count", 0L),
                totalTokens = o.optDouble("total_tokens", 0.0),
                cnyPerMillion = o.optDouble("cny_per_million", 0.0),
                cnyPerRequest = o.optDouble("cny_per_request", 0.0),
                error = o.optString("last_error"),
            )
        }
    }

    fun update(json: JSONObject): AppUpdateInfo = AppUpdateInfo(
        versionCode = json.getInt("versionCode"),
        versionName = json.getString("versionName"),
        notes = json.optString("notes", "版本更新"),
        sha256 = json.optString("sha256", "").lowercase(),
        size = json.optLong("size", 0L),
        apkUrl = json.getString("apkUrl"),
        publishedAt = json.optString("publishedAt", ""),
    )
}
