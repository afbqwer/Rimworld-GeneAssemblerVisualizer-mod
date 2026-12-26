using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 共用预览面板的“外形对比”分组：朝向切换、左右肖像卡片、语义变化摘要与随机冲突提示。
/// 布局度量只依赖纯数据模型；影子 Pawn 创建与肖像纹理只在绘制阶段进行（纹理仅在 Repaint 读取）。
/// </summary>
internal static partial class GenePreviewPanel
{
	private const float AppearanceControlHeight = 24f;
	private const float AppearanceControlGap = 4f;
	private const float AppearanceCardMaxWidth = 160f;
	private const float AppearanceTwoColumnMinWidth = 260f;
	private const float AppearanceCardGap = 8f;
	private const float AppearancePortraitHeight = 190f;
	private const float AppearanceSinglePortraitHeight = 170f;
	private const float AppearanceLabelHeight = 18f;
	private const float AppearancePillHeight = 22f;
	private const float AppearancePillGapX = 4f;
	private const float AppearancePillGapY = 2f;
	private const float AppearancePillPadX = 8f;
	private const float AppearanceSwatchSize = 12f;
	private const float AppearanceSwatchGap = 3f;
	private const float AppearanceNoChangeHeight = 20f;
	private const float AppearanceStackGap = 6f;

	private struct AppearanceBodyLayout
	{
		public Rect ControlRect;
		public bool SingleCard;
		public bool HasCards;
		public Rect PortraitBefore;
		public Rect LabelBefore;
		public Rect PortraitAfter;
		public Rect LabelAfter;
		public Rect NoChangeRect;
		public float SummaryTop;
		public float SummaryHeight;
		public float HintsTop;
		public float HintsHeight;
		public float Height;
	}

	private readonly struct AppearancePillLayout
	{
		public readonly int ChangeIndex;
		public readonly Rect Rect;

		public AppearancePillLayout(int changeIndex, Rect rect)
		{
			ChangeIndex = changeIndex;
			Rect = rect;
		}
	}

	private static string AppearanceLabelNone => "Asq_Appearance_None".Translate();

	private static string AppearanceDirectionLabel(int rotInt)
	{
		return rotInt switch
		{
			0 => "Asq_Appearance_Direction_North".Translate(),
			1 => "Asq_Appearance_Direction_East".Translate(),
			2 => "Asq_Appearance_Direction_South".Translate(),
			_ => "Asq_Appearance_Direction_West".Translate()
		};
	}

	private static string GetAppearanceGroupTitle(PreviewAppearanceState appearance)
	{
		bool debug = appearance.IsDebugOwnedHere();
		int count = appearance.Model?.Changes.Count ?? 0;
		if (count > 0)
		{
			return debug
				? "Asq_Appearance_GroupTitleDebugWithChanges".Translate(count)
				: "Asq_Appearance_GroupTitleWithChanges".Translate(count);
		}
		return debug ? "Asq_Appearance_GroupTitleDebug".Translate() : "Asq_Appearance_GroupTitle".Translate();
	}

	/// <summary>快捷预览仅在装配器界面提供；植入 / 模板 / 基因页签等宿主不显示该开关，也不生效。</summary>
	private static bool IsQuickPreviewHost(GenePreviewContext? context)
	{
		return context != null && context.Mode == GenePreviewMode.Assembler && !context.IsGeneFarm;
	}

	/// <summary>
	/// 外形预览用的快照：快捷预览开启且未处于外形调试模式时，把鼠标指向的基因视为额外加入；
	/// 未悬停基因、悬停基因已在当前选择中、或处于调试模式时直接复用主快照。
	/// </summary>
	private static GenePreviewSnapshot ResolveAppearanceSnapshot(Pawn pawn, GenePreviewSnapshot snapshot, GenePreviewContext context, GenePreviewState state)
	{
		PreviewAppearanceState appearance = state.Appearance;
		if (!appearance.QuickPreview || appearance.IsDebugOwnedHere() || !IsQuickPreviewHost(context))
		{
			return snapshot;
		}
		GeneDef? hovered = state.HoveredGene;
		if (hovered == null)
		{
			return snapshot;
		}
		IReadOnlyList<GeneDef> incoming = context.IncomingGenes;
		if (incoming != null)
		{
			for (int i = 0; i < incoming.Count; i++)
			{
				if (incoming[i] == hovered)
				{
					return snapshot;
				}
			}
		}
		List<GeneDef> quickGenes = new((incoming?.Count ?? 0) + 1);
		if (incoming != null)
		{
			for (int i = 0; i < incoming.Count; i++)
			{
				if (incoming[i] != null)
				{
					quickGenes.Add(incoming[i]);
				}
			}
		}
		quickGenes.Add(hovered);
		try
		{
			return state.QuickCache.GetSnapshot(pawn, quickGenes, context.EmptySelectionClearsXenogenes);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 快捷预览快照获取失败：\n" + ex, 0x4A1B2C72);
			return snapshot;
		}
	}

