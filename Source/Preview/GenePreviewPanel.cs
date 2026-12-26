using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 共用目标殖民者预览面板（单页滚动，技能 / 特性 / 属性 / 基因 / 装配或植入信息均可折叠分组）。
/// 装配器窗口与异种胚芽植入预览共用同一套绘制逻辑，通过 <see cref="GenePreviewContext"/> 区分模式。
/// </summary>
internal static partial class GenePreviewPanel
{
	private const float GroupHeaderHeight = 26f;

	private const float GroupPadX = 6f;

	private const float GroupPadBottom = 6f;

	private const float GroupTopPad = 2f;

	private const float GroupGap = 6f;

	private const int SkillTipIdBase = 781300;

	private const int StatTipIdBase = 783300;

	private const int StatTotalTipIdBase = 784300;

	private const int CapacityTipIdBase = 785300;

	private const int ConditionalChangeTipIdBase = 793300;

	private const int DamageFactorChangeTipIdBase = 794300;

	private const int AbilityChangeTipIdBase = 795300;
	private const int ThoughtChangeTipIdBase = 796300;

	private const float StatSubTitleHeight = 20f;

	private const float StatEmptyHeight = 18f;

	private const float StatRowHeight = 22f;

	private const float StatLabelGap = 6f;

	private const int TraitTipIdBase = 782300;

	private const float MiniPackGeneGap = GeneAssemblerDrawUtil.MiniPackGeneGap;

	private const float MiniSummaryHeight = 14f;

	private const int SkillColumns = 2;

	private static readonly List<Gene> NoTargetGenes = new();

	private static readonly List<GeneDef> NoGeneDefs = new();

	private const float SkillRowHeight = 22f;

	private const float SkillRowGap = 2f;

	private const float SkillColumnGap = 6f;

	private const float SkillRowPadX = 3f;

	private const float SkillLabelIconGap = 2f;

	private const float SkillIconSize = 18f;

	private const float SkillIconBarGap = 4f;

	private const float SkillLabelMinWidth = 40f;

	private const float SkillLabelMaxWidth = 64f;

	private const float SkillBarMinWidth = 40f;

	private const float SkillBarHeight = 16f;

	private const float SkillBarTextInset = 4f;

	private static readonly Color GenesTitle = new(250f / 250f, 250f / 250f, 180f / 250f, 1f);

	private static readonly Color SkillValueUp = new(0.45f, 0.88f, 0.58f);

	private static readonly Color SkillValueDown = new(0.95f, 0.52f, 0.48f);

	private static readonly Color SkillLabelDisabledColor = new(1f, 1f, 1f, 0.55f);

	private static readonly Color SkillValueDisabledColor = new(1f, 1f, 1f, 0.5f);

	private static readonly Color SkillBarTrackColor = new(0f, 0f, 0f, 0.32f);

	private static readonly Color SkillBarOutlineColor = new(1f, 1f, 1f, 0.12f);

	private static readonly Color SkillBarFillColor = new(1f, 1f, 1f, 0.26f);

	private static readonly Color SkillBarGainColor = new(0.45f, 0.88f, 0.58f, 0.34f);

	private static readonly Color SkillBarLossColor = new(0.95f, 0.52f, 0.48f, 0.34f);

	private static readonly Color SkillBarPreviewMarkerColor = new(1f, 1f, 1f, 0.55f);

	private static readonly Color PassionUpBg = new(0.45f, 0.88f, 0.58f, 0.30f);

	private static readonly Color PassionUpBorder = new(0.45f, 0.88f, 0.58f, 0.88f);

	private static readonly Color PassionDownBg = new(0.95f, 0.52f, 0.48f, 0.30f);

	private static readonly Color PassionDownBorder = new(0.95f, 0.52f, 0.48f, 0.88f);

	private static readonly Color PassionOtherBg = new(0.96f, 0.82f, 0.35f, 0.30f);

	private static readonly Color PassionOtherBorder = new(0.96f, 0.82f, 0.35f, 0.88f);

	private static readonly Color PassionLostMarkColor = new(1f, 0.86f, 0.82f, 0.95f);

	private static readonly Dictionary<Passion, Texture2D?> PassionIconCache = new();

	private static bool vseIconLookupInitialized;

	private static MethodInfo? vsePassionToDef;

	private static PropertyInfo? vsePassionIcon;

	/// <summary>取原版 / VSE 扩展兴趣图标；原版没有统一的兴趣图标获取方法，只有 SkillUI 的两个公开静态字段。</summary>
	private static Texture2D? GetPassionIcon(Passion passion)
	{
		if (passion == Passion.None)
		{
			return null;
		}
		if (passion == Passion.Major)
		{
			return SkillUI.PassionMajorIcon;
		}
		if (passion == Passion.Minor)
		{
			return SkillUI.PassionMinorIcon;
		}
		if (PassionIconCache.TryGetValue(passion, out Texture2D? cached))
		{
			return cached;
		}
		Texture2D? icon = ResolveVsePassionIcon(passion);
		PassionIconCache[passion] = icon;
		return icon;
	}

	private static Texture2D? ResolveVsePassionIcon(Passion passion)
	{
		if (!vseIconLookupInitialized)
		{
			vseIconLookupInitialized = true;
			try
			{
				Type? managerType = GenTypes.GetTypeInAnyAssembly("VSE.Passions.PassionManager");
				if (managerType != null)
				{
					vsePassionToDef = managerType.GetMethod("PassionToDef", BindingFlags.Public | BindingFlags.Static);
					Type? defType = vsePassionToDef?.ReturnType;
					vsePassionIcon = defType?.GetProperty("Icon", BindingFlags.Public | BindingFlags.Instance);
				}
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 初始化 VSE 兴趣图标查询失败: " + ex.Message, 783901);
			}
		}
		if (vsePassionToDef == null || vsePassionIcon == null)
		{
			return null;
		}
		try
		{
			object? def = vsePassionToDef.Invoke(null, new object[] { passion });
			return def != null ? vsePassionIcon.GetValue(def) as Texture2D : null;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 VSE 兴趣图标失败: " + ex.Message, 783902);
			return null;
		}
	}

	private static readonly Color TraitAddedBg = new(0.12f, 0.32f, 0.16f);

	private static readonly Color TraitAddedBorder = TraitAddedBg * 1.8f;

	private static readonly Color TraitRemovedBg = new(0.38f, 0.1f, 0.1f);

	private static readonly Color TraitRemovedBorder = TraitRemovedBg * 1.8f;

	private static readonly Color StatValueOldColor = new(0.70f, 0.74f, 0.82f);

	private static readonly Color StatValueChangeColor = new(0.72f, 0.86f, 1f);

	private static readonly Color StatValueUpColor = new(1f, 0.60f, 0.58f);

	private static readonly Color StatValueDownColor = new(0.60f, 0.80f, 1f);

	/// <summary>
	/// 共用预览面板唯一入口。
	/// <paramref name="drawFrame"/> 为 false 时不画外框、不额外内缩（原版基因页签由原版窗口提供外框与 10px 内边距，
	/// 由宿主传入与原版内容完全重合的矩形）；其余窗口保持原有外框 + 4px 内缩。
	/// </summary>
	public static void Draw(Rect rect, GenePreviewContext context, GenePreviewState state, bool drawFrame = true, float inset = 4f)
	{
		try
		{
			DrawCore(rect, context, state, drawFrame, inset);
		}
		finally
		{
			// 分组拖拽结束或折叠点击后立即把新的分组偏好落盘一次。
			state.FlushPendingPreviewPrefs();
		}
	}

	private static void DrawCore(Rect rect, GenePreviewContext context, GenePreviewState state, bool drawFrame, float inset)
	{
		if (drawFrame)
		{
			Widgets.DrawMenuSection(rect);
		}
		Rect inner = inset > 0f ? rect.ContractedBy(inset) : rect;

		// 顶部工具栏：模式切换（对比 / 汇总）+ 范围过滤；固定高度并计入下方内容布局。
		float y = inner.yMin;
		if (context.ShowPreviewToolbar)
		{
			DrawToolbar(inner, ref y, context, state);
		}

		if (context.SummaryOnly || state.Mode == PreviewViewMode.Summary)
		{
			// 汇总模式不依赖人物做模拟，但装配器仍需可切换“预览人物本身”的目标 Pawn：
			// 复用与对比模式完全相同的 DrawPawnHeader（含 PreviewPawnSelection 下拉选择按钮、tooltip 与人物系谱/异种信息行），
			// 并真实推进 y，正文紧接在人物标题行下方，点击区域不重叠；ITab 等其他宿主不在此处额外绘制人物行。
			if (!context.SummaryOnly && context.AllowPawnChange && context.ShowPawnHeader)
			{
				DrawPawnHeader(inner, ref y, context, state);
				y += 2f;
			}
			// 汇总模式不依赖 Pawn：不绘制人物标题行；按来源上下文选择对应的基因集合与范围过滤。
			IReadOnlyList<GeneSourceEntry> summarySources = ResolveSummarySources(context, state, out GenePreviewScope summaryScope);
			GeneSummarySnapshot snap;
			try
			{
				ThingDef? race = context.SummaryOnly ? null : context.Pawn?.def;
				Pawn? summaryPawn = context.SummaryOnly ? null : context.Pawn;
				snap = state.SummaryCache.Get(summarySources, summaryScope, race, summaryPawn);
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 汇总快照获取失败：\n" + ex, 0x4A1B2C71);
				snap = GeneSummarySnapshot.CreateFailed(summaryScope, summarySources);
			}
			Rect summaryRect = new(inner.xMin, y, inner.width, Mathf.Max(20f, inner.yMax - y));
			DrawSummaryContent(snap, context, summaryRect, state);
			return;
		}

		// 对比模式的次级控件区（ITab_Genes 对比对象选择栏的说明行）位于工具栏行之下、正文之上；
		// 对比对象按钮本身由 DrawToolbar 末尾的 DrawToolbarTrailing 回调画在模式页签同一行右侧。
		// DrawToolbar 已在页签行后追加 ToolbarContentGap 间距，这里再按回调推进说明行高度与下方间距；
		// 说明行之后紧接人物信息行（基因页签不画只读的人物标题行）。
		if (context.DrawSubHeader != null)
		{
			context.DrawSubHeader(inner, ref y);
		}

		if (!context.CompareMissingTitle.NullOrEmpty())
		{
			// 基因页签对比模式尚未选择对比对象时仍显示目标 Pawn 的异种简介（上下文可携带仅用于展示的目标 Pawn）。
			if (context.IsGenesTab)
			{
				y += DrawPawnDescriptionBox(inner, context.Pawn ?? context.DescriptionPawn);
			}
			Rect promptRect = new(inner.xMin, y, inner.width, Mathf.Max(20f, inner.yMax - y));
			GeneAssemblerDrawUtil.DrawCenteredMessage(promptRect, context.CompareMissingTitle!,
				context.CompareMissingDesc ?? string.Empty);
			return;
		}

		Pawn? pawn = context.Pawn;
		GenePreviewSnapshot? snapshot = null;
		if (pawn != null)
		{
			snapshot = context.SnapshotProvider != null
				? context.SnapshotProvider(pawn)
				: state.Cache.GetSnapshot(pawn, context.IncomingGenes, context.EmptySelectionClearsXenogenes);
		}

		if (context.ShowPawnHeader)
		{
			DrawPawnHeader(inner, ref y, context, state);
			y += 2f;
		}
		// Xenotype Descriptions 兼容：基因页签改为本面板接管后原版基因信息条不再显示异种简介，
		// 对比模式在人物信息行之后补回异种简介框（只读、固定不随下方分组滚动）。
		if (context.IsGenesTab)
		{
			y += DrawPawnDescriptionBox(inner, context.Pawn);
		}
		Rect compareRect = new(inner.xMin, y, inner.width, Mathf.Max(20f, inner.yMax - y));
		DrawPreviewContent(pawn, snapshot, context, compareRect, state);
	}

	/// <summary>基因分组正文高度（不含外层折叠分组标题与边框）。</summary>
	private static float MeasureGenesBody(Pawn? pawn, GenePreviewSnapshot? snapshot, GenePreviewContext context, float bodyWidth)
	{
		if (context.IsGeneFarmDelta)
		{
			return MeasureGeneFarmDeltaBody(pawn, snapshot, context, bodyWidth);
		}
		SelectionSummary selection = context.Selection;
		bool implant = context.IsImplant;
		CollectTargetGenes(pawn, snapshot, out List<Gene> endogenes, out List<Gene> xenogenes);
		bool empty = implant ? selection.AllGenes.Count == 0 : selection.Packs.Count == 0;
		int rejectedByRace = snapshot?.Resolution.RejectedGenes.Count ?? 0;
		bool hasIssues = !empty
			&& (rejectedByRace > 0 || selection.SuppressedGenes.Count > 0 || selection.RandomConflictSet.Count > 0 || selection.DuplicateCopies > 0 || selection.RedundantPackList.Count > 0);
		float height = MiniSummaryHeight + 1f + (hasIssues ? MiniSummaryHeight + 1f : 0f) + 2f;
		height += 20f + (endogenes.Count == 0 ? 18f : MeasureMiniFlow(null, endogenes, bodyWidth)) + 6f;
		if (implant)
		{
			if (selection.AllGenes.Count == 0)
			{
				height += 18f + 2f;
			}
			else
			{
				height += MeasureMiniFlowCount(selection.AllGenes.Count, bodyWidth);
				if (xenogenes.Count > 0)
				{
					height += 20f + MeasureMiniFlowCount(xenogenes.Count, bodyWidth);
				}
				height += 2f;
			}
		}
		else
		{
			int xenogermCount = selection.Packs.Count + xenogenes.Count;
			height += 20f + (xenogermCount == 0 ? 18f : MeasureMiniFlow(selection.Packs, xenogenes, bodyWidth)) + 2f;
		}
		return height;
	}

	private static void CollectTargetGenes(Pawn? pawn, GenePreviewSnapshot? snapshot, out List<Gene> endogenes, out List<Gene> xenogenes)
	{
		if (snapshot == null)
		{
			endogenes = NoTargetGenes;
			xenogenes = NoTargetGenes;
			return;
		}
		if (snapshot.SortedEndogenes == null)
		{
			List<Gene> endo = new(snapshot.Sim.Genes.Endogenes);
			PreviewGeneRules.SortGenes(endo, pawn);
			snapshot.SortedEndogenes = endo;
		}
		if (snapshot.SortedXenogenes == null)
		{
			List<Gene> xeno = new();
			if (pawn?.genes?.Xenogenes != null)
			{
				xeno.AddRange(pawn.genes.Xenogenes);
				PreviewGeneRules.SortGenes(xeno, pawn);
			}
			snapshot.SortedXenogenes = xeno;
		}
		endogenes = snapshot.SortedEndogenes;
		xenogenes = snapshot.SortedXenogenes;
	}

	/// <summary>基因农场增量预览：系谱与异种基因都取“模拟后”的基因追踪器结果，不读取目标人物当前异种基因。</summary>
	private static void CollectFarmTargetGenes(Pawn? pawn, GenePreviewSnapshot? snapshot, out List<Gene> endogenes, out List<Gene> xenogenes)
	{
		if (snapshot == null)
		{
			endogenes = NoTargetGenes;
			xenogenes = NoTargetGenes;
			return;
		}
		if (snapshot.SortedEndogenes == null)
		{
			List<Gene> endo = new(snapshot.Sim.Genes.Endogenes);
			PreviewGeneRules.SortGenes(endo, pawn);
			snapshot.SortedEndogenes = endo;
		}
		List<Gene> simXeno = new();
		List<Gene> trackerXeno = snapshot.Sim.Genes.Xenogenes;
		if (trackerXeno != null)
		{
			simXeno.AddRange(trackerXeno);
			PreviewGeneRules.SortGenes(simXeno, pawn);
		}
		endogenes = snapshot.SortedEndogenes;
		xenogenes = simXeno;
	}

	private static float MeasureGeneFarmDeltaBody(Pawn? pawn, GenePreviewSnapshot? snapshot, GenePreviewContext context, float bodyWidth)
	{
		CollectFarmTargetGenes(pawn, snapshot, out List<Gene> endogenes, out List<Gene> xenogenes);
		int rejectedByRace = snapshot?.Resolution.RejectedGenes.Count ?? 0;
		float height = MiniSummaryHeight + 1f + 2f;
		if (rejectedByRace > 0)
		{
			height += MiniSummaryHeight + 1f;
		}
		if (context.FarmRemovedGenes.Count > 0)
		{
			height += 20f + MeasureMiniFlowCount(context.FarmRemovedGenes.Count, bodyWidth) + 6f;
		}
		if (context.FarmAddedGenes.Count > 0)
		{
			height += 20f + MeasureMiniFlowCount(context.FarmAddedGenes.Count, bodyWidth) + 6f;
		}
		height += 20f + (endogenes.Count == 0 ? 18f : MeasureMiniFlowCount(endogenes.Count, bodyWidth)) + 6f;
		height += 20f + (xenogenes.Count == 0 ? 18f : MeasureMiniFlowCount(xenogenes.Count, bodyWidth)) + 2f;
		return height;
	}

