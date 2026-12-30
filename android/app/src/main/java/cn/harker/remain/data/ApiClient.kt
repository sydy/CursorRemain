package cn.harker.remain.data

import cn.harker.remain.BuildConfig
import cn.harker.remain.util.Parsers
import org.json.JSONException
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileOutputStream
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.nio.charset.StandardCharsets
import java.security.MessageDigest
import java.util.zip.GZIPInputStream

class ApiException(val code: Int, message: String) : Exception(message)

class UpdateUnavailableException(message: String) : Exception(message)

data class LoginResult(val accessToken: String, val refreshToken: String, val email: String, val storage: String)

object ApiClient {
    private val API: String get() = BuildConfig.API_BASE_URL
    private val SYNC: String get() = BuildConfig.SYNC_BASE_URL

    private fun open(urlStr: String, method: String, token: String?): HttpURLConnection {
        val conn = URL(urlStr).openConnection() as HttpURLConnection
        conn.requestMethod = method
        conn.connectTimeout = 15_000
        conn.readTimeout = 45_000
        conn.setRequestProperty("Accept", "application/json")
        conn.setRequestProperty("Accept-Encoding", "gzip")
        if (!token.isNullOrBlank()) conn.setRequestProperty("Authorization", "Bearer $token")
        return conn
    }

    private fun readStream(stream: InputStream): String {
        val bos = ByteArrayOutputStream()
        val buf = ByteArray(8192)
        var n = stream.read(buf)
        while (n != -1) {
            bos.write(buf, 0, n)
            n = stream.read(buf)
        }
        return bos.toString("UTF-8")
    }

    private fun request(method: String, urlStr: String, body: JSONObject?, token: String?, allowUpdate404: Boolean = false): Triple<Int, String, Boolean> {
        val conn = open(urlStr, method, token)
        try {
            if (body != null) {
                conn.doOutput = true
                conn.setRequestProperty("Content-Type", "application/json; charset=utf-8")
                val bytes = body.toString().toByteArray(StandardCharsets.UTF_8)
                conn.outputStream.use { it.write(bytes) }
            }
            val code = conn.responseCode
            val rawStream = if (code in 200..299) conn.inputStream else (conn.errorStream ?: conn.inputStream)
            val stream = if (conn.getHeaderField("Content-Encoding")?.contains("gzip", ignoreCase = true) == true) GZIPInputStream(rawStream) else rawStream
            val text = stream.use { readStream(it) }
            return Triple(code, text, !token.isNullOrBlank())
        } catch (e: ApiException) {
            throw e
        } catch (e: Exception) {
            throw ApiException(-1, "网络连接失败：${e.localizedMessage ?: "请检查网络后重试"}")
        } finally {
            conn.disconnect()
        }
    }

    private fun parseOrThrow(code: Int, text: String, allowUpdate404: Boolean = false, authed: Boolean = false): JSONObject {
        if (code !in 200..299) {
            val detail = try {
                JSONObject(text).optString("detail").ifBlank { text.take(160) }
            } catch (_: Exception) {
                text.take(160).ifBlank { "HTTP $code" }
            }
            if (allowUpdate404 && code == 404) throw UpdateUnavailableException(detail)
            val msg = if (code == 401 && authed) "登录状态已失效，请重新登录" else if (code == 401 && detail.isBlank()) "邮箱或密码错误" else detail.ifBlank { "请求失败 ($code)" }
            throw ApiException(code, msg)
        }
        return try {
            if (text.isBlank()) JSONObject() else JSONObject(text)
        } catch (e: JSONException) {
            throw ApiException(code, "服务器响应格式异常")
        }
    }

    // ---------- Auth ----------
    fun login(email: String, password: String): LoginResult {
        val (code, text, authed) = request("POST", "$SYNC/v1/auth/login", JSONObject().put("email", email).put("password", password), null)
        val obj = parseOrThrow(code, text, authed = authed)
        val token = obj.optString("access_token")
        if (token.isBlank()) throw ApiException(code, "登录响应缺少令牌")
        return LoginResult(token, obj.optString("refresh_token"), obj.optString("email", email), obj.optString("sync_storage", "server"))
    }

    fun register(email: String, password: String) {
        val (code, text, authed) = request("POST", "$API/api/register", JSONObject().put("email", email).put("password", password), null)
        parseOrThrow(code, text, authed = authed)
    }

    fun verifyEmail(email: String, codeStr: String) {
        val (code, text, authed) = request("POST", "$API/api/verify-email", JSONObject().put("email", email).put("code", codeStr), null)
        parseOrThrow(code, text, authed = authed)
    }

    fun resendVerification(email: String) {
        val (code, text, authed) = request("POST", "$API/api/resend-verification", JSONObject().put("email", email), null)
        parseOrThrow(code, text, authed = authed)
    }

    fun requestPasswordReset(email: String) {
        val (code, text, authed) = request("POST", "$API/api/password-reset/request", JSONObject().put("email", email), null)
        parseOrThrow(code, text, authed = authed)
    }

    fun confirmPasswordReset(email: String, codeStr: String, newPassword: String) {
        val (code, text, authed) = request("POST", "$API/api/password-reset/confirm", JSONObject().put("email", email).put("code", codeStr).put("new_password", newPassword), null)
        parseOrThrow(code, text, authed = authed)
    }

