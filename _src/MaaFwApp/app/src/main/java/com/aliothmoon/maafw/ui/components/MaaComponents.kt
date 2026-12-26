package com.aliothmoon.maafw.ui.components

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.calculateStartPadding
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.wrapContentWidth
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowRight
import androidx.compose.material.icons.outlined.Check
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonColors
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.layout
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.toggleableState
import androidx.compose.ui.state.ToggleableState
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.offset
import com.aliothmoon.maafw.domain.Diagnostic
import com.aliothmoon.maafw.domain.DiagnosticSeverity
import com.aliothmoon.maafw.i18n.asString
import com.aliothmoon.maafw.theme.MaaDesignTokens
import com.aliothmoon.maafw.theme.MaaIcons
import com.aliothmoon.maafw.theme.MaaMotion
import com.aliothmoon.maafw.theme.MaaTheme
import com.aliothmoon.maafw.theme.MaaTone
import com.aliothmoon.maafw.ui.i18n.asUiText

// 不依赖组合，提到文件级免得每次重组重建一整套 transition
// 只 expand/shrink 会把不透明的文字裁一半，必须配 fade；Alignment.Top 不能省——
// 默认 Bottom 展开时先冒出正文末行
internal val CardExpand = expandVertically(
    animationSpec = MaaMotion.enter(MaaMotion.DURATION_SHORT),
    expandFrom = Alignment.Top,
) + fadeIn(MaaMotion.enter(MaaMotion.DURATION_SHORT))

internal val CardCollapse = shrinkVertically(
    animationSpec = MaaMotion.exit(MaaMotion.DURATION_SHORT),
    shrinkTowards = Alignment.Top,
) + fadeOut(MaaMotion.exit(MaaMotion.DURATION_SHORT))

/**
 * [collapsible] 要求有 [title]：折叠靠点标题行，没标题就没有可点的表头
 *
 * 展开态只活在本次会话（[rememberSaveable]）——收起是临时整理视线，不是配置，不该进 DataStore
 */
@Composable
fun MaaCard(
    modifier: Modifier = Modifier,
    title: String? = null,
    leading: (@Composable () -> Unit)? = null,
    trailing: (@Composable () -> Unit)? = null,
    collapsible: Boolean = false,
    /** 仅首次组合生效；折叠态随 rememberSaveable 存续，之后由用户点击决定 */
    initiallyExpanded: Boolean = true,
    /** 收起时贴着箭头展示的单行摘要；展开后隐藏——正文自己会说明当前选择 */
    summary: String? = null,
    // 默认参数不能读 CompositionLocal；innerPadding 两风格同值，静态回落安全
    contentPadding: PaddingValues = PaddingValues(MaaDesignTokens.Card.innerPadding),
    /** 非空且变了就展开一次（设置搜索定位用）；不锁定，用户之后照样能收起 */
    revealToken: Any? = null,
    content: @Composable ColumnScope.() -> Unit,
) {
    // 不要给 rememberSaveable 传 key：运行时已废弃它，理由正是会绕开位置作用域造成状态串卡
    var expanded by rememberSaveable { mutableStateOf(initiallyExpanded) }
    val canCollapse = collapsible && title != null
    if (canCollapse && revealToken != null) {
        LaunchedEffect(revealToken) { expanded = true }
    }

    Card(
        modifier = modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface),
        elevation = CardDefaults.cardElevation(defaultElevation = MaaTheme.style.cardElevation),
        border = BorderStroke(MaaDesignTokens.Separator.thickness, MaterialTheme.colorScheme.outline),
    ) {
        CompositionLocalProvider(
            LocalCardRowBleed provides contentPadding.calculateStartPadding(LayoutDirection.Ltr),
        ) {
            Column(
                modifier = Modifier.padding(contentPadding),
                verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm),
            ) {
                // 动画状态放在 chevron 内部：不可折叠的卡片压根不组合它，也就不必付一个
                // Animatable 与常驻协程（全仓 24 个调用点里只有 8 个可折叠）
                val chevron: @Composable () -> Unit = { MaaExpandChevron(expanded) }
                when {
                    // trailing 已占住表头右侧，此时只有箭头本身可点，避免与开关抢同一片区域
                    trailing != null -> MaaLabeledControlRow(
                        label = title.orEmpty(),
                        labelStyle = MaterialTheme.typography.titleMedium,
                        leading = leading,
                        trailing = {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm),
                            ) {
                                trailing()
                                if (canCollapse) {
                                    // 表头折叠开关不挂 maaClickable：0.97 缩放对整行标题太闹，
                                    // 退回无涟漪的普通 clickable
                                    Box(
                                        Modifier.clickable(
                                            interactionSource = remember { MutableInteractionSource() },
                                            indication = null,
                                        ) { expanded = !expanded },
                                    ) {
                                        chevron()
                                    }
                                }
                            }
                        },
                    )

                    title != null -> {
                        val toggle = if (canCollapse) {
                            Modifier.clickable(
                                interactionSource = remember { MutableInteractionSource() },
                                indication = null,
                            ) { expanded = !expanded }
                        } else {
                            Modifier
                        }
                        if (canCollapse && !expanded && summary != null) {
                            // 摘要是资源名这类外部文本，可能很长：标题按自身宽度先排，摘要只拿剩下的并截断，
                            // 反过来标题会被挤成一列一个字
                            Row(
                                modifier = toggle.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.md),
                            ) {
                                leading?.invoke()
                                Text(text = title, style = MaterialTheme.typography.titleMedium, maxLines = 1)
                                Row(
                                    modifier = Modifier.weight(1f),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm, Alignment.End),
                                ) {
                                    Text(
                                        text = summary,
                                        style = MaterialTheme.typography.bodyMedium,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                        modifier = Modifier.weight(1f, fill = false),
                                    )
                                    chevron()
                                }
                            }
                        } else {
                            MaaLabeledControlRow(
                                label = title,
                                labelStyle = MaterialTheme.typography.titleMedium,
                                leading = leading,
                                modifier = toggle,
                                trailing = { if (canCollapse) chevron() },
                            )
                        }
                    }
                }
                if (canCollapse) {
                    AnimatedVisibility(visible = expanded, enter = CardExpand, exit = CardCollapse) {
                        Column(
                            verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm),
                            content = content,
                        )
                    }
                } else {
                    content()
                }
            }
        }
    }
}

