using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 汇总模式绘制分支：与对比模式共用同一套折叠 / 拖拽排序 / 滚动状态
/// （<see cref="GenePreviewState.CollapsedSections"/>、<see cref="GenePreviewState.DraggingSection"/>、
/// <see cref="GenePreviewState.DragActive"/>、<see cref="GenePreviewState.DragStartMouse"/>、
/// <see cref="GenePreviewState.PreviewScroll"/>），不独立维护状态。
/// 行数据全部取自 <see cref="GeneSummarySnapshot"/>，逐帧只读绘制，不重复计算文案。
/// 视觉上逐区复用对比模式的共享控件：DrawSkillRowCore / DrawTraitPillModel /
/// DrawRowLabel / DrawStatValueLine / 迷你基因瓦片流（PlaceMiniTile + DrawMiniGeneIcon）。
/// </summary>
internal static partial class GenePreviewPanel
{
	// 汇总模式 tooltip 稳定 id 段（与对比模式的 TipId 段错开，避免缓存串用）。
	private const int SummaryStatTipIdBase = 786300;
	private const int SummaryCapacityTipIdBase = 787300;
	private const int SummaryConditionalTipIdBase = 788300;
	private const int SummaryAbilityTipIdBase = 789300;
	private const int SummaryDamageTipIdBase = 790300;
	private const int SummaryOtherTipIdBase = 791300;
	private const int SummaryGeneTipIdBase = 792300;
	private const int SummaryThoughtTipIdBase = 797300;

	// 生统图标胶囊组件：图标 + 数值，无文字标签；三枚胶囊并排显示。
	private const float SummaryStatChipHeight = 22f;
	private const float SummaryStatChipBottomGap = 3f;
	private const float SummaryStatIconSize = 18f;
	private const float SummaryStatPaddingX = 6f;
	private const float SummaryStatIconGap = 3f;
	private const float SummaryStatGap = 6f;

	// 汇总行颜色值前的小色块（与外形变化胶囊的色块尺寸保持一致的视觉语言）。
	private const float SummaryColorSwatchSize = 12f;
	private const float SummaryColorSwatchGap = 4f;
	private static readonly Color SummaryStatChipFill = new(0.18f, 0.18f, 0.20f, 0.55f);
	private static readonly Color SummaryStatChipSelectedFill = new(0.30f, 0.27f, 0.16f, 0.75f);
	private static readonly Color SummaryStatChipBorder = new(1f, 1f, 1f, 0.16f);

	// ------------------------------------------------------------ 顶部工具栏

	/// <summary>
	/// 绘制顶部工具栏：模式切换（对比 / 汇总）与范围/来源过滤（Pawn 来源为 全部基因 / 异种基因 / 系谱基因，装配器为两项来源页签）。
	/// 工具栏高度计入下方内容布局；范围过滤仅在汇总模式显示，空间不足时自动换行，避免窄窗口中与模式切换重叠。
	/// </summary>
	private static void DrawToolbar(Rect inner, ref float y, GenePreviewContext context, GenePreviewState state)
	{
		float height = PreviewWidgetConsts.SegmentHeight;
		Rect row = new(inner.xMin, y, inner.width, height);

		List<string> modeLabels = new()
		{
			"Asq_SummaryUI_ModeCompare".Translate(),
			"Asq_SummaryUI_ModeSummary".Translate()
		};
		int modeIndex = state.Mode == PreviewViewMode.Summary ? 1 : 0;
		float modeWidth = SegmentedControl.MeasureWidth(modeLabels);
		Rect modeRect = new(row.xMin, row.yMin, modeWidth, row.height);
		int newModeIndex = SegmentedControl.Draw(modeRect, modeLabels, modeIndex);
		if (newModeIndex != modeIndex && (newModeIndex == 0 || newModeIndex == 1))
		{
			// 纯实例内状态：不写设置、不存档。
			state.Mode = newModeIndex == 1 ? PreviewViewMode.Summary : PreviewViewMode.Compare;
		}
		List<string> modeTips = new()
		{
			"Asq_SummaryUI_ModeCompareTip".Translate().ToString(),
			"Asq_SummaryUI_ModeSummaryTip".Translate().ToString()
		};
		RegisterSegmentTooltips(modeRect, modeLabels, modeTips);

		float totalHeight = height;
		if (state.Mode == PreviewViewMode.Summary)
		{
			if (context.Mode == GenePreviewMode.Assembler)
			{
				// 装配器：两个来源页签——预览目标人物自身基因 / 将装配的异种胚芽基因集。
				List<string> tabLabels = new()
				{
					"Asq_SummaryUI_Tab_Pawn".Translate(),
					"Asq_SummaryUI_Tab_Assembled".Translate()
				};
				int tabIndex = state.AssemblerSummaryTab == AssemblerSummaryTab.AssembledSet ? 1 : 0;
				int newTabIndex = DrawTrailingSegment(row, modeWidth, inner, ref totalHeight, tabLabels, tabIndex);
				if (newTabIndex != tabIndex && (newTabIndex == 0 || newTabIndex == 1))
				{
					state.AssemblerSummaryTab = newTabIndex == 1 ? AssemblerSummaryTab.AssembledSet : AssemblerSummaryTab.TargetPawn;
				}
			}
			else if (context.IsGenesTab && context.Pawn != null)
			{
				// Pawn 来源（基因页签查看人物）：全部基因 / 异种基因 / 系谱基因 三个范围页签，默认“全部基因”。
				List<string> tabLabels = new()
				{
					"Asq_SummaryUI_ScopeAll".Translate(),
					"Asq_SummaryUI_ScopeXenogenes".Translate(),
					"Asq_SummaryUI_ScopeEndogenes".Translate()
				};
				int tabIndex = state.Scope switch
				{
					GenePreviewScope.Xenogenes => 1,
					GenePreviewScope.Endogenes => 2,
					_ => 0
				};
				int newTabIndex = DrawTrailingSegment(row, modeWidth, inner, ref totalHeight, tabLabels, tabIndex);
				if (newTabIndex != tabIndex && newTabIndex >= 0 && newTabIndex <= 2)
				{
					state.Scope = newTabIndex switch
					{
						1 => GenePreviewScope.Xenogenes,
						2 => GenePreviewScope.Endogenes,
						_ => GenePreviewScope.All
					};
				}
			}
			// Thing（异种胚芽 / 基因包）及纯异种来源：不显示范围页签，汇总始终只取异种基因。
		}

		// 宿主附加控件（ITab_Genes 对比对象按钮）：与模式页签同一行、使用右侧剩余区域；空间不足时回调自行换行。
		if (context.DrawToolbarTrailing != null)
		{
			context.DrawToolbarTrailing(inner, row, row.xMin + modeWidth + ToolbarContentGap, ref totalHeight);
		}

		// 选中态分段控件的外框比未选中态更粗（会向外占用约 2px），在页签行与下方内容之间额外留出间距，避免压住内容。
		y += totalHeight + ToolbarContentGap;
	}

	private const float ToolbarContentGap = 8f;

