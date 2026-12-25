using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>两个植入窗口共用的底栏摘要、确认前校验与拒绝消息。</summary>
internal static class ImplantPickerSupport
{
	/// <summary>有选中项时确认按钮是否可点（仅用于悬停提示阻断原因；按钮本身始终可点）。</summary>
	public static bool CanConfirm(ImplantabilityInfo info, out string? blockTooltip)
	{
		if (!info.HasGenes)
		{
			blockTooltip = "Asq_SelectXenogerm_EmptyGenes".Translate();
			return false;
		}
		if (info.MetTooLow)
		{
			blockTooltip = "Asq_SelectXenogerm_DisabledMetTooltip".Translate(info.ResultMetabolism, GeneTuning.BiostatRange.TrueMin);
			return false;
		}
		if (info.IdeoForbidden)
		{
			blockTooltip = ForbiddenTooltip(info);
			return false;
		}
		if (info.ArchiteShort)
		{
			blockTooltip = "Asq_SelectXenogerm_DisabledArchiteTooltip".Translate(info.ArchiteRequired, info.ArchiteHave);
			return false;
		}
		blockTooltip = null;
		return true;
	}

	/// <summary>BS-06：意识形态 / 基因禁止的短标签文案。</summary>
	public static string ForbiddenLabel(ImplantabilityInfo info)
	{
		return info.BsGeneForbidden
			? "Asq_SelectXenogerm_BsNoXenogerms".Translate()
			: "Asq_SelectXenogerm_IdeoForbidden".Translate();
	}

	/// <summary>BS-06：意识形态 / 基因禁止的悬停提示文案。</summary>
	public static string ForbiddenTooltip(ImplantabilityInfo info)
	{
		return info.BsGeneForbidden
			? "Asq_SelectXenogerm_DisabledBsNoXenogerms".Translate()
			: "Asq_SelectXenogerm_DisabledIdeoTooltip".Translate();
	}

	/// <summary>
	/// 确认前复检：与原版 Dialog_SelectXenogerm.Accept 相同的校验与拒绝消息（含 VCT 超凡植入体）。
	/// 返回 false 表示已被拒绝，调用方应保持窗口打开。
	/// </summary>
	public static bool ValidateOrReject(Pawn? pawn, Xenogerm? xenogerm)
	{
		if (pawn == null || xenogerm == null)
		{
			return false;
		}
		GeneSet? geneSet = xenogerm.GeneSet;
		if (geneSet == null)
		{
			return false;
		}
		// 与 CanConfirm 的“不包含任何基因”阻断口径一致：阻断提示已展示的选中项不能绕过确认。
		if (!ImplantabilityEvaluator.HasAnyGene(xenogerm))
		{
			Messages.Message("CannotGenericWorkCustom".Translate("OrderImplantationIntoPawn".Translate(pawn.Named("PAWN")).Resolve().UncapitalizeFirst()
				+ ": " + "Asq_SelectXenogerm_EmptyGenes".Translate()), pawn, MessageTypeDefOf.RejectInput, historical: false);
			return false;
		}
		int metabolism = GeneUtility.MetabolismAfterImplanting(pawn, geneSet);
		if (metabolism < GeneTuning.BiostatRange.TrueMin)
		{
			Messages.Message(string.Concat("OrderImplantationIntoPawn".Translate(pawn.Named("PAWN")).Resolve().UncapitalizeFirst()
				+ ": " + "ResultingMetTooLow".Translate() + " (", metabolism.ToString(), ")"), pawn, MessageTypeDefOf.RejectInput, historical: false);
			return false;
		}
		if (xenogerm.PawnIdeoDisallowsImplanting(pawn))
		{
			// BS-06：阻断来自 BS_NoXenogerms 基因时使用基因禁止文案，不再套用教义禁止；判定不确定时回退教义文案。
			bool? bsBlock = BsCompat.HasBsNoXenogermsBlock(pawn);
			string reason = bsBlock == true
				? "Asq_SelectXenogerm_DisabledBsNoXenogerms".Translate()
				: "IdeoligionForbids".Translate();
			Messages.Message("CannotGenericWorkCustom".Translate("OrderImplantationIntoPawn".Translate(pawn.Named("PAWN")).Resolve().UncapitalizeFirst()
				+ ": " + reason), pawn, MessageTypeDefOf.RejectInput, historical: false);
			return false;
		}
		if (VctArchiteCompat.LacksArchites(pawn, geneSet, out int architeRequired, out int architeHave))
		{
			Messages.Message("CannotGenericWorkCustom".Translate("OrderImplantationIntoPawn".Translate(pawn.Named("PAWN")).Resolve().UncapitalizeFirst()
				+ ": " + "Asq_ArchiteImplantLevelTooLow".Translate(architeRequired, architeHave)), pawn, MessageTypeDefOf.RejectInput, historical: false);
			return false;
		}
		return true;
	}

	/// <summary>
	/// 底栏中间摘要：最终代谢效率标签（空间不足时先省略饥饿率倍率，再只保留警告摘要）+ 植入警告摘要。
	/// </summary>
	public static void DrawFooterSummary(float footerY, float summaryLeft, float summaryRight,
		Pawn? pawn, GenePreviewContext? context, GenePreviewState state)
	{
		if (pawn == null || context == null)
		{
			return;
		}
		float maxFinalWidth = Mathf.Max(0f, summaryRight - summaryLeft - 64f);
		float fullWidth = ImplantPreviewUtil.MeasureFinalMetabolismLabel(context, pawn, state.Cache, out GenePreviewSnapshot? snapshot, includeHunger: true);
		bool includeHunger = fullWidth <= maxFinalWidth;
		float finalWidth = includeHunger ? fullWidth : ImplantPreviewUtil.MeasureFinalMetabolismLabel(snapshot);
		if (finalWidth > 0f && finalWidth <= maxFinalWidth)
		{
			Rect finalRect = new Rect(summaryRight - finalWidth, footerY + 2f, finalWidth, 38f);
			ImplantPreviewUtil.DrawFinalMetabolismLabel(finalRect, snapshot, TextAnchor.MiddleRight, includeHunger);
			summaryRight = finalRect.xMin - 8f;
		}

		Rect summaryRect = new(summaryLeft, footerY + 2f, Mathf.Max(0f, summaryRight - summaryLeft), 38f);
		(string summary, string? tooltip) = ImplantPreviewUtil.BuildWarningSummary(context, pawn, state.Cache);
		TextAnchor oldAnchor = Text.Anchor;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(summaryRect, summary.Truncate(summaryRect.width));
		if (Mouse.IsOver(summaryRect) && tooltip != null)
		{
			TooltipHandler.TipRegion(summaryRect, tooltip);
		}
		Text.Anchor = oldAnchor;
	}
}