/**
 * 卡片的水平内边距；卡里的通栏可点行按它外扩，按下高亮铺到卡片两边，
 * 由卡片的圆角裁掉，不再缩在内容区里露出方角
 */
val LocalCardRowBleed = staticCompositionLocalOf { 0.dp }

/** 横向外扩 [bleed]，占位宽度不变；随后补回同样的内边距，内容位置不动 */
fun Modifier.cardRowClickable(bleed: Dp, enabled: Boolean = true, onClick: () -> Unit): Modifier =
    horizontalBleed(bleed)
        .maaClickable(enabled = enabled, pressScale = false, onClick = onClick)
        .padding(horizontal = bleed)

internal fun Modifier.horizontalBleed(bleed: Dp): Modifier =
    if (bleed == 0.dp) this else layout { measurable, constraints ->
        val extra = (bleed * 2).roundToPx()
        val placeable = measurable.measure(constraints.offset(horizontal = extra))
        layout((placeable.width - extra).coerceAtLeast(0), placeable.height) {
            placeable.place(-extra / 2, 0)
        }
    }

/** 尾控件固宽，标签占剩余并换行，避免长 label 挤掉 Switch/Icon */
@Composable
fun MaaLabeledControlRow(
    label: String,
    modifier: Modifier = Modifier,
    labelStyle: TextStyle = MaterialTheme.typography.bodyLarge,
    labelColor: Color = Color.Unspecified,
    leading: (@Composable () -> Unit)? = null,
    trailing: @Composable () -> Unit,
) {
    Row(
        modifier = modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.md),
    ) {
        leading?.invoke()
        Text(
            text = label,
            style = labelStyle,
            color = labelColor,
            modifier = Modifier.weight(1f),
        )
        Box(
            modifier = Modifier.wrapContentWidth(),
            contentAlignment = Alignment.Center,
        ) {
            trailing()
        }
    }
}

/**
 * 按钮的统一形状：走 `MaaTheme.style.radii.button`
 *
 * M3 的 `Button` 默认形状取自它自己的 token（`CornerFull` → 胶囊），**不经过主题的 `Shapes`**，
 * 所以换主题风格也压不到它。全仓的按钮一律走这两个 wrapper，别直接用 M3 的
 *
 * 只包了形状的**默认值**，其余参数原样透传：颜色与内边距按场景各不相同，包死反而要再开一堆口子。
 * [shape] 仍可覆盖，但只在「要跟旁边的输入框或卡片对齐」时才该覆盖，且写清理由
 */
