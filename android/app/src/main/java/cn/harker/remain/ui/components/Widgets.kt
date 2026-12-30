package cn.harker.remain.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import cn.harker.remain.data.DailyPoint
import cn.harker.remain.ui.theme.BrandBlue
import cn.harker.remain.ui.theme.DoubaoAmber
import cn.harker.remain.ui.theme.DangerRed
import cn.harker.remain.ui.theme.OkGreen
import cn.harker.remain.util.Format

@Composable
fun AppCard(modifier: Modifier = Modifier, contentPadding: Dp = 16.dp, onClick: (() -> Unit)? = null, content: @Composable ColumnScope.() -> Unit) {
    Surface(
        modifier = modifier.fillMaxWidth().then(if (onClick != null) Modifier.clickable(onClick = onClick) else Modifier),
        shape = RoundedCornerShape(18.dp),
        color = MaterialTheme.colorScheme.surface,
        border = BorderStroke(1.dp, MaterialTheme.colorScheme.outlineVariant),
        tonalElevation = 0.dp,
        shadowElevation = 0.dp,
    ) {
        Column(Modifier.padding(contentPadding), verticalArrangement = Arrangement.spacedBy(10.dp), content = content)
    }
}

@Composable
fun BrandLogo(size: Dp = 40.dp) {
    val blue = MaterialTheme.colorScheme.primary
    Canvas(Modifier.size(size)) {
        val s = this.size.minDimension
        val stroke = s * 0.14f
        drawArc(
            color = blue.copy(alpha = 0.18f),
            startAngle = 0f, sweepAngle = 360f, useCenter = false,
            topLeft = Offset(stroke, stroke), size = Size(s - 2 * stroke, s - 2 * stroke),
            style = Stroke(stroke, cap = StrokeCap.Round),
        )
        drawArc(
            color = blue,
            startAngle = -90f, sweepAngle = 265f, useCenter = false,
            topLeft = Offset(stroke, stroke), size = Size(s - 2 * stroke, s - 2 * stroke),
            style = Stroke(stroke, cap = StrokeCap.Round),
        )
        drawArc(
            color = Color(0xFFF59E0B),
            startAngle = 195f, sweepAngle = 60f, useCenter = false,
            topLeft = Offset(stroke * 1.6f, stroke * 1.6f), size = Size(s - 3.2f * stroke, s - 3.2f * stroke),
            style = Stroke(stroke * 0.85f, cap = StrokeCap.Round),
        )
    }
}

enum class TabIconType { Gauge, Chart, Compare, User, Refresh }