	/// <summary>在模式段右侧放置一组汇总范围/来源页签；空间不足时自动换到第二行并累加高度。</summary>
	private static int DrawTrailingSegment(Rect row, float modeWidth, Rect inner, ref float totalHeight,
		List<string> labels, int selectedIndex)
	{
		float width = SegmentedControl.MeasureWidth(labels);
		float height = row.height;
		bool sameRow = modeWidth + ToolbarContentGap + width <= inner.width;
		if (!sameRow)
		{
			totalHeight += PreviewWidgetConsts.SegmentGap + height;
		}
		Rect rect = sameRow
			? new Rect(row.xMax - width, row.yMin, width, height)
			: new Rect(inner.xMin, row.yMin + height + PreviewWidgetConsts.SegmentGap, width, height);
		int result = SegmentedControl.Draw(rect, labels, selectedIndex);
		List<string> tips = new(labels.Count);
		for (int i = 0; i < labels.Count; i++)
		{
			tips.Add(string.Empty);
		}
		RegisterSegmentTooltips(rect, labels, tips);
		return result;
	}

	/// <summary>
	/// 按来源解析汇总输入与过滤范围：
	/// 装配器 → 人物自身基因（系谱+异种）或正在装配基因集（纯异种）；Pawn 来源 → 异种 / 系谱页签过滤；
	/// Thing / 纯异种来源 → 不过滤，始终为异种基因。
	/// </summary>
	private static IReadOnlyList<GeneSourceEntry> ResolveSummarySources(GenePreviewContext context, GenePreviewState state,
		out GenePreviewScope scope)
	{
		if (context.Mode == GenePreviewMode.Assembler)
		{
			scope = GenePreviewScope.All;
			return state.AssemblerSummaryTab == AssemblerSummaryTab.TargetPawn
				? context.SummaryPawnSources
				: context.SummarySources;
		}
		if (context.IsGenesTab && context.Pawn != null)
		{
			// Pawn 来源支持 全部基因 / 异种基因 / 系谱基因 三种范围（默认 All）；Thing 来源不会进入此分支。
			scope = state.Scope;
			return context.SummarySources;
		}
		scope = GenePreviewScope.All;
		return context.SummarySources;
	}

	/// <summary>按分段控件的同一段宽布局逐段注册悬停提示（仅 repaint 守卫，与现有 tooltip 风格一致）。</summary>
	private static void RegisterSegmentTooltips(Rect rect, IReadOnlyList<string> labels, IReadOnlyList<string> tips)
	{
		if (!GeneAssemblerDrawUtil.IsRepaintEvent())
		{
			return;
		}
		float gap = PreviewWidgetConsts.SegmentGap;
		float segmentWidth = (rect.width - gap * (labels.Count - 1)) / labels.Count;
		for (int i = 0; i < labels.Count; i++)
		{
			Rect segment = new(rect.xMin + i * (segmentWidth + gap), rect.yMin, segmentWidth, rect.height);
			if (Mouse.IsOver(segment) && !tips[i].NullOrEmpty())
			{
				TooltipHandler.TipRegion(segment, tips[i]);
			}
		}
	}

	// ------------------------------------------------------------ 汇总内容布局

	/// <summary>Xenotype Descriptions 兼容：在基因页签汇总内容顶部绘制小人当前的异种简介框；无简介或兼容不可用时返回 0。</summary>
	private static float DrawSummaryPawnDescription(Rect contentRect, GenePreviewContext context)
	{
		if (!context.IsGenesTab)
		{
			return 0f;
		}
		return DrawPawnDescriptionBox(contentRect, context.Pawn ?? context.DescriptionPawn);
	}

	/// <summary>
	/// Xenotype Descriptions 兼容：在给定区域顶部绘制小人当前的异种简介框并返回占用高度（含底部间距）。
	/// 汇总模式与对比模式共用；无简介、无人物或兼容不可用时返回 0。
	/// </summary>
	private static float DrawPawnDescriptionBox(Rect area, Pawn? pawn)
	{
		if (pawn == null || !XdCompat.IsAvailable)
		{
			return 0f;
		}
		string? description = XdCompat.GetPawnDescription(pawn);
		if (description.NullOrEmpty())
		{
			return 0f;
		}
		float width = Mathf.Max(120f, area.width - 16f);
		return DescriptionBox.Draw(area.xMin, area.yMin, width, description, 64f);
	}

	/// <summary>汇总模式主入口：空 / 失败快照走统一空态，其余复用对比模式的分组、折叠、拖拽与滚动框架。</summary>
	private static void DrawSummaryContent(GeneSummarySnapshot snap, GenePreviewContext context, Rect contentRect, GenePreviewState state)
	{
		if (snap.Failed)
		{
			GeneAssemblerDrawUtil.DrawCenteredMessage(contentRect,
				"Asq_SummaryUI_Failed".Translate(), "Asq_Summary_Failed".Translate());
			return;
		}
		// Xenotype Descriptions 兼容：基因页签改为本面板接管后原版基因信息条不再显示异种简介，
		// 在汇总 / 对比内容顶部补回小人当前的异种简介（固定不随下方分组滚动）。
		float pawnDescriptionHeight = DrawSummaryPawnDescription(contentRect, context);
		if (pawnDescriptionHeight > 0f)
		{
			contentRect = new Rect(contentRect.xMin, contentRect.yMin + pawnDescriptionHeight, contentRect.width, Mathf.Max(20f, contentRect.height - pawnDescriptionHeight));
		}
		if (snap.IsEmpty)
		{
			GeneAssemblerDrawUtil.DrawCenteredMessage(contentRect,
				EmptyAllText(snap.Scope), "Asq_Summary_EmptyAll".Translate());
			return;
		}

		GUI.BeginGroup(contentRect);
		try
		{
			Rect outRect = contentRect.AtZero();
			float contentWidth = Mathf.Max(100f, outRect.width - 16f);
			float bodyWidth = Mathf.Max(80f, contentWidth - GroupPadX * 2f);

			float GetBodyHeight(PreviewSection section) => section switch
			{
				PreviewSection.Skills => MeasureSummarySkillsBody(snap, bodyWidth),
				PreviewSection.Traits => MeasureSummaryTraitsBody(snap, bodyWidth),
				PreviewSection.Stats => MeasureSummaryStatsBody(snap, bodyWidth),
				PreviewSection.Abilities => MeasureSummaryRowsBody(snap.AbilityRows.Count),
				PreviewSection.Thoughts => MeasureSummaryRowsBody(snap.ThoughtRows.Count),
				PreviewSection.OtherEffects => MeasureSummaryOtherBody(snap),
				PreviewSection.Genes => MeasureSummaryGenesBody(snap, bodyWidth),
				_ => 0f
			};

			List<PreviewSection> sections = BuildVisibleSectionOrder(state, context);
			List<PreviewGroupLayout> layout = BuildSummaryLayout(sections, GetBodyHeight, state);
			float totalHeight = layout.Count > 0
				? layout[layout.Count - 1].Y + layout[layout.Count - 1].Height + 2f
				: 2f;

			Rect viewRect = new(0f, 0f, contentWidth, Mathf.Max(totalHeight, outRect.height));
			ModScrollView.Begin(outRect, ref state.PreviewScroll, viewRect);

			// 拖拽排序：与对比模式共用 state 中的拖拽字段与越过阈值判断。
			if (state.DraggingSection.HasValue && Event.current.type == EventType.MouseDrag)
			{
				if (!state.DragActive && (Event.current.mousePosition - state.DragStartMouse).sqrMagnitude >= 25f)
				{
					state.DragActive = true;
				}
				if (state.DragActive && ReorderDraggedSection(sections, layout, state, contentWidth))
				{
					sections = BuildVisibleSectionOrder(state, context);
					layout = BuildSummaryLayout(sections, GetBodyHeight, state);
				}
			}

			// 视口裁剪：只绘制可见区域相交的分组；正在拖拽的分组始终绘制，避免交互中断。
			float viewTop = state.PreviewScroll.y;
			float viewBottom = viewTop + outRect.height;
			for (int i = 0; i < layout.Count; i++)
			{
				PreviewGroupLayout item = layout[i];
				if (state.DraggingSection != item.Section
					&& (item.Y > viewBottom + 4f || item.Y + item.Height < viewTop - 4f))
				{
					continue;
				}
				Rect groupRect = new(0f, item.Y, contentWidth, item.Height);
				DrawSummaryGroup(groupRect, item.Section, snap, context.Dialog, state, item.BodyHeight, bodyWidth);
			}
		}
		finally
		{
			ModScrollView.End();
			GUI.EndGroup();
		}
	}