@Composable
fun MaaButton(
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    shape: Shape = RoundedCornerShape(MaaTheme.style.radii.button),
    colors: ButtonColors = ButtonDefaults.buttonColors(),
    contentPadding: PaddingValues = ButtonDefaults.ContentPadding,
    content: @Composable RowScope.() -> Unit,
) {
    Button(
        onClick = onClick,
        modifier = modifier,
        enabled = enabled,
        shape = shape,
        colors = colors,
        contentPadding = contentPadding,
        content = content,
    )
}

@Composable
fun MaaOutlinedButton(
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    shape: Shape = RoundedCornerShape(MaaTheme.style.radii.button),
    colors: ButtonColors = ButtonDefaults.outlinedButtonColors(),
    border: BorderStroke? = ButtonDefaults.outlinedButtonBorder(enabled),
    contentPadding: PaddingValues = ButtonDefaults.ContentPadding,
    content: @Composable RowScope.() -> Unit,
) {
    OutlinedButton(
        onClick = onClick,
        modifier = modifier,
        enabled = enabled,
        shape = shape,
        colors = colors,
        border = border,
        contentPadding = contentPadding,
        content = content,
    )
}

/**
 * 语义色描边按钮：描边跟内容同语义色（error / secondary…），不用默认灰描边
 *
 * 语义色给足时太抢，内容压 [contentAlpha]（默认 0.82）、描边压 [borderAlpha]（默认 0.45）——
 * 品牌主色等要给足的场景传 1f / 0.55f；描边宽度固定 `Border.selected`，与选中态同档
 */
@Composable
fun MaaSemanticOutlinedButton(
    onClick: () -> Unit,
    semantic: Color,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    contentAlpha: Float = 0.82f,
    borderAlpha: Float = 0.45f,
    shape: Shape = RoundedCornerShape(MaaTheme.style.radii.button),
    contentPadding: PaddingValues = ButtonDefaults.ContentPadding,
    content: @Composable RowScope.() -> Unit,
) {
    MaaOutlinedButton(
        onClick = onClick,
        modifier = modifier,
        enabled = enabled,
        shape = shape,
        colors = ButtonDefaults.outlinedButtonColors(
            contentColor = semantic.copy(alpha = contentAlpha),
        ),
        border = BorderStroke(
            MaaDesignTokens.Border.selected,
            semantic.copy(alpha = borderAlpha),
        ),
        contentPadding = contentPadding,
        content = content,
    )
}

/**
 * 最常见的那种设置行：标签 + 开关
 *
 * [MaaLabeledControlRow] 的尾部什么控件都能放，这个只固定成开关——省掉每处再写一遍
 * `trailing = { MaaSwitch(...) }`。尾部不是开关（状态点、转圈、下拉）时仍用前者
 *
 * 整行可点，与任务页快捷面板里同样的行一个点法；开关本身只显示状态，不另接点击，
 * 否则点在开关上会切两次。读屏按一个开关报（Role.Switch + 当前状态）
 */
@Composable
fun MaaSwitchRow(
    label: String,
    checked: Boolean,
    onCheckedChange: (Boolean) -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
) {
    MaaLabeledControlRow(
        label = label,
        modifier = modifier
            .cardRowClickable(LocalCardRowBleed.current, enabled = enabled) { onCheckedChange(!checked) }
            .semantics(mergeDescendants = true) {
                role = Role.Switch
                toggleableState = ToggleableState(checked)
            },
        trailing = {
            MaaSwitch(checked = checked, onCheckedChange = null, enabled = enabled)
        },
    )
}

/**
 * 点进二级页面的一行：标题 + 说明 + 右侧箭头
 *
 * 与 [MaaLabeledControlRow] 分开：那个的尾部是控件、点的是控件本身；这个整行可点，
 * 语义是「离开当前页」。[external] 为 true 是离开本应用（开浏览器），行尾换成 ↗，与进二级页的 › 分开
 */
