using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 原版基因页签（<see cref="ITab_Genes"/>）的汇总入口：激活后用共用面板
/// <see cref="GenePreviewPanel"/> 替换原版 <c>FillTab</c> 绘制；未激活时沿用原版，仅在标题行追加入口按钮。
/// 状态按页签实例存放；切换选中物品时重置滚动与快照缓存；绘制异常一律回退原版，不白屏。
/// </summary>
[HarmonyPatch(typeof(ITab_Genes), "FillTab")]
public static class Patch_GenesTabSummary
{
	private const float ButtonWidth = 115f;

		/// <summary>顶部居中入口与右侧保留区/左边缘之间的安全间距。</summary>
		private const float HeaderButtonGap = 8f;

		/// <summary>
		/// 计算「汇总」与「回到原版」共用的顶部按钮槽位：同一 y（5）、同一水平中心线（size.x / 2）、同一宽高。
		/// 宽度取两个文案所需宽度的较大值；右侧保留区同时扣除“打开基因装配器”按钮与开发者模式 Devtool 槽位，
		/// 槽位随可用空间收窄；极端窄宽度下退回右侧保留区左侧的可用区域，保证不重叠。
		/// </summary>
		private static Rect ComputeCenteredHeaderButtonRect(Vector2 size)
		{
			string summaryLabel = "Asq_GenesTab_SummaryButton".Translate();
			string backLabel = "Asq_GenesTab_BackToVanilla".Translate();
			float desiredWidth = Mathf.Max(ButtonWidth,
				Mathf.Max(Text.CalcSize(summaryLabel).x, Text.CalcSize(backLabel).x) + 16f);
			float desiredHeight = Text.LineHeight;
			float y = 5f;

			// 与原版 DrawGenesInfo 的 Devtool 槽位一致：rect2.xMax - 18 - 125，宽度 115（rect2.xMax == size.x）。
			float reservedLeft = float.MaxValue;
			if (Prefs.DevMode)
			{
				reservedLeft = Mathf.Min(reservedLeft, size.x - 18f - 125f);
			}
			// 与 Patch_AddAssemblerButton_GenesTab 的“打开基因装配器”按钮槽位一致（激活隐藏时仍保留同一几何，保证槽位不变）。
			string assemblerLabel = "Asq_OpenGeneAssembler".Translate();
			float assemblerWidth = Mathf.Max(ButtonWidth, Text.CalcSize(assemblerLabel).x + 16f);
			float rightEdge = size.x - 28f;
			if (Prefs.DevMode)
			{
				rightEdge -= 115f + 6f;
			}
			reservedLeft = Mathf.Min(reservedLeft, rightEdge - assemblerWidth);

			float freeRight = reservedLeft - HeaderButtonGap;
			float centerX = size.x * 0.5f;
			float centeredWidth = Mathf.Min(desiredWidth, Mathf.Max(0f, (freeRight - centerX) * 2f));
			if (centeredWidth >= 60f)
			{
				return new Rect(centerX - centeredWidth * 0.5f, y, centeredWidth, desiredHeight);
			}

			// 极窄宽度：居中槽位已被右侧保留区挤压到不可读，退到保留区左侧的可用区域（两按钮仍共用该槽位）。
			float fallbackLeft = HeaderButtonGap;
			float fallbackWidth = Mathf.Min(desiredWidth, Mathf.Max(0f, freeRight - fallbackLeft));
			return new Rect(fallbackLeft, y, fallbackWidth, desiredHeight);
		}

	private static readonly List<string> Missing = new();

	private static readonly FieldInfo? SizeField =
		ModReflection.Field(typeof(InspectTabBase), "size", Missing);

	private static readonly MethodInfo? FillTabMethod =
		ModReflection.Method(typeof(ITab_Genes), "FillTab", Missing);

	private static readonly bool ReflectionReady = Missing.Count == 0;

	static Patch_GenesTabSummary()
	{
		ModReflection.ReportMissing("基因页汇总入口", Missing);
	}