	/// <summary>度量外形分组正文高度；度量阶段只计算纯数据模型，不创建影子 Pawn、不请求纹理。</summary>
	private static float MeasureAppearanceBody(Pawn pawn, GenePreviewSnapshot snapshot, GenePreviewContext context, GenePreviewState state, float bodyWidth)
	{
		PreviewAppearanceState appearance = state.Appearance;
		PreviewAppearanceModel? model = appearance.EnsureModel(pawn, snapshot, context);
		if (model == null)
		{
			return 20f;
		}
		bool debug = appearance.IsDebugOwnedHere();
		bool quickPreview = appearance.QuickPreview && !debug && IsQuickPreviewHost(context);
		return ComputeAppearanceBodyLayout(model, debug, quickPreview, bodyWidth).Height;
	}

	private static AppearanceBodyLayout ComputeAppearanceBodyLayout(PreviewAppearanceModel model, bool debug, bool quickPreview, float width)
	{
		AppearanceBodyLayout layout = new();
		float y = 0f;
		layout.ControlRect = new Rect(0f, y, width, AppearanceControlHeight);
		y += AppearanceControlHeight + AppearanceControlGap;

		// 快捷预览时无论有无外形变化都固定使用左右双卡布局，避免悬停切换基因时单卡 / 双卡来回跳变。
		bool twoColumn = model.HasChanges || debug || quickPreview;
		if (!twoColumn)
		{
			layout.SingleCard = true;
			layout.HasCards = true;
			float cardWidth = Mathf.Min(width, AppearanceCardMaxWidth);
			float x = (width - cardWidth) * 0.5f;
			layout.PortraitBefore = new Rect(x, y, cardWidth, AppearanceSinglePortraitHeight);
			layout.LabelBefore = new Rect(x, y + AppearanceSinglePortraitHeight + 2f, cardWidth, AppearanceLabelHeight);
			y += AppearanceSinglePortraitHeight + 2f + AppearanceLabelHeight + 4f;
			layout.NoChangeRect = new Rect(0f, y, width, AppearanceNoChangeHeight);
			y += AppearanceNoChangeHeight + 2f;
			layout.SummaryTop = y;
			layout.SummaryHeight = 0f;
		}
		else
		{
			layout.HasCards = true;
			if (width >= AppearanceTwoColumnMinWidth)
			{
				float colWidth = Mathf.Min((width - AppearanceCardGap) * 0.5f, AppearanceCardMaxWidth);
				float totalWidth = colWidth * 2f + AppearanceCardGap;
				float left = (width - totalWidth) * 0.5f;
				layout.PortraitBefore = new Rect(left, y, colWidth, AppearancePortraitHeight);
				layout.LabelBefore = new Rect(left, y + AppearancePortraitHeight + 2f, colWidth, AppearanceLabelHeight);
				float right = left + colWidth + AppearanceCardGap;
				layout.PortraitAfter = new Rect(right, y, colWidth, AppearancePortraitHeight);
				layout.LabelAfter = new Rect(right, y + AppearancePortraitHeight + 2f, colWidth, AppearanceLabelHeight);
				y += AppearancePortraitHeight + 2f + AppearanceLabelHeight + AppearanceStackGap;
			}
			else
			{
				float cardWidth = Mathf.Min(width, AppearanceCardMaxWidth);
				float x = (width - cardWidth) * 0.5f;
				layout.PortraitBefore = new Rect(x, y, cardWidth, AppearancePortraitHeight);
				layout.LabelBefore = new Rect(x, y + AppearancePortraitHeight + 2f, cardWidth, AppearanceLabelHeight);
				y += AppearancePortraitHeight + 2f + AppearanceLabelHeight + AppearanceStackGap;
				layout.PortraitAfter = new Rect(x, y, cardWidth, AppearancePortraitHeight);
				layout.LabelAfter = new Rect(x, y + AppearancePortraitHeight + 2f, cardWidth, AppearanceLabelHeight);
				y += AppearancePortraitHeight + 2f + AppearanceLabelHeight + AppearanceStackGap;
			}
			layout.SummaryTop = y;
			layout.SummaryHeight = LayoutAppearancePills(model.Changes, width, null);
			if (layout.SummaryHeight > 0f)
			{
				y += layout.SummaryHeight + 4f;
			}
		}
		layout.HintsTop = y;
		layout.HintsHeight = LayoutAppearanceHintPills(model.RandomHints, width, null);
		if (layout.HintsHeight > 0f)
		{
			y += layout.HintsHeight + 2f;
		}
		layout.Height = Mathf.Max(y, 24f);
		return layout;
	}

