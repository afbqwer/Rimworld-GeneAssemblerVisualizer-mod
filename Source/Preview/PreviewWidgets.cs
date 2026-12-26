using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 预览面板共用 UI 尺寸常量：与 <see cref="GenePreviewPanel"/> 现有绘制保持一致，
/// 汇总模式 / 对比模式及后续复用处统一引用，避免各处散落魔法数字。
/// 领域专用方向色（属性上升 / 下降等）不在此处重复定义，由调用方传参。
/// </summary>
internal static class PreviewWidgetConsts
{
	// 分组框（对应 Panel 的 GroupHeaderHeight / GroupPadX / GroupPadBottom / GroupTopPad / GroupGap）
	public const float GroupHeaderHeight = 26f;

	public const float GroupPadX = 6f;

	public const float GroupPadBottom = 6f;

	public const float GroupTopPad = 2f;

	public const float GroupGap = 6f;

	// 属性 / 数值行（对应 Panel 的 StatRowHeight / StatLabelGap）
	public const float StatRowHeight = 22f;

	public const float StatLabelGap = 6f;

	// 特性胶囊（对应 Panel 胶囊测量 / 绘制）
	public const float PillMinHeight = 22f;

	public const float PillPaddingX = 8f;

	/// <summary>文案上下合计内边距（对应 Panel 胶囊高度 size.y + 4f）。</summary>
	public const float PillPaddingY = 4f;

	public const float PillGap = 4f;

	public const float PillTextInsetX = 6f;

	// 空态提示行（对应 Panel 的 StatEmptyHeight = 18f）
	public const float EmptyLineHeight = 18f;

	// 横向分段控件
	public const float SegmentHeight = 28f;

	public const float SegmentPaddingX = 14f;

	public const float SegmentGap = 4f;

	// 拖拽排序激活阈值（平方距离，对应 Panel 拖拽判断的 25f）
	public const float DragThresholdSqr = 25f;
}

/// <summary>
/// 分组框交互所需的外部可变上下文；控件本身不绑定 GenePreviewState。
/// 宿主（面板）持有本实例，折叠集合 / 拖拽字段由宿主读写。
/// </summary>
internal sealed class PreviewGroupState
{
	/// <summary>当前按下标题栏的分组（可能是点击折叠，也可能是拖拽排序）。</summary>
	public PreviewSection? DraggingSection;

	/// <summary>是否已超过拖拽阈值，进入分组排序状态。</summary>
	public bool DragActive;

	/// <summary>拖拽起点鼠标位置。</summary>
	public Vector2 DragStartMouse;

	/// <summary>查询某分组是否处于折叠状态；为 null 时一律视为展开。</summary>
	public Func<PreviewSection, bool>? IsCollapsed = null;

	/// <summary>点击标题栏折叠 / 展开时回调；为 null 时不响应点击。</summary>
	public Action<PreviewSection>? OnToggle = null;
}

/// <summary>
/// 分组框：标题行（折叠箭头 + 悬停高亮 + 拖拽排序）+ 可选标题右侧操作区 + 正文。
/// 绘制结果与现有 DrawGroup 像素级一致：Small 字体、MiddleLeft 标题、MenuSection 边框、26f 标题高。
/// </summary>
internal static class PreviewGroup
{
	/// <summary>测量分组框总高度：折叠时仅标题栏；展开时标题栏 + 顶部内边距 + 正文 + 底部内边距。</summary>
	public static float Measure(PreviewSection section, bool collapsed, float bodyHeight)
	{
		return collapsed
			? PreviewWidgetConsts.GroupHeaderHeight
			: PreviewWidgetConsts.GroupHeaderHeight + PreviewWidgetConsts.GroupTopPad + bodyHeight + PreviewWidgetConsts.GroupPadBottom;
	}

