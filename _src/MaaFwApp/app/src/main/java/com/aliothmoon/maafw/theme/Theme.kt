package com.aliothmoon.maafw.theme

import androidx.compose.foundation.LocalIndication
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.ColorScheme
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import com.aliothmoon.maafw.ui.components.MaaPressIndication

// 暖石色（stone）中性系，对齐早期原型 UI 观感
private val LightBackground = Color(0xFFFAF9F6)
private val LightSurface = Color(0xFFFFFFFF)
private val LightSurfaceVariant = Color(0xFFF5F5F4)
private val LightOnSurface = Color(0xFF1C1917)
private val LightOnSurfaceVariant = Color(0xFF78716C)
private val LightOutline = Color(0xFFE7E5E4)

private val DarkBackground = Color(0xFF121212)
private val DarkSurface = Color(0xFF1C1C1E)
private val DarkSurfaceVariant = Color(0xFF2C2C2E)
private val DarkOnSurface = Color(0xFFFFFFFF)
private val DarkOnSurfaceVariant = Color(0xFF98989D)
private val DarkOutline = Color(0xFF3A3A3C)

private fun createLightColorScheme(
    primary: Color,
    primaryContainer: Color,
    onPrimaryContainer: Color
): ColorScheme = lightColorScheme(
    primary = primary,
    onPrimary = Color(0xFFFFFFFF),
    primaryContainer = primaryContainer,
    onPrimaryContainer = onPrimaryContainer,
    secondary = Color(0xFFA8A29E),
    onSecondary = Color(0xFFFFFFFF),
    secondaryContainer = Color(0xFFF5F5F4),
    onSecondaryContainer = Color(0xFF1C1917),
    tertiary = primary.copy(alpha = 0.8f),
    onTertiary = Color(0xFFFFFFFF),
    tertiaryContainer = primaryContainer.copy(alpha = 0.5f),
    onTertiaryContainer = onPrimaryContainer,
    background = LightBackground,
    onBackground = LightOnSurface,
    surface = LightSurface,
    onSurface = LightOnSurface,
    surfaceVariant = LightSurfaceVariant,
    onSurfaceVariant = LightOnSurfaceVariant,
    // M3 baseline 的 surfaceContainer* 带紫调，会与暖石色盘冲突（sheet/menu 底色）；
    // sheet 底（surfaceContainerLow）取 background 同源暖灰，衬白卡片建立层级
    surfaceContainerLowest = Color(0xFFFFFFFF),
    surfaceContainerLow = LightBackground,
    surfaceContainer = Color(0xFFFAF9F6),
    surfaceContainerHigh = Color(0xFFF5F5F4),
    surfaceContainerHighest = Color(0xFFE7E5E4),
    outline = LightOutline,
    outlineVariant = LightSurfaceVariant,
    error = Color(0xfff53f3f),
    onError = Color.White,
    errorContainer = Color(0xFFFFD8D6),
    onErrorContainer = Color(0xFF690005)
)

private fun createDarkColorScheme(
    primary: Color,
    primaryContainer: Color,
    onPrimaryContainer: Color
): ColorScheme = darkColorScheme(
    primary = primary,
    onPrimary = Color(0xFFFFFFFF),
    primaryContainer = primaryContainer,
    onPrimaryContainer = onPrimaryContainer,
    secondary = Color(0xFF98989D),
    onSecondary = Color(0xFFFFFFFF),
    secondaryContainer = Color(0xFF2C2C2E),
    onSecondaryContainer = Color(0xFFE5E5EA),
    tertiary = primary.copy(alpha = 0.8f),
    onTertiary = Color(0xFFFFFFFF),
    tertiaryContainer = primaryContainer.copy(alpha = 0.5f),
    onTertiaryContainer = onPrimaryContainer,
    background = DarkBackground,
    onBackground = DarkOnSurface,
    surface = DarkSurface,
    onSurface = DarkOnSurface,
    surfaceVariant = DarkSurfaceVariant,
    onSurfaceVariant = DarkOnSurfaceVariant,
    surfaceContainerLowest = Color(0xFF0F0F0F),
    surfaceContainerLow = DarkBackground,
    surfaceContainer = Color(0xFF232325),
    surfaceContainerHigh = Color(0xFF2C2C2E),
    surfaceContainerHighest = Color(0xFF3A3A3C),
    outline = DarkOutline,
    outlineVariant = DarkSurfaceVariant,
    error = Color(0xFFFF453A),
    onError = Color(0xFF690005),
    errorContainer = Color(0xFF93000A),
    onErrorContainer = Color(0xFFFFDAD6)
)

