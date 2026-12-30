package cn.harker.remain.ui

import android.app.Application
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import cn.harker.remain.BuildConfig
import cn.harker.remain.data.*
import cn.harker.remain.util.Format
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File

class AppViewModel(app: Application) : AndroidViewModel(app) {
    private val store = SecureStore(app.applicationContext)
    val messages = MutableSharedFlow<String>(extraBufferCapacity = 16)

    var themeMode by mutableStateOf(store.themeMode)
        private set
    var loggedIn by mutableStateOf(store.token.isNotBlank())
        private set
    var token by mutableStateOf(store.token)
        private set
    var email by mutableStateOf(store.lastEmail)
        private set

    var authLoading by mutableStateOf(false)
    var authError by mutableStateOf("")
    var authNotice by mutableStateOf("")

    var selectedTab by mutableIntStateOf(0)

    var bootstrap by mutableStateOf<Bootstrap?>(null)
    var overviewLoading by mutableStateOf(false)
    var overviewError by mutableStateOf("")

    var usageIsDoubao by mutableStateOf(false)
    var usageAccountId by mutableStateOf("all")
    var usagePreset by mutableStateOf("cycle")
    var usageMetric by mutableIntStateOf(0)
    var cursorPage by mutableStateOf<UsagePage?>(null)
    var doubaoPage by mutableStateOf<UsagePage?>(null)
    var usageLoading by mutableStateOf(false)
    var usageLoadingMore by mutableStateOf(false)
    var usageError by mutableStateOf("")

    var compareRows by mutableStateOf<List<CompareRow>>(emptyList())
    var compareLoading by mutableStateOf(false)
    var compareError by mutableStateOf("")

    var checkingUpdate by mutableStateOf(false)
    var pendingUpdate by mutableStateOf<AppUpdateInfo?>(null)
    var downloadProgress by mutableStateOf<Int?>(null)
    var updateBusyLabel by mutableStateOf("")

    var mutating by mutableStateOf(false)

    init {
        if (loggedIn) {
            refreshBootstrap()
            loadUsage(true)
        }
    }

    fun setTheme(mode: String) {
        themeMode = mode
        store.themeMode = mode
    }

    private suspend fun handle401(e: Exception) {
        if (e is ApiException && e.code == 401) {
            logout("登录状态已过期，请重新登录")
        }
    }

    fun login(mail: String, password: String) {
        if (authLoading) return
        val e0 = mail.trim()
        if (e0.isBlank() || password.isBlank()) {
            authError = "请输入邮箱和密码"
            return
        }
        authLoading = true
        authError = ""
        authNotice = ""
        viewModelScope.launch {
            try {
                val res = withContext(Dispatchers.IO) { ApiClient.login(e0, password) }
                if (res.storage != "server") {
                    authError = "该账号当前是端到端信封存储，请先在桌面端「云同步」中开启「服务器保存明细」后再登录手机端。"
                    authLoading = false
                    return@launch
                }
                token = res.accessToken
                email = res.email.ifBlank { e0 }
                store.token = res.accessToken
                store.refreshToken = res.refreshToken
                store.lastEmail = email
                loggedIn = true
                authLoading = false
                selectedTab = 0
                refreshBootstrap()
                loadUsage(true)
            } catch (e: Exception) {
                authError = e.message ?: "登录失败"
                authLoading = false
            }
        }
    }

    fun register(mail: String, password: String, verifyCode: String? = null, resendOnly: Boolean = false) {
        if (authLoading) return
        val e0 = mail.trim()
        if (e0.isBlank()) {
            authError = "请输入邮箱"
            return
        }
        authLoading = true
        authError = ""
        authNotice = ""
        viewModelScope.launch {
            try {
                withContext(Dispatchers.IO) {
                    when {
                        resendOnly -> ApiClient.resendVerification(e0)
                        verifyCode != null -> ApiClient.verifyEmail(e0, verifyCode.trim())
                        else -> ApiClient.register(e0, password)
                    }
                }
                authLoading = false
                authNotice = when {
                    resendOnly -> "验证邮件已重新发送，请查收邮箱"
                    verifyCode != null -> "邮箱验证成功，请直接登录"
                    else -> "注册请求已提交，请查收邮箱验证码完成验证"
                }
            } catch (e: Exception) {
                authError = e.message ?: "操作失败"
                authLoading = false
            }
        }
    }

