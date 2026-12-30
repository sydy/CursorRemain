package cn.harker.remain.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

val BrandBlue = Color(0xFF2F5BFF)
val BrandBlueSoft = Color(0xFFEEF3FF)
val DoubaoAmber = Color(0xFFD97706)
val DoubaoAmberSoft = Color(0xFFFFF5E6)
val OkGreen = Color(0xFF16A34A)
val DangerRed = Color(0xFFDC2626)

private val LightColors = lightColorScheme(
    primary = BrandBlue,
    onPrimary = Color.White,
    primaryContainer = BrandBlueSoft,
    onPrimaryContainer = Color(0xFF173FA8),
    secondary = DoubaoAmber,
    onSecondary = Color.White,
    background = Color(0xFFF4F6FA),
    onBackground = Color(0xFF171A21),
    surface = Color.White,
    onSurface = Color(0xFF171A21),
    surfaceVariant = Color(0xFFF0F2F7),
    onSurfaceVariant = Color(0xFF5B6270),
    outline = Color(0xFFD8DDE8),
    outlineVariant = Color(0xFFE8ECF3),
    error = DangerRed,
    errorContainer = Color(0xFFFEECEC),
    onErrorContainer = Color(0xFF991B1B),
)

private val DarkColors = darkColorScheme(
    primary = Color(0xFF7A9BFF),
    onPrimary = Color(0xFF0D2160),
    primaryContainer = Color(0xFF1D2D5C),
    onPrimaryContainer = Color(0xFFDCE5FF),
    secondary = Color(0xFFF5A623),
    onSecondary = Color(0xFF3B2500),
    background = Color(0xFF0F1218),
    onBackground = Color(0xFFECF0F7),
    surface = Color(0xFF181D27),
    onSurface = Color(0xFFECF0F7),
    surfaceVariant = Color(0xFF232A38),
    onSurfaceVariant = Color(0xFFAAB3C4),
    outline = Color(0xFF343E50),
    outlineVariant = Color(0xFF262E3D),
    error = Color(0xFFFF6B6B),
    errorContainer = Color(0xFF3B1B1B),
    onErrorContainer = Color(0xFFFFD4D4),
)

@Composable
fun RemainTheme(mode: String = "system", content: @Composable () -> Unit) {
    val dark = when (mode) {
        "dark" -> true
        "light" -> false
        else -> isSystemInDarkTheme()
    }
    MaterialTheme(colorScheme = if (dark) DarkColors else LightColors, content = content)
}
