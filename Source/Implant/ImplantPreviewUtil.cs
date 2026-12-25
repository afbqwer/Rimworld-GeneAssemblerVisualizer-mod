using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 植入流程各窗口共用的文案、摘要与底栏小组件：异种胚芽名称、目标人物提示、底栏警告摘要、最终代谢效率标签。
/// 仅读取预览上下文与模拟快照，不写入任何游戏状态。
/// </summary>
internal static class ImplantPreviewUtil
{
	public static string XenogermLabel(Xenogerm? xenogerm)
	{
		string label = xenogerm?.LabelNoCount.ToString() ?? string.Empty;
		if (string.IsNullOrWhiteSpace(label))
		{
			label = xenogerm?.LabelCap.ToString() ?? string.Empty;
		}
		return string.IsNullOrWhiteSpace(label) ? "Asq_Implant_Unnamed".Translate() : label;
	}

	/// <summary>植入后目标人物将显示的异种人名；未命名时回退到模组兜底文案。</summary>
	public static string XenotypeAfterLabel(Xenogerm? xenogerm)
	{
		string? name = xenogerm?.xenotypeName;
		if (string.IsNullOrWhiteSpace(name))
		{
			name = "Asq_ImplantInfo_XenogermFallbackName".Translate();
		}
		return name;
	}

	public static string BuildPawnTooltip(Pawn? pawn)
	{
		if (pawn == null)
		{
			return string.Empty;
		}
		string tooltip = "Asq_Preview_PawnTooltip".Translate(
			pawn.LabelCap,
			PawnPickerSupport.BuildSubtitle(pawn),
			pawn.ageTracker.AgeNumberString,
			GenderUtility.GetLabel(pawn.gender, false));
		// VCT 超凡植入体开启时补充目标人物当前等级，便于判断能否植入含超凡基因的胚芽。
		if (VctArchiteCompat.IsEnabled)
		{
			tooltip += "\n" + "Asq_Preview_PawnArchiteImplant".Translate(VctArchiteCompat.GetArchiteImplantLevel(pawn));
		}
		return tooltip;
	}