@Composable
fun TabGlyph(type: TabIconType, modifier: Modifier = Modifier, color: Color = LocalContentColor.current) {
    Canvas(modifier.size(22.dp)) {
        val w = size.width
        val st = w * 0.11f
        when (type) {
            TabIconType.Gauge -> {
                drawArc(color, 135f, 270f, false, topLeft = Offset(w * 0.14f, w * 0.18f), size = Size(w * 0.72f, w * 0.72f), style = Stroke(st, cap = StrokeCap.Round))
                drawLine(color, Offset(w * 0.5f, w * 0.56f), Offset(w * 0.68f, w * 0.36f), strokeWidth = st, cap = StrokeCap.Round)
                drawCircle(color, st * 0.85f, Offset(w * 0.5f, w * 0.56f))
            }
            TabIconType.Chart -> {
                drawLine(color, Offset(w * 0.16f, w * 0.86f), Offset(w * 0.86f, w * 0.86f), strokeWidth = st, cap = StrokeCap.Round)
                drawRoundRect(color, topLeft = Offset(w * 0.2f, w * 0.46f), size = Size(w * 0.15f, w * 0.34f), cornerRadius = CornerRadius(st / 2))
                drawRoundRect(color, topLeft = Offset(w * 0.43f, w * 0.24f), size = Size(w * 0.15f, w * 0.56f), cornerRadius = CornerRadius(st / 2))
                drawRoundRect(color, topLeft = Offset(w * 0.66f, w * 0.38f), size = Size(w * 0.15f, w * 0.42f), cornerRadius = CornerRadius(st / 2))
            }
            TabIconType.Compare -> {
                drawLine(color, Offset(w * 0.33f, w * 0.2f), Offset(w * 0.33f, w * 0.8f), strokeWidth = st * 1.3f, cap = StrokeCap.Round)
                drawLine(color, Offset(w * 0.67f, w * 0.32f), Offset(w * 0.67f, w * 0.8f), strokeWidth = st * 1.3f, cap = StrokeCap.Round)
                drawLine(color, Offset(w * 0.16f, w * 0.8f), Offset(w * 0.84f, w * 0.8f), strokeWidth = st, cap = StrokeCap.Round)
            }
            TabIconType.User -> {
                drawCircle(color, w * 0.17f, Offset(w * 0.5f, w * 0.32f), style = Stroke(st))
                drawArc(color, 195f, 150f, false, topLeft = Offset(w * 0.2f, w * 0.5f), size = Size(w * 0.6f, w * 0.42f), style = Stroke(st, cap = StrokeCap.Round))
            }
            TabIconType.Refresh -> {
                drawArc(color, -60f, 285f, false, topLeft = Offset(w * 0.16f, w * 0.16f), size = Size(w * 0.68f, w * 0.68f), style = Stroke(st, cap = StrokeCap.Round))
                drawLine(color, Offset(w * 0.5f, w * 0.1f), Offset(w * 0.8f, w * 0.18f), strokeWidth = st, cap = StrokeCap.Round)
            }
        }
    }
}

@Composable
fun QuotaBar(progress: Float, color: Color, height: Dp = 8.dp, modifier: Modifier = Modifier) {
    Box(modifier.fillMaxWidth().height(height).clip(RoundedCornerShape(50)).background(color.copy(alpha = 0.12f))) {
        Box(Modifier.fillMaxHeight().fillMaxWidth(progress.coerceIn(0f, 1f)).clip(RoundedCornerShape(50)).background(color))
    }
}

fun quotaColor(pct: Double?): Color = when {
    pct == null -> BrandBlue
    pct < 20 -> DangerRed
    pct < 50 -> Color(0xFFF59E0B)
    else -> OkGreen
}

@Composable
fun Badge(text: String, bg: Color, fg: Color) {
    Box(Modifier.clip(RoundedCornerShape(6.dp)).background(bg).padding(horizontal = 7.dp, vertical = 2.dp)) {
        Text(text, fontSize = 11.sp, fontWeight = FontWeight.Medium, color = fg)
    }
}