    // ---------- Data ----------
    fun me(token: String): Pair<String, String> {
        val (code, text, authed) = request("GET", "$API/api/me", null, token)
        val o = parseOrThrow(code, text, authed = authed)
        return Pair(o.optString("email"), o.optString("sync_storage"))
    }

    fun bootstrap(token: String): Bootstrap {
        val (code, text, authed) = request("GET", "$API/api/bootstrap", null, token)
        return Parsers.bootstrap(parseOrThrow(code, text, authed = authed))
    }

    private fun encode(v: String) = URLEncoder.encode(v, "UTF-8")

    fun queryCursor(token: String, accountId: String, start: String, end: String, page: Int, pageSize: Int, model: String = ""): UsagePage {
        val q = "account_id=${encode(accountId)}&start=${encode(start)}&end=${encode(end)}&page=$page&page_size=$pageSize&sort=date&dir=desc" +
            (if (model.isNotBlank()) "&model=${encode(model)}" else "")
        val (code, text, authed) = request("GET", "$API/api/query/cursor?$q", null, token)
        return Parsers.cursorPage(parseOrThrow(code, text, authed = authed))
    }

    fun queryDoubao(token: String, accountId: String, start: String, end: String, page: Int, pageSize: Int): UsagePage {
        val q = "account_id=${encode(accountId)}&start=${encode(start)}&end=${encode(end)}&page=$page&page_size=$pageSize&sort=date&dir=desc"
        val (code, text, authed) = request("GET", "$API/api/query/doubao?$q", null, token)
        return Parsers.doubaoPage(parseOrThrow(code, text, authed = authed))
    }

    fun compare(token: String): List<CompareRow> {
        val (code, text, authed) = request("GET", "$API/api/query/compare", null, token)
        return Parsers.compare(parseOrThrow(code, text, authed = authed))
    }

    fun patchSettings(token: String, monthlyPlanUsd: Double, usdCnyRate: Double) {
        val (code, text, authed) = request("PATCH", "$API/api/settings", JSONObject().put("monthly_plan_usd", monthlyPlanUsd).put("usd_cny_rate", usdCnyRate), token)
        parseOrThrow(code, text, authed = authed)
    }

    fun renameAccount(token: String, accountId: String, label: String, actualCny: Double? = null) {
        val body = JSONObject().put("label", label)
        if (actualCny != null) body.put("actual_cny", actualCny)
        val (code, text, authed) = request("PATCH", "$API/api/accounts/$accountId", body, token)
        parseOrThrow(code, text, authed = authed)
    }

    fun setActiveAccount(token: String, accountId: String) {
        val (code, text, authed) = request("POST", "$API/api/accounts/$accountId/active", JSONObject(), token)
        parseOrThrow(code, text, authed = authed)
    }

    fun changePassword(token: String, oldPassword: String, newPassword: String) {
        val (code, text, authed) = request("POST", "$API/api/cloud/password", JSONObject().put("old_password", oldPassword).put("new_password", newPassword), token)
        parseOrThrow(code, text, authed = authed)
    }

    // ---------- Android Self Update ----------
    fun checkUpdate(currentCode: Int): AppUpdateInfo? {
        val (code, text, authed) = request("GET", "$API/api/android/update?current=$currentCode", null, null, allowUpdate404 = true)
        val obj = parseOrThrow(code, text, allowUpdate404 = true)
        return Parsers.update(obj)
    }

    private fun sha256(file: File): String {
        val md = MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input ->
            val buf = ByteArray(64 * 1024)
            var n = input.read(buf)
            while (n != -1) {
                md.update(buf, 0, n)
                n = input.read(buf)
            }
        }
        return md.digest().joinToString("") { "%02x".format(it) }
    }

    fun downloadApk(info: AppUpdateInfo, dest: File, onProgress: (Int) -> Unit) {
        if (!info.apkUrl.startsWith("$API/")) {
            throw ApiException(-1, "安装包下载地址不合法")
        }
        dest.parentFile?.mkdirs()
        val tmp = File(dest.parentFile, dest.name + ".part")
        val conn = open(info.apkUrl, "GET", null)
        try {
            val code = conn.responseCode
            if (code !in 200..299) throw ApiException(code, "下载安装包失败 (HTTP $code)")
            val total = if (info.size > 0) info.size else conn.contentLengthLong
            var done = 0L
            conn.inputStream.use { input ->
                FileOutputStream(tmp).use { out ->
                    val buf = ByteArray(32 * 1024)
                    var n = input.read(buf)
                    while (n != -1) {
                        out.write(buf, 0, n)
                        done += n
                        if (total > 0) onProgress(((done * 100) / total).toInt().coerceIn(0, 100))
                        n = input.read(buf)
                    }
                }
            }
            if (info.sha256.isNotBlank()) {
                val actual = sha256(tmp)
                if (!actual.equals(info.sha256, ignoreCase = true)) {
                    tmp.delete()
                    throw ApiException(-1, "安装包校验失败（SHA-256 不一致），请重试")
                }
            }
            if (dest.exists()) dest.delete()
            if (!tmp.renameTo(dest)) throw ApiException(-1, "保存安装包失败")
            onProgress(100)
        } finally {
            conn.disconnect()
        }
    }
}