	/// <summary>按汇总分区顺序测量分组框高度；折叠 / 分组尺寸与对比模式一致。</summary>
	private static List<PreviewGroupLayout> BuildSummaryLayout(List<PreviewSection> sections,
		Func<PreviewSection, float> bodyHeightOf, GenePreviewState state)
	{
		List<PreviewGroupLayout> layout = new(sections.Count);
		float layoutY = 0f;
		for (int i = 0; i < sections.Count; i++)
		{
			PreviewSection section = sections[i];
			float bodyHeight = bodyHeightOf(section);
			float groupHeight = MeasureGroup(section, state, bodyHeight);
			layout.Add(new PreviewGroupLayout(section, layoutY, bodyHeight, groupHeight));
			layoutY += groupHeight + GroupGap;
		}
		return layout;
	}

	/// <summary>绘制单个汇总分组：标题带计数，正文回调按分区类型取快照行。</summary>
	private static void DrawSummaryGroup(Rect groupRect, PreviewSection section, GeneSummarySnapshot snap,
		Dialog_CreateXenogerm? dialog, GenePreviewState state, float bodyHeight, float bodyWidth)
	{
		string title = SummarySectionTitle(section, snap);
		Action<Rect> drawBody = section switch
		{
			PreviewSection.Skills => body => DrawSummarySkillsBody(body, snap, bodyWidth),
			PreviewSection.Traits => body => DrawSummaryTraitsBody(body, snap, bodyWidth),
			PreviewSection.Stats => body => DrawSummaryStatsBody(body, snap, bodyWidth),
			PreviewSection.Abilities => body => DrawSummaryAbilitiesBody(body, snap, bodyWidth),
			PreviewSection.Thoughts => body => DrawSummaryThoughtsBody(body, snap, bodyWidth),
			PreviewSection.OtherEffects => body => DrawSummaryOtherBody(body, snap, bodyWidth),
			PreviewSection.Genes => body => DrawSummaryGenesBody(body, snap, dialog, state, bodyWidth),
			_ => _ => { }
		};
		DrawGroup(groupRect, title, section, state, bodyHeight, drawBody);
	}

	/// <summary>汇总分区标题：按现有“标题（N）”格式带上本行数量。</summary>
	private static string SummarySectionTitle(PreviewSection section, GeneSummarySnapshot snap)
	{
		switch (section)
		{
			case PreviewSection.Skills:
				return "Asq_SummaryUI_Title_Skills".Translate(snap.AptitudeRows.Count + snap.PassionRows.Count);
			case PreviewSection.Traits:
				return "Asq_SummaryUI_Title_Traits".Translate(snap.TraitRows.Count);
			case PreviewSection.Stats:
				return "Asq_SummaryUI_Title_Stats".Translate(
					snap.StatsRows.Count + snap.CapacityRows.Count + snap.ConditionalRows.Count + snap.DamageRows.Count);
			case PreviewSection.Abilities:
				return "Asq_SummaryUI_Title_Abilities".Translate(snap.AbilityRows.Count);
			case PreviewSection.Thoughts:
				return "Asq_SummaryUI_Title_Thoughts".Translate(snap.ThoughtRows.Count);
			case PreviewSection.OtherEffects:
				return "Asq_SummaryUI_Title_Other".Translate(snap.OtherRows.Count);
			case PreviewSection.Genes:
				return "Asq_SummaryUI_Title_Genes".Translate(snap.GeneRows.Count);
			default:
				return section.ToString();
		}
	}

	// ------------------------------------------------------------ 共享“标签 - 数值”行绘制（对比 DrawStatsBody 的同款样式）