    fun resetPassword(mail: String, codeStr: String? = null, newPassword: String? = null) {
        if (authLoading) return
        val e0 = mail.trim()
        if (e0.isBlank()) {
            authError = "请输入邮箱"
            return
        }
        authLoading = true
        authError = ""
        authNotice = ""
        viewModelScope.launch {
            try {
                withContext(Dispatchers.IO) {
                    if (codeStr == null) ApiClient.requestPasswordReset(e0)
                    else ApiClient.confirmPasswordReset(e0, codeStr.trim(), newPassword.orEmpty())
                }
                authLoading = false
                authNotice = if (codeStr == null) "如该邮箱已注册，重置验证码将发送至邮箱" else "密码已重置，请使用新密码登录"
            } catch (e: Exception) {
                authError = e.message ?: "操作失败"
                authLoading = false
            }
        }
    }

    fun logout(notice: String = "") {
        store.clearSession()
        token = ""
        loggedIn = false
        bootstrap = null
        cursorPage = null
        doubaoPage = null
        compareRows = emptyList()
        authError = ""
        authNotice = notice
        selectedTab = 0
    }

    fun refreshBootstrap(onDone: (() -> Unit)? = null) {
        if (overviewLoading || token.isBlank()) return
        overviewLoading = true
        overviewError = ""
        viewModelScope.launch {
            try {
                val b = withContext(Dispatchers.IO) { ApiClient.bootstrap(token) }
                bootstrap = b
                if (b.email.isNotBlank()) email = b.email
                overviewLoading = false
                onDone?.invoke()
            } catch (e: Exception) {
                overviewLoading = false
                overviewError = e.message ?: "加载失败"
                handle401(e)
            }
        }
    }

    fun currentUsageRange(): Pair<String, String> {
        val end = Format.today()
        return when (usagePreset) {
            "cycle" -> {
                val acc = bootstrap?.cursorAccounts?.firstOrNull { it.id == usageAccountId }
                    ?: bootstrap?.cursorAccounts?.firstOrNull { it.id == bootstrap?.activeAccountId }
                val cs = acc?.cycleStart?.let { Format.cycleStartMs(it)?.let(Format::dateStr) }
                Pair(cs ?: Format.daysAgo(29), end)
            }
            "today" -> Pair(end, end)
            "7d" -> Pair(Format.daysAgo(6), end)
            "30d" -> Pair(Format.daysAgo(29), end)
            "month" -> Pair(Format.monthStart(), end)
            "all" -> Pair("2020-01-01", end)
            else -> Pair(Format.monthStart(), end)
        }
    }

    fun setUsagePlatform(isDoubao: Boolean, accountId: String? = null) {
        if (usageIsDoubao != isDoubao || (accountId != null && usageAccountId != accountId)) {
            usageIsDoubao = isDoubao
            if (accountId != null) usageAccountId = accountId
            usagePreset = if (isDoubao) "month" else "cycle"
            usageMetric = 0
            usageError = ""
            loadUsage(true)
        } else if (accountId != null) {
            usageAccountId = accountId
            loadUsage(true)
        }
    }

    fun setUsageAccount(accountId: String) {
        if (usageAccountId != accountId) {
            usageAccountId = accountId
            loadUsage(true)
        }
    }

    fun applyUsagePreset(preset: String) {
        if (usagePreset != preset) {
            usagePreset = preset
            loadUsage(true)
        }
    }

    fun openAccountUsage(isDoubao: Boolean, accountId: String) {
        selectedTab = 1
        usageIsDoubao = isDoubao
        usageAccountId = accountId
        usagePreset = if (isDoubao) "month" else "cycle"
        usageMetric = 0
        loadUsage(true)
    }

    fun loadUsage(reset: Boolean) {
        if (token.isBlank()) return
        if (reset) {
            if (usageLoading) return
            usageLoading = true
            usageError = ""
        } else {
            if (usageLoadingMore) return
            val cur = if (usageIsDoubao) doubaoPage else cursorPage
            if (cur == null || cur.page >= cur.totalPages) return
            usageLoadingMore = true
        }
        val nextPage = if (reset) 1 else ((if (usageIsDoubao) doubaoPage else cursorPage)?.page ?: 1) + 1
        val isDb = usageIsDoubao
        val accId = usageAccountId
        val range = currentUsageRange()
        viewModelScope.launch {
            try {
                val result = withContext(Dispatchers.IO) {
                    if (isDb) ApiClient.queryDoubao(token, accId, range.first, range.second, nextPage, 30)
                    else ApiClient.queryCursor(token, accId, range.first, range.second, nextPage, 30)
                }
                if (isDb) {
                    val prev = doubaoPage
                    doubaoPage = if (reset || prev == null) result else result.copy(records = prev.records + result.records)
                } else {
                    val prev = cursorPage
                    cursorPage = if (reset || prev == null) result else result.copy(records = prev.records + result.records)
                }
                usageLoading = false
                usageLoadingMore = false
            } catch (e: Exception) {
                usageLoading = false
                usageLoadingMore = false
                usageError = e.message ?: "加载失败"
                handle401(e)
            }
        }
    }

