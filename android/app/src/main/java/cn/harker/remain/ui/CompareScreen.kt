package cn.harker.remain.ui

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import cn.harker.remain.ui.components.*
import cn.harker.remain.ui.theme.OkGreen
import cn.harker.remain.util.Format

@Composable
fun CompareScreen(vm: AppViewModel, modifier: Modifier = Modifier) {
    var showSettings by remember { mutableStateOf(false) }
    var monthlyUsd by remember { mutableStateOf("") }
    var usdRate by remember { mutableStateOf("") }

    LaunchedEffect(Unit) { vm.loadCompare() }

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 14.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item {
            ScreenHeader(
                title = "账号对比",
                subtitle = "同口径对比各 Gork 账号投入与产出",
                refreshing = vm.compareLoading,
                onRefresh = { vm.loadCompare(true) },
            )
        }

        vm.bootstrap?.let { b ->
            item {
                AppCard {
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                        Text("成本参数", fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                        TextButton(onClick = {
                            monthlyUsd = if (b.settings.monthlyPlanUsd > 0) b.settings.monthlyPlanUsd.toString() else ""
                            usdRate = if (b.settings.usdCnyRate > 0) b.settings.usdCnyRate.toString() else ""
                            showSettings = true
                        }) { Text("修改") }
                    }
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                        Text("默认月费：" + (if (b.settings.monthlyPlanUsd > 0) "USD " + String.format("%.2f", b.settings.monthlyPlanUsd) else "未设置"), fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        Text("汇率：${if (b.settings.usdCnyRate > 0) String.format("%.3f", b.settings.usdCnyRate) else "默认"}", fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                }
            }
        }

        if (vm.compareError.isNotBlank() && vm.compareRows.isEmpty()) {
            item { ErrorCard(vm.compareError, onRetry = { vm.loadCompare(true) }) }
        }
        if (vm.compareLoading && vm.compareRows.isEmpty()) {
            item { Box(Modifier.fillMaxWidth().padding(32.dp), contentAlignment = Alignment.Center) { CircularProgressIndicator() } }
        }

        val validMillion = vm.compareRows.filter { it.totalTokens > 0 }.map { it.cnyPerMillion }
        val bestMillion = validMillion.minOrNull()
        items(vm.compareRows, key = { it.accountId }) { row ->
            val isBest = bestMillion != null && row.totalTokens > 0 && row.cnyPerMillion <= bestMillion + 1e-9
            AppCard {
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text(row.label, fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
                        Text(listOf(row.channelLabel, row.windowLabel).filter { it.isNotBlank() }.joinToString(" · "), fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                    if (isBest) Badge("性价比最优", OkGreen.copy(alpha = 0.12f), OkGreen)
                    if (row.remainingPercent != null) {
                        Spacer(Modifier.width(8.dp))
                        Badge("余 ${Format.percent(row.remainingPercent)}", MaterialTheme.colorScheme.primaryContainer, MaterialTheme.colorScheme.primary)
                    }
                }
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    StatTile("窗口总投入", Format.money(row.totalCny), modifier = Modifier.weight(1f))
                    StatTile("日均持有", Format.money(row.dailyHoldingCny), modifier = Modifier.weight(1f))
                }
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    StatTile("每百万 Token", if (row.totalTokens > 0) Format.money(row.cnyPerMillion) else "—", modifier = Modifier.weight(1f), valueColor = if (isBest) OkGreen else MaterialTheme.colorScheme.onSurface)
                    StatTile("单次请求成本", if (row.eventCount > 0) Format.money(row.cnyPerRequest) else "—", modifier = Modifier.weight(1f))
                }
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                    Text("请求 ${Format.int(row.eventCount)} 次 · Token ${Format.compact(row.totalTokens)}", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                if (row.error.isNotBlank()) Text(row.error, fontSize = 12.sp, color = MaterialTheme.colorScheme.error)
            }
        }
        item { Spacer(Modifier.height(12.dp)) }
    }

    if (showSettings) {
        AlertDialog(
            onDismissRequest = { if (!vm.mutating) showSettings = false },
            title = { Text("修改成本参数") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    OutlinedTextField(value = monthlyUsd, onValueChange = { monthlyUsd = it }, label = { Text("默认月费（USD）") }, singleLine = true)
                    OutlinedTextField(value = usdRate, onValueChange = { usdRate = it }, label = { Text("美元兑人民币汇率") }, singleLine = true)
                }
            },
            confirmButton = {
                Button(onClick = {
                    val usd = monthlyUsd.toDoubleOrNull()
                    val rate = usdRate.toDoubleOrNull()
                    if (usd != null && rate != null && usd in 0.0..10000.0 && rate in 0.1..100.0) {
                        vm.patchSettings(usd, rate)
                        showSettings = false
                    }
                }, enabled = !vm.mutating) { Text("保存") }
            },
            dismissButton = { TextButton(onClick = { showSettings = false }) { Text("取消") } },
        )
    }
}