private val BlueLight = createLightColorScheme(
    primary = Color(0xFF2563EB),
    primaryContainer = Color(0xFFDBEAFE),
    onPrimaryContainer = Color(0xFF1E3A8A)
)

private val BlueDark = createDarkColorScheme(
    primary = Color(0xFF3B82F6),
    primaryContainer = Color(0xFF1E3A8A),
    onPrimaryContainer = Color(0xFFDBEAFE)
)

/** 可选主题风格；DEFAULT 是暖石色 + 蓝，SEMI_DESIGN 取 Semi Design 的冷灰 + 品牌蓝 */
enum class ThemeStyle { DEFAULT, SEMI_DESIGN }

// Semi Design 默认主题配色；色值取自 @douyinfe/semi-theme-default 的 _palette.scss / global.scss
// （primary=blue-5 #0064FA，中性 grey 冷灰，暗色 palette 反转）
private val SemiLight = lightColorScheme(
    primary = Color(0xFF0064FA),
    onPrimary = Color(0xFFFFFFFF),
    primaryContainer = Color(0xFFEAF5FF),
    onPrimaryContainer = Color(0xFF004FB3),
    secondary = Color(0xFF6B7075),
    onSecondary = Color(0xFFFFFFFF),
    secondaryContainer = Color(0xFFF9F9F9),
    onSecondaryContainer = Color(0xFF1C1F23),
    tertiary = Color(0xFF0064FA),
    onTertiary = Color(0xFFFFFFFF),
    tertiaryContainer = Color(0xFFEAF5FF),
    onTertiaryContainer = Color(0xFF004FB3),
    background = Color(0xFFFFFFFF),
    onBackground = Color(0xFF1C1F23),
    surface = Color(0xFFFFFFFF),
    onSurface = Color(0xFF1C1F23),
    surfaceVariant = Color(0xFFF9F9F9),
    onSurfaceVariant = Color(0xFF555B61),
    surfaceContainerLowest = Color(0xFFFFFFFF),
    surfaceContainerLow = Color(0xFFF6F6F6),
    surfaceContainer = Color(0xFFFFFFFF),
    surfaceContainerHigh = Color(0xFFF9F9F9),
    surfaceContainerHighest = Color(0xFFE6E8EA),
    outline = Color(0xFFC6CACD),
    outlineVariant = Color(0xFFE6E8EA),
    error = Color(0xFFF93920),
    onError = Color(0xFFFFFFFF),
    errorContainer = Color(0xFFFEDDD2),
    onErrorContainer = Color(0xFF6A0103),
)

private val SemiDark = darkColorScheme(
    primary = Color(0xFF54A9FF),
    onPrimary = Color(0xFF053170),
    primaryContainer = Color(0xFF053170),
    onPrimaryContainer = Color(0xFF54A9FF),
    secondary = Color(0xFFA7ABB0),
    onSecondary = Color(0xFF1C1F23),
    secondaryContainer = Color(0xFF2E3238),
    onSecondaryContainer = Color(0xFFF9F9F9),
    tertiary = Color(0xFF54A9FF),
    onTertiary = Color(0xFF053170),
    tertiaryContainer = Color(0xFF053170),
    onTertiaryContainer = Color(0xFF54A9FF),
    background = Color(0xFF16161A),
    onBackground = Color(0xFFF9F9F9),
    surface = Color(0xFF16161A),
    onSurface = Color(0xFFF9F9F9),
    surfaceVariant = Color(0xFF2E3238),
    onSurfaceVariant = Color(0xFFA7ABB0),
    surfaceContainerLowest = Color(0xFF0F0F12),
    surfaceContainerLow = Color(0xFF16161A),
    surfaceContainer = Color(0xFF232429),
    surfaceContainerHigh = Color(0xFF35363C),
    surfaceContainerHighest = Color(0xFF43444A),
    outline = Color(0xFF41464C),
    outlineVariant = Color(0xFF2E3238),
    error = Color(0xFFFC725A),
    onError = Color(0xFF6A0103),
    errorContainer = Color(0xFF901110),
    onErrorContainer = Color(0xFFFDBEAC),
)