@Composable
fun MaaNavigationRow(
    label: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    description: String? = null,
    external: Boolean = false,
) {
    Row(
        modifier = modifier
            .fillMaxWidth()
            .cardRowClickable(LocalCardRowBleed.current, onClick = onClick)
            .padding(vertical = MaaDesignTokens.Spacing.sm),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.md),
    ) {
        Column(
            modifier = Modifier.weight(1f),
            verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xxs),
        ) {
            Text(text = label, style = MaterialTheme.typography.bodyLarge)
            description?.let {
                Text(
                    text = it,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
        Icon(
            imageVector = if (external) MaaIcons.ExternalLink else Icons.AutoMirrored.Filled.KeyboardArrowRight,
            contentDescription = null,
            tint = MaterialTheme.colorScheme.onSurfaceVariant,
            modifier = Modifier.size(MaaDesignTokens.IconSize.md),
        )
    }
}

/** 卡片配方 Surface；普通内容卡用 [MaaCard] */
@Composable
fun MaaCardSurface(
    modifier: Modifier = Modifier,
    color: Color = MaterialTheme.colorScheme.surface,
    border: BorderStroke = BorderStroke(MaaDesignTokens.Separator.thickness, MaterialTheme.colorScheme.outline),
    content: @Composable () -> Unit,
) {
    Surface(
        modifier = modifier,
        shape = MaterialTheme.shapes.medium,
        color = color,
        shadowElevation = MaaTheme.style.cardElevation,
        border = border,
        content = content,
    )
}

/**
 * 未选中态走调色板的 `switchOff`：outline 与轨道同色会糊，onSurfaceVariant 又压得慌
 *
 * [onCheckedChange] 为 null 是只显示状态（点击交给整行）：M3 这时不再套 48dp 的最小触控尺寸，
 * 这里补回去，行高不跟着缩
 */
@Composable
fun MaaSwitch(
    checked: Boolean,
    onCheckedChange: ((Boolean) -> Unit)?,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
) {
    Switch(
        checked = checked,
        onCheckedChange = onCheckedChange,
        modifier = if (onCheckedChange == null) modifier.minimumInteractiveComponentSize() else modifier,
        enabled = enabled,
        colors = SwitchDefaults.colors(
            uncheckedThumbColor = MaaTheme.palette.switchOff,
            uncheckedBorderColor = MaaTheme.palette.switchOff,
        ),
    )
}

/**
 * 同一 source 的多条并成一组：一个任务一次能报四五条，平铺时 source 前缀重复占满整屏，
 * 反而看不出到底是几个任务出了问题
 * 自身不滚动，高度受限的容器（AlertDialog 等）由调用方套 verticalScroll
 */
@Composable
fun MaaDiagnosticList(
    diagnostics: List<Diagnostic>,
    showSeverity: Boolean = false,
) {
    Column(verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm)) {
        diagnostics.groupBy { it.source }.forEach { (source, group) ->
            Column(verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xxs)) {
                Text(
                    text = source,
                    style = MaterialTheme.typography.labelMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                group.forEach {
                    val prefix = if (showSeverity) "[${it.severity.asUiText().asString()}] " else ""
                    Text(
                        text = "$prefix${it.message.asString()}",
                        style = MaterialTheme.typography.bodySmall,
                        color = if (it.severity == DiagnosticSeverity.Error) {
                            MaterialTheme.colorScheme.error
                        } else {
                            MaterialTheme.colorScheme.onSurfaceVariant
                        },
                    )
                }
            }
        }
    }
}

/**
 * 可选卡片：卡片配方 + 点击 + 选中态描边与底色
 *
 * 选中怎么表现集中在这里，各 Screen 不再各写一份 `if (selected) primaryContainer else surface`
 * [selected] 恒为 false 时就是一张普通可点卡片
 */
@Composable
fun MaaSelectableCard(
    selected: Boolean,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    content: @Composable () -> Unit,
) {
    MaaCardSurface(
        modifier = modifier
            .fillMaxWidth()
            .maaClickable(enabled = enabled, shape = MaterialTheme.shapes.medium, onClick = onClick)
            .alpha(if (enabled) 1f else MaaDesignTokens.Alpha.disabled),
        color = if (selected) {
            MaterialTheme.colorScheme.primaryContainer
        } else {
            MaterialTheme.colorScheme.surface
        },
        border = BorderStroke(
            width = if (selected) MaaDesignTokens.Border.selected else MaaDesignTokens.Separator.thickness,
            color = if (selected) {
                MaterialTheme.colorScheme.primary
            } else {
                MaterialTheme.colorScheme.outline
            },
        ),
        content = content,
    )
}

