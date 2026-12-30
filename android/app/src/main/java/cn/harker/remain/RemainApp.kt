package cn.harker.remain

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.FileProvider
import androidx.lifecycle.viewmodel.compose.viewModel
import cn.harker.remain.ui.*
import cn.harker.remain.ui.components.QuotaBar
import cn.harker.remain.ui.components.TabGlyph
import cn.harker.remain.ui.components.TabIconType
import cn.harker.remain.ui.theme.RemainTheme
import java.io.File

@Composable
fun RemainApp() {
    val vm: AppViewModel = viewModel()
    val context = LocalContext.current
    val snackbar = remember { SnackbarHostState() }

    LaunchedEffect(Unit) {
        vm.messages.collect { snackbar.showSnackbar(it) }
    }

    DisposableEffect(context) {
        vm.installApkCallback = { file -> launchApkInstall(context, file) }
        onDispose { vm.installApkCallback = null }
    }

    RemainTheme(mode = vm.themeMode) {
        Surface(modifier = Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
            if (!vm.loggedIn) {
                Scaffold(
                    snackbarHost = { SnackbarHost(snackbar) },
                    containerColor = MaterialTheme.colorScheme.background,
                ) { padding ->
                    LoginScreen(vm, modifier = Modifier.padding(padding).statusBarsPadding())
                }
            } else {
                BackHandler(enabled = vm.selectedTab != 0) { vm.selectedTab = 0 }
                Scaffold(
                    snackbarHost = { SnackbarHost(snackbar) },
                    containerColor = MaterialTheme.colorScheme.background,
                    bottomBar = {
                        NavigationBar(containerColor = MaterialTheme.colorScheme.surface) {
                            val items = listOf(
                                Triple("额度", TabIconType.Gauge, 0),
                                Triple("用量", TabIconType.Chart, 1),
                                Triple("对比", TabIconType.Compare, 2),
                                Triple("我的", TabIconType.User, 3),
                            )
                            items.forEach { (label, icon, idx) ->
                                NavigationBarItem(
                                    selected = vm.selectedTab == idx,
                                    onClick = {
                                        vm.selectedTab = idx
                                        if (idx == 2) vm.loadCompare()
                                    },
                                    icon = { TabGlyph(icon, color = if (vm.selectedTab == idx) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant) },
                                    label = { Text(label, fontSize = 12.sp) },
                                )
                            }
                        }
                    },
                ) { padding ->
                    val mod = Modifier.padding(padding).statusBarsPadding()
                    when (vm.selectedTab) {
                        0 -> OverviewScreen(vm, mod)
                        1 -> UsageScreen(vm, mod)
                        2 -> CompareScreen(vm, mod)
                        else -> MeScreen(vm, mod)
                    }
                }
            }

            val update = vm.pendingUpdate
            if (update != null) {
                AlertDialog(
                    onDismissRequest = { vm.dismissUpdateDialog() },
                    title = { Text("发现新版本 v${update.versionName}", fontWeight = FontWeight.Bold) },
                    text = {
                        Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                            Text(update.notes, fontSize = 14.sp, lineHeight = 21.sp)
                            val p = vm.downloadProgress
                            if (p != null) {
                                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                                    Text("正在下载并校验 $p%", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                    QuotaBar(p / 100f, MaterialTheme.colorScheme.primary, 8.dp)
                                }
                            }
                        }
                    },
                    confirmButton = {
                        Button(onClick = { vm.startDownloadUpdate() }, enabled = vm.downloadProgress == null) {
                            Text(if (vm.downloadProgress == null) "下载并安装" else "下载中…")
                        }
                    },
                    dismissButton = {
                        TextButton(onClick = { vm.dismissUpdateDialog() }, enabled = vm.downloadProgress == null) { Text("稍后") }
                    },
                )
            }
        }
    }
}

private fun launchApkInstall(context: Context, file: File) {
    try {
        val pm = context.packageManager
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !pm.canRequestPackageInstalls()) {
            val settingsIntent = Intent(
                Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                Uri.parse("package:${context.packageName}"),
            ).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            context.startActivity(settingsIntent)
            return
        }
        val uri: Uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file)
        val intent = Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(uri, "application/vnd.android.package-archive")
            addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        context.startActivity(intent)
    } catch (_: Exception) {
    }
}