	/// <summary>随机生效胶囊：与外形变化摘要相同的流式胶囊排布与尺寸规则。</summary>
	private static float LayoutAppearanceHintPills(List<PreviewAppearanceRandomHint> hints, float width, List<Rect>? output)
	{
		if (hints == null || hints.Count == 0)
		{
			return 0f;
		}
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		float x = 0f;
		float y = 0f;
		float available = Mathf.Max(40f, width);
		for (int i = 0; i < hints.Count; i++)
		{
			string text = BuildAppearanceRandomHintPillText(hints[i]);
			float pillWidth = Mathf.Min(Text.CalcSize(text).x + AppearancePillPadX * 2f, available);
			if (x > 0f && x + pillWidth > available)
			{
				x = 0f;
				y += AppearancePillHeight + AppearancePillGapY;
			}
			Rect pillRect = new(x, y, pillWidth, AppearancePillHeight);
			output?.Add(pillRect);
			x += pillWidth + AppearancePillGapX;
		}
		Text.Font = oldFont;
		return y + AppearancePillHeight;
	}

	private static string BuildAppearanceRandomHintPillText(PreviewAppearanceRandomHint hint)
	{
		string rep = hint.Representative?.LabelCap.ToString() ?? AppearanceLabelNone;
		return "Asq_Appearance_RandomHint".Translate(rep);
	}

	/// <summary>按流式胶囊排布测量摘要高度；output 非空时同时写入每个胶囊相对正文左上角的位置。</summary>
	private static float LayoutAppearancePills(List<PreviewAppearanceChange> changes, float width, List<AppearancePillLayout>? output)
	{
		if (changes == null || changes.Count == 0)
		{
			return 0f;
		}
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		float x = 0f;
		float y = 0f;
		float available = Mathf.Max(40f, width);
		for (int i = 0; i < changes.Count; i++)
		{
			PreviewAppearanceChange change = changes[i];
			string text = BuildAppearanceChangePillText(change);
			float pillWidth = Text.CalcSize(text).x + AppearancePillPadX * 2f;
			if (change.IsColorChange)
			{
				pillWidth += AppearanceSwatchSize + AppearanceSwatchGap;
			}
			pillWidth = Mathf.Min(pillWidth, available);
			if (x > 0f && x + pillWidth > available)
			{
				x = 0f;
				y += AppearancePillHeight + AppearancePillGapY;
			}
			Rect pillRect = new(x, y, pillWidth, AppearancePillHeight);
			output?.Add(new AppearancePillLayout(i, pillRect));
			x += pillWidth + AppearancePillGapX;
		}
		Text.Font = oldFont;
		return y + AppearancePillHeight;
	}

	// 内联展示（胶囊）：回退 defName 时按胶囊专用上限做中间省略截断；工具提示传 full = true 使用完整 defName。
	private static string DefLabel(Def? def, bool full = false)
	{
		return full
			? PreviewDefLabel.Full(def, AppearanceLabelNone)
			: PreviewDefLabel.Inline(def, AppearanceLabelNone, PreviewDefLabel.MaxPillDefNameLength);
	}

	private static string HairLabel(HairDef? hair, bool full = false)
	{
		return DefLabel(hair, full);
	}

	private static string BeardLabel(BeardDef? beard, bool full = false)
	{
		return DefLabel(beard, full);
	}

	private static string FurLabel(FurDef? fur, bool full = false)
	{
		return DefLabel(fur, full);
	}