/** 徽章/状态用的语义配色对：content + container */
data class MaaTone(val content: Color, val container: Color)

/** M3 colorScheme 之外的语义扩展色（成功/警示/信息/强调），随风格 × 明暗切换 */
data class MaaPalette(
    val success: MaaTone,
    val warning: MaaTone,
    val info: MaaTone,
    val violet: MaaTone,
    val neutral: MaaTone,
    /**
     * 未选中开关的滑块与描边
     *
     * 单开一档是因为四套 scheme 里没有现成角色能接：`outline` 在暖石亮色下与
     * `surfaceContainerHighest`（未选中轨道）同为 `#E7E5E4`，滑块会整个糊进轨道；
     * 退回 `onSurfaceVariant` 又是中性色里最重的一档，整圈描边压得慌。
     * 取值落在两者中间——亮色比轨道深一档可辨即可，暗色维持原亮度
     */
    val switchOff: Color,
) {
    /** 按稳定顺序取一组强调色，用于分组徽章、任务色条等 */
    val accents: List<MaaTone> get() = listOf(info, violet, warning, success)
}

private val LightMaaPalette = MaaPalette(
    success = MaaTone(Color(0xFF059669), Color(0xFFD1FAE5)),
    warning = MaaTone(Color(0xFFB45309), Color(0xFFFEF3C7)),
    info = MaaTone(Color(0xFF0284C7), Color(0xFFE0F2FE)),
    violet = MaaTone(Color(0xFF7C3AED), Color(0xFFEDE9FE)),
    neutral = MaaTone(Color(0xFF78716C), Color(0xFFF5F5F4)),
    // stone-400：比轨道 stone-200 深一档，比 onSurfaceVariant（stone-500）轻
    switchOff = Color(0xFFA8A29E),
)

private val DarkMaaPalette = MaaPalette(
    success = MaaTone(Color(0xFF34D399), Color(0xFF064E3B)),
    warning = MaaTone(Color(0xFFFBBF24), Color(0xFF78350F)),
    info = MaaTone(Color(0xFF38BDF8), Color(0xFF0C4A6E)),
    violet = MaaTone(Color(0xFFA78BFA), Color(0xFF4C1D95)),
    neutral = MaaTone(Color(0xFF98989D), Color(0xFF2C2C2E)),
    // 暗色下轨道本就深，滑块再压就看不见了；维持 onSurfaceVariant 的亮度
    switchOff = Color(0xFF98989D),
)

// Semi 功能色：success=green-5、warning=orange-5、info=blue-5、violet=violet-5（global.scss）
private val SemiLightMaaPalette = MaaPalette(
    success = MaaTone(Color(0xFF3BB346), Color(0xFFECF7EC)),
    warning = MaaTone(Color(0xFFFC8800), Color(0xFFFFF8EA)),
    info = MaaTone(Color(0xFF0064FA), Color(0xFFEAF5FF)),
    violet = MaaTone(Color(0xFF6A3AC7), Color(0xFFF3EDF9)),
    neutral = MaaTone(Color(0xFF6B7075), Color(0xFFF9F9F9)),
    // Semi 的边框色 grey-3；它自己的开关关闭态描边是 transparent、滑块纯白，比这还轻
    switchOff = Color(0xFFC6CACD),
)