	/// <summary>
	/// 绘制分组框。
	/// </summary>
	/// <param name="groupRect">分组框整体区域。</param>
	/// <param name="title">分组标题（不含折叠箭头，箭头由控件追加）。</param>
	/// <param name="section">分区标识，用于拖拽状态比对。</param>
	/// <param name="state">外部交互上下文。</param>
	/// <param name="bodyHeight">正文高度（折叠时忽略）。</param>
	/// <param name="drawBody">正文绘制回调，接收内缩后的正文区域。</param>
	/// <param name="headerActions">可选标题右侧操作回调，返回占用宽度；传入 Rect 为整行标题区域。</param>
	/// <param name="dragTip">标题栏悬停提示文案；为 null / 空时不注册 tooltip。</param>
	public static void Draw(
		Rect groupRect,
		string title,
		PreviewSection section,
		PreviewGroupState state,
		float bodyHeight,
		Action<Rect> drawBody,
		Func<Rect, float>? headerActions = null,
		string? dragTip = null)
	{
		bool collapsed = state.IsCollapsed?.Invoke(section) ?? false;
		bool expanded = !collapsed;

		Widgets.DrawMenuSection(groupRect);
		Rect header = new(groupRect.xMin, groupRect.yMin, groupRect.width, PreviewWidgetConsts.GroupHeaderHeight);
		float rightUsed = headerActions != null ? headerActions(header) : 0f;
		float titleRightPad = rightUsed > 0f ? rightUsed + PreviewWidgetConsts.GroupPadX + 4f : PreviewWidgetConsts.GroupPadX;
		Rect titleRect = new(header.xMin + PreviewWidgetConsts.GroupPadX, header.yMin,
			Mathf.Max(20f, header.width - PreviewWidgetConsts.GroupPadX - titleRightPad), PreviewWidgetConsts.GroupHeaderHeight);

		bool draggingThis = state.DragActive && state.DraggingSection == section;
		if (draggingThis)
		{
			Widgets.DrawHighlightSelected(header);
		}
		else if (Mouse.IsOver(titleRect))
		{
			Widgets.DrawLightHighlight(titleRect);
		}

		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(titleRect, ((expanded ? "▼ " : "▶ ") + title).Truncate(titleRect.width));
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;

		if (Mouse.IsOver(titleRect) && !dragTip.NullOrEmpty())
		{
			TooltipHandler.TipRegion(titleRect, dragTip);
		}

		HandleHeaderInteractions(titleRect, section, state);

		if (expanded)
		{
			Rect body = new(groupRect.xMin + PreviewWidgetConsts.GroupPadX, groupRect.yMin + PreviewWidgetConsts.GroupHeaderHeight + PreviewWidgetConsts.GroupTopPad,
				groupRect.width - PreviewWidgetConsts.GroupPadX * 2f, bodyHeight);
			drawBody(body);
		}
	}

	/// <summary>
	/// 在宿主滚动布局中每帧调用：检测拖拽越过阈值并触发排序回调。
	/// 排序回调返回 true 表示顺序已变化，宿主需重建布局。
	/// </summary>
	public static void NotifyDragMoved(PreviewGroupState state, Func<bool>? onReorder)
	{
		Event? ev = Event.current;
		if (ev == null || ev.type != EventType.MouseDrag)
		{
			return;
		}
		if (state.DraggingSection is not PreviewSection)
		{
			return;
		}

		if (!state.DragActive && (ev.mousePosition - state.DragStartMouse).sqrMagnitude >= PreviewWidgetConsts.DragThresholdSqr)
		{
			state.DragActive = true;
		}
		if (state.DragActive && onReorder != null)
		{
			onReorder();
		}
	}

	/// <summary>标题栏按下 / 抬起交互：按下记录拖拽起点；抬起时未拖动则切换折叠并播放提示音。</summary>
	private static void HandleHeaderInteractions(Rect titleRect, PreviewSection section, PreviewGroupState state)
	{
		Event? ev = Event.current;
		if (ev == null)
		{
			return;
		}

		if (ev.type == EventType.MouseDown && ev.button == 0 && Mouse.IsOver(titleRect))
		{
			state.DraggingSection = section;
			state.DragActive = false;
			state.DragStartMouse = ev.mousePosition;
			ev.Use();
		}
		else if (ev.type == EventType.MouseUp && state.DraggingSection == section)
		{
			bool wasDrag = state.DragActive;
			bool overTitle = Mouse.IsOver(titleRect);
			state.DraggingSection = null;
			state.DragActive = false;
			if (!wasDrag && overTitle)
			{
				state.OnToggle?.Invoke(section);
				SoundDefOf.Tick_High.PlayOneShotOnCamera();
			}
			ev.Use();
		}
	}
}