	private static string BuildAppearanceChangePillText(PreviewAppearanceChange change, bool full = false)
	{
		switch (change.Kind)
		{
			case PreviewAppearanceChangeKind.BodyType:
				return "Asq_Appearance_Change_BodyType".Translate(DefLabel(change.BodyBefore, full), DefLabel(change.BodyAfter, full));
			case PreviewAppearanceChangeKind.HeadType:
				return "Asq_Appearance_Change_HeadType".Translate(DefLabel(change.HeadBefore, full), DefLabel(change.HeadAfter, full));
			case PreviewAppearanceChangeKind.HairDef:
				return "Asq_Appearance_Change_HairDef".Translate(HairLabel(change.HairBefore, full), HairLabel(change.HairAfter, full));
			case PreviewAppearanceChangeKind.HairColor:
				return "Asq_Appearance_Change_HairColor".Translate(
					DefLabel(change.ColorBeforeGene, full),
					DefLabel(change.ColorAfterGene, full));
			case PreviewAppearanceChangeKind.SkinColor:
				return "Asq_Appearance_Change_SkinColor".Translate(
					DefLabel(change.ColorBeforeGene, full),
					DefLabel(change.ColorAfterGene, full));
			case PreviewAppearanceChangeKind.Beard:
				return "Asq_Appearance_Change_Beard".Translate(BeardLabel(change.BeardBefore, full), BeardLabel(change.BeardAfter, full));
			case PreviewAppearanceChangeKind.Fur:
				return "Asq_Appearance_Change_Fur".Translate(FurLabel(change.FurBefore, full), FurLabel(change.FurAfter, full));
			case PreviewAppearanceChangeKind.TattoosVisible:
				return "Asq_Appearance_Change_TattoosVisible".Translate(
					VisibilityLabel(change.VisibleBefore), VisibilityLabel(change.VisibleAfter));
			case PreviewAppearanceChangeKind.RenderGeneAdded:
				return "Asq_Appearance_Change_RenderAdded".Translate(change.Gene?.LabelCap.ToString() ?? AppearanceLabelNone);
			case PreviewAppearanceChangeKind.RenderGeneRemoved:
				return "Asq_Appearance_Change_RenderRemoved".Translate(change.Gene?.LabelCap.ToString() ?? AppearanceLabelNone);
			default:
				return string.Empty;
		}
	}

	private static string VisibilityLabel(bool visible)
	{
		return visible ? "Asq_Appearance_Visible".Translate() : "Asq_Appearance_Hidden".Translate();
	}

	private static string BuildAppearanceChangeTooltip(PreviewAppearanceChange change)
	{
		// 工具提示首行使用完整 defName；胶囊内联文本由 BuildAppearanceChangePillText 截断。
		string tip = BuildAppearanceChangePillText(change, full: true);
		tip += "\n\n" + PreviewAppearanceResolver.DescribeChangeSources(change);
		if (change.IsColorChange)
		{
			tip += "\n" + "Asq_Appearance_Tooltip_ColorNote".Translate();
		}
		if (change.InRandomConflictGroup && change.RandomCandidates != null && change.RandomCandidates.Count > 0)
		{
			tip += "\n" + "Asq_Appearance_RandomHintCandidates".Translate(
				change.RandomRepresentative?.LabelCap.ToString() ?? AppearanceLabelNone,
				JoinGeneLabels(change.RandomCandidates));
		}
		tip += "\n" + "Asq_Appearance_Tooltip_StandardOnly".Translate();
		return tip;
	}

	private static string JoinGeneLabels(List<GeneDef> defs)
	{
		if (defs == null || defs.Count == 0)
		{
			return AppearanceLabelNone;
		}
		string result = string.Empty;
		string separator = "Asq_Appearance_ListSeparator".Translate();
		for (int i = 0; i < defs.Count; i++)
		{
			if (defs[i] == null)
			{
				continue;
			}
			if (result.Length > 0)
			{
				result += separator;
			}
			result += defs[i].LabelCap.ToString();
		}
		return result;
	}

