package cn.harker.remain.ui

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import cn.harker.remain.ui.components.*
import cn.harker.remain.ui.theme.BrandBlue
import cn.harker.remain.ui.theme.DoubaoAmber
import cn.harker.remain.ui.theme.OkGreen
import cn.harker.remain.util.Format

@Composable
fun UsageScreen(vm: AppViewModel, modifier: Modifier = Modifier) {
    val b = vm.bootstrap
    val isDb = vm.usageIsDoubao
    val accent = if (isDb) DoubaoAmber else BrandBlue
    val pageData = if (isDb) vm.doubaoPage else vm.cursorPage

    val accountItems = buildList {
        add("all" to "全部账号")
        if (isDb) b?.doubaoAccounts?.forEach { add(it.id to it.label) }
        else b?.cursorAccounts?.forEach { add(it.id to it.label) }
    }
    val presets = buildList {
        if (!isDb) add("cycle" to "本额度周期")
        add("today" to "今天")
        add("7d" to "近7天")
        add("30d" to "近30天")
        add("month" to "本月")
        add("all" to "全部")
    }

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 14.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item {
            ScreenHeader(
                title = "用量分析",
                subtitle = "统计区间 ${vm.currentUsageRange().first} ~ ${vm.currentUsageRange().second}",
                refreshing = vm.usageLoading,
                onRefresh = { vm.refreshUsageAll() },
            )
        }
        item {
            PillTabs(
                options = listOf("cursor" to "Gork Build", "doubao" to "豆包"),
                selectedKey = if (isDb) "doubao" else "cursor",
                onSelect = { vm.setUsagePlatform(it == "doubao") },
            )
        }
        item { ChipRow(items = accountItems, selected = vm.usageAccountId, onSelect = { vm.setUsageAccount(it) }, leading = "账号") }
        item { ChipRow(items = presets, selected = vm.usagePreset, onSelect = { vm.applyUsagePreset(it) }, leading = "时间") }

        if (vm.usageLoading && pageData == null) {
            item {
                Box(Modifier.fillMaxWidth().padding(vertical = 40.dp), contentAlignment = Alignment.Center) {
                    CircularProgressIndicator(color = accent)
                }
            }
        }
        if (vm.usageError.isNotBlank() && pageData == null && !vm.usageLoading) {
            item { ErrorCard(vm.usageError, onRetry = { vm.loadUsage(true) }) }
        }

        if (pageData != null) {
            item {
                AppCard {
                    Text("核心指标", fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                    if (!isDb) {
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            StatTile("实付金额", Format.money(pageData.primaryKpi), modifier = Modifier.weight(1f), valueColor = accent)
                            StatTile("请求次数", Format.int(pageData.secondaryKpi.toLong()), modifier = Modifier.weight(1f))
                        }
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            StatTile("Token 用量", Format.compact(pageData.tertiaryKpi), modifier = Modifier.weight(1f))
                            StatTile("套餐分摊", Format.money(pageData.extraKpi), modifier = Modifier.weight(1f))
                        }
                    } else {
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            StatTile("消耗积分", Format.points(pageData.primaryKpi), modifier = Modifier.weight(1f), valueColor = accent)
                            StatTile("使用次数", Format.int(pageData.secondaryKpi.toLong()), modifier = Modifier.weight(1f))
                        }
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            StatTile("估算 Token", Format.compact(pageData.tertiaryKpi), "对话参考口径", modifier = Modifier.weight(1f))
                            StatTile("节省积分", Format.points(pageData.extraKpi), modifier = Modifier.weight(1f))
                        }
                    }
                }
            }

            item {
                AppCard {
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                        Text("每日走势", fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            val opts = if (isDb) listOf(0 to "积分", 1 to "次数") else listOf(0 to "实付", 1 to "次数")
                            opts.forEach { (m, label) ->
                                val active = vm.usageMetric == m
                                Surface(
                                    onClick = { vm.usageMetric = m },
                                    shape = MaterialTheme.shapes.small,
                                    color = if (active) MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.surfaceVariant,
                                ) {
                                    Text(
                                        label, fontSize = 12.sp, color = if (active) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant,
                                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 4.dp),
                                    )
                                }
                            }
                        }
                    }
                    if (pageData.daily.isEmpty()) {
                        Text("所选区间暂无记录", fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    } else {
                        DailyBarChart(
                            points = pageData.daily,
                            metric = vm.usageMetric,
                            accent = accent,
                            valueOf = { if (vm.usageMetric == 1) it.count else it.value },
                            formatValue = { d ->
                                if (vm.usageMetric == 1) "${Format.points(d.count)} 次"
                                else if (isDb) "${Format.points(d.value)} 积分" else Format.money(d.value)
                            },
                        )
                    }
                }
            }

            if (pageData.models.isNotEmpty()) {
                item {
                    AppCard {
                        Text("模型排行", fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                        val top = pageData.models.take(8)
                        val maxV = top.maxOfOrNull { it.value } ?: 1.0
                        top.forEach { m ->
                            Column(verticalArrangement = Arrangement.spacedBy(5.dp)) {
                                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                                    Text(m.name, fontSize = 13.sp, fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                                    Spacer(Modifier.width(8.dp))
                                    Text(
                                        if (isDb) "${Format.points(m.value)} 积分" else Format.money(m.value),
                                        fontSize = 13.sp, fontWeight = FontWeight.SemiBold, color = accent,
                                    )
                                }
                                QuotaBar(if (maxV > 0) (m.value / maxV).toFloat() else 0f, accent, 6.dp)
                                Text("${m.extraText} · ${Format.int(m.count.toLong())} 次", fontSize = 11.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                    }
                }
            }

            item {
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                    Text("明细记录", fontSize = 17.sp, fontWeight = FontWeight.Bold)
                    Text("共 ${Format.int(pageData.total.toLong())} 条", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
            if (pageData.records.isEmpty()) {
                item {
                    AppCard { Text("当前筛选条件下暂无明细记录", fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                }
            }
            itemsIndexed(pageData.records) { idx, rec ->
                AppCard(contentPadding = 14.dp) {
                    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text(rec.model.ifBlank { rec.title }, fontSize = 14.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            if (rec.title.isNotBlank() && rec.title != rec.model) {
                                Text(rec.title, fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            }
                            Text(
                                listOf(Format.dateTime(rec.timeMs), rec.accountLabel, rec.metaText).filter { it.isNotBlank() && it != "—" }.distinct().joinToString(" · "),
                                fontSize = 11.sp, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis,
                            )
                        }
                        Spacer(Modifier.width(10.dp))
                        Text(rec.amountText, fontSize = 14.sp, fontWeight = FontWeight.Bold, color = if (rec.isFree) OkGreen else accent)
                    }
                }
            }
            if (pageData.page < pageData.totalPages) {
                item {
                    OutlinedButton(
                        onClick = { vm.loadUsage(false) },
                        enabled = !vm.usageLoadingMore,
                        modifier = Modifier.fillMaxWidth(),
                    ) { Text(if (vm.usageLoadingMore) "加载中…" else "加载更多") }
                }
            }
        }
        item { Spacer(Modifier.height(12.dp)) }
    }
}