/// <summary>
/// 横向分段切换控件：等宽段 + 中性选项背景高亮，不使用高对比底色。
/// 控件本身不修改选中索引；changed 为 true 表示本帧点击了其它段。
/// </summary>
internal static class SegmentedControl
{
	/// <summary>控件标准高度（与面板按钮同字体同高）。</summary>
	public static float Height => PreviewWidgetConsts.SegmentHeight;

	/// <summary>按文案测量偏好宽度（Small 字体 + 两侧内边距 + 段间距）。</summary>
	public static float MeasureWidth(IReadOnlyList<string> labels)
	{
		if (labels == null || labels.Count == 0)
		{
			return 0f;
		}
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		float width = 0f;
		for (int i = 0; i < labels.Count; i++)
		{
			width += Text.CalcSize(labels[i] ?? string.Empty).x + PreviewWidgetConsts.SegmentPaddingX * 2f;
		}
		width += Mathf.Max(0, labels.Count - 1) * PreviewWidgetConsts.SegmentGap;
		Text.Font = oldFont;
		return width;
	}

	/// <summary>
	/// 绘制横向分段控件并返回本帧应选中的段索引：点击了未选中段时返回被点击段索引（并播放点击音），
	/// 否则原样返回 <paramref name="selectedIndex"/>。调用方据此写回状态，下一次绘制即生效。
	/// </summary>
	/// <param name="rect">控件整体区域。</param>
	/// <param name="labels">各段文案。</param>
	/// <param name="selectedIndex">当前选中段索引（越界视为无选中）。</param>
	public static int Draw(Rect rect, IReadOnlyList<string> labels, int selectedIndex)
	{
		if (labels == null || labels.Count == 0)
		{
			return selectedIndex;
		}

		int result = selectedIndex;
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.MiddleCenter;
		GUI.color = Color.white;

		float gap = PreviewWidgetConsts.SegmentGap;
		float segmentWidth = (rect.width - gap * (labels.Count - 1)) / labels.Count;
		for (int i = 0; i < labels.Count; i++)
		{
			Rect segment = new(rect.xMin + i * (segmentWidth + gap), rect.yMin, segmentWidth, rect.height);
			bool selected = i == selectedIndex;
			Widgets.DrawOptionBackground(segment, selected);
			if (!selected && Mouse.IsOver(segment))
			{
				Widgets.DrawLightHighlight(segment);
			}
			Widgets.Label(segment, (labels[i] ?? string.Empty).Truncate(segment.width - 8f));
			// 使用 Invisible 按钮接收点击（与页签/多选按钮同机制）：只在 MouseUp 命中时返回 true 并消费事件。
			if (Widgets.ButtonInvisible(segment, false) && !selected)
			{
				result = i;
				SoundDefOf.Tick_Low.PlayOneShotOnCamera();
			}
		}

		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
		return result;
	}
}

/// <summary>
/// 通用数值行：左侧标签 + 右侧数值（方向色 / 中性高亮）+ 行悬停高亮 + tooltip 区。
/// 支持单值行与两值行（旧值 / 新值），配色由调用方传入，控件不内置领域方向色。
/// </summary>
internal static class ValueRow
{
	/// <summary>标准行高（对应 Panel 的 StatRowHeight）。</summary>
	public static float RowHeight => PreviewWidgetConsts.StatRowHeight;