private val SemiDarkMaaPalette = MaaPalette(
    success = MaaTone(Color(0xFF6BCF7A), Color(0xFF1A3D1F)),
    warning = MaaTone(Color(0xFFFFB84D), Color(0xFF4A2800)),
    info = MaaTone(Color(0xFF54A9FF), Color(0xFF053170)),
    violet = MaaTone(Color(0xFF9B7CF0), Color(0xFF2A1A5C)),
    neutral = MaaTone(Color(0xFFA7ABB0), Color(0xFF2E3238)),
    switchOff = Color(0xFFA7ABB0),
)

val LocalMaaPalette = staticCompositionLocalOf { LightMaaPalette }

val LocalMaaStyleTokens = staticCompositionLocalOf { DefaultStyleTokens }

val LocalThemeStyle = staticCompositionLocalOf { ThemeStyle.DEFAULT }

/**
 * 套玻璃配色之前的不透明配色，供 [OpaqueTheme] 在弹窗里恢复；由 [MaaFwTheme] 下发
 */
val LocalOpaqueColorScheme = staticCompositionLocalOf<ColorScheme?> { null }

/** 主题扩展读取入口；Screen 不直接碰 DataStore / ThemeStyle 分支 */
object MaaTheme {
    val palette: MaaPalette
        @Composable
        @ReadOnlyComposable
        get() = LocalMaaPalette.current

    val style: MaaStyleTokens
        @Composable
        @ReadOnlyComposable
        get() = LocalMaaStyleTokens.current

    val themeStyle: ThemeStyle
        @Composable
        @ReadOnlyComposable
        get() = LocalThemeStyle.current
}

/**
 * M3 的 [Shapes] 五档全是**容器**圆角，没有一档表示胶囊——胶囊在 M3 里走 `CornerFull`，
 * 直接解析成 `CircleShape`，不经过这个对象
 *
 * 所以 extraLarge 只能给大容器档：它是 DatePickerDialog / TimePickerDialog / ModalBottomSheet
 * 的默认容器形状，喂胶囊半径进去，对话框会缩成椭圆并把自己的标题与按钮裁掉
 */
private fun shapesOf(tokens: MaaStyleTokens): Shapes = Shapes(
    extraSmall = RoundedCornerShape(tokens.radii.inner),
    small = RoundedCornerShape(tokens.radii.button),
    medium = RoundedCornerShape(tokens.radii.card),
    large = RoundedCornerShape(tokens.radii.large),
    extraLarge = RoundedCornerShape(tokens.radii.large),
)

internal fun colorSchemeOf(style: ThemeStyle, dark: Boolean, pureBlack: Boolean = false): ColorScheme {
    val scheme = when (style) {
        ThemeStyle.DEFAULT -> if (dark) BlueDark else BlueLight
        ThemeStyle.SEMI_DESIGN -> if (dark) SemiDark else SemiLight
    }
    return if (dark && pureBlack) scheme.toPureBlack() else scheme
}

private val PureBlack = Color(0xFF000000)
private val PureBlackRaised = Color(0xFF121212)

/**
 * 纯黑（OLED）：页面底、卡片、sheet 底压成纯黑，卡片靠 outline 描边分层（对齐 MaaMeow 的 PURE_DARK）
 *
 * 只动「铺满大面积」的几档；对话框与菜单用的 surfaceContainerHigh/Highest 保持原深灰，
 * 浮在纯黑上才看得出是一层
 */
private fun ColorScheme.toPureBlack(): ColorScheme = copy(
    background = PureBlack,
    surface = PureBlack,
    surfaceDim = PureBlack,
    surfaceContainerLowest = PureBlack,
    surfaceContainerLow = PureBlack,
    surfaceVariant = PureBlackRaised,
    surfaceContainer = PureBlackRaised,
)

