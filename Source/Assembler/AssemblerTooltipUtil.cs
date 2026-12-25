using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 装配器窗口的提示文本构建：基因包、选中基因、模板及底部校验提示。
/// 只负责拼文本，不参与绘制。
/// </summary>
internal static class AssemblerTooltipUtil
{
	internal static string BuildActiveGeneTooltip(GeneDef gene, int copies)
	{
		StringBuilder sb = new();
		sb.Append("Asq_GeneTooltip_Selected".Translate());
		if (copies > 1)
		{
			sb.Append("\n");
			sb.Append("Asq_GeneTooltip_Duplicate".Translate(gene.LabelCap, copies));
		}
		return sb.ToString();
	}

	/// <summary>当前生效的 leftChosenGroups 来源：沙盒使用会话内即时计算的分组，否则读取原版 dialog 字段。</summary>
	internal static List<GeneLeftChosenGroup> GetLeftChosenGroupsForDisplay(Dialog_CreateXenogerm dialog)
	{
		SandboxSession? sandbox = SandboxSession.GetActive(dialog);
		return sandbox != null ? sandbox.LeftChosenGroups : GeneAssemblerDialogAccess.GetLeftChosenGroups(dialog);
	}

	internal static string BuildSuppressedGeneTooltip(Dialog_CreateXenogerm dialog, GeneDef gene)
	{
		List<GeneLeftChosenGroup> groups = GetLeftChosenGroupsForDisplay(dialog);
		for (int i = 0; i < groups.Count; i++)
		{
			GeneLeftChosenGroup group = groups[i];
			if (!group.overriddenGenes.Contains(gene))
			{
				continue;
			}
			StringBuilder sb = new();
			sb.Append("Asq_GeneTooltip_Suppressed".Translate(group.leftChosen.LabelCap));
			sb.Append("\n");
			sb.Append("GeneLeftmostActive".Translate());
			return sb.ToString();
		}
		return "Asq_GeneTooltip_SuppressedGeneric".Translate();
	}

	private static string PackDisplayLabel(PackInfo info)
	{
		return info.DuplicateCount > 1 ? info.Label + " x" + info.DuplicateCount : info.Label;
	}