/** [MaaSelectableCard] 行首的单选标记；选中填实并打勾 */
@Composable
fun MaaSelectionMarker(
    selected: Boolean,
    modifier: Modifier = Modifier,
) {
    Box(
        contentAlignment = Alignment.Center,
        modifier = modifier
            .size(MaaDesignTokens.IconContainer.xs)
            .clip(CircleShape)
            .border(
                width = MaaDesignTokens.Border.marker,
                color = if (selected) {
                    MaterialTheme.colorScheme.primary
                } else {
                    MaterialTheme.colorScheme.onSurfaceVariant
                },
                shape = CircleShape,
            )
            .background(if (selected) MaterialTheme.colorScheme.primary else Color.Transparent),
    ) {
        if (selected) {
            Icon(
                imageVector = Icons.Outlined.Check,
                contentDescription = null,
                tint = MaterialTheme.colorScheme.onPrimary,
                modifier = Modifier.size(MaaDesignTokens.IconSize.xs),
            )
        }
    }
}

/** 图标外的一层圆或圆角方底；[shape] 默认圆角方，行尾的收起钮传 CircleShape */
@Composable
fun MaaIconBadge(
    icon: ImageVector,
    containerColor: Color,
    contentColor: Color,
    modifier: Modifier = Modifier,
    containerSize: Dp = MaaDesignTokens.IconContainer.md,
    shape: Shape? = null,
) {
    val badgeShape = shape ?: RoundedCornerShape(MaaTheme.style.radii.button)
    Box(
        contentAlignment = Alignment.Center,
        modifier = modifier
            .size(containerSize)
            .clip(badgeShape)
            .background(containerColor),
    ) {
        Icon(
            imageVector = icon,
            contentDescription = null,
            tint = contentColor,
            modifier = Modifier.size(MaaDesignTokens.IconSize.sm),
        )
    }
}

/** 卡片内一组控件的小标题；一张卡装多组时靠它区分，没有它几排 chip 分不清谁是谁 */
@Composable
fun MaaFieldLabel(text: String, modifier: Modifier = Modifier) {
    Text(
        text = text,
        style = MaterialTheme.typography.titleSmall,
        color = MaterialTheme.colorScheme.onSurfaceVariant,
        modifier = modifier,
    )
}

@Composable
fun MaaInfoRow(label: String, value: String) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.lg),
        verticalAlignment = Alignment.Top,
    ) {
        // 标签按内容量宽：固定四六分会让「MaaFramework 版本」这类长标签在右侧还空着时就换行
        Text(
            text = label,
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurface,
        )
        Text(
            text = value,
            style = MaterialTheme.typography.bodyMedium,
            textAlign = TextAlign.End,
            modifier = Modifier.weight(1f),
        )
    }
}

/** 任务这一轮跑不了的原因；跳过不算出错，用警示色不用 error */
@Composable
fun MaaSkipReason(reason: String, modifier: Modifier = Modifier) {
    Text(
        text = reason,
        style = MaterialTheme.typography.bodySmall,
        color = MaaTheme.palette.warning.content,
        modifier = modifier,
    )
}

@Composable
fun MaaToneBadge(
    text: String,
    tone: MaaTone,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
) {
    Row(
        modifier = modifier
            .clip(RoundedCornerShape(MaaTheme.style.radii.inner))
            .background(tone.container)
            .padding(
                horizontal = MaaDesignTokens.Spacing.sm,
                vertical = MaaDesignTokens.Spacing.xxs,
            ),
        verticalAlignment = Alignment.CenterVertically,
        // 调用方定宽（列表里逐条对齐）时居中；自适应宽度没有多余空间，不受影响
        horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs, Alignment.CenterHorizontally),
    ) {
        if (icon != null) {
            Icon(
                imageVector = icon,
                contentDescription = null,
                tint = tone.content,
                modifier = Modifier.size(MaaDesignTokens.IconSize.xs),
            )
        }
        Text(
            text = text,
            style = MaterialTheme.typography.labelSmall,
            color = tone.content,
        )
    }
}

/** 折叠区块的展开箭头：收起朝下，展开转 180° */
@Composable
fun MaaExpandChevron(expanded: Boolean, modifier: Modifier = Modifier) {
    val rotation by animateFloatAsState(
        targetValue = if (expanded) 180f else 0f,
        animationSpec = MaaMotion.enter(MaaMotion.DURATION_SHORT),
        label = "chevron",
    )
    Icon(
        imageVector = MaaIcons.ChevronDown,
        contentDescription = null,
        tint = MaterialTheme.colorScheme.onSurfaceVariant,
        modifier = modifier
            .size(MaaDesignTokens.IconSize.sm)
            .rotate(rotation),
    )
}
