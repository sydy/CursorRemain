package cn.harker.remain

import cn.harker.remain.util.Format
import cn.harker.remain.util.Parsers
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class FormatAndParsersTest {
    @Test
    fun testFormatHelpers() {
        assertEquals("¥12.34", Format.money(12.34))
        assertEquals("50%", Format.percent(50.4))
        assertEquals("—", Format.percent(null))
        assertEquals("1.5万", Format.compact(15000.0))
    }

    @Test
    fun testBootstrapParser() {
        val raw = JSONObject(
            """
            {
              "email": "test@example.com",
              "updated_at": "2026-12-30T12:00:00Z",
              "revision": 12,
              "active_account_id": "a1",
              "settings": {"monthly_plan_usd": 60, "usd_cny_rate": 7.2},
              "accounts": [{"id":"a1","label":"主力号","last_remaining":68.4,"membership_type":"pro","channel":"openai","billing_cycle_start":"2026-12-15T00:00:00Z","billing_cycle_end":"2027-01-15T00:00:00Z"}],
              "doubao_accounts": [{"id":"d1","label":"主账号","last_remaining":82.5,"available_points":12345.6,"quota_details":[{"name":"个人额度","total":1000,"remaining":820,"used_percent":18}],"last_error":""}],
              "query_meta": {"doubao": {"monthly_by_account": [{"account_id":"d1","count":42,"points":5300}]}}
            }
            """.trimIndent()
        )
        val b = Parsers.bootstrap(raw)
        assertEquals("test@example.com", b.email)
        assertEquals(1, b.cursorAccounts.size)
        assertEquals(68.4, b.cursorAccounts[0].remainingPercent!!, 0.001)
        assertEquals(1, b.doubaoAccounts.size)
        assertEquals(42, b.doubaoAccounts[0].monthlyCount)
        assertEquals(12345.6, b.doubaoAccounts[0].availablePoints!!, 0.001)
        assertEquals(7.2, b.settings.usdCnyRate, 0.001)
    }

    @Test
    fun testCursorAndCompareParsers() {
        val c = Parsers.cursorPage(
            JSONObject(
                """{"total":3,"page":1,"total_pages":1,"report":{"totalCny":12.5,"eventCount":3,"totalTokens":25000,"planCny":100,"daily":[{"date":"2026-12-30","cny":12.5,"count":3}],"models":[{"name":"gpt-5","tokens":25000,"count":3,"cny":12.5}]},"events":[{"timestamp_ms":1790000000000,"kind":"paid","model":"gpt-5","tokens":8000,"charged_cents":410,"_accountLabel":"主力号"}]}"""
            )
        )
        assertEquals(1, c.records.size)
        assertEquals("¥4.10", c.records[0].amountText)
        assertEquals(1, c.models.size)

        val cmp = Parsers.compare(JSONObject("""{"report":{"rows":[{"account_id":"a1","label":"号1","total_cny":200,"total_tokens":1000000,"cny_per_million":200,"cny_per_request":1.5,"event_count":133,"daily_holding_cny":5.5,"quota_remaining_percent":40}]}}"""))
        assertEquals(1, cmp.size)
        assertEquals(200.0, cmp[0].cnyPerMillion, 0.01)
    }
}