	// 标题栏右侧：快捷预览开关（原先的调试开关移到正文控件行，便于开发者模式下同时操作）。
	private static float DrawAppearanceHeaderActions(Rect header, Pawn pawn, GenePreviewSnapshot snapshot, GenePreviewContext context, GenePreviewState state)
	{
		if (!IsQuickPreviewHost(context))
		{
			return 0f;
		}
		PreviewAppearanceState appearance = state.Appearance;
		bool debug = appearance.IsDebugOwnedHere();
		string label = "Asq_Appearance_QuickPreview".Translate();

		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		float width = Mathf.Min(Text.CalcSize(label).x + 34f, header.width * 0.45f);
		Text.Font = oldFont;

		Rect rect = new(header.xMax - GroupPadX - width, header.yMin + 1f, width, GroupHeaderHeight - 2f);
		bool newValue = !debug && appearance.QuickPreview;
		Widgets.CheckboxLabeled(rect, label, ref newValue, debug);
		if (!debug && newValue != appearance.QuickPreview)
		{
			appearance.QuickPreview = newValue;
		}
		if (Mouse.IsOver(rect))
		{
			TooltipHandler.TipRegion(rect, (debug ? "Asq_Appearance_QuickPreviewDebugLocked" : "Asq_Appearance_QuickPreviewTip").Translate());
		}
		return width;
	}