	/// <summary>
	/// 单值行：标签 + 右侧数值。
	/// </summary>
	/// <param name="row">整行区域。</param>
	/// <param name="label">标签文本。</param>
	/// <param name="plainValue">纯文本数值（用于测量宽度，避免 Colorize 标记参与排版计算）。</param>
	/// <param name="coloredValue">实际绘制的数值文本（可含 Colorize 标记；纯文本时与 plainValue 一致）。</param>
	/// <param name="labelColor">标签颜色。</param>
	/// <param name="tooltip">悬停提示；为 null 时不注册。</param>
	public static void Draw(Rect row, string label, string plainValue, string coloredValue,
		Color labelColor, TipSignal? tooltip = null)
	{
		if (Mouse.IsOver(row))
		{
			Widgets.DrawLightHighlight(row);
		}
		RegisterTooltip(row, tooltip);

		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Small;

		float valueWidth = Text.CalcSize(plainValue ?? string.Empty).x;
		float labelWidth = Mathf.Max(0f, row.width - valueWidth - PreviewWidgetConsts.StatLabelGap);

		Text.Anchor = TextAnchor.MiddleLeft;
		GUI.color = labelColor;
		Widgets.Label(new Rect(row.xMin, row.yMin, labelWidth, row.height), (label ?? string.Empty).Truncate(labelWidth));

		Rect valueRect = new(row.xMax - valueWidth, row.yMin, valueWidth, row.height);
		Text.Anchor = TextAnchor.MiddleRight;
		GUI.color = Color.white;
		Widgets.Label(valueRect, coloredValue ?? string.Empty);

		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
	}

	/// <summary>
	/// 两值行：标签 + 左侧旧值 + 右侧新值（与现有“旧 → 新”属性行布局一致）。
	/// </summary>
	/// <param name="row">整行区域。</param>
	/// <param name="label">标签文本。</param>
	/// <param name="beforeText">旧值文本。</param>
	/// <param name="beforeColor">旧值颜色。</param>
	/// <param name="afterText">新值文本。</param>
	/// <param name="afterColor">新值颜色。</param>
	/// <param name="tooltip">悬停提示；为 null 时不注册。</param>
	public static void DrawPair(Rect row, string label,
		string beforeText, Color beforeColor,
		string afterText, Color afterColor,
		TipSignal? tooltip = null)
	{
		if (Mouse.IsOver(row))
		{
			Widgets.DrawLightHighlight(row);
		}
		RegisterTooltip(row, tooltip);

		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Small;

		float afterWidth = Text.CalcSize(afterText ?? string.Empty).x;
		float beforeWidth = Text.CalcSize(beforeText ?? string.Empty).x;
		float gap = PreviewWidgetConsts.StatLabelGap;
		float labelWidth = Mathf.Max(0f, row.width - afterWidth - beforeWidth - gap * 2f);

		Text.Anchor = TextAnchor.MiddleLeft;
		GUI.color = Color.white;
		Widgets.Label(new Rect(row.xMin, row.yMin, labelWidth, row.height), (label ?? string.Empty).Truncate(labelWidth));

		Rect beforeRect = new(row.xMax - afterWidth - gap - beforeWidth, row.yMin, beforeWidth, row.height);
		Text.Anchor = TextAnchor.MiddleRight;
		GUI.color = beforeColor;
		Widgets.Label(beforeRect, beforeText ?? string.Empty);

		Rect afterRect = new(row.xMax - afterWidth, row.yMin, afterWidth, row.height);
		Text.Anchor = TextAnchor.MiddleRight;
		GUI.color = afterColor;
		Widgets.Label(afterRect, afterText ?? string.Empty);

		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
	}

	/// <summary>按现有属性行规则注册 tooltip：仅 repaint 事件、悬停（或调试描边）时生效。</summary>
	private static void RegisterTooltip(Rect row, TipSignal? tooltip)
	{
		if (!GeneAssemblerDrawUtil.IsRepaintEvent())
		{
			return;
		}
		if (!Mouse.IsOver(row) && !DebugViewSettings.drawTooltipEdges)
		{
			return;
		}
		if (tooltip == null)
		{
			return;
		}
		TooltipHandler.TipRegion(row, tooltip.Value);
	}
}

/// <summary>
/// 特性胶囊：文案测量与绘制。底色 / 边框 / 文字色全部由调用方传入，控件不内置领域配色。
/// </summary>
internal static class TraitPill
{
	/// <summary>测量胶囊尺寸：文案宽度 + 左右内边距；高度至少 22f。</summary>
	public static Vector2 Measure(string label, float availableWidth)
	{
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		Vector2 size = Text.CalcSize(label ?? string.Empty);
		Text.Font = oldFont;
		float width = Mathf.Min(availableWidth, size.x + PreviewWidgetConsts.PillPaddingX * 2f);
		float height = Mathf.Max(PreviewWidgetConsts.PillMinHeight, size.y + PreviewWidgetConsts.PillPaddingY);
		return new Vector2(width, height);
	}