	/// <summary>基因农场增量：本次移除 / 本次追加的系谱基因 / 模拟后系谱基因 / 模拟后异种基因。</summary>
	private static void DrawGeneFarmDeltaBody(Rect area, Pawn? pawn, GenePreviewSnapshot? snapshot, GenePreviewContext context, GenePreviewState state)
	{
		CollectFarmTargetGenes(pawn, snapshot, out List<Gene> endogenes, out List<Gene> xenogenes);
		float curY = area.yMin;
		GameFont oldFont = Text.Font;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Tiny;
		bool emptyDelta = context.FarmRemovedGenes.Count == 0 && context.FarmAddedGenes.Count == 0;
		string summary = "Asq_GeneFarm_DeltaSummary".Translate(context.FarmRemovedGenes.Count, context.FarmAddedGenes.Count);
		GUI.color = emptyDelta ? GeneAssemblerDrawUtil.SubtleGray : Color.white;
		Widgets.Label(new Rect(area.xMin, curY, area.width, MiniSummaryHeight), summary.Truncate(area.width));
		GUI.color = oldColor;
		curY += MiniSummaryHeight + 1f;

		int rejectedByRace = snapshot?.Resolution.RejectedGenes.Count ?? 0;
		if (rejectedByRace > 0)
		{
			GUI.color = GeneAssemblerDrawUtil.FailColor;
			Widgets.Label(new Rect(area.xMin, curY, area.width, MiniSummaryHeight),
				"Asq_Implant_Footer_RejectedByRace".Translate(rejectedByRace).Truncate(area.width));
			GUI.color = oldColor;
			curY += MiniSummaryHeight + 1f;
		}
		curY += 2f;
		Text.Font = oldFont;
		float singleWidth = GeneAssemblerDrawUtil.MiniPackWidth(1);

		if (context.FarmRemovedGenes.Count > 0)
		{
			curY = DrawGeneFarmFlowHeader(area, curY, "Asq_GeneFarm_RemovedGenes".Translate(context.FarmRemovedGenes.Count));
			float flowX = area.xMin;
			float flowY = curY;
			for (int i = 0; i < context.FarmRemovedGenes.Count; i++)
			{
				GeneDef geneDef = context.FarmRemovedGenes[i];
				if (geneDef == null)
				{
					continue;
				}
				GeneDef captured = geneDef;
				GeneType removedType = i < context.FarmRemovedOrigins.Count && context.FarmRemovedOrigins[i] == GeneOrigin.Xenogene
					? GeneType.Xenogene
					: GeneType.Endogene;
				bool missing = snapshot != null && snapshot.Sim.MissingRemovedGenes.Contains(captured);
				MiniGeneTileFlags removedFlags = missing
					? MiniGeneTileFlags.Inactive | MiniGeneTileFlags.Dimmed
					: MiniGeneTileFlags.Dimmed;
				Rect tile = GeneAssemblerDrawUtil.PlaceMiniTile(singleWidth, area.xMin, area.width, ref flowX, ref flowY);
				bool conflict = state.HoveredGene != null && state.HoveredGene != captured && PreviewGeneRules.ConflictsWith(captured, state.HoveredGene);
				DrawMiniGeneTile(tile, captured, removedType, removedFlags, conflict,
					() => GenePreviewTooltip.BuildFarmGeneTooltip(captured,
						(missing ? "Asq_GeneFarm_NotOnTargetTip" : "Asq_GeneFarm_RemovedTip").Translate()),
					onHover: () => state.HoveredGeneNext = captured);
			}
			curY = flowY + GeneAssemblerDrawUtil.MiniPackActiveHeight + 6f;
		}

		if (context.FarmAddedGenes.Count > 0)
		{
			curY = DrawGeneFarmFlowHeader(area, curY, "Asq_GeneFarm_AddedGenes".Translate(context.FarmAddedGenes.Count));
			float flowX = area.xMin;
			float flowY = curY;
			for (int i = 0; i < context.FarmAddedGenes.Count; i++)
			{
				GeneDef geneDef = context.FarmAddedGenes[i];
				if (geneDef == null)
				{
					continue;
				}
				GeneDef captured = geneDef;
				Rect tile = GeneAssemblerDrawUtil.PlaceMiniTile(singleWidth, area.xMin, area.width, ref flowX, ref flowY);
				bool conflict = state.HoveredGene != null && state.HoveredGene != captured && PreviewGeneRules.ConflictsWith(captured, state.HoveredGene);
				MiniGeneTileFlags flags = FarmAddedTileFlags(snapshot, captured);
				string noteKey;
				if (snapshot != null && snapshot.Sim.SkippedExistingEndogenes.Contains(captured))
				{
					noteKey = "Asq_GeneFarm_AlreadyOwnedTip";
				}
				else if (snapshot != null && snapshot.IsRejected(captured))
				{
					noteKey = "Asq_GeneFarm_RejectedTip";
				}
				else
				{
					noteKey = "Asq_GeneFarm_AddedTip";
				}
				DrawMiniGeneTile(tile, captured, GeneType.Endogene, flags, conflict,
					() => GenePreviewTooltip.BuildFarmGeneTooltip(captured, noteKey.Translate()),
					onHover: () => state.HoveredGeneNext = captured);
			}
			curY = flowY + GeneAssemblerDrawUtil.MiniPackActiveHeight + 6f;
		}

		curY = DrawGeneFarmFlowHeader(area, curY, "Asq_GeneFarm_PostGermline".Translate(endogenes.Count));
		if (endogenes.Count == 0)
		{
			string emptyGermline = pawn == null ? "Asq_Preview_NoPawn".Translate() : "Asq_Preview_NoGermlineGenes".Translate();
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
			Widgets.Label(new Rect(area.xMin + 2f, curY, Mathf.Max(20f, area.width - 2f), 18f), emptyGermline.Truncate(area.width - 2f));
			GUI.color = oldColor;
			curY += 18f;
		}
		else
		{
			float flowX = area.xMin;
			float flowY = curY;
			for (int i = 0; i < endogenes.Count; i++)
			{
				Rect tile = GeneAssemblerDrawUtil.PlaceMiniTile(singleWidth, area.xMin, area.width, ref flowX, ref flowY);
				DrawTargetGeneMiniTile(tile, endogenes[i], isXenogerm: false, willBeReplaced: false, state, snapshot, implant: false,
					randomConflictDefs: snapshot?.Sim.RandomConflictSet,
					wasOverriddenBefore: snapshot?.Sim.PreOverriddenEndogenes.Contains(endogenes[i].def) ?? false,
					dialog: null);
			}
			curY = flowY + GeneAssemblerDrawUtil.MiniPackActiveHeight;
		}
		curY += 6f;

		curY = DrawGeneFarmFlowHeader(area, curY, "Asq_GeneFarm_PostXenogerm".Translate(xenogenes.Count));
		if (xenogenes.Count == 0)
		{
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
			Widgets.Label(new Rect(area.xMin + 2f, curY, Mathf.Max(20f, area.width - 2f), 18f),
				"Asq_Preview_NoXenogermGenes".Translate().Truncate(area.width - 2f));
			GUI.color = oldColor;
			curY += 18f;
		}
		else
		{
			float flowX = area.xMin;
			float flowY = curY;
			for (int i = 0; i < xenogenes.Count; i++)
			{
				Rect tile = GeneAssemblerDrawUtil.PlaceMiniTile(singleWidth, area.xMin, area.width, ref flowX, ref flowY);
				DrawTargetGeneMiniTile(tile, xenogenes[i], isXenogerm: true, willBeReplaced: false, state, snapshot, implant: false,
					randomConflictDefs: snapshot?.Sim.RandomConflictSet, dialog: null);
			}
			curY = flowY + GeneAssemblerDrawUtil.MiniPackActiveHeight;
		}
		curY += 2f;
	}

	private static float DrawGeneFarmFlowHeader(Rect area, float curY, string title)
	{
		Color oldColor = GUI.color;
		GUI.color = GenesTitle;
		Widgets.Label(new Rect(area.xMin, curY, area.width, 20f), title);
		GUI.color = oldColor;
		return curY + 20f;
	}

	private static MiniGeneTileFlags FarmAddedTileFlags(GenePreviewSnapshot? snapshot, GeneDef gene)
	{
		if (snapshot == null)
		{
			return MiniGeneTileFlags.None;
		}
		if (snapshot.Sim.SkippedExistingEndogenes.Contains(gene))
		{
			return MiniGeneTileFlags.Inactive | MiniGeneTileFlags.Dimmed;
		}
		if (snapshot.IsRejected(gene))
		{
			return MiniGeneTileFlags.Rejected | MiniGeneTileFlags.Dimmed;
		}
		List<SuppressedGene> suppressed = snapshot.Resolution.SuppressedGenes;
		for (int i = 0; i < suppressed.Count; i++)
		{
			if (ReferenceEquals(suppressed[i].Gene, gene))
			{
				return MiniGeneTileFlags.Suppressed | MiniGeneTileFlags.Dimmed;
			}
		}
		return MiniGeneTileFlags.None;
	}

	/// <summary>按模拟结果统计最终仍生效的本次异种基因种类数（去重）；无快照时退回选择摘要的统计。</summary>
	private static int CountFinalActiveIncoming(GenePreviewSnapshot? snapshot, SelectionSummary selection)
	{
		GeneSimulationResult? sim = snapshot?.Sim;
		if (sim == null)
		{
			return selection.ActiveGenes.Count;
		}
		HashSet<GeneDef>? seen = snapshot!.ActiveXenogeneDefs;
		if (seen == null)
		{
			seen = new HashSet<GeneDef>();
			List<Gene> xenos = sim.Genes.Xenogenes;
			for (int i = 0; i < xenos.Count; i++)
			{
				Gene gene = xenos[i];
				if (gene?.def != null && PreviewGeneRules.IsActive(gene, sim.Genes.pawn))
				{
					seen.Add(gene.def);
				}
			}
			snapshot.ActiveXenogeneDefs = seen;
		}
		return seen.Count;
	}

	/// <summary>按当前像素宽度缓存快照内的截断文案，避免 OnGUI 多事件重复做 Truncate 逐字符测量。</summary>
	private static string TruncateSnapshotText(string text, float width, ref float cachedWidth, ref string? cachedText)
	{
		if (cachedText != null && cachedWidth == width)
		{
			return cachedText;
		}
		cachedWidth = width;
		cachedText = text.Truncate(width);
		return cachedText;
	}