@Composable
fun PillTabs(options: List<Pair<String, String>>, selectedKey: String, onSelect: (String) -> Unit, modifier: Modifier = Modifier) {
    Row(
        modifier = modifier.fillMaxWidth().clip(RoundedCornerShape(12.dp)).background(MaterialTheme.colorScheme.surfaceVariant).padding(4.dp),
        horizontalArrangement = Arrangement.spacedBy(4.dp),
    ) {
        options.forEach { (key, label) ->
            val selected = key == selectedKey
            Box(
                modifier = Modifier.weight(1f).clip(RoundedCornerShape(9.dp))
                    .background(if (selected) MaterialTheme.colorScheme.surface else Color.Transparent)
                    .clickable { onSelect(key) }.padding(vertical = 9.dp),
                contentAlignment = Alignment.Center,
            ) {
                Text(
                    label,
                    fontSize = 14.sp,
                    fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Normal,
                    color = if (selected) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }
}

@Composable
fun ChipRow(items: List<Pair<String, String>>, selected: String, onSelect: (String) -> Unit, leading: String? = null) {
    Row(
        modifier = Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        if (leading != null) {
            Text(leading, fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.align(Alignment.CenterVertically).padding(end = 2.dp))
        }
        items.forEach { (key, label) ->
            val active = key == selected
            Surface(
                modifier = Modifier.clip(RoundedCornerShape(50)).clickable { onSelect(key) },
                color = if (active) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.surfaceVariant,
                shape = RoundedCornerShape(50),
            ) {
                Text(
                    label,
                    fontSize = 12.sp,
                    fontWeight = if (active) FontWeight.SemiBold else FontWeight.Normal,
                    color = if (active) MaterialTheme.colorScheme.onPrimary else MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 7.dp),
                )
            }
        }
    }
}

@Composable
fun StatTile(title: String, value: String, subtitle: String = "", modifier: Modifier = Modifier, valueColor: Color = MaterialTheme.colorScheme.onSurface) {
    Surface(
        modifier = modifier,
        shape = RoundedCornerShape(14.dp),
        color = MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.65f),
    ) {
        Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(title, fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Text(value, fontSize = 20.sp, fontWeight = FontWeight.Bold, color = valueColor, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (subtitle.isNotBlank()) {
                Text(subtitle, fontSize = 11.sp, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}

@Composable
fun DailyBarChart(
    points: List<DailyPoint>,
    metric: Int,
    accent: Color,
    formatValue: (DailyPoint) -> String,
    valueOf: (DailyPoint) -> Double,
    modifier: Modifier = Modifier,
) {
    if (points.isEmpty()) return
    val display = if (points.size > 45) points.takeLast(45) else points
    var selected by remember(display) { mutableStateOf(display.lastIndex.coerceAtLeast(0)) }
    val labelColor = MaterialTheme.colorScheme.onSurfaceVariant
    val gridColor = MaterialTheme.colorScheme.outlineVariant
    val maxVal = display.maxOfOrNull { valueOf(it) } ?: 1.0
    val topV = maxOf(maxVal, 1.0)
    val idx = selected.coerceIn(0, display.lastIndex)
    val cur = display[idx]

    Column(modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
            Text(cur.date, fontSize = 12.sp, color = labelColor)
            Text(formatValue(cur), fontSize = 13.sp, fontWeight = FontWeight.SemiBold, color = accent)
        }
        Box(Modifier.fillMaxWidth().height(150.dp)) {
            Canvas(
                Modifier.fillMaxSize().pointerInput(display, metric) {
                    detectTapGestures { pos ->
                        val barSlot = size.width / display.size.coerceAtLeast(1)
                        selected = (pos.x / barSlot).toInt().coerceIn(0, display.lastIndex)
                    }
                }
            ) {
                val n = display.size
                val slot = size.width / n.coerceAtLeast(1)
                val barW = (slot * 0.62f).coerceAtMost(26f)
                drawLine(gridColor, Offset(0f, size.height - 2f), Offset(size.width, size.height - 2f), strokeWidth = 2f)
                drawLine(gridColor.copy(alpha = 0.55f), Offset(0f, size.height * 0.5f), Offset(size.width, size.height * 0.5f), strokeWidth = 1f)
                display.forEachIndexed { i, p ->
                    val v = valueOf(p)
                    val h = if (topV > 0) (v / topV * (size.height - 12f)).toFloat().coerceAtLeast(if (v > 0) 5f else 0f) else 0f
                    val left = i * slot + (slot - barW) / 2f
                    val top = size.height - 2f - h
                    drawRoundRect(
                        color = if (i == idx) accent else accent.copy(alpha = 0.55f),
                        topLeft = Offset(left, top),
                        size = Size(barW, h.coerceAtLeast(2f)),
                        cornerRadius = CornerRadius(5f, 5f),
                    )
                }
            }
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Text(display.first().date.drop(5), fontSize = 11.sp, color = labelColor)
            Text(display[display.lastIndex / 2].date.drop(5), fontSize = 11.sp, color = labelColor)
            Text(display.last().date.drop(5), fontSize = 11.sp, color = labelColor)
        }
    }
}