	/// <summary>
	/// 绘制胶囊：底色 + 1px 边框 + 居中截断文字。
	/// </summary>
	/// <param name="pill">胶囊区域。</param>
	/// <param name="label">胶囊文案。</param>
	/// <param name="bg">底色。</param>
	/// <param name="border">1px 边框色。</param>
	/// <param name="textColor">文字色。</param>
	public static void Draw(Rect pill, string label, Color bg, Color border, Color textColor)
	{
		Color oldColor = GUI.color;
		GUI.color = bg;
		GUI.DrawTexture(pill, BaseContent.WhiteTex);
		GUI.color = border;
		Widgets.DrawBox(pill, 1);

		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.MiddleCenter;
		GUI.color = textColor;
		Rect textRect = new(pill.x + PreviewWidgetConsts.PillTextInsetX, pill.y,
			Mathf.Max(4f, pill.width - PreviewWidgetConsts.PillTextInsetX * 2f), pill.height);
		Widgets.Label(textRect, (label ?? string.Empty).Truncate(pill.width - 8f));

		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
		GUI.color = oldColor;
	}
}

/// <summary>
/// 通用网格流布局：按可用宽度与固定瓦片尺寸 / 间距换行排布，逐项回调绘制。
/// 不内置基因业务；瓦片内容由调用方在回调中给出。
/// </summary>
internal static class MiniGeneFlow
{
	/// <summary>默认迷你瓦片尺寸（运行时读取设置，与现有迷你基因图标一致）。</summary>
	public static float DefaultTileSize => GeneAssemblerDrawUtil.MiniPackActiveGeneSize;

	/// <summary>按可用宽度与瓦片尺寸测量流布局总高度。</summary>
	/// <param name="count">瓦片数量。</param>
	/// <param name="tileWidth">单瓦片宽度。</param>
	/// <param name="tileHeight">单瓦片高度。</param>
	/// <param name="gap">瓦片横向间距与行间距。</param>
	/// <param name="contentWidth">可用内容宽度。</param>
	public static float MeasureHeight(int count, float tileWidth, float tileHeight, float gap, float contentWidth)
	{
		if (count <= 0 || contentWidth <= 0f)
		{
			return 0f;
		}
		float x = 0f;
		float y = 0f;
		for (int i = 0; i < count; i++)
		{
			PlaceNext(tileWidth, tileHeight, gap, contentWidth, ref x, ref y);
		}
		return y + tileHeight;
	}

	/// <summary>逐瓦片回调绘制；返回流布局总高度（相对区域顶部）。</summary>
	/// <param name="area">排布区域。</param>
	/// <param name="tileWidth">单瓦片宽度。</param>
	/// <param name="tileHeight">单瓦片高度。</param>
	/// <param name="gap">瓦片横向间距与行间距。</param>
	/// <param name="count">瓦片数量。</param>
	/// <param name="drawTile">逐项绘制回调：序号 + 瓦片区域。</param>
	public static float Draw(Rect area, float tileWidth, float tileHeight, float gap, int count, Action<int, Rect> drawTile)
	{
		if (count <= 0 || drawTile == null)
		{
			return 0f;
		}
		float x = area.xMin;
		float y = area.yMin;
		for (int i = 0; i < count; i++)
		{
			Rect tile = PlaceNext(tileWidth, tileHeight, gap, area.width, ref x, ref y);
			drawTile(i, tile);
		}
		return y + tileHeight - area.yMin;
	}

	/// <summary>放下一瓦片：放不下时换行；与现有 PlaceMiniTile 的换行语义一致。</summary>
	private static Rect PlaceNext(float tileWidth, float tileHeight, float gap, float contentWidth, ref float x, ref float y)
	{
		float width = Mathf.Min(tileWidth, contentWidth);
		if (x > 0f && x + width > contentWidth + 0.01f)
		{
			x = 0f;
			y += tileHeight + gap;
		}
		Rect rect = new(x, y, width, tileHeight);
		x += width + gap;
		return rect;
	}
}