	/// <summary>
	/// 底栏一行警告摘要及其悬停完整列表：替换现有异种基因、覆盖系谱基因、被抑制基因、重复副本。
	/// 植入预览窗口的“植入信息”分组与底栏共用同一份统计口径。
	/// </summary>
	public static (string Summary, string? Tooltip) BuildWarningSummary(GenePreviewContext? context, Pawn? pawn, GenePreviewCache cache)
	{
		if (context == null)
		{
			return ("Asq_Implant_Footer_NoWarnings".Translate(), null);
		}

		GenePreviewSnapshot? snapshot = pawn != null
			? cache.GetSnapshot(pawn, context.IncomingGenes, context.EmptySelectionClearsXenogenes)
			: null;

		List<string> parts = new();
		List<string> tooltipLines = new();

		// VCT 超凡植入体：目标人物等级不足以支撑该胚芽的超凡基因数时，作为首要阻塞警告展示。
		if (snapshot != null && VctArchiteCompat.LacksArchites(pawn, context.IncomingGenes, out int architeRequired, out int architeHave))
		{
			string line = "Asq_Implant_Footer_ArchiteShort".Translate(architeRequired, architeHave);
			parts.Add(line);
			tooltipLines.Add(line + "\n" + "Asq_Implant_Footer_ArchiteShortTip".Translate());
		}

		int replacedXenogenes = pawn?.genes?.Xenogenes.Count ?? 0;
		if (replacedXenogenes > 0)
		{
			string line = "Asq_Implant_Footer_ReplaceXenogenes".Translate(replacedXenogenes);
			parts.Add(line);
			tooltipLines.Add(line);
			if (pawn?.genes?.Xenogenes != null)
			{
				for (int i = 0; i < pawn.genes.Xenogenes.Count; i++)
				{
					Gene? gene = pawn.genes.Xenogenes[i];
					if (gene?.def != null)
					{
						tooltipLines.Add("  - " + gene.LabelCap);
					}
				}
			}
		}

		int overwrittenGermline = snapshot?.Sim.OverwrittenGenes.Count ?? 0;
		if (overwrittenGermline > 0)
		{
			string line = "Asq_Implant_Footer_OverwriteGermline".Translate(overwrittenGermline);
			parts.Add(line);
			tooltipLines.Add(line);
			for (int i = 0; i < snapshot!.Sim.OverwrittenGenes.Count; i++)
			{
				Gene gene = snapshot.Sim.OverwrittenGenes[i];
				if (gene?.def != null)
				{
					tooltipLines.Add("  - " + gene.def.LabelCap);
				}
			}
		}

		SelectionSummary selection = context.Selection;
		int rejectedByRace = snapshot?.Resolution.RejectedGenes.Count ?? 0;
		if (rejectedByRace > 0)
		{
			string line = "Asq_Implant_Footer_RejectedByRace".Translate(rejectedByRace);
			parts.Add(line);
			tooltipLines.Add(line + "\n" + "Asq_Implant_Footer_RejectedByRaceTip".Translate());
			for (int i = 0; i < snapshot!.Resolution.RejectedGenes.Count; i++)
			{
				GeneDef gene = snapshot.Resolution.RejectedGenes[i];
				if (gene != null)
				{
					tooltipLines.Add("  - " + gene.LabelCap);
				}
			}
		}

		int suppressed = selection.SuppressedGenes.Count;
		if (suppressed > 0)
		{
			string line = "Asq_Implant_Footer_Suppressed".Translate(suppressed);
			parts.Add(line);
			tooltipLines.Add(line);
			for (int i = 0; i < selection.SuppressedGenes.Count; i++)
			{
				GeneDef gene = selection.SuppressedGenes[i];
				if (gene != null)
				{
					tooltipLines.Add("  - " + gene.LabelCap);
				}
			}
		}

		int duplicates = selection.DuplicateCopies;
		if (duplicates > 0)
		{
			string line = "Asq_Implant_Footer_Duplicates".Translate(duplicates);
			parts.Add(line);
			tooltipLines.Add(line);
			foreach (KeyValuePair<GeneDef, int> pair in selection.Copies)
			{
				if (pair.Value > 1)
				{
					tooltipLines.Add("  - " + pair.Key.LabelCap + " ×" + pair.Value);
				}
			}
		}

		int randomConflictCount = snapshot != null ? snapshot.Sim.RandomConflictSet.Count : selection.RandomConflictSet.Count;
		if (randomConflictCount > 0)
		{
			parts.Add("Asq_Footer_RandomConflictCount".Translate(randomConflictCount));
			tooltipLines.Add("Asq_Selection_RandomConflictTooltip".Translate());
			if (snapshot != null)
			{
				for (int i = 0; i < snapshot.Sim.RandomConflictGroups.Count; i++)
				{
					tooltipLines.Add("  - " + GeneSimulationResult.JoinLabels(snapshot.Sim.RandomConflictGroups[i].Candidates));
				}
			}
			else
			{
				for (int i = 0; i < selection.RandomConflictGroups.Count; i++)
				{
					tooltipLines.Add("  - " + GeneSimulationResult.JoinLabels(selection.RandomConflictGroups[i]));
				}
			}
		}

		if (parts.Count == 0)
		{
			return ("Asq_Implant_Footer_NoWarnings".Translate(), null);
		}
		return (string.Join(" · ", parts), string.Join("\n", tooltipLines));
	}

	public const float MetabolismIconSize = 18f;

	private const float MetabolismIconGap = 4f;

	/// <summary>页脚“最终代谢率”的完整宽度（图标 + Small 字体文本）；无有效模拟结果时为“—”的宽度。</summary>
	public static float MeasureFinalMetabolismLabel(GenePreviewContext? context, Pawn? pawn, GenePreviewCache cache, out GenePreviewSnapshot? snapshot, bool includeHunger = false)
	{
		snapshot = context != null && pawn != null && context.Selection.AllGenes.Count > 0
			? cache.GetSnapshot(pawn, context.IncomingGenes, context.EmptySelectionClearsXenogenes)
			: null;
		return MeasureFinalMetabolismLabel(snapshot, includeHunger);
	}

