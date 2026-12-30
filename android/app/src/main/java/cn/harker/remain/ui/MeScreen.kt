package cn.harker.remain.ui

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import cn.harker.remain.BuildConfig
import cn.harker.remain.ui.components.*
import cn.harker.remain.util.Format

@Composable
fun MeScreen(vm: AppViewModel, modifier: Modifier = Modifier) {
    val uriHandler = LocalUriHandler.current
    var dialog by remember { mutableStateOf("") } // active, rename, renameEdit, password
    var selectedAccountId by remember { mutableStateOf("") }
    var renameLabel by remember { mutableStateOf("") }
    var actualCny by remember { mutableStateOf("") }
    var oldPw by remember { mutableStateOf("") }
    var newPw by remember { mutableStateOf("") }

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 14.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item { ScreenHeader(title = "我的", subtitle = "账号、同步与应用设置") }

        item {
            AppCard {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    BrandLogo(46.dp)
                    Spacer(Modifier.width(12.dp))
                    Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                        Text(vm.email.ifBlank { "云同步账号" }, fontSize = 16.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        Text("服务器保存明细 · 与桌面端同步", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                }
                Text("云端快照更新：${Format.isoText(vm.bootstrap?.updatedAt ?: "")}", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }

        item {
            AppCard {
                Text("外观", fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                PillTabs(
                    options = listOf("system" to "跟随系统", "light" to "亮色", "dark" to "暗色"),
                    selectedKey = vm.themeMode,
                    onSelect = { vm.setTheme(it) },
                )
            }
        }

        item {
            AppCard(contentPadding = 4.dp) {
                Column(Modifier.padding(horizontal = 12.dp, vertical = 4.dp)) {
                    Text("账号管理", fontSize = 15.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(vertical = 8.dp))
                    MeRow("设置默认 Gork 账号", vm.bootstrap?.cursorAccounts?.firstOrNull { it.id == vm.bootstrap?.activeAccountId }?.label ?: "未设置") {
                        dialog = "active"
                    }
                    HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                    MeRow("账号改名 / 实际月费", "修改云端展示") {
                        dialog = "rename"
                    }
                    HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                    MeRow("修改登录密码", "邮箱云账号密码") {
                        oldPw = ""; newPw = ""; dialog = "password"
                    }
                }
            }
        }

        item {
            AppCard(contentPadding = 4.dp) {
                Column(Modifier.padding(horizontal = 12.dp, vertical = 4.dp)) {
                    Text("应用与更新", fontSize = 15.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(vertical = 8.dp))
                    MeRow("检查版本更新", "v${BuildConfig.VERSION_NAME} (${BuildConfig.VERSION_CODE})") { vm.checkForUpdate(true) }
                    HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                    MeRow("打开网页版用量中心", "remain.harker.cn") { uriHandler.openUri("https://remain.harker.cn/") }
                    HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                    MeRow("同步最新云端数据", "立即刷新") {
                        vm.refreshBootstrap()
                        vm.loadUsage(true)
                    }
                }
            }
        }

        item {
            OutlinedButton(
                onClick = { vm.logout() },
                modifier = Modifier.fillMaxWidth().height(48.dp),
                colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.error),
            ) { Text("退出当前账号", fontWeight = FontWeight.SemiBold) }
            Spacer(Modifier.height(8.dp))
            Box(Modifier.fillMaxWidth(), contentAlignment = Alignment.Center) { Text("余量计 Remain · Android 客户端", fontSize = 11.sp, color = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
    }

    val accounts = vm.bootstrap?.cursorAccounts.orEmpty()

    if (dialog == "active") {
        AlertDialog(
            onDismissRequest = { dialog = "" },
            title = { Text("选择默认账号") },
            text = {
                Column {
                    accounts.forEach { a ->
                        Row(
                            Modifier.fillMaxWidth().clickable { vm.setActiveAccount(a.id); dialog = "" }.padding(vertical = 12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            RadioButton(selected = a.id == vm.bootstrap?.activeAccountId, onClick = null)
                            Spacer(Modifier.width(8.dp))
                            Text(a.label, fontSize = 15.sp)
                        }
                    }
                    if (accounts.isEmpty()) Text("暂无账号", fontSize = 14.sp)
                }
            },
            confirmButton = { TextButton(onClick = { dialog = "" }) { Text("关闭") } },
        )
    }

    if (dialog == "rename") {
        AlertDialog(
            onDismissRequest = { dialog = "" },
            title = { Text("选择要修改的账号") },
            text = {
                Column {
                    accounts.forEach { a ->
                        Row(
                            Modifier.fillMaxWidth().clickable {
                                selectedAccountId = a.id
                                renameLabel = a.label
                                actualCny = a.actualCny?.toString() ?: ""
                                dialog = "renameEdit"
                            }.padding(vertical = 12.dp),
                        ) { Text(a.label, fontSize = 15.sp) }
                    }
                    if (accounts.isEmpty()) Text("暂无账号", fontSize = 14.sp)
                }
            },
            confirmButton = { TextButton(onClick = { dialog = "" }) { Text("关闭") } },
        )
    }

    if (dialog == "renameEdit") {
        AlertDialog(
            onDismissRequest = { if (!vm.mutating) dialog = "" },
            title = { Text("编辑账号信息") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    OutlinedTextField(value = renameLabel, onValueChange = { renameLabel = it }, label = { Text("账号名称（1–40 字）") }, singleLine = true)
                    OutlinedTextField(value = actualCny, onValueChange = { actualCny = it }, label = { Text("实际月费（元，可留空）") }, singleLine = true)
                }
            },
            confirmButton = {
                Button(onClick = {
                    if (renameLabel.trim().isNotBlank()) {
                        vm.renameAccount(selectedAccountId, renameLabel.trim(), actualCny.toDoubleOrNull())
                        dialog = ""
                    }
                }) { Text("保存") }
            },
            dismissButton = { TextButton(onClick = { dialog = "" }) { Text("取消") } },
        )
    }

    if (dialog == "password") {
        AlertDialog(
            onDismissRequest = { if (!vm.mutating) dialog = "" },
            title = { Text("修改登录密码") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    OutlinedTextField(value = oldPw, onValueChange = { oldPw = it }, label = { Text("当前密码") }, singleLine = true, visualTransformation = PasswordVisualTransformation())
                    OutlinedTextField(value = newPw, onValueChange = { newPw = it }, label = { Text("新密码（至少 8 位）") }, singleLine = true, visualTransformation = PasswordVisualTransformation())
                }
            },
            confirmButton = {
                Button(
                    onClick = { vm.changePassword(oldPw, newPw); dialog = "" },
                    enabled = newPw.length >= 8 && oldPw.isNotBlank() && !vm.mutating,
                ) { Text("确认修改") }
            },
            dismissButton = { TextButton(onClick = { dialog = "" }) { Text("取消") } },
        )
    }
}

@Composable
private fun MeRow(title: String, subtitle: String, onClick: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().clickable(onClick = onClick).padding(vertical = 13.dp),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(title, fontSize = 14.sp, fontWeight = FontWeight.Medium)
        Text("$subtitle ›", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
    }
}