/// <summary>
/// 统一空态灰字提示：单行、18f 行高，使用与现有空态行相同的柔和灰色。
/// </summary>
internal static class EmptyHint
{
	/// <summary>空态提示行高（对应 Panel 的 StatEmptyHeight = 18f）。</summary>
	public static float LineHeight => PreviewWidgetConsts.EmptyLineHeight;

	/// <summary>
	/// 绘制单行灰色空态提示。
	/// </summary>
	/// <param name="rect">提示区域。</param>
	/// <param name="text">提示文案。</param>
	/// <param name="centered">true 时水平居中（MiddleCenter）；false 时左上对齐（MiddleLeft）。</param>
	public static void Draw(Rect rect, string text, bool centered = false)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Small;
		Text.Anchor = centered ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
		GUI.color = ColoredText.SubtleGrayColor;
		Widgets.Label(rect, (text ?? string.Empty).Truncate(rect.width));
		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
	}
}

/// <summary>
/// 只读简介框：Xenotype Descriptions 兼容用，在模板选择器预览、保存预览与基因页签汇总中显示异种简介。
/// 文本超出上限高度时裁剪显示，整个框悬停可查看完整文本。
/// </summary>
internal static class DescriptionBox
{
	private const float PadX = 6f;

	private const float PadTop = 5f;

	private const float PadBottom = 6f;

	private const float LabelHeight = 14f;

	private const float DefaultMaxTextHeight = 72f;

	private const float BottomGap = 6f;

	/// <summary>绘制简介框并返回占用总高度（含底部间距）；简介为空时返回 0 且不绘制。</summary>
	public static float Draw(float x, float y, float width, string? description, float maxTextHeight = DefaultMaxTextHeight)
	{
		string text = (description ?? string.Empty).Trim();
		if (text.Length == 0 || width < 60f)
		{
			return 0f;
		}
		float textWidth = Mathf.Max(40f, width - PadX * 2f);
		GameFont oldFont = Text.Font;
		bool oldWordWrap = Text.WordWrap;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		float fullTextHeight;
		try
		{
			Text.Font = GameFont.Small;
			Text.WordWrap = true;
			Text.Anchor = TextAnchor.UpperLeft;
			fullTextHeight = Mathf.Max(16f, Text.CalcHeight(text, textWidth));
		}
		finally
		{
			Text.Font = oldFont;
			Text.WordWrap = oldWordWrap;
			Text.Anchor = oldAnchor;
			GUI.color = oldColor;
		}
		float textHeight = Mathf.Min(fullTextHeight, Mathf.Max(16f, maxTextHeight));
		float boxHeight = PadTop + LabelHeight + textHeight + PadBottom;
		Rect box = new(x, y, width, boxHeight);
		Widgets.DrawBoxSolid(box, new Color(1f, 1f, 1f, 0.035f));
		Widgets.DrawBox(box, 1);

		try
		{
			Text.Font = GameFont.Tiny;
			Text.Anchor = TextAnchor.UpperLeft;
			Text.WordWrap = false;
			GUI.color = ColoredText.SubtleGrayColor;
			Widgets.Label(new Rect(x + PadX, y + PadTop - 1f, textWidth, LabelHeight), "Asq_Xd_DescriptionLabel".Translate().Truncate(textWidth));
			GUI.color = oldColor;

			Rect textRect = new(x + PadX, y + PadTop + LabelHeight, textWidth, textHeight);
			GUI.BeginGroup(textRect);
			try
			{
				Text.Font = GameFont.Small;
				Text.Anchor = TextAnchor.UpperLeft;
				Text.WordWrap = true;
				GUI.color = oldColor;
				Widgets.Label(new Rect(0f, 0f, textWidth, fullTextHeight), text);
			}
			finally
			{
				GUI.EndGroup();
			}
		}
		finally
		{
			GUI.color = oldColor;
			Text.Font = oldFont;
			Text.WordWrap = oldWordWrap;
			Text.Anchor = oldAnchor;
		}

		if (Mouse.IsOver(box))
		{
			TooltipHandler.TipRegion(box, text);
		}
		return boxHeight + BottomGap;
	}
}
