package cn.harker.remain.ui

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import cn.harker.remain.ui.components.AppCard
import cn.harker.remain.ui.components.BrandLogo
import cn.harker.remain.ui.components.PillTabs
import cn.harker.remain.ui.theme.OkGreen

@Composable
fun LoginScreen(vm: AppViewModel, modifier: Modifier = Modifier) {
    var mode by remember { mutableStateOf("login") }
    var email by remember { mutableStateOf("") }
    var password by remember { mutableStateOf("") }
    var code by remember { mutableStateOf("") }
    var newPassword by remember { mutableStateOf("") }
    var stepSent by remember { mutableStateOf(false) }
    val uriHandler = LocalUriHandler.current

    Column(
        modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState()).imePadding().padding(horizontal = 20.dp, vertical = 20.dp),
        verticalArrangement = Arrangement.spacedBy(18.dp),
    ) {
        Spacer(Modifier.height(16.dp))
        Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
            BrandLogo(54.dp)
            Text("余量计 Remain", fontSize = 28.sp, fontWeight = FontWeight.Bold, color = MaterialTheme.colorScheme.onBackground)
            Text("手机端 · Gork Build 与豆包额度、用量随身看", fontSize = 14.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }

        PillTabs(
            options = listOf("login" to "登录", "register" to "注册账号", "reset" to "找回密码"),
            selectedKey = mode,
            onSelect = { mode = it; vm.authError = ""; vm.authNotice = ""; stepSent = false },
        )

        AppCard {
            if (mode == "login") {
                OutlinedTextField(
                    value = email, onValueChange = { email = it },
                    label = { Text("邮箱") }, singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email),
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = password, onValueChange = { password = it },
                    label = { Text("密码") }, singleLine = true,
                    visualTransformation = PasswordVisualTransformation(),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password),
                    modifier = Modifier.fillMaxWidth(),
                )
                Button(
                    onClick = { vm.login(email, password) },
                    enabled = !vm.authLoading,
                    modifier = Modifier.fillMaxWidth().height(48.dp),
                    shape = MaterialTheme.shapes.medium,
                ) {
                    if (vm.authLoading) CircularProgressIndicator(Modifier.size(20.dp), color = MaterialTheme.colorScheme.onPrimary, strokeWidth = 2.dp)
                    else Text("登录", fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
                }
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                    TextButton(onClick = { mode = "register"; vm.authError = ""; vm.authNotice = "" }) { Text("注册新账号", fontSize = 13.sp) }
                    TextButton(onClick = { vm.register(email, password.orEmpty(), resendOnly = true) }, enabled = !vm.authLoading) { Text("重发验证邮件", fontSize = 13.sp) }
                }
            } else if (mode == "register") {
                OutlinedTextField(
                    value = email, onValueChange = { email = it },
                    label = { Text("邮箱") }, singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email),
                    modifier = Modifier.fillMaxWidth(),
                )
                if (!stepSent) {
                    OutlinedTextField(
                        value = password, onValueChange = { password = it },
                        label = { Text("设置密码（至少 8 位）") }, singleLine = true,
                        visualTransformation = PasswordVisualTransformation(),
                        modifier = Modifier.fillMaxWidth(),
                    )
                    Button(
                        onClick = { stepSent = true; vm.register(email, password) },
                        enabled = !vm.authLoading,
                        modifier = Modifier.fillMaxWidth().height(46.dp),
                    ) { Text("获取邮箱验证码") }
                } else {
                    OutlinedTextField(
                        value = code, onValueChange = { code = it },
                        label = { Text("6 位邮箱验证码") }, singleLine = true,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                        modifier = Modifier.fillMaxWidth(),
                    )
                    Button(
                        onClick = { vm.register(email, password, verifyCode = code) },
                        enabled = !vm.authLoading && code.isNotBlank(),
                        modifier = Modifier.fillMaxWidth().height(46.dp),
                    ) { Text("验证并启用账号") }
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                        TextButton(onClick = { vm.register(email, password, resendOnly = true) }) { Text("重新发送") }
                        TextButton(onClick = { stepSent = false }) { Text("返回上一步") }
                    }
                }
            } else {
                OutlinedTextField(
                    value = email, onValueChange = { email = it },
                    label = { Text("注册邮箱") }, singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email),
                    modifier = Modifier.fillMaxWidth(),
                )
                if (!stepSent) {
                    Button(
                        onClick = { stepSent = true; vm.resetPassword(email) },
                        enabled = !vm.authLoading,
                        modifier = Modifier.fillMaxWidth().height(46.dp),
                    ) { Text("发送重置验证码") }
                } else {
                    OutlinedTextField(
                        value = code, onValueChange = { code = it },
                        label = { Text("邮箱验证码") }, singleLine = true,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = newPassword, onValueChange = { newPassword = it },
                        label = { Text("新密码（至少 8 位）") }, singleLine = true,
                        visualTransformation = PasswordVisualTransformation(),
                        modifier = Modifier.fillMaxWidth(),
                    )
                    Button(
                        onClick = { vm.resetPassword(email, code, newPassword); mode = "login" },
                        enabled = !vm.authLoading && code.isNotBlank() && newPassword.length >= 8,
                        modifier = Modifier.fillMaxWidth().height(46.dp),
                    ) { Text("重置密码并登录") }
                }
            }
        }

        if (vm.authError.isNotBlank()) {
            Surface(color = MaterialTheme.colorScheme.errorContainer, shape = MaterialTheme.shapes.medium) {
                Text(vm.authError, color = MaterialTheme.colorScheme.onErrorContainer, fontSize = 13.sp, modifier = Modifier.padding(12.dp))
            }
        }
        if (vm.authNotice.isNotBlank()) {
            Surface(color = MaterialTheme.colorScheme.primaryContainer, shape = MaterialTheme.shapes.medium) {
                Text(vm.authNotice, color = OkGreen, fontSize = 13.sp, modifier = Modifier.padding(12.dp))
            }
        }

        Text(
            "使用「余量计 Remain」云同步账号登录。明细与额度来自云端已同步数据，Token 与 Cookie 仅保存在本机加密存储中，不会下发到手机。",
            fontSize = 12.sp, lineHeight = 18.sp, color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.Center) {
            TextButton(onClick = { uriHandler.openUri("https://remain.harker.cn/android.html") }) {
                Text("获取网页版 / 下载说明", fontSize = 13.sp)
            }
        }
        Spacer(Modifier.height(20.dp))
    }
}