	/// <summary>
	/// 汇总 / 对比共用的属性行外壳：整行悬停高亮 + 稳定 id tooltip + 左标签 + 右数值（方向着色与 ▲▼ 后缀）。
	/// 标签使用共享 <see cref="DrawRowLabel"/>，数值使用共享 <see cref="DrawStatValueLine"/>。
	/// <paramref name="truncationCache"/> 为所属快照的富文本截断缓存（随快照生命周期，不跨窗口共享）。
	/// </summary>
	private static void DrawSummaryValueRow(Rect inner, TruncationCache truncationCache, float y, string label, Color labelColor, string valueText,
		int direction, bool dimValue, ISummaryTooltipProvider? tooltip, int tipId, bool leftAlignValue = false, Color? valueSwatch = null,
		bool truncateValue = false)
	{
		Rect row = new(inner.xMin, y, inner.width, StatRowHeight);
		if (Mouse.IsOver(row))
		{
			Widgets.DrawLightHighlight(row);
		}

		string displayValue = valueText;
		if (truncateValue)
		{
			float maxValueWidth = Mathf.Max(40f, inner.width * 0.62f);
			if (listWidthOfValue(displayValue) > maxValueWidth)
			{
				displayValue = RichTextUtil.TruncateRich(displayValue, maxValueWidth, truncationCache);
			}
		}
		string plain = BuildSummaryPlainValue(displayValue, direction);
		string colored = BuildSummaryColoredValue(displayValue, direction, dimValue);
		float valueTextWidth = listWidthOfValue(plain);
		float swatchWidth = valueSwatch.HasValue ? SummaryColorSwatchSize + SummaryColorSwatchGap : 0f;
		float valueWidth = valueTextWidth + swatchWidth;
		DrawRowLabel(inner, y, label, valueWidth, labelColor);

		Rect valueRect = new(inner.xMin, y, inner.width, StatRowHeight);
		if (leftAlignValue)
		{
			// 能力行：左侧为能力名、右侧为来源基因（灰字），与对比模式一致。
			TextAnchor oldAnchor = Text.Anchor;
			Text.Anchor = TextAnchor.MiddleRight;
			Text.WordWrap = false;
			GUI.color = Color.white;
			Widgets.Label(valueRect, colored);
			Text.WordWrap = true;
			Text.Anchor = oldAnchor;
		}
		else
		{
			if (valueSwatch.HasValue)
			{
				// 颜色值：数值左侧绘制色块，文本仍右对齐。
				float swatchX = inner.xMax - valueWidth;
				Rect swatchRect = new(swatchX, y + (StatRowHeight - SummaryColorSwatchSize) * 0.5f,
					SummaryColorSwatchSize, SummaryColorSwatchSize);
				Widgets.DrawBoxSolid(swatchRect, valueSwatch.Value);
				Widgets.DrawBox(swatchRect, 1);
			}
			DrawStatValueLine(valueRect, y, colored, valueTextWidth);
		}

		if (tooltip != null && GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(row) || DebugViewSettings.drawTooltipEdges))
		{
			string? tip = tooltip.Tooltip;
			if (!tip.NullOrEmpty())
			{
				TooltipHandler.TipRegion(row, new TipSignal(() => tip!, tipId));
			}
		}
	}

	/// <summary>
	/// AG-04：自定义描述行双行绘制。第一行标签（基因名 / 来源），第二行描述正文整行铺满；
	/// 正文超出整行宽度时按整行宽度截断（标签不再挤压值列），完整文本由 tooltip 保留。
	/// </summary>
	private static void DrawSummaryCustomDescriptionRow(Rect inner, TruncationCache truncationCache, float y, OtherRow row, int tipId)
	{
		float entryHeight = 2f * StatRowHeight;
		Rect entry = new(inner.xMin, y, inner.width, entryHeight);
		if (Mouse.IsOver(entry))
		{
			Widgets.DrawLightHighlight(entry);
		}

		// 第一行：标签，整行宽度。
		DrawRowLabel(inner, y, row.KindLabel, 0f, Color.white);

		// 第二行：描述正文，整行左对齐；TruncateRich 内部会先测量，放不下才截断。
		string description = row.ValueText ?? string.Empty;
		float descWidth = Mathf.Max(40f, inner.width - StatLabelGap);
		string display = RichTextUtil.TruncateRich(description, descWidth, truncationCache);
		Rect descRect = new(inner.xMin, y + StatRowHeight, inner.width, StatRowHeight);
		TextAnchor oldAnchor = Text.Anchor;
		bool oldWrap = Text.WordWrap;
		Text.WordWrap = false;
		Text.Anchor = TextAnchor.MiddleLeft;
		GUI.color = Color.white;
		Widgets.Label(descRect, display);
		Text.WordWrap = oldWrap;
		Text.Anchor = oldAnchor;

		if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(entry) || DebugViewSettings.drawTooltipEdges))
		{
			string? tip = row.Tooltip;
			if (!tip.NullOrEmpty())
			{
				TooltipHandler.TipRegion(entry, new TipSignal(() => tip!, tipId));
			}
		}
	}

	/// <summary>按缓存文本宽度测量标签 - 数值行文本宽度。</summary>
	private static float listWidthOfValue(string text)
	{
		return Text.CalcSize(text).x + 2f;
	}

	private static string BuildSummaryPlainValue(string valueText, int direction)
	{
		if (direction > 0)
		{
			return valueText + " ▲";
		}
		if (direction < 0)
		{
			return valueText + " ▼";
		}
		return valueText;
	}

	private static string BuildSummaryColoredValue(string valueText, int direction, bool dimValue)
	{
		if (dimValue)
		{
			return valueText.Colorize(Color.gray);
		}
		if (direction > 0)
		{
			return valueText.Colorize(StatValueUpColor) + " " + "▲".Colorize(StatValueUpColor);
		}
		if (direction < 0)
		{
			return valueText.Colorize(StatValueDownColor) + " " + "▼".Colorize(StatValueDownColor);
		}
		return valueText.Colorize(StatValueChangeColor);
	}

	// ------------------------------------------------------------ 行高测量

	/// <summary>纯行列表分区正文高度：空态单行灰字，否则逐行固定行高。</summary>
	private static float MeasureSummaryRowsBody(int rowCount)
	{
		return rowCount == 0 ? PreviewWidgetConsts.EmptyLineHeight : rowCount * StatRowHeight;
	}

	/// <summary>P3-07：其他效果按固定分组展示，每组带子标题，空组不占高度。</summary>
	private static float MeasureSummaryOtherBody(GeneSummarySnapshot snap)
	{
		if (snap.OtherRows.Count == 0)
		{
			return PreviewWidgetConsts.EmptyLineHeight;
		}
		float height = 0f;
		for (int g = 0; g < OtherEffectRules.GroupOrder.Count; g++)
		{
			OtherEffectGroup group = OtherEffectRules.GroupOrder[g];
			int count = 0;
			float rowHeight = 0f;
			for (int i = 0; i < snap.OtherRows.Count; i++)
			{
				OtherRow row = snap.OtherRows[i];
				if (row.Group != group)
				{
					continue;
				}
				count++;
				rowHeight += IsFullWidthDescriptionRow(row) ? 2f * StatRowHeight : StatRowHeight;
			}
			if (count > 0)
			{
				height += StatSubTitleHeight + rowHeight;
			}
		}
		return height;
	}

	/// <summary>AG-04：自定义描述行独占两行（标签一行、正文整行铺满），高度按两行计。</summary>
	private static bool IsFullWidthDescriptionRow(OtherRow row)
	{
		return row.Kind == OtherEffectKind.CustomEffectDescription;
	}

	private static int CountSummaryOtherRows(GeneSummarySnapshot snap, OtherEffectGroup group)
	{
		int count = 0;
		for (int i = 0; i < snap.OtherRows.Count; i++)
		{
			if (snap.OtherRows[i].Group == group)
			{
				count++;
			}
		}
		return count;
	}

	/// <summary>技能分区：适性与兴趣声明合并成同一套两列技能行网格（行高 / 列距同对比模式）。</summary>
	private static float MeasureSummarySkillsBody(GeneSummarySnapshot snap, float bodyWidth)
	{
		int total = snap.AptitudeRows.Count + snap.PassionRows.Count;
		if (total == 0)
		{
			return PreviewWidgetConsts.EmptyLineHeight;
		}
		int rows = (total + SkillColumns - 1) / SkillColumns;
		return rows * SkillRowHeight + Mathf.Max(0, rows - 1) * SkillRowGap;
	}

	/// <summary>特性分区：与 MeasureTraitPills 相同的胶囊宽度 / 行距规则。</summary>
	private static float MeasureSummaryTraitsBody(GeneSummarySnapshot snap, float bodyWidth)
	{
		if (snap.TraitRows.Count == 0)
		{
			return PreviewWidgetConsts.EmptyLineHeight;
		}
		float x = 0f;
		float y = 0f;
		for (int i = 0; i < snap.TraitRows.Count; i++)
		{
			GenePreviewTraits.TraitPillModel model = SummaryTraitPill(snap.TraitRows[i]);
			string label = TraitPillLabel(model);
			Vector2 size = snap.GetTextSize(label);
			float pillWidth = Mathf.Min(Mathf.Max(size.x + 16f, 0f), bodyWidth);
			float pillHeight = Mathf.Max(PreviewWidgetConsts.PillMinHeight, size.y + 4f);
			if (x > 0f && x + pillWidth > bodyWidth)
			{
				x = 0f;
				y += pillHeight + PreviewWidgetConsts.PillGap;
			}
			x += pillWidth + PreviewWidgetConsts.PillGap;
			if (i == snap.TraitRows.Count - 1)
			{
				return y + pillHeight + 6f;
			}
		}
		return PreviewWidgetConsts.EmptyLineHeight;
	}

	/// <summary>属性修正组：能力修正 → 属性 → 条件属性修正 → 伤害系数，子区为空时隐藏（属性始终保留空态）。</summary>
	private static float MeasureSummaryStatsBody(GeneSummarySnapshot snap, float bodyWidth)
	{
		float height = 0f;
		if (snap.CapacityRows.Count > 0)
		{
			height += StatSubTitleHeight;
			for (int i = 0; i < snap.CapacityRows.Count; i++)
			{
				height += CapacityLineCount(snap.CapacityRows[i]) * StatRowHeight;
			}
		}
		height += StatSubTitleHeight;
		height += snap.StatsRows.Count == 0 ? PreviewWidgetConsts.EmptyLineHeight : snap.StatsRows.Count * StatRowHeight;
		if (snap.ConditionalRows.Count > 0)
		{
			height += StatSubTitleHeight + snap.ConditionalRows.Count * StatRowHeight;
		}
		if (snap.DamageRows.Count > 0)
		{
			height += StatSubTitleHeight + snap.DamageRows.Count * StatRowHeight;
		}
		return height;
	}

	private static int CapacityLineCount(CapacityRow row)
	{
		return 1 + (row.OffsetChanged && row.FactorChanged ? 1 : 0) + (row.SetMaxChanged ? 1 : 0);
	}

	/// <summary>
	/// 基因分区：生统概览 + 全部基因的迷你瓦片流。来源同时含系谱与异种时，与对比模式一致按“系谱基因 → 异种基因”分组；
	/// 组内不再按生效 / 被抑制 / 随机 / 重复拆分，被抑制基因直接以暗化瓦片混排展示。
	/// </summary>
	private static float MeasureSummaryGenesBody(GeneSummarySnapshot snap, float bodyWidth)
	{
		float height = SummaryStatChipHeight + SummaryStatChipBottomGap;
		if (snap.HasBothOrigins)
		{
			height += 20f + MeasureMiniFlowCount(CountGeneRows(snap, GeneOrigin.Endogene), bodyWidth) + 6f;
			height += 20f + MeasureMiniFlowCount(CountGeneRows(snap, GeneOrigin.Xenogene), bodyWidth);
		}
		else
		{
			height += MeasureMiniFlowCount(snap.GeneRows.Count, bodyWidth);
		}
		return height;
	}

	private static int CountGeneRows(GeneSummarySnapshot snap, GeneOrigin origin)
	{
		int count = 0;
		for (int i = 0; i < snap.GeneRows.Count; i++)
		{
			if (snap.GeneRows[i].Origin == origin)
			{
				count++;
			}
		}
		return count;
	}

	// ------------------------------------------------------------ 正文绘制

	/// <summary>技能分区：复用 DrawSkillRowCore（标签列 + 兴趣图标瓦片 + 等级进度条），两列网格与对比模式一致。</summary>
	private static void DrawSummarySkillsBody(Rect body, GeneSummarySnapshot snap, float bodyWidth)
	{
		int total = snap.AptitudeRows.Count + snap.PassionRows.Count;
		if (total == 0)
		{
			float emptyY = body.yMin;
			DrawSummaryEmptyLine(body, ref emptyY, "Asq_Summary_Empty_Aptitudes".Translate());
			return;
		}
		float columnWidth = (body.width - SkillColumnGap * (SkillColumns - 1)) / SkillColumns;
		if (columnWidth <= 0f)
		{
			return;
		}
		// 与对比模式一致：列宽决定标签列上限，适性/兴趣声明共用同一标签列宽。
		float labelWidth = MeasureSummarySkillLabelWidth(snap, columnWidth);

		float x = body.xMin;
		float y = body.yMin;
		int placed = 0;
		for (int i = 0; i < snap.AptitudeRows.Count; i++)
		{
			if (placed > 0 && placed % SkillColumns == 0)
			{
				x = body.xMin;
				y += SkillRowHeight + SkillRowGap;
			}
			Rect row = new(x, y, columnWidth, SkillRowHeight);
			DrawSummaryAptitudeRow(row, labelWidth, snap, snap.AptitudeRows[i], SummarySkillTipId(i));
			x += columnWidth + SkillColumnGap;
			placed++;
		}
		for (int i = 0; i < snap.PassionRows.Count; i++)
		{
			if (placed > 0 && placed % SkillColumns == 0)
			{
				x = body.xMin;
				y += SkillRowHeight + SkillRowGap;
			}
			Rect row = new(x, y, columnWidth, SkillRowHeight);
			DrawSummaryPassionRow(row, labelWidth, snap, snap.PassionRows[i], 920000 + i);
			x += columnWidth + SkillColumnGap;
			placed++;
		}
	}

	private static float MeasureSummarySkillLabelWidth(GeneSummarySnapshot snap, float columnWidth)
	{
		float maxLabel = 0f;
		for (int i = 0; i < snap.AptitudeRows.Count; i++)
		{
			maxLabel = Mathf.Max(maxLabel, snap.GetTextWidth(snap.AptitudeRows[i].Label));
		}
		for (int i = 0; i < snap.PassionRows.Count; i++)
		{
			maxLabel = Mathf.Max(maxLabel, snap.GetTextWidth(snap.PassionRows[i].Label));
		}
		float fixedWidth = SkillRowPadX * 2f + SkillLabelIconGap + SkillIconSize + SkillIconBarGap
			+ SkillBarTextInset + 26f;
		float maxAllowed = Mathf.Max(SkillLabelMinWidth, Mathf.Min(SkillLabelMaxWidth, columnWidth - fixedWidth));
		return Mathf.Clamp(maxLabel + 2f, SkillLabelMinWidth, maxAllowed);
	}

	private static int SummarySkillTipId(int index)
	{
		return 900000 + index;
	}

	/// <summary>适性行：标签 + 空兴趣位 + 等级条（0 → 等级 / 20）与行内数值，复用 DrawSkillRowCore。</summary>
	private static void DrawSummaryAptitudeRow(Rect row, float labelWidth, GeneSummarySnapshot snap, AptitudeRow data, int tipId)
	{
		int level = 0;
		if (data.Skill != null && data.ValueText != null)
		{
			int.TryParse(data.ValueText.TrimStart('+'), out level);
		}
		Color valueColor = data.Direction > 0 ? SkillValueUp : (data.Direction < 0 ? SkillValueDown : Color.white);
		// 正适性画绿色上升条（0 → level），负适性画等宽红色绝对值条（0 → -level），见 DrawSkillBar 负值分支。
		int barLevel = Mathf.Clamp(level, -20, 20);
		DrawSkillRowCore(row, labelWidth, data.Label, disabled: false,
			icon: null, tileMark: null, tileMarkColor: Color.white,
			tileHighlight: false, tileBg: Color.clear, tileBorder: Color.clear,
			barCurrent: 0, barPreview: barLevel, barText: data.ValueText ?? level.ToString(), barTextColor: valueColor);
		if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(row) || DebugViewSettings.drawTooltipEdges))
		{
			string? tip = data.Tooltip;
			if (!tip.NullOrEmpty())
			{
				TooltipHandler.TipRegion(row, new TipSignal(() => tip!, tipId));
			}
		}
	}

	/// <summary>兴趣声明行：同款技能行布局，兴趣图标位展示声明（增级 / 降级 / 失去），条区显示声明文本。</summary>
	private static void DrawSummaryPassionRow(Rect row, float labelWidth, GeneSummarySnapshot snap, PassionRow data, int tipId)
	{
		Texture2D? icon = null;
		string? mark = null;
		bool highlight = false;
		Color bg = Color.clear;
		Color border = Color.clear;
		if (data.ModType == PassionMod.PassionModType.AddOneLevel)
		{
			icon = GetPassionIcon(Passion.Minor);
			highlight = true;
			bg = PassionUpBg;
			border = PassionUpBorder;
		}
		else if (data.ModType == PassionMod.PassionModType.DropAll)
		{
			mark = "×";
			highlight = true;
			bg = PassionDownBg;
			border = PassionDownBorder;
		}
		else
		{
			mark = "?";
			highlight = true;
			bg = PassionOtherBg;
			border = PassionOtherBorder;
		}

		DrawSkillRowCore(row, labelWidth, data.Label, disabled: false,
			icon: icon, tileMark: mark, tileMarkColor: PassionLostMarkColor,
			tileHighlight: highlight, tileBg: bg, tileBorder: border,
			barCurrent: 0, barPreview: 0, barText: data.StatementText ?? string.Empty, barTextColor: Color.white);
		if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(row) || DebugViewSettings.drawTooltipEdges))
		{
			string? tip = data.Tooltip;
			if (!tip.NullOrEmpty())
			{
				TooltipHandler.TipRegion(row, new TipSignal(() => tip!, tipId));
			}
		}
	}

	/// <summary>特性分区：复用 TraitPillModel / TraitPillLabel / DrawTraitPillModel（胶囊外观与颜色规则同对比模式）。</summary>
	private static GenePreviewTraits.TraitPillModel SummaryTraitPill(TraitRow row)
	{
		GenePreviewTraits.PillKind kind = row.Suppressed
			? GenePreviewTraits.PillKind.Suppressed
			: (row.Forced ? GenePreviewTraits.PillKind.WouldBeAdded : GenePreviewTraits.PillKind.WouldBeRemoved);
		return new GenePreviewTraits.TraitPillModel(row.Trait, row.Degree, kind);
	}

	private static void DrawSummaryTraitsBody(Rect body, GeneSummarySnapshot snap, float bodyWidth)
	{
		if (snap.TraitRows.Count == 0)
		{
			float emptyY = body.yMin;
			DrawSummaryEmptyLine(body, ref emptyY, "Asq_Summary_Empty_Traits".Translate());
			return;
		}
		float x = body.xMin;
		float y = body.yMin;
		float flowWidth = body.width;
		for (int i = 0; i < snap.TraitRows.Count; i++)
		{
			TraitRow row = snap.TraitRows[i];
			GenePreviewTraits.TraitPillModel model = SummaryTraitPill(row);
			string label = TraitPillLabel(model);
			Vector2 size = snap.GetTextSize(label);
			float pillWidth = Mathf.Min(Mathf.Max(size.x + 16f, 0f), flowWidth);
			float pillHeight = Mathf.Max(PreviewWidgetConsts.PillMinHeight, size.y + 4f);
			if (x > body.xMin && x + pillWidth > body.xMin + flowWidth)
			{
				x = body.xMin;
				y += pillHeight + PreviewWidgetConsts.PillGap;
			}
			Rect pillRect = new(x, y, pillWidth, pillHeight);
			DrawTraitPillModel(pillRect, model, label);
			if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(pillRect) || DebugViewSettings.drawTooltipEdges))
			{
				string? tip = row.Tooltip;
				if (!tip.NullOrEmpty())
				{
					TooltipHandler.TipRegion(pillRect, new TipSignal(() => tip!, 880000 + i));
				}
			}
			x += pillWidth + PreviewWidgetConsts.PillGap;
		}
	}

	/// <summary>属性修正组：能力修正 → 属性 → 条件属性修正 → 伤害系数。</summary>
	private static void DrawSummaryStatsBody(Rect body, GeneSummarySnapshot snap, float bodyWidth)
	{
		float curY = body.yMin;

		if (snap.CapacityRows.Count > 0)
		{
			DrawSummarySubtitle(body, ref curY, "Asq_StatGroup_Section_Capacities".Translate(snap.CapacityRows.Count));
			for (int i = 0; i < snap.CapacityRows.Count; i++)
			{
				CapacityRow row = snap.CapacityRows[i];
				int tipId = SummaryCapacityTipIdBase + i;
				bool first = true;
				if (row.OffsetChanged)
				{
					DrawSummaryValueRow(body, snap.RichTextTruncation, curY, first ? row.Label : string.Empty, Color.white, row.OffsetText,
						row.OffsetDirection, dimValue: false, row, tipId);
					curY += StatRowHeight;
					first = false;
				}
				if (row.FactorChanged)
				{
					DrawSummaryValueRow(body, snap.RichTextTruncation, curY, first ? row.Label : string.Empty, Color.white, row.FactorText,
						row.FactorDirection, dimValue: false, row, tipId);
					curY += StatRowHeight;
					first = false;
				}
				if (row.SetMaxChanged)
				{
					DrawSummaryValueRow(body, snap.RichTextTruncation, curY, first ? row.Label : string.Empty, Color.white, row.SetMaxText,
						row.SetMaxDirection, dimValue: false, row, tipId);
					curY += StatRowHeight;
					first = false;
				}
				if (first)
				{
					// 理论上不会出现（无任何分量变动的不入表）；兜底绘制上限文本占位。
					DrawSummaryValueRow(body, snap.RichTextTruncation, curY, row.Label, Color.white, row.SetMaxText, row.SetMaxDirection,
						dimValue: false, row, tipId);
					curY += StatRowHeight;
				}
			}
		}

		DrawSummarySubtitle(body, ref curY, "Asq_StatGroup_Section_Stats".Translate(snap.StatsRows.Count));
		if (snap.StatsRows.Count == 0)
		{
			DrawSummaryEmptyLine(body, ref curY, "Asq_Summary_Empty_Stats".Translate());
		}
		else
		{
			for (int i = 0; i < snap.StatsRows.Count; i++)
			{
				StatRow row = snap.StatsRows[i];
				DrawSummaryValueRow(body, snap.RichTextTruncation, curY, row.Label, Color.white, row.ValueText, row.Direction,
					dimValue: false, row, SummaryStatTipIdBase + i);
				curY += StatRowHeight;
			}
		}

		if (snap.ConditionalRows.Count > 0)
		{
			DrawSummarySubtitle(body, ref curY, "Asq_StatGroup_Section_Conditional".Translate(snap.ConditionalRows.Count));
			for (int i = 0; i < snap.ConditionalRows.Count; i++)
			{
				ConditionalRow row = snap.ConditionalRows[i];
				string label = row.ConditionLabel.NullOrEmpty() ? row.Label : row.Label + " · " + row.ConditionLabel;
				// P3-11：已评估且生效按正常颜色；未评估 / 已评估但未满足均用灰色，由 tooltip 说明原因。
				bool applied = row.Evaluated && row.Applies;
				DrawSummaryValueRow(body, snap.RichTextTruncation, curY, label, applied ? Color.white : ColoredText.SubtleGrayColor,
					row.ValueText, row.Direction, dimValue: !applied, row, SummaryConditionalTipIdBase + i);
				curY += StatRowHeight;
			}
		}

		if (snap.DamageRows.Count > 0)
		{
			DrawSummarySubtitle(body, ref curY, "Asq_StatGroup_Section_Damage".Translate(snap.DamageRows.Count));
			for (int i = 0; i < snap.DamageRows.Count; i++)
			{
				DamageRow row = snap.DamageRows[i];
				DrawSummaryValueRow(body, snap.RichTextTruncation, curY, row.Label, Color.white, row.FactorText, row.Direction,
					dimValue: false, row, SummaryDamageTipIdBase + i);
				curY += StatRowHeight;
			}
		}
	}

	private static void DrawSummaryAbilitiesBody(Rect body, GeneSummarySnapshot snap, float bodyWidth)
	{
		float curY = body.yMin;
		if (snap.AbilityRows.Count == 0)
		{
			DrawSummaryEmptyLine(body, ref curY, "Asq_Summary_Empty_Abilities".Translate());
			return;
		}
		
		for (int i = 0; i < snap.AbilityRows.Count; i++)
		{
			AbilityRow row = snap.AbilityRows[i];
			string source = row.Gene.LabelCap.ToString();
			DrawSummaryValueRow(body, snap.RichTextTruncation, curY, row.Label, Color.white, source, direction: 0,
				dimValue: true, row, SummaryAbilityTipIdBase + i);
			curY += StatRowHeight;
		}
	}

	private static void DrawSummaryThoughtsBody(Rect body, GeneSummarySnapshot snap, float bodyWidth)
	{
		float curY = body.yMin;
		if (snap.ThoughtRows.Count == 0)
		{
			DrawSummaryEmptyLine(body, ref curY, "Asq_Summary_Empty_Thoughts".Translate());
			return;
		}
		for (int i = 0; i < snap.ThoughtRows.Count; i++)
		{
			ThoughtRow row = snap.ThoughtRows[i];
			DrawSummaryValueRow(body, snap.RichTextTruncation, curY, row.Label, Color.white, row.ValueText, direction: 0,
				dimValue: false, row, SummaryThoughtTipIdBase + i);
			curY += StatRowHeight;
		}
	}

	private static void DrawSummaryOtherBody(Rect body, GeneSummarySnapshot snap, float bodyWidth)
	{
		float curY = body.yMin;
		if (snap.OtherRows.Count == 0)
		{
			DrawSummaryEmptyLine(body, ref curY, "Asq_Summary_Empty_Other".Translate());
			return;
		}
		for (int g = 0; g < OtherEffectRules.GroupOrder.Count; g++)
		{
			OtherEffectGroup group = OtherEffectRules.GroupOrder[g];
			int count = CountSummaryOtherRows(snap, group);
			if (count == 0)
			{
				continue;
			}
			DrawSummarySubtitle(body, ref curY, OtherEffectRules.GroupTitle(group, count));
			for (int i = 0; i < snap.OtherRows.Count; i++)
			{
				OtherRow row = snap.OtherRows[i];
				if (row.Group != group)
				{
					continue;
				}
				if (IsFullWidthDescriptionRow(row))
				{
					DrawSummaryCustomDescriptionRow(body, snap.RichTextTruncation, curY, row, SummaryOtherTipIdBase + i);
					curY += 2f * StatRowHeight;
				}
				else
				{
					DrawSummaryValueRow(body, snap.RichTextTruncation, curY, row.KindLabel, Color.white, row.ValueText, row.Direction,
						dimValue: false, row, SummaryOtherTipIdBase + i, valueSwatch: row.Color, truncateValue: row.TruncateValue);
					curY += StatRowHeight;
				}
			}
		}
	}

	/// <summary>基因分区：生统概览 + 全部基因的迷你瓦片流（与对比模式相同的全部展示 + 被抑制暗化）。</summary>
	private static void DrawSummaryGenesBody(Rect body, GeneSummarySnapshot snap, Dialog_CreateXenogerm? dialog, GenePreviewState state, float bodyWidth)
	{
		float curY = body.yMin;
		DrawSummaryBiostatLine(body, ref curY, snap, state);

		IReadOnlyList<SummaryGeneRow> rows = GetSortedGeneRows(snap, state.SummaryGeneSort);
		float singleWidth = GeneAssemblerDrawUtil.MiniPackWidth(1);
		if (snap.HasBothOrigins)
		{
			// 全部基因且来源同时含系谱与异种：按对比模式顺序“系谱基因 → 异种基因”分组，组内全部平铺展示。
			DrawSummaryOriginGroup(body, ref curY, snap, rows, GeneOrigin.Endogene, singleWidth, bodyWidth, dialog);
			curY += 6f;
			DrawSummaryOriginGroup(body, ref curY, snap, rows, GeneOrigin.Xenogene, singleWidth, bodyWidth, dialog);
		}
		else
		{
			DrawSummaryGeneFlow(body, ref curY, rows, null, singleWidth, dialog);
		}
	}

	private static void DrawSummaryOriginGroup(Rect body, ref float curY, GeneSummarySnapshot snap,
		IReadOnlyList<SummaryGeneRow> rows, GeneOrigin origin, float singleWidth, float bodyWidth, Dialog_CreateXenogerm? dialog)
	{
		string label = origin == GeneOrigin.Endogene
			? "Asq_Preview_GermlineGenes".Translate(CountGeneRows(snap, origin))
			: "Asq_Preview_XenogermGenes".Translate();
		DrawGeneFlowSubtitle(body, ref curY, label);
		DrawSummaryGeneFlow(body, ref curY, rows, origin, singleWidth, dialog);
	}

	/// <summary>按当前排序状态返回基因展示顺序；降序排序稳定，属性相同时保持原版顺序。</summary>
	private static IReadOnlyList<SummaryGeneRow> GetSortedGeneRows(GeneSummarySnapshot snap, SummaryGeneSort sort)
	{
		if (sort == SummaryGeneSort.None || snap.GeneRows.Count <= 1)
		{
			return snap.GeneRows;
		}
		List<SummaryGeneRow> sorted = new(snap.GeneRows);
		for (int i = 1; i < sorted.Count; i++)
		{
			SummaryGeneRow current = sorted[i];
			int currentValue = GetSummarySortValue(current.Gene, sort);
			int j = i - 1;
			while (j >= 0 && GetSummarySortValue(sorted[j].Gene, sort) < currentValue)
			{
				sorted[j + 1] = sorted[j];
				j--;
			}
			sorted[j + 1] = current;
		}
		return sorted;
	}

	private static int GetSummarySortValue(GeneDef? gene, SummaryGeneSort sort)
	{
		return sort switch
		{
			SummaryGeneSort.Complexity => gene?.biostatCpx ?? 0,
			SummaryGeneSort.Metabolism => gene?.biostatMet ?? 0,
			SummaryGeneSort.Archites => gene?.biostatArc ?? 0,
			_ => 0
		};
	}

	/// <summary>
	/// 绘制单个基因瓦片流：全部基因按当前顺序连续排布，被抑制的基因直接混在其中并以暗化图标表示；
	/// 将要加入的异种基因若参与随机冲突，则额外使用与对比模式一致的黄色随机冲突边框。
	/// </summary>
	private static void DrawSummaryGeneFlow(Rect body, ref float curY, IReadOnlyList<SummaryGeneRow> rows,
		GeneOrigin? origin, float singleWidth, Dialog_CreateXenogerm? dialog = null)
	{
		float x = body.xMin;
		float y = curY;
		for (int i = 0; i < rows.Count; i++)
		{
			SummaryGeneRow row = rows[i];
			if (origin.HasValue && row.Origin != origin.Value)
			{
				continue;
			}
			Rect tile = GeneAssemblerDrawUtil.PlaceMiniTile(singleWidth, body.xMin, body.width, ref x, ref y);
			MiniGeneTileFlags flags = MiniGeneTileFlags.None;
			if (row.Rejected)
			{
				flags |= MiniGeneTileFlags.Rejected | MiniGeneTileFlags.Dimmed;
			}
			else if (row.Suppressed)
			{
				flags |= row.Existing
					? MiniGeneTileFlags.Inactive | MiniGeneTileFlags.Dimmed
					: MiniGeneTileFlags.Suppressed | MiniGeneTileFlags.Dimmed;
			}
			if (row.RandomConflict)
			{
				flags |= MiniGeneTileFlags.RandomConflict;
			}
			if (row.MissingPrerequisite)
			{
				flags |= MiniGeneTileFlags.MissingPrerequisite;
			}
			DrawMiniGeneTile(tile, row.Gene,
				row.Origin == GeneOrigin.Endogene ? GeneType.Endogene : GeneType.Xenogene,
				flags, conflict: false, row.TooltipProvider, 800000 + i, dialog: dialog);
		}
		curY = y + GeneAssemblerDrawUtil.MiniPackActiveHeight;
	}

	/// <summary>
	/// 生统概览行：复杂度 / 代谢率（含饥饿率） / 超凡胶囊三枚图标胶囊并排，无文字标签；
	/// 悬停显示原版标题与说明，点击任一胶囊按该属性降序排序，再点一次还原。
	/// </summary>
	private static void DrawSummaryBiostatLine(Rect body, ref float y, GeneSummarySnapshot snap, GenePreviewState state)
	{
		string hungerRate = HungerRateText(snap.Metabolism);
		float x = body.xMin;
		x = DrawSummaryStatChip(x, y, GeneUtility.GCXTex, snap.Complexity.ToString(),
			"Complexity", "ComplexityDesc", SummaryGeneSort.Complexity, state);
		x += SummaryStatGap;
		x = DrawSummaryStatChip(x, y, GeneUtility.METTex, snap.Metabolism.ToStringWithSign() + "  " + hungerRate,
			"Metabolism", "MetabolismDesc", SummaryGeneSort.Metabolism, state, extraTip: hungerRate);
		x += SummaryStatGap;
		DrawSummaryStatChip(x, y, GeneUtility.ARCTex, snap.Archites.ToString(),
			"Asq_Template_ArchiteTooltip_Title", "ArchitesRequiredDesc", SummaryGeneSort.Archites, state);
		y += SummaryStatChipHeight + SummaryStatChipBottomGap;
	}

	private static string HungerRateText(int metabolism)
	{
		return GeneAssemblerDrawUtil.HungerRateLabel(metabolism);
	}

	/// <summary>单枚生统胶囊：暗色底框 + 原版图标 + 数值，悬停高亮并显示原版说明；点击切换降序排序。</summary>
	private static float DrawSummaryStatChip(float x, float y, CachedTexture? icon, string value,
		string labelKey, string descKey, SummaryGeneSort sort, GenePreviewState state, string? extraTip = null)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;

		Text.Font = GameFont.Small;
		Vector2 valueSize = Text.CalcSize(value);
		float chipWidth = SummaryStatPaddingX + SummaryStatIconSize + SummaryStatIconGap + valueSize.x + SummaryStatPaddingX;
		Rect chip = new(x, y, chipWidth, SummaryStatChipHeight);
		bool hover = Mouse.IsOver(chip);
		bool selected = state.SummaryGeneSort == sort;

		if (hover)
		{
			Widgets.DrawHighlight(chip);
		}
		else
		{
			GUI.color = selected ? SummaryStatChipSelectedFill : SummaryStatChipFill;
			GUI.DrawTexture(chip, BaseContent.WhiteTex);
		}
		GUI.color = selected ? GenesTitle : SummaryStatChipBorder;
		Widgets.DrawBox(chip, selected ? 2 : 1);

		Texture2D? iconTex = icon?.Texture;
		if (iconTex != null)
		{
			GUI.color = Color.white;
			float iconY = y + (SummaryStatChipHeight - SummaryStatIconSize) * 0.5f;
			GUI.DrawTexture(new Rect(x + SummaryStatPaddingX, iconY, SummaryStatIconSize, SummaryStatIconSize), iconTex);
		}

		float textX = x + SummaryStatPaddingX + SummaryStatIconSize + SummaryStatIconGap;
		Text.Anchor = TextAnchor.MiddleLeft;
		GUI.color = Color.white;
		Widgets.Label(new Rect(textX, y, valueSize.x + 4f, SummaryStatChipHeight), value);

		Text.Font = oldFont;
		Text.Anchor = oldAnchor;
		GUI.color = oldColor;

		if (hover)
		{
			string tip = labelKey.Translate().CapitalizeFirst().Colorize(ColoredText.TipSectionTitleColor)
				+ "\n\n" + descKey.Translate();
			if (!extraTip.NullOrEmpty())
			{
				tip += "\n\n" + extraTip;
			}
			TooltipHandler.TipRegion(chip, tip);
		}
		if (Widgets.ButtonInvisible(chip))
		{
			state.SummaryGeneSort = selected ? SummaryGeneSort.None : sort;
		}
		return chip.xMax;
	}

	/// <summary>基因分区子标题：与 DrawGenesBody 的“系谱基因 / 异种基因”子标题同款 20px 行高与颜色。</summary>
	private static void DrawGeneFlowSubtitle(Rect body, ref float y, string label)
	{
		Color oldColor = GUI.color;
		GUI.color = GenesTitle;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(new Rect(body.xMin, y, body.width, 20f), label);
		Text.Anchor = oldAnchor;
		GUI.color = oldColor;
		y += 20f;
	}

	/// <summary>属性 / 能力分区子标题（能力组标题）。</summary>
	private static void DrawSummarySubtitle(Rect body, ref float y, string label)
	{
		Color oldColor = GUI.color;
		GUI.color = ColoredText.SubtleGrayColor;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(new Rect(body.xMin, y, body.width, StatSubTitleHeight), label);
		Text.Anchor = oldAnchor;
		GUI.color = oldColor;
		y += StatSubTitleHeight;
	}

	private static void DrawSummaryEmptyLine(Rect body, ref float y, string text)
	{
		Color oldColor = GUI.color;
		GUI.color = ColoredText.SubtleGrayColor;
		Widgets.Label(new Rect(body.xMin, y, body.width, PreviewWidgetConsts.EmptyLineHeight), text);
		GUI.color = oldColor;
		y += PreviewWidgetConsts.EmptyLineHeight;
	}

	// ------------------------------------------------------------ 文案 / 空态

	private static string EmptyAllText(GenePreviewScope scope)
	{
		return scope switch
		{
			GenePreviewScope.Endogenes => "Asq_SummaryUI_EmptyAll_Endogenes".Translate(),
			GenePreviewScope.Xenogenes => "Asq_SummaryUI_EmptyAll_Xenogenes".Translate(),
			_ => "Asq_SummaryUI_EmptyAll_All".Translate()
		};
	}
}