	internal static string BuildPackGeneTooltip(PackInfo info, GeneDef gene, SelectionSummary selection)
	{
		StringBuilder sb = new();
		sb.Append("Asq_PackTooltip_Pack".Translate(PackDisplayLabel(info)).Colorize(ColoredText.TipSectionTitleColor));
		sb.Append("\n");
		sb.Append((info.Selected ? "Asq_PackTooltip_ClickRemove" : "Asq_PackTooltip_ClickAdd").Translate().Colorize(ColoredText.SubtleGrayColor));
		AppendPackBadges(sb, info);
		if (info.MatchedGeneTargets != null && info.MatchedGeneTargets.TryGetValue(gene, out List<GeneDef>? suppressTargets) && suppressTargets.Count > 0)
		{
			sb.Append("\n");
			sb.Append("Asq_GeneTooltip_SuppressTargets".Translate(AssemblerSearch.FormatGeneNames(suppressTargets))
				.Colorize(GeneAssemblerDrawUtil.OrangeColor));
		}
		if (info.Selected && selection.RandomConflictSet.Contains(gene))
		{
			sb.Append("\n");
			sb.Append("Asq_GeneTooltip_RandomChosenConflict".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor));
			List<GeneDef> others = GeneSimulationResult.GetOtherMembers(gene, selection.RandomConflictGroups);
			if (others.Count > 0)
			{
				sb.Append("\n").Append("Asq_GeneTooltip_RandomConflictOthers".Translate(GeneSimulationResult.JoinLabels(others))
					.Colorize(GeneAssemblerDrawUtil.WarnColor));
			}
		}
		else if (info.Selected && selection.SuppressedSet.Contains(gene))
		{
			sb.Append("\n");
			sb.Append("Asq_GeneTooltip_SuppressedGeneric".Translate().Colorize(GeneAssemblerDrawUtil.OrangeColor));
		}
		return sb.ToString();
	}

	private static void AppendPackBadges(StringBuilder sb, PackInfo info)
	{
		if (info.DuplicateCount > 1)
		{
			sb.Append("\n").Append("Asq_PackTooltip_IdenticalCopies".Translate(info.DuplicateCount).Colorize(ColoredText.SubtleGrayColor));
		}
		if (info.Unpowered)
		{
			sb.Append("\n").Append("GenepackUnusableGenebankUnpowered".Translate().Colorize(GeneAssemblerDrawUtil.OrangeColor));
		}
		if (info.Selected)
		{
			sb.Append("\n").Append("Asq_PackTooltip_Selected".Translate().Colorize(ColoredText.SubtleGrayColor));
		}
		if (info.Redundant)
		{
			sb.Append("\n").Append((info.Selected ? "Asq_PackTooltip_RedundantSelected" : "Asq_PackTooltip_Redundant").Translate().Colorize(ColoredText.SubtleGrayColor));
		}
		if (info.NewForPawn)
		{
			sb.Append("\n").Append("Asq_PackTooltip_NewForPawn".Translate().Colorize(ColoredText.SubtleGrayColor));
		}
		if (info.OverridesGermline)
		{
			sb.Append("\n").Append("Asq_PackTooltip_OverridesGermline".Translate().Colorize(GeneAssemblerDrawUtil.OrangeColor));
		}
		if (info.ContainsSuppressed)
		{
			sb.Append("\n").Append("Asq_PackTooltip_ContainsSuppressed".Translate().Colorize(GeneAssemblerDrawUtil.OrangeColor));
		}
	}

	internal static string BuildSelectedChipTooltip(Genepack pack, bool redundant, bool sandbox = false, string? displayLabel = null)
	{
		StringBuilder sb = new();
		sb.Append((displayLabel ?? pack.Label.CapitalizeFirst()).Colorize(ColoredText.TipSectionTitleColor));
		sb.Append("\n");
		List<GeneDef>? genes = pack.GeneSet?.GenesListForReading;
		if (genes != null)
		{
			sb.Append(string.Join(", ", genes.Where(g => g != null).Select(g => g.LabelCap.ToString())));
		}
		sb.Append("\n\n");
		sb.Append((sandbox ? "Asq_Sandbox_ChipTooltip" : "Asq_ChipTooltip_ClickRemove").Translate());
		if (redundant)
		{
			sb.Append("\n").Append("Asq_PackTooltip_RedundantSelected".Translate().Colorize(ColoredText.SubtleGrayColor));
		}
		return sb.ToString();
	}

	internal static string BuildSelectionWarningTooltip(Dialog_CreateXenogerm dialog, SelectionSummary selection)
	{
		List<string> lines = new();
		if (selection.SuppressedGenes.Count > 0)
		{
			lines.Add("GenesConflict".Translate() + ":");
			List<GeneLeftChosenGroup> groups = GetLeftChosenGroupsForDisplay(dialog);
			List<GeneDef> explained = new();
			for (int i = 0; i < groups.Count; i++)
			{
				GeneLeftChosenGroup group = groups[i];
				string suppressed = string.Join(", ", group.overriddenGenes.Select(g => g.LabelCap.ToString()));
				lines.Add("  • " + group.leftChosen.LabelCap + " (" + "Active".Translate() + ") ← " + suppressed + " (" + "Suppressed".Translate() + ")");
				for (int j = 0; j < group.overriddenGenes.Count; j++)
				{
					if (group.overriddenGenes[j] != null)
					{
						explained.Add(group.overriddenGenes[j]);
					}
				}
			}
			// 随机冲突导致的被覆盖基因不一定出现在原版 leftChosenGroups 里，这里补列，避免只显示标题。
			for (int i = 0; i < selection.SuppressedGenes.Count; i++)
			{
				GeneDef gene = selection.SuppressedGenes[i];
				if (gene != null && !explained.Contains(gene))
				{
					lines.Add("  • " + gene.LabelCap + " (" + "Suppressed".Translate() + ")");
				}
			}
		}
		if (selection.RandomConflictGroups.Count > 0)
		{
			lines.Add("Asq_Selection_RandomConflictTooltip".Translate());
			for (int i = 0; i < selection.RandomConflictGroups.Count; i++)
			{
				lines.Add("  • " + GeneSimulationResult.JoinLabels(selection.RandomConflictGroups[i]));
			}
		}
		if (selection.DuplicateCopies > 0)
		{
			lines.Add("Asq_Tooltip_DuplicateGenes".Translate() + ":");
			foreach (KeyValuePair<GeneDef, int> pair in selection.Copies.Where(p => p.Value > 1))
			{
				lines.Add("  • " + pair.Key.LabelCap + " ×" + pair.Value);
			}
		}
		if (selection.RedundantPackList.Count > 0)
		{
			lines.Add("Asq_Tooltip_RedundantPacks".Translate() + ":");
			AssemblerUIState? uiState = AssemblerUIState.Peek(dialog);
			for (int i = 0; i < selection.RedundantPackList.Count; i++)
			{
				Genepack redundantPack = selection.RedundantPackList[i];
				lines.Add("  • " + (uiState != null ? uiState.GetPackDisplayLabel(redundantPack) : redundantPack.Label.CapitalizeFirst()));
			}
		}
		return string.Join("\n", lines);
	}

	internal static string BuildTemplateGeneTooltip(GeneDef gene, bool available, string? providerLabel = null)
	{
		string tip = gene.LabelCap.Colorize(ColoredText.TipSectionTitleColor) + "\n\n" + gene.DescriptionFull;
		if (!available)
		{
			tip = tip + "\n\n" + "Asq_Template_PackMissingTip".Translate().Colorize(GeneAssemblerDrawUtil.FailColor);
		}
		else if (!providerLabel.NullOrEmpty())
		{
			tip = tip + "\n\n" + "Asq_Template_GeneProvidedBy".Translate(providerLabel).Colorize(GeneAssemblerDrawUtil.OkColor);
		}
		return tip;
	}

	internal static string BuildMissingGeneDefTooltip(string defName)
	{
		return "Asq_Template_MissingGeneDef".Translate().Colorize(ColoredText.TipSectionTitleColor)
			+ "\n\n" + "Asq_Template_MissingGeneDefDesc".Translate(defName).Colorize(GeneAssemblerDrawUtil.FailColor);
	}

	internal static string BuildTemplatePackTooltip(int index, TemplatePackView pack, bool available, bool partial = false)
	{
		StringBuilder sb = new();
		GeneSet? geneset = pack.Resolved;
		string label = !pack.Label.NullOrEmpty()
			? pack.Label
			: geneset != null && geneset.GenesListForReading.Count > 0
				? geneset.Label
				: string.Join("/", pack.RawGenes.Select(TemplateLibrary.FormatGeneName));
		if (label.NullOrEmpty())
		{
			label = "?";
		}
		sb.Append("Asq_Template_PackIndex".Translate(index + 1, label).Colorize(ColoredText.TipSectionTitleColor));
		string statusKey = available ? "Asq_Template_PackAvailable" : partial ? "Asq_Template_PackPartial" : "Asq_Template_PackMissing";
		Color statusColor = available ? GeneAssemblerDrawUtil.OkColor : partial ? GeneAssemblerDrawUtil.WarnColor : GeneAssemblerDrawUtil.FailColor;
		sb.Append("\n").Append(statusKey.Translate().Colorize(statusColor));
		if (!available)
		{
			string tipKey = partial ? "Asq_Template_PackPartialTip" : "Asq_Template_PackMissingTip";
			sb.Append("\n").Append(tipKey.Translate().Colorize(statusColor));
		}
		List<string> missingDefs = new List<string>();
		for (int i = 0; i < pack.RawGenes.Count; i++)
		{
			string defName = pack.RawGenes[i];
			if (!defName.NullOrEmpty() && TemplateLibrary.ResolvePackGene(pack, defName) == null)
			{
				missingDefs.Add(TemplateLibrary.FormatGeneName(defName));
			}
		}
		if (missingDefs.Count > 0)
		{
			sb.Append("\n").Append("Asq_Template_PackMissingDefs".Translate(string.Join(", ", missingDefs)).Colorize(GeneAssemblerDrawUtil.FailColor));
		}
		List<GeneDef>? genes = geneset?.GenesListForReading;
		if (genes != null && genes.Count > 0)
		{
			sb.Append("\n\n").Append(string.Join(", ", genes.Select(g => g.LabelCap.ToString())));
		}
		return sb.ToString();
	}
}