private fun paletteOf(style: ThemeStyle, dark: Boolean): MaaPalette = when (style) {
    ThemeStyle.DEFAULT -> if (dark) DarkMaaPalette else LightMaaPalette
    ThemeStyle.SEMI_DESIGN -> if (dark) SemiDarkMaaPalette else SemiLightMaaPalette
}

@Composable
fun MaaFwTheme(
    themeStyle: ThemeStyle = ThemeStyle.DEFAULT,
    darkTheme: Boolean = isSystemInDarkTheme(),
    /** 只在 [darkTheme] 时生效 */
    pureBlack: Boolean = false,
    content: @Composable () -> Unit
) {
    val styleTokens = styleTokensOf(themeStyle)
    val colorScheme = colorSchemeOf(themeStyle, darkTheme, pureBlack)
    val palette = paletteOf(themeStyle, darkTheme)

    CompositionLocalProvider(
        LocalMaaPalette provides palette,
        LocalMaaStyleTokens provides styleTokens,
        LocalThemeStyle provides themeStyle,
        LocalOpaqueColorScheme provides colorScheme,
    ) {
        MaterialTheme(
            colorScheme = colorScheme,
            typography = Typography,
            shapes = shapesOf(styleTokens),
        ) {
            // 必须放在 MaterialTheme 里面：它会把 LocalIndication 换成 ripple()，放外层等于没设。
            // foundation 层 clickable / selectable / toggleable 由此统一用 MaaPressIndication，
            // 不再借原生 ripple 的宿主视图池（按下反馈会串到别的组件上，见 MaaPressIndication）
            CompositionLocalProvider(LocalIndication provides MaaPressIndication(), content = content)
        }
    }
}

/** 有自定义背景时卡片与各级 surface 的不透明度 */
const val GLASS_SURFACE_ALPHA = 0.82f

/**
 * 玻璃配色（移植自 MaaMeow）：页面底透明露出背景图，各级 surface 半透，前景 on* 色保持不透明
 */
fun ColorScheme.toGlass(surfaceAlpha: Float = GLASS_SURFACE_ALPHA): ColorScheme = copy(
    background = Color.Transparent,
    surface = surface.copy(alpha = surfaceAlpha),
    surfaceVariant = surfaceVariant.copy(alpha = surfaceAlpha),
    surfaceBright = surfaceBright.copy(alpha = surfaceAlpha),
    surfaceDim = surfaceDim.copy(alpha = surfaceAlpha),
    surfaceContainer = surfaceContainer.copy(alpha = surfaceAlpha),
    surfaceContainerLowest = surfaceContainerLowest.copy(alpha = surfaceAlpha),
    surfaceContainerLow = surfaceContainerLow.copy(alpha = surfaceAlpha),
    surfaceContainerHigh = surfaceContainerHigh.copy(alpha = surfaceAlpha),
    surfaceContainerHighest = surfaceContainerHighest.copy(alpha = surfaceAlpha),
)

/**
 * 在玻璃作用域里恢复不透明配色
 *
 * 弹窗与 sheet 另开窗口，底下是别的页面而不是背景图，半透只会把下层文字透出来。
 * 不在玻璃作用域里时是无副作用的透传
 */
@Composable
fun OpaqueTheme(content: @Composable () -> Unit) {
    val opaque = LocalOpaqueColorScheme.current
    if (opaque == null || opaque === MaterialTheme.colorScheme) {
        content()
    } else {
        ProvideColorScheme(opaque, content)
    }
}

/**
 * 换一套配色重新套 MaterialTheme，排版与形状照旧
 *
 * MaterialTheme 会把 LocalIndication 换回 ripple，这里要再压回 [MaaPressIndication]；
 * 内容色同步成新配色的 onSurface
 */
@Composable
fun ProvideColorScheme(scheme: ColorScheme, content: @Composable () -> Unit) {
    MaterialTheme(colorScheme = scheme, typography = MaterialTheme.typography, shapes = MaterialTheme.shapes) {
        CompositionLocalProvider(
            LocalIndication provides MaaPressIndication(),
            LocalContentColor provides scheme.onSurface,
            content = content,
        )
    }
}
