package cn.harker.remain.ui

import androidx.compose.foundation.background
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
import cn.harker.remain.ui.theme.DoubaoAmber
import cn.harker.remain.util.Format

@Composable
fun OverviewScreen(vm: AppViewModel, modifier: Modifier = Modifier) {
    val b = vm.bootstrap
    var kindFilter by remember { mutableStateOf("all") }

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 14.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item {
            ScreenHeader(
                title = "额度总览",
                subtitle = if (b != null) "云端同步于 ${Format.isoText(b.updatedAt)}" else "正在加载云端额度…",
                refreshing = vm.overviewLoading,
                onRefresh = { vm.refreshBootstrap(); vm.refreshUsageAll() },
            )
        }

        if (b != null) {
            item {
                val minCursor = b.cursorAccounts.mapNotNull { it.remainingPercent }.minOrNull()
                val pointsSum = b.doubaoAccounts.mapNotNull { it.availablePoints }.sum()
                AppCard {
                    Row(Modifier.fillMaxWidth()) {
                        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text("Gork Build 最低剩余", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            Text(Format.percent(minCursor), fontSize = 26.sp, fontWeight = FontWeight.Bold, color = quotaColor(minCursor))
                            Text("${b.cursorAccounts.size} 个账号", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                        Box(Modifier.width(1.dp).height(60.dp).background(MaterialTheme.colorScheme.outlineVariant))
                        Spacer(Modifier.width(18.dp))
                        Column(Modifier.weight(1.3f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text("豆包可用积分合计", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            Text(Format.points(pointsSum), fontSize = 26.sp, fontWeight = FontWeight.Bold, color = DoubaoAmber)
                            Text("${b.doubaoAccounts.size} 个豆包账号", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
            }
            item {
                ChipRow(
                    items = listOf("all" to "全部", "cursor" to "Gork Build", "doubao" to "豆包"),
                    selected = kindFilter,
                    onSelect = { kindFilter = it },
                )
            }

            if (kindFilter != "doubao") {
                if (b.cursorAccounts.isEmpty()) {
                    item {
                        AppCard { Text("暂无 Gork Build 账号额度，桌面端刷新后自动同步到手机。", fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                    }
                }
                items(b.cursorAccounts, key = { "cur-" + it.id }) { acc ->
                    val qc = quotaColor(acc.remainingPercent)
                    AppCard {
                        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                            Text(acc.label, fontSize = 16.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f), maxLines = 1)
                            if (acc.id == b.activeAccountId) Badge("默认", MaterialTheme.colorScheme.primaryContainer, MaterialTheme.colorScheme.primary)
                            Spacer(Modifier.width(8.dp))
                            Text(Format.percent(acc.remainingPercent), fontSize = 22.sp, fontWeight = FontWeight.Bold, color = qc)
                        }
                        QuotaBar(Format.pctBar(acc.remainingPercent), qc, 8.dp)
                        val cyc = listOf(acc.cycleStart.take(10), acc.cycleEnd.take(10)).filter { it.isNotBlank() }.joinToString(" ~ ")
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            Text(listOf(acc.membershipType, acc.channel).filter { it.isNotBlank() }.joinToString(" · ").ifBlank { "Gork Build 账号" }, fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            if (cyc.isNotBlank()) Text(cyc, fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                        if (acc.error.isNotBlank()) Text("状态提醒：${acc.error}", fontSize = 12.sp, color = MaterialTheme.colorScheme.error)
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                            Text("更新 ${Format.isoText(acc.updatedAt)}", fontSize = 11.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            TextButton(onClick = { vm.openAccountUsage(false, acc.id) }, contentPadding = PaddingValues(0.dp)) { Text("查看用量 ›", fontSize = 13.sp) }
                        }
                    }
                }
            }

            if (kindFilter != "cursor") {
                if (b.doubaoAccounts.isEmpty()) {
                    item {
                        AppCard { Text("暂未同步豆包额度。桌面端登录豆包账号并刷新后，这里会显示剩余百分比与真实可用积分。", fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                    }
                }
                items(b.doubaoAccounts, key = { "db-" + it.id }) { acc ->
                    val qc = quotaColor(acc.remainingPercent)
                    AppCard {
                        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                            Text(acc.label, fontSize = 16.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f), maxLines = 1)
                            Badge("豆包", MaterialTheme.colorScheme.secondary.copy(alpha = 0.12f), DoubaoAmber)
                            Spacer(Modifier.width(8.dp))
                            Text(if (acc.remainingPercent != null) Format.percent(acc.remainingPercent) else "—", fontSize = 22.sp, fontWeight = FontWeight.Bold, color = qc)
                        }
                        QuotaBar(Format.pctBar(acc.remainingPercent), qc, 8.dp)
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            Text(
                                if (acc.availablePoints != null) "可用额度 ${Format.points(acc.availablePoints)} 积分" else "可用积分待同步",
                                fontSize = 13.sp, fontWeight = FontWeight.Medium, color = DoubaoAmber,
                            )
                            if (acc.monthlyCount > 0) Text("本月 ${acc.monthlyCount} 次", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                        acc.details.take(3).forEach { d ->
                            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                                Text(d.name, fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, modifier = Modifier.weight(1f))
                                Spacer(Modifier.width(8.dp))
                                Text(
                                    buildString {
                                        if (d.remaining != null) append("剩 ${Format.points(d.remaining)}")
                                        if (d.usedPercent != null) append(if (isEmpty()) "已用 ${d.usedPercent}%" else " · 已用 ${d.usedPercent}%")
                                    }.ifBlank { "—" },
                                    fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                        }
                        if (acc.error.isNotBlank()) Text("状态提醒：${acc.error}", fontSize = 12.sp, color = MaterialTheme.colorScheme.error)
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                            Text("更新 ${Format.isoText(acc.updatedAt)}", fontSize = 11.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            TextButton(onClick = { vm.openAccountUsage(true, acc.id) }, contentPadding = PaddingValues(0.dp)) { Text("查看明细 ›", fontSize = 13.sp) }
                        }
                    }
                }
            }
        }

        if (vm.overviewError.isNotBlank() && b != null) {
            item { Text(vm.overviewError, fontSize = 12.sp, color = MaterialTheme.colorScheme.error) }
        } else if (b == null && !vm.overviewLoading && vm.overviewError.isNotBlank()) {
            item { ErrorCard(vm.overviewError, onRetry = { vm.refreshBootstrap(); vm.loadUsage(true) }) }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}