	/// <summary>
	/// Prefix 返回语义（与同仓 <c>Patch_GeneAssemblerUI</c> 一致）：true = 继续执行原版 FillTab；
	/// false = 跳过原版 FillTab。未激活 / 解析失败时返回 true 让原版绘制；
	/// 激活且汇总面板绘制成功时返回 false 跳过原版；catch 已手动 Invoke 原版后返回 false 避免重复执行。
	/// </summary>
	private static bool Prefix(ITab_Genes __instance)
	{
		if (!ReflectionReady || !ModsConfig.BiotechActive)
		{
			return true;
		}

		GenesTabState state = GenesTabStateTable.Get(__instance);

		bool resolved;
		Pawn? pawn;
		List<GeneSourceEntry> sources;
		Thing? target;
		try
		{
			resolved = GenesTabSources.TryResolve(out pawn, out sources, out target);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 解析基因页选中目标失败：\n" + ex, 0x4A1B2C61);
			state.Active = false;
			return true;
		}

		if (!resolved || target == null)
		{
			state.Active = false;
			state.SelectedThingId = null;
			return true;
		}

		// 切换选中物品：重置滚动位置、快照缓存与对比对象选择（保留 Mode / 范围 / 装配器页签开关）。
		string thingId = target.ThingID;
		if (state.SelectedThingId != thingId)
		{
			state.SelectedThingId = thingId;
			state.Preview.PreviewScroll = Vector2.zero;
			state.Preview.Cache.Invalidate();
			state.Preview.SummaryCache.Invalidate();
			state.Preview.Appearance.Clear();
			state.CachedContext = null;
			state.CachedCompareKey = null;
			state.CompareXenogerm = null;
			state.ComparePawn = null;
		}

		if (!state.Active)
		{
			// 未激活：原版 FillTab 正常绘制，入口按钮由 Postfix 追加。
			return true;
		}

		try
		{
			DrawPanel(__instance, state, pawn, sources, target);
			return false;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 基因页汇总绘制失败，已回退原版：\n" + ex, 0x4A1B2C62);
			state.Active = false;
			try
			{
				FillTabMethod!.Invoke(__instance, null);
			}
			catch (Exception inner)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 回退原版基因页绘制再次失败：\n" + inner, 0x4A1B2C63);
			}
			// 原版 FillTab 已手动执行，返回 false 避免 Harmony 再跑一遍。
			return false;
		}
	}

	/// <summary>Postfix：未激活时在标题行追加「汇总」入口，与现有“打开基因装配器”按钮同一行。</summary>
	private static void Postfix(ITab_Genes __instance)
	{
		if (!ReflectionReady || !ModsConfig.BiotechActive)
		{
			return;
		}

		GenesTabState state = GenesTabStateTable.Get(__instance);
		if (state.Active)
		{
			return;
		}

		bool resolved;
		try
		{
			resolved = GenesTabSources.TryResolve(out _, out _, out _);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 基因页汇总入口检查失败：\n" + ex, 0x4A1B2C64);
			return;
		}
		if (!resolved)
		{
			return;
		}

		Vector2 size = (Vector2)SizeField!.GetValue(__instance)!;
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		try
		{
			Text.Font = GameFont.Small;
			Text.Anchor = TextAnchor.UpperLeft;

			string label = "Asq_GenesTab_SummaryButton".Translate();
			// 与「回到原版」共用同一居中槽位：两者矩形完全一致，切换时不跳动；
			// 槽位同时避开右侧“打开基因装配器”按钮与开发者模式 Devtool 原版槽位，窄宽度下自动收窄。
			Rect summaryRect = ComputeCenteredHeaderButtonRect(size);
			string displayLabel = label.Truncate(Mathf.Max(0f, summaryRect.width - 12f));
			if (Widgets.ButtonText(summaryRect, displayLabel, drawBackground: true, doMouseoverSound: true, active: true))
			{
				state.Active = true;
			}
			if (Mouse.IsOver(summaryRect))
			{
				TooltipHandler.TipRegion(summaryRect, "Asq_GenesTab_SummaryButtonDesc".Translate());
			}
		}
		finally
		{
			Text.Font = oldFont;
			Text.Anchor = oldAnchor;
		}
	}

	private static void DrawPanel(ITab_Genes tab, GenesTabState state, Pawn? pawn, List<GeneSourceEntry> sources, Thing target)
	{
		Vector2 size = (Vector2)SizeField!.GetValue(tab)!;
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		try
		{
			Text.Font = GameFont.Small;
			Text.Anchor = TextAnchor.UpperLeft;
			GUI.color = Color.white;

			// 与原版「汇总」入口共用同一居中槽位（位置、宽高、中心线完全一致，切换时不跳动）。
			// 调用前已设为 Small 字体，保证与 Postfix 中测算的宽度一致。
			string backLabel = "Asq_GenesTab_BackToVanilla".Translate();
			Rect backRect = ComputeCenteredHeaderButtonRect(size);
			if (Widgets.ButtonText(backRect, backLabel.Truncate(Mathf.Max(0f, backRect.width - 12f))))
			{
				state.Active = false;
			}
			if (Mouse.IsOver(backRect))
			{
				TooltipHandler.TipRegion(backRect, "Asq_GenesTab_BackToVanillaDesc".Translate());
			}

			// 主体：与原版 GeneUIUtility.DrawGenesInfo 完全一致的布局——
			// FillTab 矩形为 (0,20,size.x,size.y-20)，原版再 ContractedBy(10) 作为内容区。
			// 这里直接传入同一内容矩形，且不画额外外框/内缩，避免变成错位的内部面板；每帧按当前 size 计算以适配页签尺寸变化。
			Rect contentRect = new Rect(0f, 20f, size.x, Mathf.Max(0f, size.y - 20f)).ContractedBy(10f);

			if (state.Preview.Mode == PreviewViewMode.Compare)
			{
				// 基因页签的对比视图需要手动选择对比对象：Person 选异种胚芽 / 胚芽选目标人物。
				// 对比对象按钮放在顶部工具栏行右侧（与模式页签同一行，不额外占高度，窄宽度时自动换行）；
				// 说明行作为面板内部的次级控件区（DrawSubHeader 回调）绘制：
				// 面板顺序为“顶部模式页签 + 对比对象按钮 → 加粗边框间距 → 对比说明行 → 人物信息行（系谱·异种型）→ 正文”。
				// 人物标题行（名字 (异种型)）不绘制：名字已在说明行、其余信息在人物信息行，见 GenePreviewPanel.DrawPawnHeader。
				ResolveCompareSelection(state, pawn, target, out Pawn? comparePawn, out List<GeneDef>? genes,
					out Xenogerm? xenogerm, out string? missingTitle, out string? missingDesc);
				string selectionKey = genes != null && comparePawn != null
					? "Compare|" + (xenogerm != null ? "xg:" + xenogerm.ThingID : "holder:" + target.ThingID)
					: "Compare|missing|" + target.ThingID;
				GenePreviewContext compareContext = GetOrBuildContext(state, comparePawn, sources, selectionKey,
					() => genes != null && comparePawn != null
						? GenePreviewContext.CreateGenesTabCompare(comparePawn, genes, xenogerm)
						: GenePreviewContext.CreateGenesTabCompareMissing(missingTitle, missingDesc));
				Pawn? selectorTargetPawn = pawn;
				Thing selectorTarget = target;
				compareContext.DrawToolbarTrailing = (Rect inner, Rect row, float trailingLeft, ref float totalHeight) =>
					DrawCompareButtonInToolbar(row, trailingLeft, ref totalHeight, state, selectorTargetPawn, selectorTarget);
				compareContext.DrawSubHeader = (Rect inner, ref float headerY) =>
				{
					Rect infoRect = new(inner.xMin, headerY, inner.width, CompareInfoHeight);
					DrawCompareInfo(infoRect, state, selectorTargetPawn, selectorTarget);
					headerY += CompareInfoHeight + CompareInfoGap;
				};
				GenePreviewPanel.Draw(contentRect, compareContext, state.Preview, drawFrame: false, inset: 0f);
				return;
			}

			string summaryKey = "Summary|" + target.ThingID;
			GenePreviewContext context = GetOrBuildContext(state, pawn, sources, summaryKey,
				() => GenePreviewContext.CreateGenesTab(pawn, sources));
			GenePreviewPanel.Draw(contentRect, context, state.Preview, drawFrame: false, inset: 0f);
		}
		finally
		{
			Text.Font = oldFont;
			Text.Anchor = oldAnchor;
			GUI.color = oldColor;
		}
	}

	private const float CompareInfoHeight = 18f;

	private const float CompareInfoGap = 8f;

	/// <summary>工具栏右侧剩余宽度低于该值时，对比对象按钮换到第二行并占满整行。</summary>
	private const float CompareButtonMinWidth = 150f;

	/// <summary>
	/// 解析（并校验/清理）对比对象选择，不绘制：供构造对比上下文使用。
	/// 选择按钮的绘制由 <see cref="DrawCompareButtonInToolbar"/> 在顶部工具栏行完成，说明行由 <see cref="DrawCompareInfo"/> 绘制。
	/// </summary>
	private static void ResolveCompareSelection(GenesTabState state, Pawn? targetPawn, Thing target,
		out Pawn? comparePawn, out List<GeneDef>? genes, out Xenogerm? xenogerm, out string? missingTitle, out string? missingDesc)
	{
		comparePawn = null;
		genes = null;
		xenogerm = null;
		missingTitle = null;
		missingDesc = null;
		if (targetPawn != null)
		{
			if (state.CompareXenogerm != null && !IsValidXenogerm(state.CompareXenogerm, targetPawn.Map))
			{
				state.CompareXenogerm = null;
				state.CachedContext = null;
			}
			if (state.CompareXenogerm == null)
			{
				missingTitle = "Asq_GenesTab_CompareMissingXenogermTitle".Translate();
				missingDesc = "Asq_GenesTab_CompareMissingXenogermDesc".Translate();
				return;
			}
			comparePawn = targetPawn;
			xenogerm = state.CompareXenogerm;
			genes = CopyGenes(state.CompareXenogerm.GeneSet?.GenesListForReading);
			return;
		}

		if (state.ComparePawn != null && !PreviewPawnSelection.IsCandidate(state.ComparePawn))
		{
			state.ComparePawn = null;
			state.CachedContext = null;
		}
		IReadOnlyList<GeneDef>? holderGenes = (target as GeneSetHolderBase)?.GeneSet?.GenesListForReading;
		if (state.ComparePawn == null || holderGenes == null)
		{
			missingTitle = "Asq_GenesTab_CompareMissingPawnTitle".Translate();
			missingDesc = "Asq_GenesTab_CompareMissingPawnDesc".Translate();
			return;
		}
		comparePawn = state.ComparePawn;
		genes = CopyGenes(holderGenes);
	}

	private static List<GeneDef> CopyGenes(IReadOnlyList<GeneDef>? source)
	{
		List<GeneDef> genes = new();
		if (source != null)
		{
			for (int i = 0; i < source.Count; i++)
			{
				if (source[i] != null)
				{
					genes.Add(source[i]);
				}
			}
		}
		return genes;
	}

	/// <summary>
	/// 工具栏行右侧的对比对象按钮（与模式页签同一行）：占满模式页签右侧的剩余宽度，
	/// 剩余宽度不足 CompareButtonMinWidth 时换到第二行并占满整行（推进 totalHeight）。
	/// </summary>
	private static void DrawCompareButtonInToolbar(Rect row, float trailingLeft, ref float totalHeight,
		GenesTabState state, Pawn? targetPawn, Thing target)
	{
		float available = row.xMax - trailingLeft;
		Rect buttonRect;
		if (available >= CompareButtonMinWidth)
		{
			buttonRect = new Rect(trailingLeft, row.yMin, available, row.height);
		}
		else
		{
			totalHeight += PreviewWidgetConsts.SegmentGap + row.height;
			buttonRect = new Rect(row.xMin, row.yMin + row.height + PreviewWidgetConsts.SegmentGap, row.width, row.height);
		}
		DrawCompareButton(buttonRect, state, targetPawn, target);
	}

	/// <summary>对比对象按钮：显示当前选择并可点击更换；绘制前校验目标有效性，失效则清空选择。</summary>
	private static void DrawCompareButton(Rect buttonRect, GenesTabState state, Pawn? targetPawn, Thing target)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		try
		{
			Text.Font = GameFont.Small;
			Text.Anchor = TextAnchor.MiddleLeft;
			if (targetPawn != null)
			{
				// 目标人物：选择地图上可用的异种胚芽。
				if (state.CompareXenogerm != null && !IsValidXenogerm(state.CompareXenogerm, targetPawn.Map))
				{
					state.CompareXenogerm = null;
					state.CachedContext = null;
				}
				string label = state.CompareXenogerm != null
					? "Asq_GenesTab_CompareXenogermCurrent".Translate(ImplantPreviewUtil.XenogermLabel(state.CompareXenogerm))
					: "Asq_GenesTab_CompareXenogermChoose".Translate();
				if (Widgets.ButtonText(buttonRect, label.Truncate(buttonRect.width - 12f)))
				{
					OpenXenogermComparePicker(targetPawn, state);
				}
				if (Mouse.IsOver(buttonRect))
				{
					TooltipHandler.TipRegion(buttonRect, "Asq_GenesTab_CompareXenogermTip".Translate());
				}
				return;
			}

			// 异种胚芽 / 基因包等 Thing：选择目标 Pawn。
			if (state.ComparePawn != null && !PreviewPawnSelection.IsCandidate(state.ComparePawn))
			{
				state.ComparePawn = null;
				state.CachedContext = null;
			}
			string pawnLabel = state.ComparePawn != null
				? "Asq_GenesTab_ComparePawnCurrent".Translate(state.ComparePawn.LabelShortCap)
				: "Asq_GenesTab_ComparePawnChoose".Translate();
			if (Widgets.ButtonText(buttonRect, pawnLabel.Truncate(buttonRect.width - 12f)))
			{
				OpenPawnComparePicker(target, state);
			}
			if (Mouse.IsOver(buttonRect))
			{
				TooltipHandler.TipRegion(buttonRect, "Asq_GenesTab_ComparePawnTip".Translate());
			}
		}
		finally
		{
			Text.Font = oldFont;
			Text.Anchor = oldAnchor;
			GUI.color = oldColor;
		}
	}

	/// <summary>
	/// 对比说明行（工具栏下一行）：已选择时显示当前配对，未选择时显示灰色提示。
	/// 校验与清空已在 ResolveCompareSelection / DrawCompareButton 中完成，这里只读状态。
	/// </summary>
	private static void DrawCompareInfo(Rect infoRect, GenesTabState state, Pawn? targetPawn, Thing target)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		try
		{
			Text.Font = GameFont.Small;
			Text.Anchor = TextAnchor.MiddleLeft;
			GUI.color = ColoredText.SubtleGrayColor;
			if (targetPawn != null)
			{
				if (state.CompareXenogerm == null)
				{
					Widgets.Label(infoRect, "Asq_GenesTab_CompareXenogermHint".Translate().Truncate(infoRect.width));
					return;
				}
				int geneCount = state.CompareXenogerm!.GeneSet?.GenesListForReading?.Count ?? 0;
				Widgets.Label(infoRect, "Asq_GenesTab_CompareHintPawn".Translate(targetPawn.LabelShortCap, geneCount).Truncate(infoRect.width));
				return;
			}

			if (state.ComparePawn == null)
			{
				Widgets.Label(infoRect, "Asq_GenesTab_ComparePawnHint".Translate().Truncate(infoRect.width));
				return;
			}
			IReadOnlyList<GeneDef>? holderGenes = (target as GeneSetHolderBase)?.GeneSet?.GenesListForReading;
			if (holderGenes == null)
			{
				return;
			}
			Widgets.Label(infoRect, "Asq_GenesTab_CompareHintHolder".Translate(target.LabelCap, state.ComparePawn!.LabelShortCap).Truncate(infoRect.width));
		}
		finally
		{
			Text.Font = oldFont;
			Text.Anchor = oldAnchor;
			GUI.color = oldColor;
		}
	}

	private static bool IsValidXenogerm(Xenogerm? xenogerm, Map? map)
	{
		return xenogerm != null && !xenogerm.Destroyed && xenogerm.Spawned
			&& xenogerm.Map != null && xenogerm.Map == map
			&& !xenogerm.PositionHeld.Fogged(xenogerm.Map);
	}

	/// <summary>目标为人物：打开现有异种胚芽选择窗口的对比选择模式，从地图可用胚芽中选择对比对象。</summary>
	private static void OpenXenogermComparePicker(Pawn targetPawn, GenesTabState state)
	{
		Map? map = targetPawn.Map ?? Find.CurrentMap;
		List<Xenogerm> xenogerms = CollectMapXenogerms(map);
		Dialog_XenogermImplantSelect window = new(targetPawn, xenogerms, state.CompareXenogerm, xg =>
		{
			state.CompareXenogerm = xg;
			state.CachedContext = null;
		}, compareMode: true);
		Find.WindowStack.Add(window);
	}

	/// <summary>目标为异种胚芽 / 基因包等持有物：打开现有目标选择窗口的对比选择模式，选择对比人物。</summary>
	private static void OpenPawnComparePicker(Thing holder, GenesTabState state)
	{
		Dialog_XenogermImplantTargetSelect window = new(holder, p =>
		{
			state.ComparePawn = p;
			state.CachedContext = null;
		}, state.ComparePawn);
		Find.WindowStack.Add(window);
	}

	private static List<Xenogerm> CollectMapXenogerms(Map? map)
	{
		List<Xenogerm> xenogerms = new();
		if (map == null)
		{
			return xenogerms;
		}
		foreach (Thing thing in map.listerThings.ThingsOfDef(ThingDefOf.Xenogerm))
		{
			if (thing is Xenogerm xenogerm && IsValidXenogerm(xenogerm, map))
			{
				xenogerms.Add(xenogerm);
			}
		}
		return xenogerms;
	}

	/// <summary>按选中物 + 模式/对比选择 + 来源基因引用指纹缓存上下文，避免每帧重建选择摘要（数百基因时开销明显）。</summary>
	private static GenePreviewContext GetOrBuildContext(GenesTabState state, Pawn? contextPawn, List<GeneSourceEntry> sources,
		string selectionKey, Func<GenePreviewContext> builder)
	{
		int hash = Gen.HashCombine(0, sources.Count);
		for (int i = 0; i < sources.Count; i++)
		{
			GeneSourceEntry entry = sources[i];
			hash = Gen.HashCombine(hash, entry.Gene != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(entry.Gene) : 0);
			hash = Gen.HashCombine(hash, (int)entry.Origin);
		}
		hash = Gen.HashCombine(hash, GeneEffectFormatting.StableHash(selectionKey));
		hash = Gen.HashCombine(hash, contextPawn != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(contextPawn) : 0);
		if (state.CachedContext != null
			&& state.CachedContextThingId == state.SelectedThingId
			&& state.CachedCompareKey == selectionKey
			&& state.CachedContextHash == hash
			&& ReferenceEquals(state.CachedContext.Pawn, contextPawn))
		{
			return state.CachedContext;
		}
		GenePreviewContext context = builder();
		state.CachedContext = context;
		state.CachedContextThingId = state.SelectedThingId;
		state.CachedCompareKey = selectionKey;
		state.CachedContextHash = hash;
		return context;
	}

}