	public static float MeasureFinalMetabolismLabel(GenePreviewSnapshot? snapshot, bool includeHunger = false)
	{
		string label = FormatFinalMetabolismLabel(snapshot, includeHunger);
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		float width = MetabolismIconSize + MetabolismIconGap + Text.CalcSize(label).x + 4f;
		Text.Font = oldFont;
		return width;
	}

	/// <summary>
	/// 绘制页脚最终代谢率：仅显示数值与饥饿率倍率（不显示计算过程），仅最终数值使用警示色。
	/// includeHunger 为 true 且当前宽度放不下时自动退回只显示数值。
	/// </summary>
	public static void DrawFinalMetabolismLabel(Rect rect, GenePreviewSnapshot? snapshot, TextAnchor anchor, bool includeHunger = false)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Small;
		string value;
		string suffix;
		if (snapshot == null)
		{
			value = "—";
			suffix = string.Empty;
		}
		else
		{
			GeneSimulationResult sim = snapshot.Sim;
			value = sim.FinalMetabolism.ToString();
			suffix = includeHunger ? "  " + GeneAssemblerDrawUtil.HungerRateLabel(sim.FinalMetabolism) : string.Empty;
			float fixedWidth = MetabolismIconSize + MetabolismIconGap;
			if (!string.IsNullOrEmpty(suffix)
				&& fixedWidth + Text.CalcSize(value).x + Text.CalcSize(suffix).x > rect.width)
			{
				suffix = string.Empty;
			}
		}
		float textWidth = Text.CalcSize(value).x + (string.IsNullOrEmpty(suffix) ? 0f : Text.CalcSize(suffix).x);
		float contentWidth = MetabolismIconSize + MetabolismIconGap + textWidth;
		float contentX = anchor == TextAnchor.MiddleRight
			? Mathf.Max(rect.xMin, rect.xMax - contentWidth)
			: rect.xMin;
		float iconY = rect.center.y - MetabolismIconSize * 0.5f;
		Texture2D? iconTex = GeneUtility.METTex?.Texture;
		GUI.color = snapshot != null ? Color.white : GeneAssemblerDrawUtil.SubtleGray;
		if (iconTex != null)
		{
			GUI.DrawTexture(new Rect(contentX, iconY, MetabolismIconSize, MetabolismIconSize), iconTex);
		}
		float textX = contentX + MetabolismIconSize + MetabolismIconGap;
		Rect textRect = new(textX, rect.y, Mathf.Max(0f, rect.xMax - textX), rect.height);
		if (snapshot == null)
		{
			Text.Anchor = TextAnchor.MiddleLeft;
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
			Widgets.Label(textRect, value.Truncate(textRect.width));
		}
		else
		{
			GeneAssemblerDrawUtil.DrawSegmentedLabel(textRect, string.Empty, value, suffix,
				GeneAssemblerDrawUtil.FinalMetabolismColor(snapshot.Sim.FinalMetabolism), TextAnchor.MiddleLeft);
		}
		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
		if (snapshot != null && Mouse.IsOver(rect))
		{
			Widgets.DrawHighlight(rect);
			string tip = snapshot.MetabolismTooltip ??= GenePreviewTooltip.BuildMetabolismTooltip(snapshot.Sim);
			TooltipHandler.TipRegion(rect, tip);
		}
	}

	private static string FormatFinalMetabolismLabel(GenePreviewSnapshot? snapshot, bool includeHunger)
	{
		if (snapshot == null)
		{
			return "—";
		}
		GeneSimulationResult sim = snapshot.Sim;
		return sim.FinalMetabolism.ToString()
			+ (includeHunger ? "  " + GeneAssemblerDrawUtil.HungerRateLabel(sim.FinalMetabolism) : string.Empty);
	}
}