	/// <summary>同字体（GameFont.Small）文本宽度缓存；快照内同一文案只测量一次。</summary>
	private static float MeasureCachedWidth(GenePreviewSnapshot? snapshot, string? text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return 0f;
		}
		string key = text;
		if (snapshot == null)
		{
			return Text.CalcSize(key).x;
		}
		if (!snapshot.TextWidthCache.TryGetValue(key, out float width))
		{
			width = Text.CalcSize(key).x;
			snapshot.TextWidthCache[key] = width;
		}
		return width;
	}

	private static float MeasureMiniFlow(List<Genepack>? packs, List<Gene>? genes, float contentWidth)
	{
		float x = 0f;
		float y = 0f;
		bool any = false;
		if (packs != null)
		{
			for (int i = 0; i < packs.Count; i++)
			{
				int visible = GeneAssemblerDrawUtil.MiniPackVisibleGenes(packs[i].GeneSet?.GenesListForReading?.Count ?? 0, contentWidth);
				if (visible <= 0)
				{
					continue;
				}
				GeneAssemblerDrawUtil.PlaceMiniTile(GeneAssemblerDrawUtil.MiniPackWidth(visible), 0f, contentWidth, ref x, ref y);
				any = true;
			}
		}
		if (genes != null)
		{
			float singleWidth = GeneAssemblerDrawUtil.MiniPackWidth(1);
			for (int i = 0; i < genes.Count; i++)
			{
				GeneAssemblerDrawUtil.PlaceMiniTile(singleWidth, 0f, contentWidth, ref x, ref y);
				any = true;
			}
		}
		return any ? y + GeneAssemblerDrawUtil.MiniPackActiveHeight : 0f;
	}

	/// <summary>按单个迷你基因瓦片宽度估算平铺流高度（植入模式按扁平基因列表平铺）。</summary>
	private static float MeasureMiniFlowCount(int tileCount, float contentWidth)
	{
		if (tileCount <= 0)
		{
			return 0f;
		}
		float x = 0f;
		float y = 0f;
		float singleWidth = GeneAssemblerDrawUtil.MiniPackWidth(1);
		for (int i = 0; i < tileCount; i++)
		{
			GeneAssemblerDrawUtil.PlaceMiniTile(singleWidth, 0f, contentWidth, ref x, ref y);
		}
		return y + GeneAssemblerDrawUtil.MiniPackActiveHeight;
	}

	private static void DrawGenesBody(Rect area, Pawn? pawn, GenePreviewSnapshot? snapshot, GenePreviewContext context, GenePreviewState state)
	{
		if (context.IsGeneFarmDelta)
		{
			DrawGeneFarmDeltaBody(area, pawn, snapshot, context, state);
			return;
		}
		SelectionSummary selection = context.Selection;
		bool implant = context.IsImplant;
		CollectTargetGenes(pawn, snapshot, out List<Gene> endogenes, out List<Gene> xenogenes);
		bool empty = implant ? selection.AllGenes.Count == 0 : selection.Packs.Count == 0;
		int rejectedByRace = snapshot?.Resolution.RejectedGenes.Count ?? 0;
		bool hasIssues = !empty
			&& (rejectedByRace > 0 || selection.SuppressedGenes.Count > 0 || selection.RandomConflictSet.Count > 0 || selection.DuplicateCopies > 0 || selection.RedundantPackList.Count > 0);

		float curY = area.yMin;
		GameFont oldFont = Text.Font;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Tiny;
		Rect summaryRect = new(area.xMin, curY, area.width, MiniSummaryHeight);
		string summary;
		string issuesText = string.Empty;
		if (snapshot != null
			&& ReferenceEquals(snapshot.GenesSummarySelection, selection)
			&& snapshot.GenesSummaryImplant == implant
			&& snapshot.GenesSummaryText != null)
		{
			summary = snapshot.GenesSummaryText;
			issuesText = snapshot.GenesIssuesText ?? string.Empty;
		}
		else
		{
			int activeIncomingCount = CountFinalActiveIncoming(snapshot, selection);
			if (implant)
			{
				summary = empty
					? "Asq_MiniSelection_Empty".Translate()
					: "Asq_Implant_GenesSummary".Translate(selection.AllGenes.Count, activeIncomingCount);
			}
			else
			{
				summary = empty
					? "Asq_MiniSelection_Empty".Translate()
					: "Asq_Selection_Header".Translate(selection.Packs.Count, activeIncomingCount);
			}
			if (hasIssues)
			{
				List<string> parts = new();
				if (rejectedByRace > 0)
				{
					parts.Add("Asq_Implant_Footer_RejectedByRace".Translate(rejectedByRace));
				}
				if (selection.SuppressedGenes.Count > 0)
				{
					parts.Add(implant
						? "Asq_Implant_SuppressedList".Translate(selection.SuppressedGenes.Count, TopGeneNames(selection.SuppressedGenes, 4))
						: "Asq_Footer_SuppressedCount".Translate(selection.SuppressedGenes.Count));
				}
				if (selection.RandomConflictSet.Count > 0)
				{
					parts.Add("Asq_Footer_RandomConflictCount".Translate(selection.RandomConflictSet.Count));
				}
				if (selection.DuplicateCopies > 0)
				{
					parts.Add("Asq_Footer_DuplicateCount".Translate(selection.DuplicateCopies));
				}
				if (selection.RedundantPackList.Count > 0)
				{
					parts.Add("Asq_Footer_RedundantCount".Translate(selection.RedundantPackList.Count));
				}
				issuesText = string.Join(" · ", parts);
			}
			if (snapshot != null)
			{
				snapshot.GenesSummarySelection = selection;
				snapshot.GenesSummaryImplant = implant;
				snapshot.GenesSummaryText = summary;
				snapshot.GenesIssuesText = issuesText;
				// 摘要文本随选择变化时，按宽度缓存的截断结果必须一起失效，否则同宽下会显示旧文案。
				snapshot.GenesSummaryDisplayWidth = -1f;
				snapshot.GenesSummaryDisplay = null;
				snapshot.GenesIssuesDisplayWidth = -1f;
				snapshot.GenesIssuesDisplay = null;
			}
		}
		GUI.color = empty ? GeneAssemblerDrawUtil.SubtleGray : Color.white;
		string summaryDisplay = snapshot != null
			? TruncateSnapshotText(summary, area.width, ref snapshot.GenesSummaryDisplayWidth, ref snapshot.GenesSummaryDisplay)
			: summary.Truncate(area.width);
		Widgets.Label(summaryRect, summaryDisplay);
		GUI.color = oldColor;
		if (Mouse.IsOver(summaryRect))
		{
			string tip;
			if (empty)
			{
				tip = "Asq_MiniSelection_EmptyTip".Translate();
			}
			else if (snapshot == null)
			{
				tip = implant ? GenePreviewTooltip.BuildImplantSummaryTooltip(selection) : GenePreviewTooltip.BuildMiniSelectionTooltip(selection);
			}
			else if (implant)
			{
				tip = snapshot.ImplantSummaryTooltip ??= GenePreviewTooltip.BuildImplantSummaryTooltip(selection, snapshot.Resolution);
			}
			else
			{
				tip = snapshot.MiniSelectionTooltip ??= GenePreviewTooltip.BuildMiniSelectionTooltip(selection, snapshot.Resolution);
			}
			TooltipHandler.TipRegion(summaryRect, tip);
		}
		curY += MiniSummaryHeight + 1f;

		if (hasIssues)
		{
			GUI.color = rejectedByRace > 0 || selection.SuppressedGenes.Count > 0 ? GeneAssemblerDrawUtil.FailColor : GeneAssemblerDrawUtil.WarnColor;
			string issuesDisplay = snapshot != null
				? TruncateSnapshotText(issuesText, area.width, ref snapshot.GenesIssuesDisplayWidth, ref snapshot.GenesIssuesDisplay)
				: issuesText.Truncate(area.width);
			Widgets.Label(new Rect(area.xMin, curY, area.width, MiniSummaryHeight), issuesDisplay);
			GUI.color = oldColor;
			curY += MiniSummaryHeight + 1f;
		}
		Text.Font = oldFont;
		curY += 2f;

		GUI.color = GenesTitle;
		Widgets.Label(new Rect(area.xMin, curY, area.width, 20f), "Asq_Preview_GermlineGenes".Translate(endogenes.Count));
		GUI.color = oldColor;
		curY += 20f;
		if (endogenes.Count == 0)
		{
			string emptyGermline = pawn == null
				? "Asq_Preview_NoPawn".Translate()
				: "Asq_Preview_NoGermlineGenes".Translate();
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
			Widgets.Label(new Rect(area.xMin + 2f, curY, Mathf.Max(20f, area.width - 2f), 18f),
				emptyGermline.Truncate(area.width - 2f));
			GUI.color = oldColor;
			curY += 18f;
		}
		else
		{
			float flowX = area.xMin;
			float flowY = curY;
			float singleWidth = GeneAssemblerDrawUtil.MiniPackWidth(1);
			for (int i = 0; i < endogenes.Count; i++)
			{
				Rect tile = GeneAssemblerDrawUtil.PlaceMiniTile(singleWidth, area.xMin, area.width, ref flowX, ref flowY);
				DrawTargetGeneMiniTile(tile, endogenes[i], isXenogerm: false, willBeReplaced: false, state, snapshot, implant: false,
					randomConflictDefs: snapshot?.Sim.RandomConflictSet,
					wasOverriddenBefore: snapshot?.Sim.PreOverriddenEndogenes.Contains(endogenes[i].def) ?? false,
					dialog: context.Dialog);
			}
			curY = flowY + GeneAssemblerDrawUtil.MiniPackActiveHeight;
		}
		curY += 6f;

		if (implant)
		{
			if (selection.AllGenes.Count == 0)
			{
				GUI.color = GeneAssemblerDrawUtil.SubtleGray;
				Widgets.Label(new Rect(area.xMin + 2f, curY, Mathf.Max(20f, area.width - 2f), 18f),
					"Asq_Preview_NoXenogermGenes".Translate().Truncate(area.width - 2f));
				GUI.color = oldColor;
				curY += 18f;
			}
			else
			{
				float flowX = area.xMin;
				float flowY = curY;
				float singleWidth = GeneAssemblerDrawUtil.MiniPackWidth(1);
				for (int i = 0; i < selection.AllGenes.Count; i++)
				{
					Rect tile = GeneAssemblerDrawUtil.PlaceMiniTile(singleWidth, area.xMin, area.width, ref flowX, ref flowY);
					DrawIncomingGeneTile(tile, selection.AllGenes[i], selection, snapshot, state, context.IsTemplatePreview, context.Dialog);
				}
				curY = flowY + GeneAssemblerDrawUtil.MiniPackActiveHeight;

				// 目标人物当前异种基因：仅在有将植入基因且目标确实持有旧异种基因时才绘制变暗区块。
				if (xenogenes.Count > 0)
				{
					GUI.color = GenesTitle;
					Widgets.Label(new Rect(area.xMin, curY, area.width, 20f), "Asq_Preview_CurrentXenogermGenes".Translate());
					GUI.color = oldColor;
					curY += 20f;
					flowX = area.xMin;
					flowY = curY;
					for (int i = 0; i < xenogenes.Count; i++)
					{
						Rect tile = GeneAssemblerDrawUtil.PlaceMiniTile(singleWidth, area.xMin, area.width, ref flowX, ref flowY);
						DrawTargetGeneMiniTile(tile, xenogenes[i], isXenogerm: true, willBeReplaced: true, state, snapshot, implant: true, dialog: context.Dialog);
					}
					curY = flowY + GeneAssemblerDrawUtil.MiniPackActiveHeight;
				}
			}
		}
		else
		{
			GUI.color = GenesTitle;
			Widgets.Label(new Rect(area.xMin, curY, area.width, 20f), "Asq_Preview_XenogermGenes".Translate());
			GUI.color = oldColor;
			curY += 20f;

			int xenogermCount = selection.Packs.Count + xenogenes.Count;
			if (xenogermCount == 0)
			{
				GUI.color = GeneAssemblerDrawUtil.SubtleGray;
				Widgets.Label(new Rect(area.xMin + 2f, curY, Mathf.Max(20f, area.width - 2f), 18f),
					"Asq_Preview_NoXenogermGenes".Translate().Truncate(area.width - 2f));
				GUI.color = oldColor;
				curY += 18f;
			}
			else
			{
				float flowX = area.xMin;
				float flowY = curY;
				for (int i = 0; i < selection.Packs.Count; i++)
				{
					Genepack pack = selection.Packs[i];
					int visible = GeneAssemblerDrawUtil.MiniPackVisibleGenes(pack.GeneSet?.GenesListForReading?.Count ?? 0, area.width);
					if (visible <= 0)
					{
						continue;
					}
					Rect tile = GeneAssemblerDrawUtil.PlaceMiniTile(GeneAssemblerDrawUtil.MiniPackWidth(visible), area.xMin, area.width, ref flowX, ref flowY);
					DrawMiniGenepackTile(tile, context.Dialog!, pack, selection, state, snapshot);
				}
				float singleWidth = GeneAssemblerDrawUtil.MiniPackWidth(1);
				for (int i = 0; i < xenogenes.Count; i++)
				{
					Rect tile = GeneAssemblerDrawUtil.PlaceMiniTile(singleWidth, area.xMin, area.width, ref flowX, ref flowY);
					DrawTargetGeneMiniTile(tile, xenogenes[i], isXenogerm: true, willBeReplaced: !empty, state, snapshot, implant: false, dialog: context.Dialog);
				}
			}
		}
	}

	internal static void DrawMiniGenepackTile(Rect rect, Dialog_CreateXenogerm dialog, Genepack pack, SelectionSummary selection, GenePreviewState state, GenePreviewSnapshot? snapshot)
	{
		bool redundant = selection.IsRedundant(pack);
		List<GeneDef> genes = pack.GeneSet?.GenesListForReading ?? NoGeneDefs;
		bool containsFavorite = GeneAssemblerDrawUtil.ContainsFavoriteGene(genes);
		Widgets.DrawOptionBackground(rect, selected: false);
		Color oldStyle = GUI.color;
		GUI.color = new Color(0.95f, 0.80f, 0.38f, 0.12f);
		GUI.DrawTexture(rect, BaseContent.WhiteTex);
		if (containsFavorite)
		{
			Widgets.DrawBoxSolid(rect, GeneAssemblerDrawUtil.FavoriteFillColor);
		}
		GUI.color = containsFavorite
			? GeneAssemblerDrawUtil.FavoriteBorderColor
			: redundant ? GeneAssemblerDrawUtil.WarnColor : GeneAssemblerDrawUtil.SelectedOutline;
		Widgets.DrawBox(rect, 1);
		GUI.color = oldStyle;

		float geneSize = GeneAssemblerDrawUtil.MiniPackActiveGeneSize;
		float iconY = rect.yMin + (rect.height - geneSize) / 2f;
		float iconX = rect.xMin;
		GeneDef? hoveredGene = null;
		int drawnGenes = 0;
		Rect lastIconRect = default;
		for (int i = 0; i < genes.Count; i++)
		{
			if (iconX + geneSize > rect.xMax + 0.5f)
			{
				break;
			}
			GeneDef gene = genes[i];
			bool rejected = snapshot != null && snapshot.IsRejected(gene);
			bool suppressed = !rejected && selection.SuppressedSet.Contains(gene);
			bool randomConflict = !rejected && selection.RandomConflictSet.Contains(gene);
			int copies = selection.CopiesOf(gene);
			Rect iconRect = new(iconX, iconY, geneSize, geneSize);
			lastIconRect = iconRect;
			drawnGenes++;
			bool conflict = !rejected && state.HoveredGene != null && state.HoveredGene != gene && PreviewGeneRules.ConflictsWith(gene, state.HoveredGene);
			GeneAssemblerDrawUtil.DrawMiniGeneIcon(iconRect, gene, suppressed || rejected, conflict);
			if (randomConflict)
			{
				Color oldColor2 = GUI.color;
				GUI.color = GeneAssemblerDrawUtil.WarnColor;
				Widgets.DrawBox(iconRect, 1);
				GUI.color = oldColor2;
			}
			else if (rejected)
			{
				Color oldColor2 = GUI.color;
				GUI.color = GeneAssemblerDrawUtil.FailColor;
				Widgets.DrawBox(iconRect, 1);
				GUI.color = oldColor2;
			}

			if (Mouse.IsOver(iconRect))
			{
				hoveredGene = gene;
				state.HoveredGeneNext = gene;
				if (Event.current.type == EventType.MouseDown && Event.current.button == 1)
				{
					AssemblerSelectionUtil.ShowMiniGeneMenu(dialog, gene);
					Event.current.Use();
					return;
				}
				Widgets.DrawLightHighlight(iconRect);
				string geneTip;
				bool missingPrereq = snapshot != null
					? snapshot.IsPrerequisiteMissing(gene)
					: SelectionHasMissingPrerequisite(gene, selection);
				if (snapshot == null)
				{
					geneTip = GenePreviewTooltip.BuildMiniGeneTooltip(dialog, gene, suppressed, copies, randomConflict,
						randomConflict ? GeneSimulationResult.GetOtherMembers(gene, selection.RandomConflictGroups) : null,
						rejected, missingPrereq);
				}
				else
				{
					var key = (gene, suppressed || rejected, copies, randomConflict, rejected, missingPrereq);
					if (!snapshot.MiniGeneTooltips.TryGetValue(key, out string? cachedTip))
					{
						cachedTip = GenePreviewTooltip.BuildMiniGeneTooltip(dialog, gene, suppressed || rejected, copies, randomConflict,
							randomConflict ? GeneSimulationResult.GetOtherMembers(gene, selection.RandomConflictGroups) : null,
							rejected, missingPrereq);
						snapshot.MiniGeneTooltips[key] = cachedTip;
					}
					geneTip = cachedTip;
				}
				TooltipHandler.TipRegion(iconRect, geneTip);
			}
			iconX += geneSize + MiniPackGeneGap;
		}

		if (drawnGenes > 0 && drawnGenes < genes.Count)
		{
			Rect moreRect = new(lastIconRect.xMax - 17f, lastIconRect.yMax - 12f, 17f, 12f);
			GameFont oldFont = Text.Font;
			TextAnchor oldAnchor = Text.Anchor;
			Color oldMoreColor = GUI.color;
			Widgets.DrawBoxSolid(moreRect, new Color(0f, 0f, 0f, 0.78f));
			Text.Font = GameFont.Tiny;
			Text.Anchor = TextAnchor.MiddleCenter;
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Widgets.Label(moreRect, "+" + (genes.Count - drawnGenes));
			GUI.color = oldMoreColor;
			Text.Anchor = oldAnchor;
			Text.Font = oldFont;
		}
		if (containsFavorite)
		{
			Widgets.DrawBoxSolid(rect, GeneAssemblerDrawUtil.FavoriteOverlayColor);
		}

		if (Mouse.IsOver(rect))
		{
			if (hoveredGene == null)
			{
				string packTip;
				AssemblerUIState? uiState = AssemblerUIState.Peek(dialog);
				SandboxSession? activeSandbox = uiState?.ActiveSandbox;
				bool isSandboxPack = activeSandbox != null && activeSandbox.IsPseudoPack(pack);
				string? displayLabel = uiState?.GetPackDisplayLabel(pack);
				if (snapshot == null)
				{
					packTip = AssemblerTooltipUtil.BuildSelectedChipTooltip(pack, redundant, isSandboxPack, displayLabel);
				}
				else
				{
					// 沙盒伪包 ThingID 全为 0，缓存键改用会话内唯一的 GenesInOrder 索引（兜底用显示名哈希），避免不同基因共用同一提示文本。
					int chipId = isSandboxPack ? activeSandbox!.IndexOfPack(pack) : pack.thingIDNumber;
					if (isSandboxPack && chipId < 0)
					{
						chipId = (displayLabel ?? pack.Label.CapitalizeFirst()).GetHashCode();
					}
					var packKey = (chipId, redundant);
					if (!snapshot.SelectedChipTooltips.TryGetValue(packKey, out string? cachedPackTip))
					{
						cachedPackTip = AssemblerTooltipUtil.BuildSelectedChipTooltip(pack, redundant, isSandboxPack, displayLabel);
						snapshot.SelectedChipTooltips[packKey] = cachedPackTip;
					}
					packTip = cachedPackTip;
				}
				TooltipHandler.TipRegion(rect, packTip);
			}
			if (Event.current.type == EventType.MouseDown && Event.current.button == 1)
			{
				AssemblerSelectionUtil.ShowEjectMenu(dialog, pack);
				Event.current.Use();
				return;
			}
			if (Widgets.ButtonInvisible(rect))
			{
				AssemblerSelectionUtil.RemoveSelectedInPreview(dialog, pack);
				SoundDefOf.Tick_Low.PlayOneShotOnCamera();
				return;
			}
		}
	}

	[Flags]
	private enum MiniGeneTileFlags
	{
		None = 0,
		/// <summary>图标变暗（被抑制 / 被覆盖 / 将被替换等）。</summary>
		Dimmed = 1,
		/// <summary>被覆盖：红底 + FailColor 边框（与随机冲突叠加时改黄底 + WarnColor）。</summary>
		Overridden = 2,
		/// <summary>仅失效 / 植入前已覆盖：灰底灰框。</summary>
		Inactive = 4,
		/// <summary>对比模式：将被本次植入替换（紫底紫框）。</summary>
		WillBeReplaced = 8,
		/// <summary>被抑制：按系谱/异种底色 + FailColor 边框。</summary>
		Suppressed = 16,
		/// <summary>随机冲突：按系谱/异种底色 + WarnColor 边框。</summary>
		RandomConflict = 32,
		/// <summary>随机冲突组的计入代表：按系谱/异种底色 + OkColor 边框。</summary>
		RandomIncluded = 64,
		/// <summary>重复基因：按系谱/异种底色 + WarnColor 边框。</summary>
		Duplicate = 128,
		/// <summary>该种族无法接受（HAR 基因限制）：灰底灰图标 + FailColor 边框。</summary>
		Rejected = 256,
		/// <summary>P3-01 / P3-09：缺少 prerequisite，警告边框并在 tooltip 说明。</summary>
		MissingPrerequisite = 512
	}

	/// <summary>
	/// 对比与汇总共用的迷你基因瓦片组件：统一处理底框（DrawOptionBackground）、
	/// 按 GeneType 区分的系谱/异种底色与边框、被覆盖/失效/被抑制/随机冲突/重复等状态、
	/// DrawMiniGeneIcon 图标与装饰（遵循设置项）、悬停高亮、焦点回调与 tooltip 提示。
	/// 对比模式的 DrawIncomingGeneTile / DrawTargetGeneMiniTile 与汇总基因分区均调用本组件。
	/// </summary>
	private static void DrawMiniGeneTile(Rect rect, GeneDef? gene, GeneType geneType, MiniGeneTileFlags flags, bool conflict,
		Func<string>? tooltipProvider, int tipId = -1, Action? onHover = null, Dialog_CreateXenogerm? dialog = null)
	{
		if (gene == null)
		{
			return;
		}
		bool endogene = geneType == GeneType.Endogene;
		Color fill = endogene ? new Color(0.16f, 0.16f, 0.17f, 0.25f) : new Color(0.20f, 0.15f, 0.25f, 0.35f);
		Color border = endogene ? new Color(1f, 1f, 1f, 0.20f) : new Color(0.70f, 0.55f, 0.90f, 0.55f);
		Color iconFill = endogene ? new Color(0.23f, 0.23f, 0.25f, 0.95f) : new Color(0.27f, 0.21f, 0.32f, 0.95f);
		bool randomConflict = (flags & MiniGeneTileFlags.RandomConflict) != 0;
		bool missingPrerequisite = (flags & MiniGeneTileFlags.MissingPrerequisite) != 0;
		if ((flags & MiniGeneTileFlags.Rejected) != 0)
		{
			fill = new Color(0.16f, 0.16f, 0.18f, 0.35f);
			border = GeneAssemblerDrawUtil.FailColor;
			iconFill = new Color(0.20f, 0.20f, 0.22f, 0.92f);
		}
		else if ((flags & MiniGeneTileFlags.Inactive) != 0)
		{
			fill = new Color(0.16f, 0.16f, 0.18f, 0.35f);
			border = randomConflict ? GeneAssemblerDrawUtil.WarnColor : new Color(1f, 1f, 1f, 0.12f);
			iconFill = new Color(0.20f, 0.20f, 0.22f, 0.92f);
		}
		else if ((flags & MiniGeneTileFlags.Overridden) != 0)
		{
			fill = randomConflict ? new Color(0.30f, 0.20f, 0.08f, 0.55f) : new Color(0.30f, 0.08f, 0.08f, 0.55f);
			border = randomConflict ? GeneAssemblerDrawUtil.WarnColor : GeneAssemblerDrawUtil.FailColor;
			iconFill = new Color(0.30f, 0.08f, 0.08f, 0.92f);
		}
		else if ((flags & MiniGeneTileFlags.WillBeReplaced) != 0)
		{
			fill = new Color(0.15f, 0.10f, 0.20f, 0.55f);
			border = new Color(0.68f, 0.48f, 0.86f, 0.85f);
			iconFill = new Color(0.20f, 0.14f, 0.26f, 0.92f);
		}
		else if (randomConflict)
		{
			border = GeneAssemblerDrawUtil.WarnColor;
		}
		else if ((flags & MiniGeneTileFlags.RandomIncluded) != 0)
		{
			border = GeneAssemblerDrawUtil.OkColor;
		}
		else if ((flags & MiniGeneTileFlags.Duplicate) != 0)
		{
			border = GeneAssemblerDrawUtil.WarnColor;
		}
		else if ((flags & MiniGeneTileFlags.Suppressed) != 0)
		{
			border = GeneAssemblerDrawUtil.FailColor;
		}
		else if (missingPrerequisite)
		{
			border = GeneAssemblerDrawUtil.WarnColor;
		}
		bool dimmed = (flags & MiniGeneTileFlags.Dimmed) != 0;

		Widgets.DrawOptionBackground(rect, selected: false);
		Color oldStyle = GUI.color;
		GUI.color = fill;
		GUI.DrawTexture(rect, BaseContent.WhiteTex);
		GUI.color = border;
		Widgets.DrawBox(rect, 1);
		GUI.color = oldStyle;
		if (conflict)
		{
			Widgets.DrawBoxSolid(rect, GeneAssemblerDrawUtil.ConflictFillColor);
		}

		float geneSize = GeneAssemblerDrawUtil.MiniPackActiveGeneSize;
		Rect iconRect = new(rect.xMin, rect.yMin + (rect.height - geneSize) / 2f, geneSize, geneSize);
		GeneAssemblerDrawUtil.DrawMiniGeneIcon(
			iconRect,
			gene,
			dimmed,
			conflictHighlight: false,
			geneType,
			allowDecorations: true,
			fillOverride: iconFill,
			dimmedIconAlpha: 0.5f);
		if (conflict)
		{
			GeneAssemblerDrawUtil.DrawConflictBorder(rect);
		}

		if (Mouse.IsOver(rect))
		{
			if (Event.current.type == EventType.MouseDown && Event.current.button == 1)
			{
				AssemblerSelectionUtil.ShowMiniGeneMenu(dialog, gene);
				Event.current.Use();
				return;
			}
			Widgets.DrawLightHighlight(rect);
			onHover?.Invoke();
			if (tooltipProvider != null)
			{
				string tip = tooltipProvider();
				if (!tip.NullOrEmpty())
				{
					if (tipId >= 0)
					{
						TooltipHandler.TipRegion(rect, new TipSignal(tip, tipId));
					}
					else
					{
						TooltipHandler.TipRegion(rect, tip);
					}
				}
			}
		}
	}

	/// <summary>植入 / 模板预览模式：单个“将植入的异种基因”（或模板基因）迷你瓦片，只读、无移除/弹出菜单。</summary>
	private static void DrawIncomingGeneTile(Rect rect, GeneDef gene, SelectionSummary selection, GenePreviewSnapshot? snapshot, GenePreviewState state, bool templatePreview, Dialog_CreateXenogerm? dialog = null)
	{
		GeneSimulationResult? sim = snapshot?.Sim;
		bool rejected = snapshot != null && snapshot.IsRejected(gene);
		bool? simSuppressed = null;
		bool randomConflict = !rejected && (sim != null ? sim.RandomConflictSet.Contains(gene) : selection.RandomConflictSet.Contains(gene));
		if (sim != null && !rejected)
		{
			Gene? simGene = snapshot!.FindXenogene(gene);
			if (simGene != null)
			{
				simSuppressed = !PreviewGeneRules.IsActive(simGene, sim.Genes.pawn);
			}
		}
		if (!randomConflict && !rejected)
		{
			randomConflict = selection.RandomConflictSet.Contains(gene);
		}
		bool suppressed = !rejected && (simSuppressed ?? selection.SuppressedSet.Contains(gene));
		bool conflict = !rejected && state.HoveredGene != null && state.HoveredGene != gene && PreviewGeneRules.ConflictsWith(gene, state.HoveredGene);
		bool missingPrerequisite = snapshot != null
			? snapshot.IsPrerequisiteMissing(gene)
			: SelectionHasMissingPrerequisite(gene, selection);
		string? inactiveReason = suppressed ? snapshot?.GetAgeInactiveReason(gene) : null;
		MiniGeneTileFlags flags = MiniGeneTileFlags.None;
		if (rejected)
		{
			flags |= MiniGeneTileFlags.Rejected | MiniGeneTileFlags.Dimmed;
		}
		if (suppressed)
		{
			flags |= MiniGeneTileFlags.Suppressed | MiniGeneTileFlags.Dimmed;
		}
		if (randomConflict)
		{
			flags |= MiniGeneTileFlags.RandomConflict;
		}
		if (missingPrerequisite)
		{
			flags |= MiniGeneTileFlags.MissingPrerequisite;
		}
		bool capturedTemplatePreview = templatePreview;
		bool capturedSuppressed = suppressed;
		bool capturedRandomConflict = randomConflict;
		bool? capturedSimSuppressed = simSuppressed;
		bool capturedRejected = rejected;
		bool capturedMissingPrereq = missingPrerequisite;
		string? capturedInactiveReason = inactiveReason;
		DrawMiniGeneTile(rect, gene, GeneType.Xenogene, flags, conflict, () =>
		{
			if (snapshot == null)
			{
				return GenePreviewTooltip.BuildIncomingGeneTooltip(gene, selection, capturedTemplatePreview, capturedSimSuppressed,
					capturedRandomConflict,
					capturedRandomConflict ? GeneSimulationResult.GetOtherMembers(gene, selection.RandomConflictGroups) : null,
					capturedRejected, capturedMissingPrereq, capturedInactiveReason);
			}
			var key = (gene, capturedTemplatePreview, capturedSuppressed, capturedRandomConflict, capturedRejected, capturedMissingPrereq, capturedInactiveReason);
			if (!snapshot.IncomingGeneTooltips.TryGetValue(key, out string? cachedTip))
			{
				List<GeneDef>? others = capturedRandomConflict
					? (sim != null && sim.RandomConflictSet.Contains(gene)
						? GeneSimulationResult.GetOtherMembers(gene, sim.RandomConflictGroups)
						: GeneSimulationResult.GetOtherMembers(gene, selection.RandomConflictGroups))
					: null;
				cachedTip = GenePreviewTooltip.BuildIncomingGeneTooltip(gene, selection, capturedTemplatePreview, capturedSuppressed,
					capturedRandomConflict, others, capturedRejected, capturedMissingPrereq, capturedInactiveReason);
				snapshot.IncomingGeneTooltips[key] = cachedTip;
			}
			return cachedTip;
		}, onHover: () => state.HoveredGeneNext = gene, dialog: dialog);
	}

	private static bool SelectionHasMissingPrerequisite(GeneDef gene, SelectionSummary selection)
	{
		if (gene?.prerequisite == null)
		{
			return false;
		}
		IReadOnlyList<GeneDef> genes = selection.AllGenes;
		for (int i = 0; i < genes.Count; i++)
		{
			if (ReferenceEquals(genes[i], gene.prerequisite))
			{
				return false;
			}
		}
		return true;
	}

	private static void DrawTargetGeneMiniTile(Rect rect, Gene gene, bool isXenogerm, bool willBeReplaced, GenePreviewState state, GenePreviewSnapshot? snapshot, bool implant, HashSet<GeneDef>? randomConflictDefs = null, bool wasOverriddenBefore = false, Dialog_CreateXenogerm? dialog = null)
	{
		if (gene?.def == null)
		{
			return;
		}
		bool inactive = !PreviewGeneRules.IsActive(gene, gene.pawn);
		// BS-02：覆盖者为 BS DummyGene 占位时不算真实基因覆盖，不挂“被覆盖”高亮。
		bool overridden = gene.overriddenByGene != null && !BsCompat.IsBsDummyOverride(gene);
		// 植入前就已经被覆盖的系谱基因只是当前状态，显示为单纯灰色，不算本次植入造成的新覆盖。
		bool alreadyOverridden = !willBeReplaced && wasOverriddenBefore && inactive;
		bool newlyOverridden = inactive && !alreadyOverridden && overridden;
		bool randomConflict = !willBeReplaced && !alreadyOverridden && randomConflictDefs != null && randomConflictDefs.Contains(gene.def);
		bool dimmed = willBeReplaced || inactive;
		bool conflict = state.HoveredGene != null && state.HoveredGene != gene.def && PreviewGeneRules.ConflictsWith(gene.def, state.HoveredGene);
		MiniGeneTileFlags flags = dimmed ? MiniGeneTileFlags.Dimmed : MiniGeneTileFlags.None;
		if (alreadyOverridden || (inactive && !newlyOverridden))
		{
			flags |= MiniGeneTileFlags.Inactive;
		}
		else if (newlyOverridden)
		{
			flags |= MiniGeneTileFlags.Overridden;
		}
		else if (willBeReplaced)
		{
			flags |= MiniGeneTileFlags.WillBeReplaced;
		}
		if (randomConflict)
		{
			flags |= MiniGeneTileFlags.RandomConflict;
		}
		bool missingPrerequisite = snapshot != null && snapshot.IsPrerequisiteMissing(gene.def);
		if (missingPrerequisite)
		{
			flags |= MiniGeneTileFlags.MissingPrerequisite;
		}
		GeneType geneType = isXenogerm ? GeneType.Xenogene : GeneType.Endogene;
		GeneDef capturedDef = gene.def;
		bool capturedIsXenogerm = isXenogerm;
		bool capturedWillBeReplaced = willBeReplaced;
		bool capturedImplant = implant;
		bool capturedRandomConflict = randomConflict;
		bool capturedAlreadyOverridden = alreadyOverridden;
		bool capturedMissingPrereq = missingPrerequisite;
		DrawMiniGeneTile(rect, capturedDef, geneType, flags, conflict, () =>
		{
			if (snapshot == null)
			{
				return GenePreviewTooltip.BuildTargetGeneTooltip(gene, capturedIsXenogerm, capturedWillBeReplaced, capturedImplant,
					capturedRandomConflict, capturedAlreadyOverridden, missingPrerequisite: capturedMissingPrereq);
			}
			var key = (capturedDef, capturedIsXenogerm, capturedWillBeReplaced, capturedImplant, capturedRandomConflict, capturedAlreadyOverridden, capturedMissingPrereq);
			if (!snapshot.TargetGeneTooltips.TryGetValue(key, out string? cachedTip))
			{
				List<GeneDef>? others = capturedRandomConflict
					? GeneSimulationResult.GetOtherMembers(capturedDef, snapshot.Sim.RandomConflictGroups)
					: null;
				cachedTip = GenePreviewTooltip.BuildTargetGeneTooltip(gene, capturedIsXenogerm, capturedWillBeReplaced, capturedImplant,
					capturedRandomConflict, capturedAlreadyOverridden, others, capturedMissingPrereq);
				snapshot.TargetGeneTooltips[key] = cachedTip;
			}
			return cachedTip ?? string.Empty;
		}, onHover: () => state.HoveredGeneNext = capturedDef, dialog: dialog);
	}

	private static void DrawPawnHeader(Rect inner, ref float y, GenePreviewContext context, GenePreviewState state)
	{
		Pawn? pawn = context.Pawn;
		string xenotype = pawn?.genes?.XenotypeLabelCap ?? Translator.Translate("Unknown").CapitalizeFirst();
		// 基因页签（ITab_Genes）只在对比模式绘制人物头：人物名已在对比说明行（植入目标 / 对比人物）里，
		// 系谱 / 异种型 / 生理年龄 / 性别在下方信息行里，只读的“名字 (异种型)”标题行完全重复，故不绘制，避免开头行数过多。
		if (!context.IsGenesTab)
		{
			// 与左侧基因库标题行按钮对齐：同样从面板顶部 +2 开始、高 26px。
			float buttonHeight = Dialog_CreateXenogermUI.RowButtonHeight;
			Rect buttonRect = new(inner.xMin, y - 2f, inner.width, buttonHeight);
			string buttonLabel = pawn == null
				? "Asq_Preview_SelectPawn".Translate()
				: $"{pawn.LabelShortCap} ({xenotype})";
			if (context.AllowPawnChange)
			{
				if (Widgets.ButtonText(buttonRect, buttonLabel.Truncate(buttonRect.width - 12f)) && context.Dialog != null)
				{
					PreviewPawnSelection.ShowWindow(context.Dialog);
				}
			}
			else
			{
				// 植入 / 模板预览等：目标人物固定，只读展示标签，不响应点击。
				Widgets.Label(buttonRect, buttonLabel.Truncate(buttonRect.width - 12f));
			}
			if (pawn != null && Mouse.IsOver(buttonRect))
			{
				TooltipHandler.TipRegion(buttonRect, ImplantPreviewUtil.BuildPawnTooltip(pawn));
			}
			y += 26f;
		}

		Text.Font = GameFont.Tiny;
		if (pawn == null)
		{
			Widgets.Label(new Rect(inner.xMin, y, inner.width, 16f), "Asq_Preview_NoPawnHeader".Translate());
			y += 16f;
			Text.Font = GameFont.Small;
			return;
		}

		// 种族 (异种型) / 生理年龄 / 性别合并为同一行，与人物选择器副标题写法一致。
		string infoLine = "Asq_Preview_PawnInfoLine".Translate(
			PawnPickerSupport.BuildSubtitle(pawn),
			pawn.ageTracker.AgeNumberString,
			GenderUtility.GetLabel(pawn.gender, false));
		Widgets.Label(new Rect(inner.xMin, y, inner.width, 16f), infoLine.Truncate(inner.width));
		y += 16f;
		Text.Font = GameFont.Small;
	}

	private readonly struct PreviewGroupLayout
	{
		public readonly PreviewSection Section;

		public readonly float Y;

		public readonly float BodyHeight;

		public readonly float Height;

		public PreviewGroupLayout(PreviewSection section, float y, float bodyHeight, float height)
		{
			Section = section;
			Y = y;
			BodyHeight = bodyHeight;
			Height = height;
		}
	}

	private static void DrawPreviewContent(Pawn? pawn, GenePreviewSnapshot? snapshot, GenePreviewContext context, Rect contentRect, GenePreviewState state)
	{
		if (pawn == null || snapshot == null)
		{
			GeneAssemblerDrawUtil.DrawCenteredMessage(contentRect, "Asq_Preview_NoPawn".Translate(), "Asq_Preview_NoPawnDesc".Translate());
			return;
		}

		GUI.BeginGroup(contentRect);
		try
		{
			Rect outRect = contentRect.AtZero();
			float contentWidth = Mathf.Max(100f, outRect.width - 16f);
			float bodyWidth = Mathf.Max(80f, contentWidth - GroupPadX * 2f);
			bool showStatTotals = state.ShowStatTotals && snapshot.EnsureStatTotals();
			// 外形分组的快捷预览快照：开启时把鼠标指向的基因视为额外加入（不改动主快照与其他分组）。
			// 基因农场预览不显示外形分组，也不构造外形影子 Pawn。
			GenePreviewSnapshot appearanceSnapshot = context.IsGeneFarm ? snapshot : ResolveAppearanceSnapshot(pawn, snapshot, context, state);

			float skillsBody = MeasureSkillsBodyHeight(pawn);
			float traitsBody = MeasureTraitsBodyHeight(snapshot, bodyWidth);
			float statsBody = MeasureStatsBodyHeight(snapshot, showStatTotals);
			float abilitiesBody = snapshot.AbilityChanges.Count == 0
				? PreviewWidgetConsts.EmptyLineHeight
				: snapshot.AbilityChanges.Count * StatRowHeight;
			float thoughtsBody = snapshot.ThoughtChanges.Count == 0
				? PreviewWidgetConsts.EmptyLineHeight
				: snapshot.ThoughtChanges.Count * StatRowHeight;
			float genesBody = MeasureGenesBody(pawn, snapshot, context, bodyWidth);
			float buildBody = 0f;
			float implantBody = 0f;
			if (!context.IsTemplatePreview && !context.IsGenesTab && !context.IsGeneFarm)
			{
				if (context.IsImplant)
				{
					implantBody = MeasureImplantInfoBody(pawn, snapshot, context);
				}
				else
				{
					buildBody = MeasureBuildBody(snapshot, context.Build!, context.Selection);
				}
			}

			float GetBodyHeight(PreviewSection section)
			{
				return section switch
				{
					PreviewSection.Appearance => MeasureAppearanceBody(pawn, appearanceSnapshot, context, state, bodyWidth),
					PreviewSection.Skills => skillsBody,
					PreviewSection.Traits => traitsBody,
					PreviewSection.Stats => statsBody,
					PreviewSection.Abilities => abilitiesBody,
					PreviewSection.Thoughts => thoughtsBody,
					PreviewSection.OtherEffects => MeasureOtherChangesBody(snapshot, context.IsGenesTab),
					PreviewSection.Genes => genesBody,
					PreviewSection.Build => buildBody,
					PreviewSection.ImplantInfo => implantBody,
					_ => 0f
				};
			}

			List<PreviewGroupLayout> BuildLayout(List<PreviewSection> sections)
			{
				List<PreviewGroupLayout> layout = new(sections.Count);
				float layoutY = 0f;
				for (int i = 0; i < sections.Count; i++)
				{
					PreviewSection section = sections[i];
					float bodyHeight = GetBodyHeight(section);
					float groupHeight = MeasureGroup(section, state, bodyHeight);
					layout.Add(new PreviewGroupLayout(section, layoutY, bodyHeight, groupHeight));
					layoutY += groupHeight + GroupGap;
				}
				return layout;
			}

			List<PreviewSection> sections = BuildVisibleSectionOrder(state, context);
			List<PreviewGroupLayout> layout = BuildLayout(sections);
			float totalHeight = layout.Count > 0
				? layout[layout.Count - 1].Y + layout[layout.Count - 1].Height + 2f
				: 2f;

			Rect viewRect = new(0f, 0f, contentWidth, Mathf.Max(totalHeight, outRect.height));
			ModScrollView.Begin(outRect, ref state.PreviewScroll, viewRect);

			if (state.DraggingSection.HasValue && Event.current.type == EventType.MouseDrag)
			{
				if (!state.DragActive && (Event.current.mousePosition - state.DragStartMouse).sqrMagnitude >= 25f)
				{
					state.DragActive = true;
				}
				if (state.DragActive && ReorderDraggedSection(sections, layout, state, contentWidth))
				{
					sections = BuildVisibleSectionOrder(state, context);
					layout = BuildLayout(sections);
				}
			}

			int displayedStats = showStatTotals ? snapshot.StatTotalChanges?.Count ?? 0 : snapshot.StatChanges.Count;
			int displayedTotal = displayedStats + snapshot.CapacityChanges.Count
				+ snapshot.ConditionalChanges.Count + snapshot.DamageFactorChanges.Count;
			string statsTitle = displayedTotal > 0
				? "Asq_SummaryUI_Title_Stats".Translate(displayedTotal)
				: "Asq_Preview_StatChangesTitle".Translate();

			// 视口裁剪：只绘制与当前滚动可见区域相交的分组；正在拖拽的分组始终绘制，避免拖拽交互中断。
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
				switch (item.Section)
				{
					case PreviewSection.Appearance:
						DrawGroup(groupRect, GetAppearanceGroupTitle(state.Appearance), PreviewSection.Appearance, state, item.BodyHeight,
							body => DrawAppearanceBody(body, pawn, appearanceSnapshot, context, state),
							header => DrawAppearanceHeaderActions(header, pawn, snapshot, context, state));
						break;
					case PreviewSection.Skills:
						{
							string skillsTitle = snapshot.PassionChangeCount > 0
								? "Asq_Preview_Group_SkillsWithPassionChanges".Translate(snapshot.PassionChangeCount)
								: "Asq_Preview_Group_Skills".Translate();
							DrawGroup(groupRect, skillsTitle, PreviewSection.Skills, state, item.BodyHeight,
								body => DrawSkillsBody(body, pawn, snapshot));
							break;
						}
					case PreviewSection.Traits:
						DrawGroup(groupRect, "Traits".Translate(), PreviewSection.Traits, state, item.BodyHeight,
							body => DrawTraitsBody(body, snapshot, pawn));
						break;
					case PreviewSection.Stats:
						DrawGroup(groupRect, statsTitle, PreviewSection.Stats, state, item.BodyHeight,
							body => DrawStatsBody(body, snapshot, showStatTotals),
							header => DrawStatsHeaderActions(header, state, snapshot));
						break;
					case PreviewSection.Genes:
						DrawGroup(groupRect, GetGenesGroupTitle(context), PreviewSection.Genes, state, item.BodyHeight,
							body => DrawGenesBody(body, pawn, snapshot, context, state));
						break;
					case PreviewSection.Abilities:
						DrawGroup(groupRect, "Asq_SummaryUI_Title_Abilities".Translate(snapshot.AbilityChanges.Count),
							PreviewSection.Abilities, state, item.BodyHeight,
							body => DrawAbilityChangesBody(body, snapshot));
						break;
					case PreviewSection.Thoughts:
						DrawGroup(groupRect, "Asq_SummaryUI_Title_Thoughts".Translate(snapshot.ThoughtChanges.Count),
							PreviewSection.Thoughts, state, item.BodyHeight,
							body => DrawThoughtChangesBody(body, snapshot));
						break;
					case PreviewSection.OtherEffects:
						DrawGroup(groupRect, "Asq_SummaryUI_Title_Other".Translate(CountVisibleOtherChanges(snapshot, context.IsGenesTab)),
							PreviewSection.OtherEffects, state, item.BodyHeight,
							body => DrawOtherChangesBody(body, snapshot, context.IsGenesTab));
						break;
					case PreviewSection.Build:
						DrawGroup(groupRect, "Asq_Preview_Tab_Build".Translate(), PreviewSection.Build, state, item.BodyHeight,
							body => DrawBuildBody(body, snapshot, context.Build!, context.Selection));
						break;
					case PreviewSection.ImplantInfo:
						DrawGroup(groupRect, "Asq_Preview_Tab_ImplantInfo".Translate(), PreviewSection.ImplantInfo, state, item.BodyHeight,
							body => DrawImplantInfoBody(body, pawn, snapshot!, context));
						break;
				}
			}
		}
		finally
		{
			ModScrollView.End();
			GUI.EndGroup();
		}
	}

	private static bool IsSectionVisibleForContext(PreviewSection section, GenePreviewContext context, PreviewViewMode mode)
	{
		// 外形对比仅在对比模式的对话框宿主显示：汇总模式、ITab_Genes 对比模式与基因农场预览都不显示。
		if (section == PreviewSection.Appearance)
		{
			return mode == PreviewViewMode.Compare && !context.IsGenesTab && !context.IsGeneFarm;
		}
		if (mode == PreviewViewMode.Summary)
		{
			// 汇总模式：装配 / 植入信息分组不显示；其余汇总分区按快照内容绘制。
			return section != PreviewSection.Build && section != PreviewSection.ImplantInfo;
		}
		// 对比模式：汇总专用分区必须在布局/测量/拖排序之前被过滤掉，不能留下空分组占位。
		switch (section)
		{
			case PreviewSection.Build:
				return !context.IsImplant && !context.IsGenesTab && !context.IsGeneFarm;
			case PreviewSection.ImplantInfo:
				return context.IsImplant && !context.IsTemplatePreview && !context.IsGenesTab && !context.IsGeneFarm;
			case PreviewSection.OtherEffects:
				// P3-08：对比模式展开“其他效果”分区；外形声明在非基因页签不重复（已有 Appearance 分区），基因页签保留兜底。
				return true;
			default:
				return true;
		}
	}

	private static List<PreviewSection> BuildVisibleSectionOrder(GenePreviewState state, GenePreviewContext context)
	{
		List<PreviewSection> visible = new();
		HashSet<PreviewSection> seen = new();
		for (int i = 0; i < state.SectionOrder.Count; i++)
		{
			PreviewSection section = state.SectionOrder[i];
			if (IsSectionVisibleForContext(section, context, state.Mode) && seen.Add(section))
			{
				visible.Add(section);
			}
		}
		return visible;
	}

	/// <summary>拖拽分组标题栏经过其它分组标题栏时，把被拖分组移动到目标位置。</summary>
	private static bool ReorderDraggedSection(List<PreviewSection> visibleOrder, List<PreviewGroupLayout> layout, GenePreviewState state, float contentWidth)
	{
		if (state.DraggingSection is not PreviewSection dragged)
		{
			return false;
		}
		int fromIndex = visibleOrder.IndexOf(dragged);
		if (fromIndex < 0)
		{
			return false;
		}
		for (int i = 0; i < layout.Count; i++)
		{
			PreviewSection target = layout[i].Section;
			if (target == dragged)
			{
				continue;
			}
			Rect targetHeader = new(0f, layout[i].Y, contentWidth, GroupHeaderHeight);
			if (!Mouse.IsOver(targetHeader))
			{
				continue;
			}
			int toIndex = visibleOrder.IndexOf(target);
			if (toIndex < 0 || toIndex == fromIndex)
			{
				continue;
			}
			visibleOrder.RemoveAt(fromIndex);
			visibleOrder.Insert(Mathf.Clamp(toIndex, 0, visibleOrder.Count), dragged);
			ApplyVisibleSectionOrder(state, visibleOrder);
			return true;
		}
		return false;
	}

	/// <summary>把可见分组的新顺序写回全量顺序表，同时保持当前模式下不可见分组的占位顺序。</summary>
	private static void ApplyVisibleSectionOrder(GenePreviewState state, List<PreviewSection> visibleOrder)
	{
		HashSet<PreviewSection> visibleSet = new(visibleOrder);
		int next = 0;
		List<PreviewSection> fullOrder = state.SectionOrder;
		for (int i = 0; i < fullOrder.Count && next < visibleOrder.Count; i++)
		{
			if (visibleSet.Contains(fullOrder[i]))
			{
				fullOrder[i] = visibleOrder[next++];
			}
		}
		// 分组顺序是跨窗口、跨存档共享的界面偏好：同步写回 Mod 设置，下次打开任意预览宿主都沿用。
		state.PersistSectionOrder();
	}

	private static float MeasureGroup(PreviewSection section, GenePreviewState state, float bodyHeight)
	{
		return PreviewGroup.Measure(section, state.IsSectionCollapsed(section), bodyHeight);
	}

	private static void DrawGroup(Rect groupRect, string title, PreviewSection section, GenePreviewState state,
		float bodyHeight, Action<Rect> drawBody, Func<Rect, float>? drawHeaderRight = null)
	{
		// 与汇总模式共用同一分组控件；拖拽 / 折叠状态仍存于实例级 GenePreviewState，两种模式完全一致。
		PreviewGroupState groupState = new()
		{
			DraggingSection = state.DraggingSection,
			DragActive = state.DragActive,
			DragStartMouse = state.DragStartMouse,
			IsCollapsed = state.IsSectionCollapsed,
			OnToggle = state.ToggleSection
		};
		PreviewGroup.Draw(groupRect, title, section, groupState, bodyHeight, drawBody, drawHeaderRight,
			"Asq_Preview_Group_DragTip".Translate());
		state.DraggingSection = groupState.DraggingSection;
		state.DragActive = groupState.DragActive;
		state.DragStartMouse = groupState.DragStartMouse;
	}

	/// <summary>属性变化分组标题栏右侧的“显示总值”复选框；返回占用宽度。</summary>
	private static float DrawStatsHeaderActions(Rect header, GenePreviewState state, GenePreviewSnapshot? snapshot)
	{
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		string toggleLabel = "Asq_Preview_StatShowTotals".Translate();
		float toggleWidth = Mathf.Min(header.width * 0.55f, MeasureCachedWidth(snapshot, toggleLabel) + 34f);
		Rect toggleRect = new(header.xMax - GroupPadX - toggleWidth, header.yMin + 1f, toggleWidth, GroupHeaderHeight - 2f);
		Widgets.CheckboxLabeled(toggleRect, toggleLabel, ref state.ShowStatTotals);
		if (Mouse.IsOver(toggleRect))
		{
			TooltipHandler.TipRegion(toggleRect, "Asq_Preview_StatTotalsTooltip".Translate());
		}
		Text.Font = oldFont;
		return toggleWidth;
	}

	private static string GetGenesGroupTitle(GenePreviewContext context)
	{
		SelectionSummary selection = context.Selection;
		if (context.IsGeneFarmDelta)
		{
			return "Asq_GeneFarm_GenesSection".Translate();
		}
		if (context.IsTemplatePreview)
		{
			return "Asq_Preview_TemplateGenes".Translate(selection.AllGenes.Count);
		}
		if (context.IsImplant)
		{
			return "Asq_Preview_ImplantGenes".Translate(selection.AllGenes.Count);
		}
		return "Asq_Preview_GenesSection".Translate();
	}

	private static float MeasureSkillsBodyHeight(Pawn pawn)
	{
		int skillCount = pawn.skills?.skills?.Count ?? 0;
		if (skillCount <= 0)
		{
			return 22f;
		}
		int rows = GeneAssemblerDrawUtil.RowCount(skillCount, SkillColumns);
		return rows * SkillRowHeight + Mathf.Max(0, rows - 1) * SkillRowGap;
	}

	private static void DrawSkillsBody(Rect body, Pawn pawn, GenePreviewSnapshot snapshot)
	{
		List<SkillRecord>? skills = pawn.skills?.skills;
		if (skills == null || skills.Count == 0)
		{
			Widgets.Label(new Rect(body.xMin + 2f, body.yMin, Mathf.Max(20f, body.width - 2f), 22f), "Asq_Preview_NoSkills".Translate());
			return;
		}
		float columnW = (body.width - SkillColumnGap) / SkillColumns;
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		float labelWidth = MeasureSkillLabelWidth(skills, snapshot, columnW);
		for (int i = 0; i < skills.Count; i++)
		{
			int rowIndex = i / SkillColumns;
			int col = i % SkillColumns;
			Rect rowRect = new(body.xMin + col * (columnW + SkillColumnGap),
				body.yMin + rowIndex * (SkillRowHeight + SkillRowGap), columnW, SkillRowHeight);
			DrawSkillRow(rowRect, skills[i], i, snapshot, labelWidth);
		}
		Text.Font = oldFont;
	}

	private static float MeasureTraitsBodyHeight(GenePreviewSnapshot snapshot, float width)
	{
		return snapshot.TraitPills.Count > 0 ? MeasureTraitPills(snapshot, width) : 20f;
	}

	private static void DrawTraitsBody(Rect body, GenePreviewSnapshot snapshot, Pawn pawn)
	{
		if (snapshot.TraitPills.Count > 0)
		{
			DrawTraitPills(body, snapshot, pawn);
			return;
		}
		Color old = GUI.color;
		GUI.color = ColoredText.SubtleGrayColor;
		Widgets.Label(new Rect(body.xMin + 2f, body.yMin, Mathf.Max(20f, body.width - 2f), 20f),
			"Asq_Preview_NoTraitChanges".Translate().Truncate(body.width - 2f));
		GUI.color = old;
	}

	private static float MeasureStatsBodyHeight(GenePreviewSnapshot snapshot, bool showTotals)
	{
		float height = 0f;
		List<GenePreviewStats.CapacityChange> capacityChanges = snapshot.CapacityChanges;
		if (capacityChanges.Count > 0)
		{
			height += StatSubTitleHeight;
			for (int i = 0; i < capacityChanges.Count; i++)
			{
				height += CapacityLineCount(capacityChanges[i]) * StatRowHeight;
			}
		}
		height += StatSubTitleHeight;
		height += MeasureStatRowsHeight(snapshot, showTotals);
		if (snapshot.ConditionalChanges.Count > 0)
		{
			height += StatSubTitleHeight + snapshot.ConditionalChanges.Count * StatRowHeight;
		}
		if (snapshot.DamageFactorChanges.Count > 0)
		{
			height += StatSubTitleHeight + snapshot.DamageFactorChanges.Count * StatRowHeight;
		}
		return height;
	}

	private static float MeasureStatRowsHeight(GenePreviewSnapshot snapshot, bool showTotals)
	{
		if (showTotals)
		{
			int totalCount = snapshot.StatTotalChanges?.Count ?? 0;
			return totalCount == 0 ? StatEmptyHeight : totalCount * StatRowHeight;
		}
		List<GenePreviewStats.StatChange> changes = snapshot.StatChanges;
		if (changes.Count == 0)
		{
			return StatEmptyHeight;
		}
		float height = 0f;
		for (int i = 0; i < changes.Count; i++)
		{
			if (changes[i].OffsetChanged)
			{
				height += StatRowHeight;
			}
			if (changes[i].FactorChanged)
			{
				height += StatRowHeight;
			}
		}
		return height;
	}

	private static int CapacityLineCount(GenePreviewStats.CapacityChange change)
	{
		return (change.OffsetChanged ? 1 : 0) + (change.FactorChanged ? 1 : 0) + (change.SetMaxChanged ? 1 : 0);
	}

	private static void DrawStatsBody(Rect inner, GenePreviewSnapshot snapshot, bool showTotals)
	{
		List<GenePreviewStats.StatChange> changes = snapshot.StatChanges;
		List<GenePreviewStats.StatTotalChange>? totalChanges = showTotals ? snapshot.StatTotalChanges : null;
		int displayedCount = showTotals ? totalChanges?.Count ?? 0 : changes.Count;
		float curY = inner.yMin;

		GameFont oldFont = Text.Font;
		Color oldColor = GUI.color;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Font = GameFont.Small;
		GUI.color = Color.white;

		if (snapshot.CapacityChanges.Count > 0)
		{
			DrawCapacityChanges(inner, snapshot, ref curY);
		}

		DrawSummarySubtitle(inner, ref curY, "Asq_StatGroup_Section_Stats".Translate(displayedCount));

		if (displayedCount == 0)
		{
			Text.Font = GameFont.Small;
			Text.Anchor = TextAnchor.MiddleLeft;
			GUI.color = ColoredText.SubtleGrayColor;
			string emptyKey = showTotals ? "Asq_Preview_NoStatTotalsChanges" : "Asq_Preview_NoStatChanges";
			Widgets.Label(new Rect(inner.xMin, curY, inner.width, StatEmptyHeight), emptyKey.Translate());
			GUI.color = Color.white;
			curY += StatEmptyHeight;
		}
		else if (showTotals && totalChanges != null)
		{
			Text.Font = GameFont.Small;
			for (int i = 0; i < totalChanges.Count; i++)
			{
				GenePreviewStats.StatTotalChange change = totalChanges[i];
				Rect entryRect = new(inner.xMin, curY, inner.width, StatRowHeight);
				if (Mouse.IsOver(entryRect))
				{
					Widgets.DrawLightHighlight(entryRect);
				}
				if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(entryRect) || DebugViewSettings.drawTooltipEdges))
				{
					int statIndex = i;
					TooltipHandler.TipRegion(entryRect,
						new TipSignal(() => GetStatTotalTooltip(snapshot, statIndex), StatTotalTipIdBase + statIndex));
				}

				string beforeText = GenePreviewStats.FormatStatValue(change.Stat, change.BeforeValue);
				string afterText = GenePreviewStats.FormatStatValue(change.Stat, change.AfterValue);
				(string plain, string colored) = BuildValueChangeText(beforeText, afterText,
					GenePreviewStats.Direction(change.BeforeValue, change.AfterValue));
				float valueWidth = MeasureCachedWidth(snapshot, plain);
				DrawStatLabel(inner, curY, change.Stat, valueWidth);
				DrawStatValueLine(inner, curY, colored, valueWidth);
				curY += StatRowHeight;
			}
		}
		else
		{
			Text.Font = GameFont.Small;
			for (int i = 0; i < changes.Count; i++)
			{
				GenePreviewStats.StatChange change = changes[i];
				int lineCount = (change.OffsetChanged ? 1 : 0) + (change.FactorChanged ? 1 : 0);
				float entryHeight = lineCount * StatRowHeight;
				Rect entryRect = new(inner.xMin, curY, inner.width, entryHeight);
				if (Mouse.IsOver(entryRect))
				{
					Widgets.DrawLightHighlight(entryRect);
				}
				if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(entryRect) || DebugViewSettings.drawTooltipEdges))
				{
					int statIndex = i;
					TooltipHandler.TipRegion(entryRect,
						new TipSignal(() => GetStatTooltip(snapshot, statIndex), StatTipIdBase + statIndex));
				}

				string offsetPlain = string.Empty;
				string offsetColored = string.Empty;
				float offsetWidth = 0f;
				if (change.OffsetChanged)
				{
					(offsetPlain, offsetColored) = BuildStatValueText(change.Stat, change.OffsetBefore, change.OffsetAfter, false);
					offsetWidth = MeasureCachedWidth(snapshot, offsetPlain);
				}
				string factorPlain = string.Empty;
				string factorColored = string.Empty;
				float factorWidth = 0f;
				if (change.FactorChanged)
				{
					(factorPlain, factorColored) = BuildStatValueText(change.Stat, change.FactorBefore, change.FactorAfter, true);
					factorWidth = MeasureCachedWidth(snapshot, factorPlain);
				}
				DrawStatLabel(inner, curY, change.Stat, Mathf.Max(offsetWidth, factorWidth));

				float lineY = curY;
				if (change.OffsetChanged)
				{
					DrawStatValueLine(inner, lineY, offsetColored, offsetWidth);
					lineY += StatRowHeight;
				}
				if (change.FactorChanged)
				{
					DrawStatValueLine(inner, lineY, factorColored, factorWidth);
				}
				curY += entryHeight;
			}
		}

		if (snapshot.ConditionalChanges.Count > 0)
		{
			DrawSummarySubtitle(inner, ref curY, "Asq_StatGroup_Section_Conditional".Translate(snapshot.ConditionalChanges.Count));
			for (int i = 0; i < snapshot.ConditionalChanges.Count; i++)
			{
				DrawConditionalChangeRow(inner, ref curY, snapshot, i);
			}
		}

		if (snapshot.DamageFactorChanges.Count > 0)
		{
			DrawSummarySubtitle(inner, ref curY, "Asq_StatGroup_Section_Damage".Translate(snapshot.DamageFactorChanges.Count));
			for (int i = 0; i < snapshot.DamageFactorChanges.Count; i++)
			{
				DrawDamageFactorChangeRow(inner, ref curY, snapshot, i);
			}
		}

		Text.Font = oldFont;
		Text.Anchor = oldAnchor;
		GUI.color = oldColor;
	}

	private static void DrawConditionalChangeRow(Rect inner, ref float curY, GenePreviewSnapshot snapshot, int index)
	{
		GenePreviewStats.ConditionalChange change = snapshot.ConditionalChanges[index];
		bool effective = change.Evaluated && change.Applies;
		string condition = change.ConditionLabel.NullOrEmpty()
			? "Asq_Summary_ConditionFallback".Translate()
			: change.ConditionLabel!;
		string statLabel = change.Stat.LabelCap.ToString();
		if (statLabel.NullOrEmpty())
		{
			statLabel = change.Stat.defName;
		}
		string label = statLabel + " · " + condition;
		string effectText = GenePreviewStats.FormatConditionalEffect(change.Stat, change.Offset, change.Factor);
		string noneText = "Asq_Preview_StatNone".Translate();
		string beforeText;
		string afterText;
		int direction;
		if (change.Added)
		{
			beforeText = noneText;
			afterText = effectText;
			direction = GenePreviewStats.ConditionalNetDirection(change.Offset, change.Factor);
		}
		else
		{
			beforeText = effectText;
			afterText = noneText;
			direction = -GenePreviewStats.ConditionalNetDirection(change.Offset, change.Factor);
		}

		string plain;
		string colored;
		if (effective)
		{
			(plain, colored) = BuildValueChangeText(beforeText, afterText, direction);
		}
		else
		{
			plain = beforeText + " → " + afterText;
			colored = plain.Colorize(ColoredText.SubtleGrayColor);
		}

		Rect row = new(inner.xMin, curY, inner.width, StatRowHeight);
		if (Mouse.IsOver(row))
		{
			Widgets.DrawLightHighlight(row);
		}
		if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(row) || DebugViewSettings.drawTooltipEdges))
		{
			int changeIndex = index;
			TooltipHandler.TipRegion(row,
				new TipSignal(() => GetConditionalChangeTooltip(snapshot, changeIndex), ConditionalChangeTipIdBase + changeIndex));
		}
		float valueWidth = MeasureCachedWidth(snapshot, plain);
		DrawRowLabel(inner, curY, label, valueWidth, effective ? Color.white : ColoredText.SubtleGrayColor);
		DrawStatValueLine(inner, curY, colored, valueWidth);
		curY += StatRowHeight;
	}

	private static void DrawDamageFactorChangeRow(Rect inner, ref float curY, GenePreviewSnapshot snapshot, int index)
	{
		GenePreviewStats.DamageFactorChange change = snapshot.DamageFactorChanges[index];
		string label = change.Damage.LabelCap.ToString();
		if (label.NullOrEmpty())
		{
			label = change.Damage.defName;
		}
		string beforeText = GeneEffectFormatting.FormatDamageFactor(change.FactorBefore);
		string afterText = GeneEffectFormatting.FormatDamageFactor(change.FactorAfter);
		(string plain, string colored) = BuildValueChangeText(beforeText, afterText,
			GeneEffectFormatting.Direction(change.FactorBefore, change.FactorAfter));

		Rect row = new(inner.xMin, curY, inner.width, StatRowHeight);
		if (Mouse.IsOver(row))
		{
			Widgets.DrawLightHighlight(row);
		}
		if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(row) || DebugViewSettings.drawTooltipEdges))
		{
			int changeIndex = index;
			TooltipHandler.TipRegion(row,
				new TipSignal(() => GetDamageFactorChangeTooltip(snapshot, changeIndex), DamageFactorChangeTipIdBase + changeIndex));
		}
		float valueWidth = MeasureCachedWidth(snapshot, plain);
		DrawRowLabel(inner, curY, label, valueWidth, Color.white);
		DrawStatValueLine(inner, curY, colored, valueWidth);
		curY += StatRowHeight;
	}

	private static string GetConditionalChangeTooltip(GenePreviewSnapshot snapshot, int index)
	{
		if (index < 0 || index >= snapshot.ConditionalChanges.Count || index >= snapshot.ConditionalTooltips.Length)
		{
			return string.Empty;
		}
		string? cached = snapshot.ConditionalTooltips[index];
		if (cached == null)
		{
			cached = GenePreviewTooltip.BuildConditionalChangeTooltip(snapshot.ConditionalChanges[index]);
			snapshot.ConditionalTooltips[index] = cached;
		}
		return cached;
	}

	private static string GetDamageFactorChangeTooltip(GenePreviewSnapshot snapshot, int index)
	{
		if (index < 0 || index >= snapshot.DamageFactorChanges.Count || index >= snapshot.DamageFactorTooltips.Length)
		{
			return string.Empty;
		}
		string? cached = snapshot.DamageFactorTooltips[index];
		if (cached == null)
		{
			cached = GenePreviewTooltip.BuildDamageFactorChangeTooltip(snapshot.DamageFactorChanges[index]);
			snapshot.DamageFactorTooltips[index] = cached;
		}
		return cached;
	}

	private static void DrawAbilityChangesBody(Rect inner, GenePreviewSnapshot snapshot)
	{
		float curY = inner.yMin;
		GameFont oldFont = Text.Font;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Small;
		if (snapshot.AbilityChanges.Count == 0)
		{
			GUI.color = ColoredText.SubtleGrayColor;
			Widgets.Label(new Rect(inner.xMin, curY, inner.width, PreviewWidgetConsts.EmptyLineHeight),
				"Asq_Preview_Empty_Abilities".Translate());
			GUI.color = oldColor;
			Text.Font = oldFont;
			return;
		}

		for (int i = 0; i < snapshot.AbilityChanges.Count; i++)
		{
			GenePreviewStats.AbilityChange change = snapshot.AbilityChanges[i];
			if (change.SourceLabel == null)
			{
				change.SourceLabel = string.Join(", ", change.Sources.Select(gene => gene.LabelCap.ToString()));
			}
			string valueText = (change.Added ? "Asq_Preview_AbilityGained" : "Asq_Preview_AbilityLost")
				.Translate(change.SourceLabel);
			Color valueColor = change.Added ? SkillValueUp : SkillValueDown;
			string label = change.Ability.LabelCap.ToString();
			if (label.NullOrEmpty())
			{
				label = change.Ability.defName;
			}

			Rect row = new(inner.xMin, curY, inner.width, StatRowHeight);
			if (Mouse.IsOver(row))
			{
				Widgets.DrawLightHighlight(row);
			}
			if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(row) || DebugViewSettings.drawTooltipEdges))
			{
				int changeIndex = i;
				TooltipHandler.TipRegion(row,
					new TipSignal(() => GetAbilityChangeTooltip(snapshot, changeIndex), AbilityChangeTipIdBase + changeIndex));
			}
			float valueWidth = MeasureCachedWidth(snapshot, valueText);
			DrawRowLabel(inner, curY, label, valueWidth, Color.white);
			DrawStatValueLine(inner, curY, valueText.Colorize(valueColor), valueWidth);
			curY += StatRowHeight;
		}
		GUI.color = oldColor;
		Text.Font = oldFont;
	}

	private static string GetAbilityChangeTooltip(GenePreviewSnapshot snapshot, int index)
	{
		if (index < 0 || index >= snapshot.AbilityChanges.Count || index >= snapshot.AbilityChangeTooltips.Length)
		{
			return string.Empty;
		}
		string? cached = snapshot.AbilityChangeTooltips[index];
		if (cached == null)
		{
			cached = GenePreviewTooltip.BuildAbilityChangeTooltip(snapshot.AbilityChanges[index]);
			snapshot.AbilityChangeTooltips[index] = cached;
		}
		return cached;
	}

	/// <summary>F-04：对比模式情绪 / 想法变化行（获得 / 失去想法，或开始 / 不再消除想法）。</summary>
	private static void DrawThoughtChangesBody(Rect inner, GenePreviewSnapshot snapshot)
	{
		float curY = inner.yMin;
		GameFont oldFont = Text.Font;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Small;
		if (snapshot.ThoughtChanges.Count == 0)
		{
			GUI.color = ColoredText.SubtleGrayColor;
			Widgets.Label(new Rect(inner.xMin, curY, inner.width, PreviewWidgetConsts.EmptyLineHeight),
				"Asq_Preview_Empty_Thoughts".Translate());
			GUI.color = oldColor;
			Text.Font = oldFont;
			return;
		}

		for (int i = 0; i < snapshot.ThoughtChanges.Count; i++)
		{
			GenePreviewStats.ThoughtChange change = snapshot.ThoughtChanges[i];
			string valueText;
			if (change.Kind == ThoughtEffectKind.Granted)
			{
				valueText = (change.Added ? "Asq_Preview_ThoughtGained" : "Asq_Preview_ThoughtLost")
					.Translate(change.MoodText);
			}
			else
			{
				valueText = (change.Added ? "Asq_Preview_ThoughtNullified" : "Asq_Preview_ThoughtNoLongerNullified")
					.Translate(change.MoodText);
			}
			Color valueColor = change.Added ? SkillValueUp : SkillValueDown;

			Rect row = new(inner.xMin, curY, inner.width, StatRowHeight);
			if (Mouse.IsOver(row))
			{
				Widgets.DrawLightHighlight(row);
			}
			if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(row) || DebugViewSettings.drawTooltipEdges))
			{
				int changeIndex = i;
				TooltipHandler.TipRegion(row,
					new TipSignal(() => GetThoughtChangeTooltip(snapshot, changeIndex), ThoughtChangeTipIdBase + changeIndex));
			}
			float valueWidth = MeasureCachedWidth(snapshot, valueText);
			DrawRowLabel(inner, curY, change.Label, valueWidth, Color.white);
			DrawStatValueLine(inner, curY, valueText.Colorize(valueColor), valueWidth);
			curY += StatRowHeight;
		}
		GUI.color = oldColor;
		Text.Font = oldFont;
	}

	private static string GetThoughtChangeTooltip(GenePreviewSnapshot snapshot, int index)
	{
		if (index < 0 || index >= snapshot.ThoughtChanges.Count || index >= snapshot.ThoughtChangeTooltips.Length)
		{
			return string.Empty;
		}
		string? cached = snapshot.ThoughtChangeTooltips[index];
		if (cached == null)
		{
			cached = GenePreviewTooltip.BuildThoughtChangeTooltip(snapshot.ThoughtChanges[index]);
			snapshot.ThoughtChangeTooltips[index] = cached;
		}
		return cached;
	}

	// ------------------------------------------------------------ P3-08 对比“其他效果”

	private const int OtherChangeTipIdBase = 798300;

	private static bool IsOtherChangeVisible(GenePreviewStats.OtherChange change, bool includeAppearance)
	{
		return includeAppearance || change.Group != OtherEffectGroup.AppearanceDeclaration;
	}

	private static int CountVisibleOtherChanges(GenePreviewSnapshot snapshot, bool includeAppearance)
	{
		int count = 0;
		for (int i = 0; i < snapshot.OtherChanges.Count; i++)
		{
			if (IsOtherChangeVisible(snapshot.OtherChanges[i], includeAppearance))
			{
				count++;
			}
		}
		return count;
	}

	private static int CountVisibleOtherChanges(GenePreviewSnapshot snapshot, OtherEffectGroup group, bool includeAppearance)
	{
		if (!includeAppearance && group == OtherEffectGroup.AppearanceDeclaration)
		{
			return 0;
		}
		int count = 0;
		for (int i = 0; i < snapshot.OtherChanges.Count; i++)
		{
			if (snapshot.OtherChanges[i].Group == group)
			{
				count++;
			}
		}
		return count;
	}

	private static float MeasureOtherChangesBody(GenePreviewSnapshot snapshot, bool includeAppearance)
	{
		if (CountVisibleOtherChanges(snapshot, includeAppearance) == 0)
		{
			return PreviewWidgetConsts.EmptyLineHeight;
		}
		float height = 0f;
		for (int g = 0; g < OtherEffectRules.GroupOrder.Count; g++)
		{
			OtherEffectGroup group = OtherEffectRules.GroupOrder[g];
			int count = CountVisibleOtherChanges(snapshot, group, includeAppearance);
			if (count > 0)
			{
				height += StatSubTitleHeight + count * StatRowHeight;
			}
		}
		return height;
	}

	private static void DrawOtherChangesBody(Rect inner, GenePreviewSnapshot snapshot, bool includeAppearance)
	{
		float curY = inner.yMin;
		GameFont oldFont = Text.Font;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Small;
		if (CountVisibleOtherChanges(snapshot, includeAppearance) == 0)
		{
			GUI.color = ColoredText.SubtleGrayColor;
			Widgets.Label(new Rect(inner.xMin, curY, inner.width, PreviewWidgetConsts.EmptyLineHeight),
				"Asq_Preview_Empty_OtherEffects".Translate());
			GUI.color = oldColor;
			Text.Font = oldFont;
			return;
		}
		for (int g = 0; g < OtherEffectRules.GroupOrder.Count; g++)
		{
			OtherEffectGroup group = OtherEffectRules.GroupOrder[g];
			int count = CountVisibleOtherChanges(snapshot, group, includeAppearance);
			if (count == 0)
			{
				continue;
			}
			DrawSummarySubtitle(inner, ref curY, OtherEffectRules.GroupTitle(group, count));
			for (int i = 0; i < snapshot.OtherChanges.Count; i++)
			{
				GenePreviewStats.OtherChange change = snapshot.OtherChanges[i];
				if (change.Group != group || !IsOtherChangeVisible(change, includeAppearance))
				{
					continue;
				}
				(string plain, string colored) = BuildOtherChangeText(inner, snapshot, change);

				Rect row = new(inner.xMin, curY, inner.width, StatRowHeight);
				if (Mouse.IsOver(row))
				{
					Widgets.DrawLightHighlight(row);
				}
				if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(row) || DebugViewSettings.drawTooltipEdges))
				{
					string tip = change.Tooltip;
					if (!tip.NullOrEmpty())
					{
						TooltipHandler.TipRegion(row, new TipSignal(() => tip, OtherChangeTipIdBase + i));
					}
				}
				float valueWidth = MeasureCachedWidth(snapshot, plain);
				DrawRowLabel(inner, curY, change.Label, valueWidth, Color.white);
				DrawStatValueLine(inner, curY, colored, valueWidth);
				curY += StatRowHeight;
			}
		}
		GUI.color = oldColor;
		Text.Font = oldFont;
	}

	/// <summary>
	/// 对比“其他效果”行的值文本：按“保留标签最小宽度后的剩余行宽”截断前后两段，
	/// 避免长值向左溢出挤掉标签；完整前后文本由 tooltip 保留。
	/// </summary>
	private static (string Plain, string Colored) BuildOtherChangeText(Rect inner, GenePreviewSnapshot snapshot,
		GenePreviewStats.OtherChange change)
	{
		string before = change.BeforeText ?? string.Empty;
		string after = change.AfterText ?? string.Empty;
		const string arrow = " → ";
		string glyph = change.Direction > 0 ? "▲" : (change.Direction < 0 ? "▼" : string.Empty);
		string suffix = glyph.NullOrEmpty() ? string.Empty : " " + glyph;
		float reservedLabel = Mathf.Min(inner.width * 0.40f, 160f);
		float maxValueWidth = Mathf.Max(40f, inner.width - reservedLabel - StatLabelGap);
		if (MeasureCachedWidth(snapshot, before + arrow + after + suffix) > maxValueWidth)
		{
			float available = Mathf.Max(8f, maxValueWidth - MeasureCachedWidth(snapshot, arrow + suffix));
			float beforeWidth = MeasureCachedWidth(snapshot, before);
			float afterWidth = MeasureCachedWidth(snapshot, after);
			float beforeAlloc;
			float afterAlloc;
			if (beforeWidth <= available * 0.5f)
			{
				beforeAlloc = beforeWidth;
				afterAlloc = available - beforeWidth;
			}
			else if (afterWidth <= available * 0.5f)
			{
				afterAlloc = afterWidth;
				beforeAlloc = available - afterWidth;
			}
			else
			{
				beforeAlloc = available * 0.5f;
				afterAlloc = available * 0.5f;
			}
			before = TruncateOtherText(snapshot, before, beforeAlloc);
			after = TruncateOtherText(snapshot, after, afterAlloc);
		}

		if (!change.UseWarningColor)
		{
			return BuildValueChangeText(before, after, change.Direction);
		}
		string plain = before + arrow + after + suffix;
		Color afterColor = change.Direction > 0 ? GeneAssemblerDrawUtil.WarnColor : SkillValueUp;
		string colored = before.Colorize(StatValueOldColor) + arrow
			+ after.Colorize(afterColor)
			+ (glyph.NullOrEmpty() ? string.Empty : " " + glyph.Colorize(afterColor));
		return (plain, colored);
	}

	private static string TruncateOtherText(GenePreviewSnapshot snapshot, string text, float width)
	{
		if (text.NullOrEmpty() || width <= 0f)
		{
			return string.Empty;
		}
		if (MeasureCachedWidth(snapshot, text) <= width)
		{
			return text;
		}
		return RichTextUtil.TruncateRich(text, width, snapshot.RichTextTruncation);
	}

	private static void DrawCapacityChanges(Rect inner, GenePreviewSnapshot snapshot, ref float curY)
	{
		List<GenePreviewStats.CapacityChange> capacityChanges = snapshot.CapacityChanges;
		if (capacityChanges.Count == 0)
		{
			return;
		}

		DrawSummarySubtitle(inner, ref curY, "Asq_StatGroup_Section_Capacities".Translate(capacityChanges.Count));

		Pawn? pawn = snapshot.Pawn;
		for (int i = 0; i < capacityChanges.Count; i++)
		{
			GenePreviewStats.CapacityChange change = capacityChanges[i];
			int lineCount = CapacityLineCount(change);
			float entryHeight = lineCount * StatRowHeight;
			Rect entryRect = new(inner.xMin, curY, inner.width, entryHeight);
			if (Mouse.IsOver(entryRect))
			{
				Widgets.DrawLightHighlight(entryRect);
			}
			if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(entryRect) || DebugViewSettings.drawTooltipEdges))
			{
				int capacityIndex = i;
				TooltipHandler.TipRegion(entryRect,
					new TipSignal(() => GetCapacityTooltip(snapshot, capacityIndex), CapacityTipIdBase + capacityIndex));
			}

			string offsetPlain = string.Empty;
			string offsetColored = string.Empty;
			float offsetWidth = 0f;
			if (change.OffsetChanged)
			{
				(offsetPlain, offsetColored) = BuildCapacityValueText(change.OffsetBefore, change.OffsetAfter, false);
				offsetWidth = MeasureCachedWidth(snapshot, offsetPlain);
			}
			string factorPlain = string.Empty;
			string factorColored = string.Empty;
			float factorWidth = 0f;
			if (change.FactorChanged)
			{
				(factorPlain, factorColored) = BuildCapacityValueText(change.FactorBefore, change.FactorAfter, true);
				factorWidth = MeasureCachedWidth(snapshot, factorPlain);
			}
			string setMaxPlain = string.Empty;
			string setMaxColored = string.Empty;
			float setMaxWidth = 0f;
			if (change.SetMaxChanged)
			{
				(setMaxPlain, setMaxColored) = BuildCapacitySetMaxText(change.SetMaxBefore, change.SetMaxAfter);
				setMaxWidth = MeasureCachedWidth(snapshot, setMaxPlain);
			}

			float valueWidth = Mathf.Max(offsetWidth, Mathf.Max(factorWidth, setMaxWidth));
			DrawCapacityLabel(inner, curY, change.Capacity, pawn, valueWidth);

			float lineY = curY;
			if (change.OffsetChanged)
			{
				DrawStatValueLine(inner, lineY, offsetColored, offsetWidth);
				lineY += StatRowHeight;
			}
			if (change.FactorChanged)
			{
				DrawStatValueLine(inner, lineY, factorColored, factorWidth);
				lineY += StatRowHeight;
			}
			if (change.SetMaxChanged)
			{
				DrawStatValueLine(inner, lineY, setMaxColored, setMaxWidth);
			}
			curY += entryHeight;
		}
	}

	private static void DrawCapacityLabel(Rect inner, float y, PawnCapacityDef capacity, Pawn? pawn, float valueWidth)
	{
		float labelWidth = Mathf.Max(0f, inner.width - valueWidth - StatLabelGap);
		string label = pawn != null ? capacity.GetLabelFor(pawn) : capacity.label;
		if (label.NullOrEmpty())
		{
			label = capacity.label;
		}
		if (label.NullOrEmpty())
		{
			label = capacity.defName;
		}
		Text.Anchor = TextAnchor.MiddleLeft;
		GUI.color = Color.white;
		Widgets.Label(new Rect(inner.xMin, y, labelWidth, StatRowHeight),
			label.CapitalizeFirst().Truncate(labelWidth));
	}

	private static (string Plain, string Colored) BuildCapacityValueText(float before, float after, bool factor)
	{
		string beforeText = factor
			? GenePreviewStats.FormatCapacityFactor(before)
			: GenePreviewStats.FormatCapacityOffset(before);
		string afterText = factor
			? GenePreviewStats.FormatCapacityFactor(after)
			: GenePreviewStats.FormatCapacityOffset(after);
		return BuildValueChangeText(beforeText, afterText, GenePreviewStats.Direction(before, after));
	}

	private static (string Plain, string Colored) BuildCapacitySetMaxText(float before, float after)
	{
		string beforeText = GenePreviewStats.FormatCapacitySetMax(before);
		string afterText = GenePreviewStats.FormatCapacitySetMax(after);
		return BuildValueChangeText(beforeText, afterText, GenePreviewStats.Direction(before, after));
	}

	private static string GetCapacityTooltip(GenePreviewSnapshot snapshot, int capacityIndex)
	{
		List<GenePreviewStats.CapacityChange> capacityChanges = snapshot.CapacityChanges;
		if (capacityIndex < 0 || capacityIndex >= capacityChanges.Count)
		{
			return string.Empty;
		}
		GenePreviewStats.CapacityChange change = capacityChanges[capacityIndex];
		if (change.Tooltip == null)
		{
			change.Tooltip = GenePreviewTooltip.BuildCapacityChangeTooltip(change);
		}
		return change.Tooltip;
	}

	private static void DrawStatLabel(Rect inner, float y, StatDef stat, float valueWidth)
	{
		string label = stat.LabelCap.ToString();
		if (label.NullOrEmpty())
		{
			label = stat.defName;
		}
		DrawRowLabel(inner, y, label, valueWidth, Color.white);
	}

	/// <summary>对比 / 汇总共用的左侧标签绘制（Small、MiddleLeft、右侧按数值宽度让位、截断）。</summary>
	private static void DrawRowLabel(Rect inner, float y, string label, float valueWidth, Color color)
	{
		float labelWidth = Mathf.Max(0f, inner.width - valueWidth - StatLabelGap);
		TextAnchor oldAnchor = Text.Anchor;
		Text.Anchor = TextAnchor.MiddleLeft;
		GUI.color = color;
		Widgets.Label(new Rect(inner.xMin, y, labelWidth, StatRowHeight), (label ?? string.Empty).Truncate(labelWidth));
		Text.Anchor = oldAnchor;
	}

	private static (string Plain, string Colored) BuildStatValueText(StatDef stat, float before, float after, bool factor)
	{
		string beforeText = factor
			? GenePreviewStats.FormatFactor(stat, before)
			: GenePreviewStats.FormatOffset(stat, before);
		string afterText = factor
			? GenePreviewStats.FormatFactor(stat, after)
			: GenePreviewStats.FormatOffset(stat, after);
		return BuildValueChangeText(beforeText, afterText, GenePreviewStats.Direction(before, after));
	}

	private static (string Plain, string Colored) BuildValueChangeText(string beforeText, string afterText, int direction)
	{
		string glyph = direction > 0 ? "▲" : direction < 0 ? "▼" : string.Empty;
		string suffix = glyph.NullOrEmpty() ? string.Empty : " " + glyph;
		string plain = beforeText + " → " + afterText + suffix;
		Color afterColor = direction > 0 ? StatValueUpColor : direction < 0 ? StatValueDownColor : StatValueChangeColor;
		string colored = beforeText.Colorize(StatValueOldColor) + " → "
			+ afterText.Colorize(afterColor)
			+ (glyph.NullOrEmpty() ? string.Empty : " " + glyph.Colorize(afterColor));
		return (plain, colored);
	}

	private static void DrawStatValueLine(Rect rowRect, float y, string colored, float width)
	{
		Rect valueRect = new(rowRect.xMax - width, y, width, StatRowHeight);
		TextAnchor oldAnchor = Text.Anchor;
		Text.Anchor = TextAnchor.MiddleRight;
		GUI.color = Color.white;
		Widgets.Label(valueRect, colored);
		Text.Anchor = oldAnchor;
	}

	private static string GetStatTooltip(GenePreviewSnapshot snapshot, int statIndex)
	{
		if (statIndex < 0 || statIndex >= snapshot.StatChanges.Count || statIndex >= snapshot.StatTooltips.Length)
		{
			return string.Empty;
		}
		string? cached = snapshot.StatTooltips[statIndex];
		if (cached == null)
		{
			cached = GenePreviewTooltip.BuildStatChangeTooltip(snapshot.StatChanges[statIndex]);
			snapshot.StatTooltips[statIndex] = cached;
		}
		return cached;
	}

	private static string GetStatTotalTooltip(GenePreviewSnapshot snapshot, int statIndex)
	{
		List<GenePreviewStats.StatTotalChange>? totalChanges = snapshot.StatTotalChanges;
		if (totalChanges == null || statIndex < 0 || statIndex >= totalChanges.Count)
		{
			return string.Empty;
		}
		GenePreviewStats.StatTotalChange change = totalChanges[statIndex];
		if (change.Tooltip == null)
		{
			change.Tooltip = GenePreviewTooltip.BuildStatTotalTooltip(change);
		}
		return change.Tooltip;
	}

	private static string GetSkillTooltip(GenePreviewSnapshot snapshot, int skillIndex)
	{
		if (snapshot.Pawn?.skills == null || skillIndex < 0)
		{
			return string.Empty;
		}
		List<SkillRecord> skills = snapshot.Pawn.skills.skills;
		if (skillIndex >= skills.Count || skillIndex >= snapshot.SkillTooltips.Length)
		{
			return string.Empty;
		}
		string? cached = snapshot.SkillTooltips[skillIndex];
		if (cached == null)
		{
			cached = GenePreviewTooltip.BuildSkillTooltip(skills[skillIndex], snapshot.Pawn, snapshot.Sim);
			snapshot.SkillTooltips[skillIndex] = cached;
		}
		return cached;
	}

	private static string GetTraitTooltip(GenePreviewSnapshot snapshot, int pillIndex, Pawn pawn)
	{
		if (pillIndex < 0 || pillIndex >= snapshot.TraitPills.Count)
		{
			return string.Empty;
		}
		string? cached = snapshot.TraitTooltips[pillIndex];
		if (cached == null)
		{
			cached = GenePreviewTooltip.BuildTraitPillTooltip(snapshot.TraitPills[pillIndex], pawn);
			snapshot.TraitTooltips[pillIndex] = cached;
		}
		return cached;
	}

	private static (string Label, float Width) GetSkillLabelEntry(GenePreviewSnapshot snapshot, SkillDef def)
	{
		if (snapshot.SkillCache.TryGetValue(def, out var entry) && entry.Width > 0f)
		{
			return entry;
		}
		string label = def.skillLabel.CapitalizeFirst();
		entry = (label, Text.CalcSize(label).x);
		snapshot.SkillCache[def] = entry;
		return entry;
	}

	/// <summary>按当前技能名计算统一名称列宽，并把剩余宽度尽量留给等级条。</summary>
	private static float MeasureSkillLabelWidth(List<SkillRecord> skills, GenePreviewSnapshot snapshot, float columnWidth)
	{
		float fixedWidth = SkillRowPadX * 2f + SkillLabelIconGap + SkillIconSize + SkillIconBarGap + SkillBarMinWidth;
		float labelCap = Mathf.Min(SkillLabelMaxWidth, Mathf.Max(24f, columnWidth - fixedWidth));
		float labelFloor = Mathf.Min(SkillLabelMinWidth, labelCap);
		float widest = 0f;
		for (int i = 0; i < skills.Count; i++)
		{
			SkillRecord? skill = skills[i];
			if (skill?.def == null)
			{
				continue;
			}
			float width = GetSkillLabelEntry(snapshot, skill.def).Width;
			if (width > widest)
			{
				widest = width;
			}
		}
		return Mathf.Clamp(widest, labelFloor, labelCap);
	}

	private static void DrawSkillBar(Rect rect, int currentLevel, int previewLevel)
	{
		Widgets.DrawBoxSolid(rect, SkillBarTrackColor);
		if (previewLevel < 0)
		{
			// 负等级（如汇总适性减益）：用绝对值的红色条从左端起绘制，与正等级上升的绿色条对称。
			float negativePct = Mathf.Clamp01(-previewLevel / 20f);
			if (negativePct > 0f)
			{
				Widgets.DrawBoxSolid(new Rect(rect.x, rect.y, rect.width * negativePct, rect.height), SkillBarLossColor);
			}
			Color negativeOldColor = GUI.color;
			GUI.color = SkillBarOutlineColor;
			Widgets.DrawBox(rect, 1);
			GUI.color = negativeOldColor;
			return;
		}
		float currentPct = Mathf.Clamp01(currentLevel / 20f);
		float previewPct = Mathf.Clamp01(previewLevel / 20f);
		float basePct = Mathf.Min(currentPct, previewPct);
		if (basePct > 0f)
		{
			Widgets.DrawBoxSolid(new Rect(rect.x, rect.y, rect.width * basePct, rect.height), SkillBarFillColor);
		}
		if (previewPct > currentPct)
		{
			Widgets.DrawBoxSolid(new Rect(rect.x + rect.width * currentPct, rect.y,
				rect.width * (previewPct - currentPct), rect.height), SkillBarGainColor);
		}
		else if (previewPct < currentPct)
		{
			// 下降时把“将失去的等级”画在预览终点之后的轨道上，并用细线标出新的终点。
			Widgets.DrawBoxSolid(new Rect(rect.x + rect.width * previewPct, rect.y,
				rect.width * (currentPct - previewPct), rect.height), SkillBarLossColor);
			Widgets.DrawBoxSolid(new Rect(rect.x + rect.width * previewPct, rect.y, 1f, rect.height), SkillBarPreviewMarkerColor);
		}
		Color oldColor = GUI.color;
		GUI.color = SkillBarOutlineColor;
		Widgets.DrawBox(rect, 1);
		GUI.color = oldColor;
	}

	private static void DrawPassionTileMark(Rect iconRect, string mark, Color color)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Tiny;
		Text.Anchor = TextAnchor.MiddleCenter;
		GUI.color = color;
		Widgets.Label(iconRect, mark);
		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
	}

	private static void DrawSkillRow(Rect row, SkillRecord skill, int skillIndex, GenePreviewSnapshot snapshot, float labelWidth)
	{
		(string label, _) = GetSkillLabelEntry(snapshot, skill.def);
		bool disabled = skill.PermanentlyDisabled || skill.TotallyDisabled;
		Texture2D? passionIcon = null;
		string? tileMark = null;
		Color tileMarkColor = Color.white;
		bool tileHighlight = false;
		Color tileBg = Color.clear;
		Color tileBorder = Color.clear;
		int barCurrent = 0;
		int barPreview = 0;
		string barText;
		Color barTextColor;
		if (disabled)
		{
			barText = "-";
			barTextColor = SkillValueDisabledColor;
		}
		else
		{
			PassionPreview? passionPreview = snapshot.GetPassionPreview(skill.def);
			bool passionChanged = passionPreview != null && passionPreview.Changed;
			Passion shownPassion = passionPreview != null ? passionPreview.After : skill.passion;
			if (passionChanged)
			{
				bool comparableUp = passionPreview!.TryGetComparableDirection(out bool up);
				tileHighlight = true;
				tileBg = comparableUp ? (up ? PassionUpBg : PassionDownBg) : PassionOtherBg;
				tileBorder = comparableUp ? (up ? PassionUpBorder : PassionDownBorder) : PassionOtherBorder;
			}
			if (shownPassion != Passion.None)
			{
				passionIcon = GetPassionIcon(shownPassion);
				if (passionIcon == null && passionChanged)
				{
					tileMark = "?";
					tileMarkColor = PassionLostMarkColor;
				}
			}
			else if (passionChanged)
			{
				// 预览后兴趣降为无：图标位保留红/黄底，中央画“×”表示将失去兴趣。
				tileMark = "×";
				tileMarkColor = PassionLostMarkColor;
			}

			int aptitude = snapshot.GetAptitude(skill.def);
			barCurrent = skill.Level;
			barPreview = GenePreviewTooltip.PreviewSkillLevel(skill, aptitude);
			if (barPreview > barCurrent)
			{
				barTextColor = SkillValueUp;
				barText = "▲" + barPreview;
			}
			else if (barPreview < barCurrent)
			{
				barTextColor = SkillValueDown;
				barText = "▼" + barPreview;
			}
			else
			{
				barTextColor = Color.white;
				barText = barPreview.ToString();
			}
		}

		DrawSkillRowCore(row, labelWidth, label, disabled, passionIcon, tileMark, tileMarkColor, tileHighlight, tileBg, tileBorder,
			barCurrent, barPreview, barText, barTextColor);

		if (snapshot.Pawn != null && GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(row) || DebugViewSettings.drawTooltipEdges))
		{
			int index = skillIndex;
			TooltipHandler.TipRegion(row, new TipSignal(() => GetSkillTooltip(snapshot, index), SkillTipIdBase + index));
		}
	}

	/// <summary>
	/// 对比 / 汇总共用的技能行绘制：悬停高亮 + 名称列 + 兴趣图标瓦片（可带高亮底/标记）+ 等级条 + 条内文本。
	/// 参数由调用方按数据来源（Pawn 技能记录 / 汇总适性与兴趣声明）装配，绘制与交互完全一致。
	/// </summary>
	private static void DrawSkillRowCore(Rect row, float labelWidth, string label, bool disabled,
		Texture2D? icon, string? tileMark, Color tileMarkColor, bool tileHighlight, Color tileBg, Color tileBorder,
		int barCurrent, int barPreview, string barText, Color barTextColor)
	{
		if (Mouse.IsOver(row))
		{
			Widgets.DrawLightHighlight(row);
		}

		Rect labelRect = new(row.xMin + SkillRowPadX, row.y, labelWidth, row.height);
		Rect iconRect = new(labelRect.xMax + SkillLabelIconGap,
			row.y + (row.height - SkillIconSize) / 2f, SkillIconSize, SkillIconSize);
		float barX = iconRect.xMax + SkillIconBarGap;
		Rect barRect = new(barX, row.y + (row.height - SkillBarHeight) / 2f,
			Mathf.Max(0f, row.xMax - SkillRowPadX - barX), SkillBarHeight);

		Color oldColor = GUI.color;
		TextAnchor oldAnchor = Text.Anchor;

		GUI.color = disabled ? SkillLabelDisabledColor : Color.white;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(labelRect, (label ?? string.Empty).Truncate(labelRect.width));

		if (!disabled)
		{
			if (tileHighlight)
			{
				Color oldTileColor = GUI.color;
				GUI.color = tileBg;
				GUI.DrawTexture(iconRect, BaseContent.WhiteTex);
				GUI.color = tileBorder;
				Widgets.DrawBox(iconRect, 1);
				GUI.color = oldTileColor;
			}

			GUI.color = Color.white;
			if (icon != null)
			{
				GUI.DrawTexture(iconRect, icon);
			}
			if (!NullOrEmptyMark(tileMark))
			{
				DrawPassionTileMark(iconRect, tileMark!, tileMarkColor);
			}

			DrawSkillBar(barRect, barCurrent, barPreview);
		}

		Rect levelRect = new(barRect.x + SkillBarTextInset, row.y,
			Mathf.Max(0f, barRect.width - SkillBarTextInset), row.height);
		Text.Anchor = TextAnchor.MiddleLeft;
		GUI.color = barTextColor;
		Widgets.Label(levelRect, (barText ?? string.Empty).Truncate(levelRect.width));
		Text.Anchor = oldAnchor;
		GUI.color = oldColor;
	}

	private static bool NullOrEmptyMark(string? mark)
	{
		return string.IsNullOrEmpty(mark);
	}

	private static string GetTraitPillLabel(GenePreviewSnapshot snapshot, int index)
	{
		if (snapshot.TraitPillLabels[index] == null)
		{
			snapshot.TraitPillLabels[index] = TraitPillLabel(snapshot.TraitPills[index]);
		}
		return snapshot.TraitPillLabels[index]!;
	}

	private static Vector2 GetTraitPillSize(GenePreviewSnapshot snapshot, int index, string label)
	{
		Vector2? cached = snapshot.TraitPillSizes[index];
		if (cached == null)
		{
			cached = Text.CalcSize(label);
			snapshot.TraitPillSizes[index] = cached;
		}
		return cached.Value;
	}

	private static float MeasureTraitPills(GenePreviewSnapshot snapshot, float width)
	{
		List<GenePreviewTraits.TraitPillModel> pills = snapshot.TraitPills;
		if (pills.Count == 0)
		{
			return 0f;
		}
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		float x = 0f;
		float y = 0f;
		float maxY = 0f;
		for (int i = 0; i < pills.Count; i++)
		{
			string label = GetTraitPillLabel(snapshot, i);
			Vector2 size = GetTraitPillSize(snapshot, i, label);
			float pillWidth = Mathf.Min(width, size.x + 16f);
			float pillHeight = Mathf.Max(22f, size.y + 4f);
			if (x > 0f && x + pillWidth > width)
			{
				x = 0f;
				y += pillHeight + 4f;
			}
			maxY = Mathf.Max(maxY, y + pillHeight);
			x += pillWidth + 4f;
		}
		Text.Font = oldFont;
		return maxY + 6f;
	}

	private static void DrawTraitPills(Rect area, GenePreviewSnapshot snapshot, Pawn pawn)
	{
		List<GenePreviewTraits.TraitPillModel> pills = snapshot.TraitPills;
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		TextAnchor oldAnchor = Text.Anchor;
		float width = area.width;
		float x = area.xMin;
		float y = area.yMin;
		for (int i = 0; i < pills.Count; i++)
		{
			GenePreviewTraits.TraitPillModel pill = pills[i];
			string label = GetTraitPillLabel(snapshot, i);
			Vector2 size = GetTraitPillSize(snapshot, i, label);
			float pillWidth = Mathf.Min(width, size.x + 16f);
			float pillHeight = Mathf.Max(22f, size.y + 4f);
			if (x > area.xMin && x + pillWidth > area.xMax)
			{
				x = area.xMin;
				y += pillHeight + 4f;
			}
			Rect pillRect = new(x, y, pillWidth, pillHeight);
			DrawTraitPillModel(pillRect, pill, label);
			int pillIndex = i;
			if (GeneAssemblerDrawUtil.IsRepaintEvent() && (Mouse.IsOver(pillRect) || DebugViewSettings.drawTooltipEdges))
			{
				TooltipHandler.TipRegion(pillRect, new TipSignal(() => GetTraitTooltip(snapshot, pillIndex, pawn), TraitTipIdBase + pillIndex));
			}
			x += pillWidth + 4f;
		}
		Text.Font = oldFont;
	}

	/// <summary>对比 / 汇总共用的特性胶囊绘制：背景 + 边框 + 居中截断文字（颜色由 PillKind 决定）。</summary>
	private static void DrawTraitPillModel(Rect pillRect, GenePreviewTraits.TraitPillModel model, string label)
	{
		DrawTraitPillBackground(pillRect, model.Kind);
		TextAnchor oldAnchor = Text.Anchor;
		Color old = GUI.color;
		Text.Anchor = TextAnchor.MiddleCenter;
		GUI.color = TraitPillTextColor(model);
		Widgets.Label(new Rect(pillRect.x + 6f, pillRect.y, Mathf.Max(4f, pillRect.width - 12f), pillRect.height),
			(label ?? string.Empty).Truncate(pillRect.width - 8f));
		Text.Anchor = oldAnchor;
		GUI.color = old;
	}

	private static string TraitPillLabel(GenePreviewTraits.TraitPillModel pill)
	{
		string label = pill.LabelCap;
		return pill.Kind switch
		{
			GenePreviewTraits.PillKind.WouldBeAdded => "+ " + label,
			GenePreviewTraits.PillKind.WouldBeUnsuppressed => "↑ " + label,
			GenePreviewTraits.PillKind.WouldBeRemoved => "− " + label,
			_ => label
		};
	}

	private static void DrawTraitPillBackground(Rect pill, GenePreviewTraits.PillKind kind)
	{
		Color old = GUI.color;
		switch (kind)
		{
			case GenePreviewTraits.PillKind.WouldBeAdded:
			case GenePreviewTraits.PillKind.WouldBeUnsuppressed:
				GUI.color = TraitAddedBg;
				GUI.DrawTexture(pill, BaseContent.WhiteTex);
				GUI.color = TraitAddedBorder;
				Widgets.DrawBox(pill, 1);
				break;
			case GenePreviewTraits.PillKind.WouldBeRemoved:
				GUI.color = TraitRemovedBg;
				GUI.DrawTexture(pill, BaseContent.WhiteTex);
				GUI.color = TraitRemovedBorder;
				Widgets.DrawBox(pill, 1);
				break;
			default:
				Widgets.DrawOptionBackground(pill, false);
				break;
		}
		GUI.color = old;
	}

	private static Color TraitPillTextColor(GenePreviewTraits.TraitPillModel model)
	{
		return model.Kind switch
		{
			GenePreviewTraits.PillKind.WouldBeAdded => new Color(0.95f, 0.95f, 0.95f),
			GenePreviewTraits.PillKind.WouldBeUnsuppressed => new Color(0.95f, 0.95f, 0.95f),
			// 被基因抑制的特性与原版角色卡一致显示为灰色文字。
			GenePreviewTraits.PillKind.WouldBeRemoved => ColoredText.SubtleGrayColor,
			GenePreviewTraits.PillKind.Suppressed => ColoredText.SubtleGrayColor,
			GenePreviewTraits.PillKind.GeneColored => ColoredText.GeneColor,
			_ => Color.white
		};
	}

	private static List<(string text, Color color, string? tooltip)> CollectBuildInfoLines(GenePreviewSnapshot? snapshot, BuildSummary build, SelectionSummary selection)
	{
		// 与快照 + BuildSummary 实例绑定的一次性构建：避免布局测量与每个 OnGUI 事件重复拼接文案；
		// 外部状态变化（供电 / 研究等）会让装配器视图重建并产生新的 BuildSummary，此时必须重建以同步 DurationText。
		if (snapshot?.BuildInfoLines != null && ReferenceEquals(snapshot.BuildInfoLinesBuild, build))
		{
			return snapshot.BuildInfoLines;
		}
		List<(string text, Color color, string? tooltip)> infoLines = new();
		if (!string.IsNullOrEmpty(build.DurationText))
		{
			infoLines.Add((build.DurationText, Color.white, build.DurationTooltip));
		}
		int rejectedByRace = snapshot?.Resolution.RejectedGenes.Count ?? 0;
		if (rejectedByRace > 0)
		{
			List<GeneDef> rejected = snapshot!.Resolution.RejectedGenes;
			string rejectedTip = "Asq_Implant_Footer_RejectedByRaceTip".Translate() + "\n" + GeneSimulationResult.JoinLabels(rejected);
			infoLines.Add(("Asq_BuildWarning_RejectedByRace".Translate(rejectedByRace, TopGeneNames(rejected, 4)), GeneAssemblerDrawUtil.FailColor, rejectedTip));
		}
		if (selection.SuppressedGenes.Count > 0)
		{
			string names = string.Join(", ", selection.SuppressedGenes.Take(4).Select(g => g.LabelCap.ToString()));
			if (selection.SuppressedGenes.Count > 4)
			{
				names += "…";
			}
			infoLines.Add(("Asq_BuildWarning_Suppressed".Translate(selection.SuppressedGenes.Count, names), GeneAssemblerDrawUtil.FailColor, null));
		}
		if (selection.RandomConflictSet.Count > 0)
		{
			string names = string.Join(", ", selection.RandomConflictSet.Take(4).Select(g => g.LabelCap.ToString()));
			if (selection.RandomConflictSet.Count > 4)
			{
				names += "…";
			}
			infoLines.Add(("Asq_BuildWarning_RandomConflict".Translate(selection.RandomConflictSet.Count, names), GeneAssemblerDrawUtil.WarnColor,
				GenePreviewTooltip.BuildSelectionRandomConflictTooltip(selection)));
		}
		if (selection.DuplicateCopies > 0)
		{
			infoLines.Add(("Asq_BuildWarning_Duplicates".Translate(selection.DuplicateCopies), GeneAssemblerDrawUtil.WarnColor, "Asq_Tooltip_DuplicateGenes".Translate()));
		}
		if (selection.RedundantPackList.Count > 0)
		{
			infoLines.Add(("Asq_BuildWarning_Redundant".Translate(selection.RedundantPackList.Count), GeneAssemblerDrawUtil.WarnColor, "Asq_Tooltip_RedundantPacks".Translate()));
		}
		if (snapshot != null && snapshot.Sim.OverwrittenGenes.Count > 0)
		{
			infoLines.Add(("Asq_BuildWarning_OverwrittenGermline".Translate(snapshot.Sim.OverwrittenGenes.Count), GeneAssemblerDrawUtil.WarnColor,
				snapshot.OverwrittenTooltip ??= GenePreviewTooltip.BuildOverwrittenTooltip(snapshot.Sim)));
		}
		if (rejectedByRace == 0 && selection.SuppressedGenes.Count == 0 && selection.RandomConflictSet.Count == 0 && selection.DuplicateCopies == 0 && selection.RedundantPackList.Count == 0)
		{
			infoLines.Add((selection.Packs.Count == 0 ? "Asq_BuildInfo_Empty".Translate() : "Asq_BuildInfo_Clean".Translate(), GeneAssemblerDrawUtil.OkColor, null));
		}
		if (snapshot != null)
		{
			snapshot.BuildInfoLines = infoLines;
			snapshot.BuildInfoLinesBuild = build;
		}
		return infoLines;
	}

	private static float MeasureBuildBody(GenePreviewSnapshot snapshot, BuildSummary build, SelectionSummary selection)
	{
		int infoCount = CollectBuildInfoLines(snapshot, build, selection).Count;
		return 80f + 6f + (22f + build.Checks.Count * 26f + 4f) + 6f + (22f + infoCount * 22f + 4f);
	}

	private static void DrawBuildBody(Rect body, GenePreviewSnapshot snapshot, BuildSummary build, SelectionSummary selection)
	{
		List<BuildCheck> checks = build.Checks;
		List<(string text, Color color, string? tooltip)> infoLines = CollectBuildInfoLines(snapshot, build, selection);
		float xMin = body.xMin;
		float width = body.width;
		float y = body.yMin;

		DrawPreviewSummary(new Rect(xMin, y, width, 80f), build, snapshot, selection);
		y += 80f + 6f;

		Widgets.Label(new Rect(xMin, y, width, 22f), "Asq_Preview_BuildChecklist".Translate());
		y += 22f;
		for (int i = 0; i < checks.Count; i++)
		{
			BuildCheck check = checks[i];
			Rect row = new(xMin, y, width, 26f);
			if (i % 2 == 1)
			{
				Widgets.DrawLightHighlight(row);
			}
			GeneAssemblerDrawUtil.DrawCheckMark(new Rect(xMin + 2f, y + 3f, 18f, 20f), check.Ok);
			float detailWidth = Mathf.Clamp(width * 0.34f, 78f, 138f);
			float labelWidth = Mathf.Max(40f, width - 24f - detailWidth - 4f);
			Text.Font = GameFont.Small;
			Text.Anchor = TextAnchor.MiddleLeft;
			Widgets.Label(new Rect(xMin + 22f, y, labelWidth, 26f), check.Label.Truncate(labelWidth));
			Color old = GUI.color;
			GUI.color = check.Ok ? GeneAssemblerDrawUtil.OkColor : GeneAssemblerDrawUtil.FailColor;
			Text.Anchor = TextAnchor.MiddleRight;
			Widgets.Label(new Rect(xMin + 22f + labelWidth + 2f, y, detailWidth, 26f), check.Detail.Truncate(detailWidth));
			GUI.color = old;
			Text.Anchor = TextAnchor.UpperLeft;
			if (Mouse.IsOver(row) && !string.IsNullOrEmpty(check.Tooltip))
			{
				TooltipHandler.TipRegion(row, check.Tooltip);
			}
			y += 26f;
		}
		y += 4f + 6f;

		Widgets.Label(new Rect(xMin, y, width, 22f), "Asq_Preview_BuildNotes".Translate());
		y += 22f;
		for (int i = 0; i < infoLines.Count; i++)
		{
			(string text, Color color, string? tooltip) = infoLines[i];
			Rect lineRect = new(xMin, y, width, 22f);
			Color old = GUI.color;
			GUI.color = color;
			Text.Font = GameFont.Small;
			Text.Anchor = TextAnchor.MiddleLeft;
			Widgets.Label(lineRect, ("• " + text).Truncate(width));
			GUI.color = old;
			Text.Anchor = TextAnchor.UpperLeft;
			if (Mouse.IsOver(lineRect))
			{
				TooltipHandler.TipRegion(lineRect, tooltip ?? text);
			}
			y += 22f;
		}
	}

	private static void DrawPreviewSummary(Rect rect, BuildSummary build, GenePreviewSnapshot? snapshot, SelectionSummary selection)
	{
		Widgets.DrawMenuSection(rect);
		Rect inner = rect.ContractedBy(6f);
		GeneSimulationResult? sim = snapshot?.Sim;
		int metabolism = sim?.FinalMetabolism ?? build.Metabolism;
		int complexity = snapshot?.Complexity ?? build.Complexity;
		int archites = snapshot?.Archites ?? build.Archites;

		Rect line1 = new(inner.xMin, inner.yMin, inner.width, 22f);
		GeneAssemblerDrawUtil.DrawFinalMetabolismLabel(line1, metabolism, TextAnchor.MiddleLeft);
		if (sim != null && Mouse.IsOver(line1))
		{
			string tip = snapshot!.OverwrittenTooltip ??= GenePreviewTooltip.BuildOverwrittenTooltip(sim);
			TooltipHandler.TipRegion(line1, tip);
		}

		Widgets.Label(new Rect(inner.xMin, inner.yMin + 22f, inner.width, 22f),
			"Asq_Preview_Complexity".Translate(complexity, build.MaxComplexity).Truncate(inner.width));
		Widgets.Label(new Rect(inner.xMin, inner.yMin + 44f, inner.width, 22f),
			"Asq_Preview_ArchCapsules".Translate(archites).Truncate(inner.width));
	}

	// ------------------------------------------------------------------
	// 植入信息分组（ImplantConfirm / ImplantReadOnly / ImplantSelect 共用，只读）
	// ------------------------------------------------------------------

	private const float InfoRowHeight = 22f;

	private const float InfoTitleHeight = 22f;

	private static float MeasureImplantInfoBody(Pawn? pawn, GenePreviewSnapshot? snapshot, GenePreviewContext context)
	{
		CollectTargetGenes(pawn, snapshot, out _, out List<Gene> xenogenes);
		float height = 0f;
		// 异种胚芽：标题 + 名称行 + 代谢 / 复杂度 / 胶囊三行
		height += InfoTitleHeight + 24f + InfoRowHeight * 3f;
		height += 6f;
		// 目标人物：标题 + 当前行 + 过渡行
		height += InfoTitleHeight + InfoRowHeight * 2f;
		height += 6f;
		// 手术需求：标题 + 药物行 + 昏迷时长行 + 备注行（VCT 超凡植入体开启且胚芽含超凡基因时多一行等级需求）
		height += InfoTitleHeight + InfoRowHeight * 2f + 18f;
		if (VctArchiteCompat.IsEnabled && ArchiteRequirement(snapshot, context) > 0)
		{
			height += InfoRowHeight;
		}
		height += 6f;
		// 警告：标题 + 若干行；无警告时至少保留一行“No warnings”。
		int warningRows = CountWarningRows(context, snapshot, xenogenes.Count);
		if (warningRows == 0)
		{
			warningRows = 1;
		}
		height += InfoTitleHeight + warningRows * InfoRowHeight + 4f;
		return height;
	}

	private static void DrawImplantInfoBody(Rect body, Pawn? pawn, GenePreviewSnapshot snapshot, GenePreviewContext context)
	{
		float y = body.yMin;
		DrawImplantXenogermSection(context, snapshot, body, ref y);
		y += 6f;
		DrawImplantTargetSection(context, pawn, body, ref y);
		y += 6f;
		DrawImplantSurgerySection(pawn, snapshot, context, body, ref y);
		y += 6f;
		DrawImplantWarningsSection(context, snapshot, pawn, body, ref y);
	}

	private static int CountWarningRows(GenePreviewContext context, GenePreviewSnapshot? snapshot, int replacedXenogeneCount)
	{
		int rows = 0;
		if ((snapshot?.Resolution.RejectedGenes.Count ?? 0) > 0)
		{
			rows++;
		}
		if ((snapshot?.Sim.OverwrittenGenes.Count ?? 0) > 0)
		{
			rows++;
		}
		if (context.Selection.SuppressedGenes.Count > 0)
		{
			rows++;
		}
		if (HasRandomConflictWarning(snapshot, context.Selection))
		{
			rows++;
		}
		if (context.Selection.DuplicateCopies > 0)
		{
			rows++;
		}
		if (replacedXenogeneCount > 0)
		{
			rows++;
		}
		return rows;
	}

	private static bool HasRandomConflictWarning(GenePreviewSnapshot? snapshot, SelectionSummary selection)
	{
		return snapshot != null ? snapshot.Sim.RandomConflictSet.Count > 0 : selection.RandomConflictSet.Count > 0;
	}

	private static List<GeneDef> GetRandomConflictNames(GenePreviewSnapshot? snapshot, SelectionSummary selection)
	{
		List<GeneDef> names = new();
		if (snapshot != null)
		{
			names.AddRange(snapshot.Sim.RandomConflictGenes);
		}
		else
		{
			names.AddRange(selection.RandomConflictSet);
			PreviewGeneRules.SortGeneDefs(names);
		}
		return names;
	}

	private static void DrawSectionTitle(Rect area, ref float y, string label)
	{
		GUI.color = GenesTitle;
		Widgets.Label(new Rect(area.xMin, y, area.width, InfoTitleHeight), label);
		GUI.color = Color.white;
		y += InfoTitleHeight;
	}

	private static void DrawImplantXenogermSection(GenePreviewContext context, GenePreviewSnapshot? snapshot, Rect body, ref float y)
	{
		Rect area = new(body.xMin, y, body.width, 0f);
		DrawSectionTitle(area, ref y, "Asq_ImplantInfo_XenogermSection".Translate());

		Xenogerm? xenogerm = context.Xenogerm;
		string? name = xenogerm?.LabelCap;
		if (string.IsNullOrWhiteSpace(name))
		{
			name = xenogerm?.LabelNoCount;
		}
		if (string.IsNullOrWhiteSpace(name))
		{
			name = "Asq_ImplantInfo_XenogermFallbackName".Translate();
		}
		int geneCount = context.Selection.AllGenes.Count;
		int complexity = snapshot?.Complexity ?? 0;
		int metabolism = snapshot?.Sim.FinalMetabolism ?? 0;
		int archites = snapshot?.Archites ?? 0;

		Texture2D? icon = xenogerm?.iconDef?.Icon;
		float iconSize = 24f;
		float nameX = area.xMin;
		if (icon != null)
		{
			Widgets.DrawBoxSolid(new Rect(area.xMin, y, iconSize, iconSize), new Color(0.15f, 0.15f, 0.15f, 0.9f));
			GUI.DrawTexture(new Rect(area.xMin + 2f, y + 2f, iconSize - 4f, iconSize - 4f), icon);
			nameX = area.xMin + iconSize + 6f;
		}
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(new Rect(nameX, y, area.width - (nameX - area.xMin), 24f),
			"Asq_ImplantInfo_XenogermLine".Translate(name, geneCount).Truncate(area.width - (nameX - area.xMin)));
		Text.Anchor = TextAnchor.UpperLeft;
		y += 24f;

		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		Rect metRect = new(area.xMin, y, area.width, InfoRowHeight);
		GeneAssemblerDrawUtil.DrawFinalMetabolismLabel(metRect, metabolism, TextAnchor.MiddleLeft);
		if (snapshot?.Sim != null && Mouse.IsOver(metRect))
		{
			string tip = snapshot.OverwrittenTooltip ??= GenePreviewTooltip.BuildOverwrittenTooltip(snapshot.Sim);
			TooltipHandler.TipRegion(metRect, tip);
		}
		y += InfoRowHeight;
		Widgets.Label(new Rect(area.xMin, y, area.width, InfoRowHeight),
			"Asq_Preview_ComplexityOnly".Translate(complexity).Truncate(area.width));
		y += InfoRowHeight;
		Widgets.Label(new Rect(area.xMin, y, area.width, InfoRowHeight),
			"Asq_Preview_ArchCapsules".Translate(archites).Truncate(area.width));
		y += InfoRowHeight;
		Text.Font = oldFont;
	}

	private static void DrawImplantTargetSection(GenePreviewContext context, Pawn? pawn, Rect body, ref float y)
	{
		Rect area = new(body.xMin, y, body.width, 0f);
		DrawSectionTitle(area, ref y, "Asq_ImplantInfo_TargetSection".Translate());

		string currentXenotype = pawn?.genes?.XenotypeLabelCap ?? Translator.Translate("Unknown").CapitalizeFirst();
		string? newXenotypeName = context.Xenogerm?.xenotypeName;
		if (string.IsNullOrWhiteSpace(newXenotypeName))
		{
			newXenotypeName = "Asq_ImplantInfo_XenogermFallbackName".Translate();
		}

		string pawnLabel = pawn?.LabelShortCap ?? "?";
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		Widgets.Label(new Rect(area.xMin, y, area.width, InfoRowHeight),
			"Asq_ImplantInfo_TargetLine".Translate(pawnLabel, currentXenotype).Truncate(area.width));
		y += InfoRowHeight;
		Widgets.Label(new Rect(area.xMin, y, area.width, InfoRowHeight),
			"Asq_ImplantInfo_TargetTransition".Translate(currentXenotype, newXenotypeName).Truncate(area.width));
		y += InfoRowHeight;
		Text.Font = oldFont;
	}

	private static int ArchiteRequirement(GenePreviewSnapshot? snapshot, GenePreviewContext context)
	{
		if (snapshot != null)
		{
			return snapshot.Archites;
		}
		PreviewGeneRules.GetGeneListBiostats(context.IncomingGenes, out _, out _, out int archites);
		return archites;
	}

	private static void DrawImplantSurgerySection(Pawn? pawn, GenePreviewSnapshot? snapshot, GenePreviewContext context, Rect body, ref float y)
	{
		Rect area = new(body.xMin, y, body.width, 0f);
		DrawSectionTitle(area, ref y, "Asq_ImplantInfo_SurgerySection".Translate());

		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;

		int medicine = ImplantMedicineCount();
		Widgets.Label(new Rect(area.xMin, y, area.width, InfoRowHeight),
			"Asq_ImplantInfo_Medicine".Translate(medicine).Truncate(area.width));
		y += InfoRowHeight;

		// VCT 超凡植入体：植入含超凡基因的胚芽要求目标人物的超凡植入体等级不小于超凡基因数。
		int architeRequired = ArchiteRequirement(snapshot, context);
		if (VctArchiteCompat.IsEnabled && architeRequired > 0)
		{
			int architeHave = VctArchiteCompat.GetArchiteImplantLevel(pawn);
			Color oldArchiteColor = GUI.color;
			GUI.color = architeHave >= architeRequired ? GeneAssemblerDrawUtil.OkColor : GeneAssemblerDrawUtil.FailColor;
			Widgets.Label(new Rect(area.xMin, y, area.width, InfoRowHeight),
				"Asq_ImplantInfo_ArchiteImplant".Translate(architeHave, architeRequired).Truncate(area.width));
			GUI.color = oldArchiteColor;
			y += InfoRowHeight;
		}

		string? comaText = ImplantComaDurationText();
		if (comaText == null)
		{
			comaText = ImplantComaFallbackText(pawn);
		}
		Widgets.Label(new Rect(area.xMin, y, area.width, InfoRowHeight), comaText.Truncate(area.width));
		y += InfoRowHeight;
		GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		Widgets.Label(new Rect(area.xMin, y, area.width, 18f), "Asq_ImplantInfo_ComaNote".Translate().Truncate(area.width));
		GUI.color = Color.white;
		y += 18f;

		Text.Font = oldFont;
	}

	private static void DrawImplantWarningsSection(GenePreviewContext context, GenePreviewSnapshot? snapshot, Pawn? pawn, Rect body, ref float y)
	{
		CollectTargetGenes(pawn, snapshot, out _, out List<Gene> xenogenes);
		Rect area = new(body.xMin, y, body.width, 0f);
		DrawSectionTitle(area, ref y, "Asq_ImplantInfo_WarningsSection".Translate());

		int overwritten = snapshot?.Sim.OverwrittenGenes.Count ?? 0;
		int rejectedByRace = snapshot?.Resolution.RejectedGenes.Count ?? 0;
		List<GeneDef> suppressed = context.Selection.SuppressedGenes;
		int duplicates = context.Selection.DuplicateCopies;
		int replacedXeno = xenogenes.Count;
		bool randomConflict = HasRandomConflictWarning(snapshot, context.Selection);
		bool any = overwritten > 0 || rejectedByRace > 0 || suppressed.Count > 0 || randomConflict || duplicates > 0 || replacedXeno > 0;

		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		if (!any)
		{
			GUI.color = GeneAssemblerDrawUtil.OkColor;
			Widgets.Label(new Rect(area.xMin, y, area.width, InfoRowHeight), "Asq_ImplantInfo_NoWarnings".Translate().Truncate(area.width));
			GUI.color = Color.white;
			y += InfoRowHeight;
			Text.Font = oldFont;
			return;
		}

		if (overwritten > 0)
		{
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Widgets.Label(new Rect(area.xMin, y, area.width, InfoRowHeight),
				"Asq_ImplantInfo_WarnOverwrittenGermline".Translate(overwritten).Truncate(area.width));
			GUI.color = Color.white;
			y += InfoRowHeight;
		}
		if (rejectedByRace > 0)
		{
			List<GeneDef> rejected = snapshot!.Resolution.RejectedGenes;
			GUI.color = GeneAssemblerDrawUtil.FailColor;
			Rect rejectedRect = new(area.xMin, y, area.width, InfoRowHeight);
			Widgets.Label(rejectedRect, "Asq_ImplantInfo_WarnRejectedByRace".Translate(rejectedByRace, TopGeneNames(rejected, 4)).Truncate(area.width));
			GUI.color = Color.white;
			if (Mouse.IsOver(rejectedRect))
			{
				TooltipHandler.TipRegion(rejectedRect, "Asq_Implant_Footer_RejectedByRaceTip".Translate() + "\n" + GeneSimulationResult.JoinLabels(rejected));
			}
			y += InfoRowHeight;
		}
		if (suppressed.Count > 0)
		{
			GUI.color = GeneAssemblerDrawUtil.FailColor;
			Widgets.Label(new Rect(area.xMin, y, area.width, InfoRowHeight),
				"Asq_ImplantInfo_WarnSuppressed".Translate(suppressed.Count, TopGeneNames(suppressed, 4)).Truncate(area.width));
			GUI.color = Color.white;
			y += InfoRowHeight;
		}
		if (randomConflict)
		{
			List<GeneDef> randomGenes = GetRandomConflictNames(snapshot, context.Selection);
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Rect randomRect = new(area.xMin, y, area.width, InfoRowHeight);
			Widgets.Label(randomRect, "Asq_ImplantInfo_WarnRandomConflict".Translate(TopGeneNames(randomGenes, 4)).Truncate(area.width));
			GUI.color = Color.white;
			if (Mouse.IsOver(randomRect))
			{
				TooltipHandler.TipRegion(randomRect, "Asq_Preview_RandomConflictTooltip".Translate() + ": " + GeneSimulationResult.JoinLabels(randomGenes));
			}
			y += InfoRowHeight;
		}
		if (duplicates > 0)
		{
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Widgets.Label(new Rect(area.xMin, y, area.width, InfoRowHeight),
				"Asq_ImplantInfo_WarnDuplicates".Translate(duplicates).Truncate(area.width));
			GUI.color = Color.white;
			y += InfoRowHeight;
		}
		if (replacedXeno > 0)
		{
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Widgets.Label(new Rect(area.xMin, y, area.width, InfoRowHeight),
				"Asq_ImplantInfo_WarnReplaceXenogenes".Translate(replacedXeno).Truncate(area.width));
			GUI.color = Color.white;
			y += InfoRowHeight;
		}
		Text.Font = oldFont;
	}

	/// <summary>取最多前 <paramref name="max"/> 个基因的名称，逗号连接，超出追加省略号。</summary>
	private static string TopGeneNames(List<GeneDef> genes, int max)
	{
		string names = string.Join(", ", genes.Take(max).Select(g => g.LabelCap.ToString()));
		if (genes.Count > max)
		{
			names += "…";
		}
		return names;
	}

	/// <summary>镜像原版 Xenogerm.RequiredMedicineForImplanting：统计植入配方所需工业药物数量。任何异常都回退为 0。</summary>
	private static int ImplantMedicineCount()
	{
		try
		{
			RecipeDef? recipe = RecipeDefOf.ImplantXenogerm;
			if (recipe?.ingredients == null)
			{
				return 0;
			}
			int total = 0;
			for (int i = 0; i < recipe.ingredients.Count; i++)
			{
				IngredientCount? ingredient = recipe.ingredients[i];
				if (ingredient != null && ingredient.filter != null
					&& ThingDefOf.MedicineIndustrial != null && ingredient.filter.Allows(ThingDefOf.MedicineIndustrial))
				{
					total += (int)ingredient.GetBaseCount();
				}
			}
			return total;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取植入配方药物需求失败：\n" + ex, 0x4A1B2C55);
			return 0;
		}
	}

	/// <summary>从手术 outcomes 中取昏迷 hediff 的质量-天数曲线，换算为时长范围；缺失返回 null。</summary>
	private static string? ImplantComaDurationText()
	{
		try
		{
			SurgeryOutcomeEffectDef? effect = RecipeDefOf.ImplantXenogerm?.surgeryOutcomeEffect;
			if (effect?.outcomes == null)
			{
				return null;
			}
			SurgeryOutcome_HediffWithDuration? coma = null;
			SurgeryOutcome_HediffWithDuration? first = null;
			for (int i = 0; i < effect.outcomes.Count; i++)
			{
				if (effect.outcomes[i] is SurgeryOutcome_HediffWithDuration duration)
				{
					first ??= duration;
					if (duration.hediff == HediffDefOf.XenogerminationComa)
					{
						coma = duration;
						break;
					}
				}
			}
			coma ??= first;
			SimpleCurve? curve = coma?.qualityToDurationDaysCurve;
			if (curve == null || curve.PointsCount == 0)
			{
				return null;
			}
			int minTicks = Mathf.RoundToInt(curve.MinY * 60000f);
			int maxTicks = Mathf.RoundToInt(curve.MaxY * 60000f);
			string range = "Asq_ImplantInfo_ComaDurationRange".Translate(
				minTicks.ToStringTicksToPeriod(), maxTicks.ToStringTicksToPeriod());
			return "Asq_ImplantInfo_ComaDuration".Translate(range);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取植入手术昏迷时长曲线失败：\n" + ex, 0x4A1B2C56);
			return null;
		}
	}

	/// <summary>曲线/定义缺失时回退：原版警告文案；连 HediffDef 都缺失时使用模组兜底 Key。</summary>
	private static string ImplantComaFallbackText(Pawn? pawn)
	{
		try
		{
			HediffDef? comaDef = HediffDefOf.XenogerminationComa;
			if (comaDef == null)
			{
				return "Asq_ImplantInfo_ComaFallback".Translate();
			}
			int? trueMax = comaDef.CompProps<HediffCompProperties_Disappears>()?.disappearsAfterTicks.TrueMax;
			string? comaDuration = trueMax.HasValue ? trueMax.Value.ToStringTicksToPeriod() : null;
			if (comaDuration.NullOrEmpty())
			{
				return "Asq_ImplantInfo_ComaFallback".Translate();
			}
			string pawnLabel = pawn?.LabelCap ?? "?";
			return "ImplantXenogermWarningDesc".Translate(
				pawnLabel.Named("PAWN"), comaDuration.Named("COMADURATION"));
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取植入昏迷警告文案失败：\n" + ex, 0x4A1B2C57);
			return "Asq_ImplantInfo_ComaFallback".Translate();
		}
	}
}
