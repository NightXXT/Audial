package br.com.audial.ui

import android.os.Build
import androidx.compose.material3.MaterialExpressiveTheme
import androidx.compose.material3.MotionScheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.dynamicDarkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import br.com.audial.playback.Settings

/** O esquema escuro gerado do rosa do Audial (#F43F5E), o mesmo do beta. */
val AudialScheme = darkColorScheme(
    primary = Color(0xFFFFB2BB),
    onPrimary = Color(0xFF67001F),
    primaryContainer = Color(0xFF8E0F35),
    onPrimaryContainer = Color(0xFFFFD9DC),
    secondaryContainer = Color(0xFF5C3F43),
    onSecondaryContainer = Color(0xFFFFD9DC),
    tertiary = Color(0xFFD0BCFF),
    onTertiary = Color(0xFF381E72),
    background = Color(0xFF191113),
    surface = Color(0xFF191113),
    surfaceContainerLowest = Color(0xFF140C0E),
    surfaceContainerLow = Color(0xFF22191B),
    surfaceContainer = Color(0xFF261D1F),
    surfaceContainerHigh = Color(0xFF31282A),
    surfaceContainerHighest = Color(0xFF3D3234),
    onSurface = Color(0xFFF0DEE0),
    onBackground = Color(0xFFF0DEE0),
    onSurfaceVariant = Color(0xFFD6C2C4),
    outline = Color(0xFF9F8C8E),
    outlineVariant = Color(0xFF524345),
    errorContainer = Color(0xFF93000A),
    onErrorContainer = Color(0xFFFFDAD6),
)

/** Material 3 Expressive, escuro. Android 12+: cores do papel de parede (Material You), se a opção estiver ligada. */
@Composable
fun AudialTheme(content: @Composable () -> Unit) {
    val changes by Settings.changes.collectAsState()
    val wallpaper = changes.let { Settings.wallpaperColors } && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S
    val scheme = if (wallpaper) dynamicDarkColorScheme(LocalContext.current) else AudialScheme
    MaterialExpressiveTheme(colorScheme = scheme, motionScheme = MotionScheme.expressive(), content = content)
}