    fun refreshUsageAll() {
        refreshBootstrap()
        loadUsage(true)
    }

    fun loadCompare(force: Boolean = false) {
        if (token.isBlank() || compareLoading) return
        if (!force && compareRows.isNotEmpty()) return
        compareLoading = true
        compareError = ""
        viewModelScope.launch {
            try {
                compareRows = withContext(Dispatchers.IO) { ApiClient.compare(token) }
                compareLoading = false
            } catch (e: Exception) {
                compareLoading = false
                compareError = e.message ?: "加载失败"
                handle401(e)
            }
        }
    }

    fun patchSettings(monthlyUsd: Double, rate: Double) = runMutation("成本参数已保存") {
        ApiClient.patchSettings(token, monthlyUsd, rate)
    }

    fun renameAccount(accountId: String, label: String, actualCny: Double?) = runMutation("账号信息已更新") {
        ApiClient.renameAccount(token, accountId, label, actualCny)
    }

    fun setActiveAccount(accountId: String) = runMutation("已切换默认账号") {
        ApiClient.setActiveAccount(token, accountId)
    }

    fun changePassword(oldPw: String, newPw: String) = runMutation("登录密码已修改") {
        ApiClient.changePassword(token, oldPw, newPw)
    }

    private fun runMutation(okMsg: String, block: suspend () -> Unit) {
        if (mutating) return
        mutating = true
        viewModelScope.launch {
            try {
                withContext(Dispatchers.IO) { block() }
                mutating = false
                messages.tryEmit(okMsg)
                refreshBootstrap()
                if (selectedTab == 2) loadCompare(true)
            } catch (e: Exception) {
                mutating = false
                messages.tryEmit(e.message ?: "操作失败")
                handle401(e)
            }
        }
    }

    // ---------- Update ----------
    fun checkForUpdate(manual: Boolean = true) {
        if (checkingUpdate) return
        checkingUpdate = true
        updateBusyLabel = "正在检查更新…"
        viewModelScope.launch {
            try {
                val info = withContext(Dispatchers.IO) { ApiClient.checkUpdate(BuildConfig.VERSION_CODE) }
                checkingUpdate = false
                updateBusyLabel = ""
                if (info == null || info.versionCode <= BuildConfig.VERSION_CODE) {
                    if (manual) messages.tryEmit("当前已是最新版本 v${BuildConfig.VERSION_NAME}")
                } else {
                    pendingUpdate = info
                }
            } catch (e: UpdateUnavailableException) {
                checkingUpdate = false
                updateBusyLabel = ""
                if (manual) messages.tryEmit("Android 安装包即将上线，敬请期待")
            } catch (e: Exception) {
                checkingUpdate = false
                updateBusyLabel = ""
                if (manual) messages.tryEmit(e.message ?: "检查更新失败")
            }
        }
    }

    fun startDownloadUpdate() {
        val info = pendingUpdate ?: return
        if (downloadProgress != null) return
        downloadProgress = 0
        viewModelScope.launch {
            try {
                val file = File(getApplication<Application>().cacheDir, "updates/Remain-${info.versionName}.apk")
                withContext(Dispatchers.IO) {
                    ApiClient.downloadApk(info, file) { pct ->
                        viewModelScope.launch(Dispatchers.Main) { downloadProgress = pct }
                    }
                }
                downloadProgress = null
                installApkCallback?.invoke(file)
                messages.tryEmit("安装包已就绪，请按系统提示完成安装")
            } catch (e: Exception) {
                downloadProgress = null
                messages.tryEmit(e.message ?: "下载失败")
            }
        }
    }

    var installApkCallback: ((File) -> Unit)? = null

    fun dismissUpdateDialog() {
        if (downloadProgress == null) pendingUpdate = null
    }
}