	private static void RequestEnterAppearanceDebug(Pawn pawn, GenePreviewSnapshot snapshot, GenePreviewContext context, GenePreviewState state)
	{
		if (PreviewAppearanceDebugSession.Active != null)
		{
			return;
		}
		if (!AsqGeneAssemblerPreviewSettings.appearancePreviewDebugAcknowledged)
		{
			Pawn capturedPawn = pawn;
			GenePreviewSnapshot capturedSnapshot = snapshot;
			GenePreviewContext capturedContext = context;
			GenePreviewState capturedState = state;
			Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
				"Asq_Appearance_Debug_ConfirmText".Translate(),
				() => ConfirmEnterAppearanceDebug(capturedPawn, capturedSnapshot, capturedContext, capturedState),
				destructive: true,
				title: "Asq_Appearance_Debug_ConfirmTitle".Translate()));
			return;
		}
		ConfirmEnterAppearanceDebug(pawn, snapshot, context, state);
	}

	private static void ConfirmEnterAppearanceDebug(Pawn pawn, GenePreviewSnapshot snapshot, GenePreviewContext context, GenePreviewState state)
	{
		if (PreviewAppearanceDebugSession.Active != null)
		{
			return;
		}
		if (pawn == null || pawn.Destroyed || pawn.Dead || pawn.genes == null || !GeneAssemblerUtil.IsValidOnCurrentMap(pawn))
		{
			return;
		}
		if (!GenePreviewContextMatchesPawn(context, pawn))
		{
			return;
		}
		if (state.Appearance.HostClosed)
		{
			return;
		}
		if (state.Appearance.TryEnterDebugNow(pawn, snapshot, context))
		{
			AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.appearancePreviewDebugAcknowledged, true);
			AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.appearancePreviewDebugDirectEdit, true);
			AsqGeneAssemblerPreviewSettings.Flush();
		}
	}

	private static bool GenePreviewContextMatchesPawn(GenePreviewContext context, Pawn pawn)
	{
		return context != null && context.Pawn == pawn;
	}

	/// <summary>绘制外形分组正文：朝向控件、肖像卡片、摘要胶囊与随机冲突提示。</summary>
	private static void DrawAppearanceBody(Rect body, Pawn pawn, GenePreviewSnapshot snapshot, GenePreviewContext context, GenePreviewState state)
	{
		PreviewAppearanceState appearance = state.Appearance;
		PreviewAppearanceModel? model = appearance.EnsureModel(pawn, snapshot, context);
		if (model == null)
		{
			DrawAppearanceCenteredText(new Rect(body.x, body.y, body.width, 20f), "Asq_Appearance_CreateFailed".Translate(), GameFont.Tiny, Color.gray);
			return;
		}
		bool debug = appearance.IsDebugOwnedHere();
		AppearanceBodyLayout layout = ComputeAppearanceBodyLayout(model, debug, appearance.QuickPreview && !debug && IsQuickPreviewHost(context), body.width);

		float rowY = body.y + layout.ControlRect.y;
		float rowHeight = layout.ControlRect.height;
		float arrowWidth = 30f;
		Rect ccwRect = new(body.x + layout.ControlRect.x, rowY, arrowWidth, rowHeight);
		Rect cwRect = new(ccwRect.xMax + AppearanceControlGap, rowY, arrowWidth, rowHeight);
		int selectedRot = appearance.Rotation.AsInt;
		bool rotated = false;
		if (Widgets.ButtonText(ccwRect, "↶"))
		{
			selectedRot = (selectedRot + 3) % 4;
			rotated = true;
		}
		if (Widgets.ButtonText(cwRect, "↷"))
		{
			selectedRot = (selectedRot + 1) % 4;
			rotated = true;
		}
		if (rotated)
		{
			appearance.Rotation = new Rot4(selectedRot);
		}

		string refreshLabel = "Asq_Appearance_Refresh".Translate();
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		float refreshWidth = Mathf.Min(Text.CalcSize(refreshLabel).x + 20f, Mathf.Max(50f, body.width * 0.4f));
		Text.Font = oldFont;
		Rect refreshRect = new(body.x + body.width - refreshWidth, rowY, refreshWidth, rowHeight);
		if (Widgets.ButtonText(refreshRect, refreshLabel))
		{
			appearance.RefreshShadows(pawn);
			model = appearance.EnsureModel(pawn, snapshot, context);
			if (model == null)
			{
				DrawAppearanceCenteredText(new Rect(body.x, body.y, body.width, 20f), "Asq_Appearance_CreateFailed".Translate(), GameFont.Tiny, Color.gray);
				return;
			}
			debug = appearance.IsDebugOwnedHere();
			layout = ComputeAppearanceBodyLayout(model, debug, appearance.QuickPreview && !debug && IsQuickPreviewHost(context), body.width);
		}
		if (Mouse.IsOver(refreshRect))
		{
			TooltipHandler.TipRegion(refreshRect, "Asq_Appearance_RefreshTooltip".Translate());
		}
		if (Mouse.IsOver(ccwRect))
		{
			TooltipHandler.TipRegion(ccwRect, "Asq_Appearance_RotateCCWTooltip".Translate(AppearanceDirectionLabel(selectedRot)));
		}
		if (Mouse.IsOver(cwRect))
		{
			TooltipHandler.TipRegion(cwRect, "Asq_Appearance_RotateCWTooltip".Translate(AppearanceDirectionLabel(selectedRot)));
		}

		float hintLeft = cwRect.xMax + AppearanceControlGap;
		// 正文控件行：调试开关（仅开发者模式且宿主支持时显示；快捷预览开关已移到分组标题栏右侧）。
		if (Prefs.DevMode && PreviewAppearanceState.IsDebugSupportedHost(context))
		{
			string debugLabel = "Asq_Appearance_Debug_Toggle".Translate();
			bool canToggle = appearance.CanToggleDebug(pawn, context, out bool otherSession);
			Text.Font = GameFont.Small;
			float debugPreferred = Text.CalcSize(debugLabel).x + 34f;
			Text.Font = oldFont;
			float debugLeft = cwRect.xMax + AppearanceControlGap + 4f;
			float debugMaxWidth = refreshRect.xMin - AppearanceControlGap - debugLeft;
			float debugWidth = Mathf.Min(debugPreferred, debugMaxWidth);
			if (debugWidth >= 48f)
			{
				Rect debugRect = new(debugLeft, rowY, debugWidth, rowHeight);
				bool newValue = debug;
				Widgets.CheckboxLabeled(debugRect, debugLabel, ref newValue, !canToggle, placeCheckboxNearText: true);
				if (Mouse.IsOver(debugRect))
				{
					string tip;
					if (otherSession)
					{
						tip = "Asq_Appearance_Debug_DisabledByOtherTooltip".Translate();
					}
					else if (!canToggle && (pawn == null || pawn.genes == null || !ModsConfig.BiotechActive))
					{
						tip = "Asq_Appearance_Debug_UnavailablePawn".Translate();
					}
					else
					{
						tip = "Asq_Appearance_Debug_ToggleTooltip".Translate();
					}
					TooltipHandler.TipRegion(debugRect, tip);
				}
				if (canToggle && newValue != debug && pawn != null)
				{
					if (newValue)
					{
						RequestEnterAppearanceDebug(pawn, snapshot, context, state);
					}
					else
					{
						appearance.ExitDebug(persistDisable: true);
					}
					debug = appearance.IsDebugOwnedHere();
					model = appearance.EnsureModel(pawn, snapshot, context);
					if (model == null)
					{
						DrawAppearanceCenteredText(new Rect(body.x, body.y, body.width, 20f), "Asq_Appearance_CreateFailed".Translate(), GameFont.Tiny, Color.gray);
						return;
					}
					layout = ComputeAppearanceBodyLayout(model, debug, appearance.QuickPreview && !debug && IsQuickPreviewHost(context), body.width);
				}
				hintLeft = debugRect.xMax + AppearanceControlGap;
			}
		}
		float hintRight = refreshRect.xMin - AppearanceControlGap;
		if (debug && hintRight - hintLeft > 40f)
		{
			Rect debugHintRect = new(hintLeft, rowY, hintRight - hintLeft, rowHeight);
			Color oldColor = GUI.color;
			GUI.color = Color.yellow;
			Widgets.Label(debugHintRect, "Asq_Appearance_Debug_ActiveHintShort".Translate().Truncate(debugHintRect.width));
			GUI.color = oldColor;
			TooltipHandler.TipRegion(debugHintRect, "Asq_Appearance_Debug_ActiveHint".Translate());
		}

		if (layout.HasCards)
		{
			appearance.EnsurePortraitPawns(out Pawn? beforePawn, out Pawn? afterPawn, out bool debugMode);
			string dirTip = "Asq_Appearance_PortraitTooltip".Translate(AppearanceDirectionLabel(selectedRot));
			if (layout.SingleCard)
			{
				Rect portraitRect = OffsetRect(layout.PortraitBefore, body);
				DrawAppearancePortraitCard(portraitRect, beforePawn, appearance, dirTip, afterSide: false);
				DrawAppearanceCenteredLabel(OffsetRect(layout.LabelBefore, body), "Asq_Appearance_Label_Current".Translate());
				DrawAppearanceCenteredText(OffsetRect(layout.NoChangeRect, body), "Asq_Appearance_NoChange".Translate(), GameFont.Tiny, new Color(0.82f, 0.82f, 0.82f));
			}
			else
			{
				string beforeLabel = debugMode ? "Asq_Appearance_Label_BaselineDebug".Translate() : "Asq_Appearance_Label_Current".Translate();
				string afterLabel = debugMode ? "Asq_Appearance_Label_RealDebug".Translate() : "Asq_Appearance_Label_After".Translate();
				DrawAppearancePortraitCard(OffsetRect(layout.PortraitBefore, body), beforePawn, appearance, dirTip, afterSide: false);
				DrawAppearanceCenteredLabel(OffsetRect(layout.LabelBefore, body), beforeLabel);
				DrawAppearancePortraitCard(OffsetRect(layout.PortraitAfter, body), afterPawn, appearance, dirTip, afterSide: true);
				DrawAppearanceCenteredLabel(OffsetRect(layout.LabelAfter, body), afterLabel);

				if (layout.SummaryHeight > 0f)
				{
					List<AppearancePillLayout> pills = new(model.Changes.Count);
					LayoutAppearancePills(model.Changes, body.width, pills);
					for (int i = 0; i < pills.Count && pills[i].ChangeIndex < model.Changes.Count; i++)
					{
						DrawAppearancePill(OffsetRect(pills[i].Rect, body, layout.SummaryTop), model.Changes[pills[i].ChangeIndex]);
					}
				}
			}
		}

		if (model.RandomHints.Count > 0)
		{
			List<Rect> hintRects = new(model.RandomHints.Count);
			LayoutAppearanceHintPills(model.RandomHints, body.width, hintRects);
			for (int i = 0; i < model.RandomHints.Count && i < hintRects.Count; i++)
			{
				PreviewAppearanceRandomHint hint = model.RandomHints[i];
				Rect pillRect = OffsetRect(hintRects[i], body, layout.HintsTop);
				DrawAppearanceRandomHintPill(pillRect, hint, debug);
				// 调试模式右侧是真实角色，随机结果由游戏实际决定，因此不允许切换。
				if (!debug && Widgets.ButtonInvisible(pillRect))
				{
					appearance.CycleRandomChoice(snapshot, hint.GroupIndex);
				}
			}
		}
	}

	/// <summary>绘制一个随机生效胶囊：外观与外形变化摘要胶囊一致，左键点击循环切换到下一个候选基因。</summary>
	private static void DrawAppearanceRandomHintPill(Rect rect, PreviewAppearanceRandomHint hint, bool locked)
	{
		Widgets.DrawBoxSolid(rect, new Color(1f, 1f, 1f, 0.07f));
		if (!locked && Mouse.IsOver(rect))
		{
			Widgets.DrawLightHighlight(rect);
		}
		Widgets.DrawBox(rect, 1);
		Rect textRect = new(rect.x + AppearancePillPadX, rect.y, rect.xMax - rect.x - AppearancePillPadX - 4f, rect.height);
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(textRect, BuildAppearanceRandomHintPillText(hint).Truncate(textRect.width));
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
		string tip = "Asq_Appearance_RandomHintCandidates".Translate(
			hint.Representative?.LabelCap.ToString() ?? AppearanceLabelNone,
			JoinGeneLabels(hint.Candidates));
		tip += "\n" + (locked ? "Asq_Appearance_RandomHintLocked".Translate() : "Asq_Appearance_RandomHintClickTip".Translate());
		TooltipHandler.TipRegion(rect, tip);
	}

	private static Rect OffsetRect(Rect rect, Rect body)
	{
		return new Rect(body.x + rect.x, body.y + rect.y, rect.width, rect.height);
	}

	private static Rect OffsetRect(Rect rect, Rect body, float extraY)
	{
		return new Rect(body.x + rect.x, body.y + extraY + rect.y, rect.width, rect.height);
	}

	private static void DrawAppearancePortraitCard(Rect rect, Pawn? pawn, PreviewAppearanceState appearance, string tooltip, bool afterSide)
	{
		Widgets.DrawMenuSection(rect);
		Rect inner = rect.ContractedBy(4f);
		if (pawn == null)
		{
			DrawAppearanceCenteredText(inner, "Asq_Appearance_CreateFailed".Translate(), GameFont.Tiny, Color.gray);
			return;
		}
		if (Event.current.type == EventType.Repaint)
		{
			// 按 8px 向下取整，拖拽改变窗口宽度时避免长时间命中不同尺寸的缓存槽位。
			float w = Mathf.Max(64f, Mathf.Floor(inner.width / 8f) * 8f);
			float h = Mathf.Max(64f, Mathf.Floor(inner.height / 8f) * 8f);
			Vector2 texSize = new(w, h);
			RenderTexture? texture = appearance.GetPortraitForDraw(pawn, texSize, afterSide);
			if (texture != null)
			{
				Color oldColor = GUI.color;
				GUI.color = Color.white;
				GUI.DrawTexture(inner, texture, ScaleMode.ScaleToFit, true);
				GUI.color = oldColor;
			}
			else
			{
				DrawAppearanceCenteredText(inner, "Asq_Appearance_RenderFailed".Translate(), GameFont.Tiny, new Color(0.9f, 0.55f, 0.55f));
			}
		}
		TooltipHandler.TipRegion(rect, tooltip + "\n" + "Asq_Appearance_Tooltip_StandardOnly".Translate());
	}

	private static void DrawAppearancePill(Rect rect, PreviewAppearanceChange change)
	{
		Widgets.DrawBoxSolid(rect, new Color(1f, 1f, 1f, 0.07f));
		Widgets.DrawBox(rect, 1);
		float x = rect.x + AppearancePillPadX;
		if (change.IsColorChange)
		{
			Rect swatch = new(x, rect.y + (rect.height - AppearanceSwatchSize) * 0.5f, AppearanceSwatchSize, AppearanceSwatchSize);
			Widgets.DrawBoxSolid(swatch, change.ColorAfter);
			Widgets.DrawBox(swatch, 1);
			x += AppearanceSwatchSize + AppearanceSwatchGap;
		}
		Rect textRect = new(x, rect.y, rect.xMax - x - 4f, rect.height);
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(textRect, BuildAppearanceChangePillText(change).Truncate(textRect.width));
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
		TooltipHandler.TipRegion(rect, BuildAppearanceChangeTooltip(change));
	}

	private static void DrawAppearanceCenteredLabel(Rect rect, string text)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.MiddleCenter;
		Widgets.Label(rect, text.Truncate(rect.width));
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
	}

	private static void DrawAppearanceCenteredText(Rect rect, string text, GameFont font, Color color)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		Text.Font = font;
		Text.Anchor = TextAnchor.MiddleCenter;
		GUI.color = color;
		Widgets.Label(rect, text.Truncate(rect.width));
		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
	}
}