using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

public static class GenePreviewTooltip
{
	private static readonly Color TooltipOriginalLine = new(0.72f, 0.78f, 0.95f);

	private static readonly Color TooltipPreviewUp = new(0.48f, 0.9f, 0.58f);

	private static readonly Color TooltipPreviewDown = new(0.95f, 0.52f, 0.48f);

	private static readonly Color TooltipPreviewSame = new(0.82f, 0.82f, 0.86f);

	private static readonly Color TooltipPreviewOther = new(0.96f, 0.82f, 0.35f);

	/// <summary>基因农场增量预览的轻量提示：基因名 + 本次操作说明 + 原版描述。</summary>
	internal static string BuildFarmGeneTooltip(GeneDef gene, string note)
	{
		StringBuilder sb = new();
		if (gene == null)
		{
			return string.Empty;
		}
		sb.Append(gene.LabelCap);
		if (!note.NullOrEmpty())
		{
			sb.AppendLine();
			sb.Append(note);
		}
		if (!gene.description.NullOrEmpty())
		{
			sb.AppendLine();
			sb.AppendLine();
			sb.Append(gene.description);
		}
		return sb.ToString();
	}

	/// <summary>从模拟后效果画像读取技能适性合计（等价于旧逐基因 IsActive + AptitudeFor 口径）。</summary>
	internal static int SimulatedGeneAptitude(SkillDef skillDef, GeneEffectProfile after)
	{
		if (skillDef != null && after.Aptitudes.TryGetValue(skillDef, out AptitudeNetEffect? effect))
		{
			return effect.Level;
		}
		return 0;
	}

	internal static int PreviewSkillLevel(SkillRecord skill, GeneEffectProfile after)
	{
		return PreviewSkillLevel(skill, SimulatedGeneAptitude(skill.def, after));
	}

	public static int PreviewSkillLevel(SkillRecord skill, int aptitude)
	{
		if (skill == null || skill.TotallyDisabled || skill.PermanentlyDisabled)
		{
			return 0;
		}
		int level = skill.GetLevel(false);
		return Mathf.Clamp(level + aptitude, 0, 20);
	}

	public static string BuildSkillTooltip(SkillRecord skill, Pawn pawn, GeneSimulationResult sim)
	{
		StringBuilder sb = new();
		if (!skill.def.description.NullOrEmpty())
		{
			sb.AppendLine(skill.def.description);
			sb.AppendLine();
		}
		sb.AppendLine(Translator.Translate("SkillLevel") + ": " + skill.Level + " - " + skill.LevelDescriptor);
		sb.AppendLine("  - " + Translator.Translate("LearnedLevel") + ": " + skill.GetLevel(false));

		GeneEffectProfile before = pawn?.genes != null
			? GeneEffectCollector.Collect(pawn.genes.GenesListForReading, pawn, GeneOrigin.Endogene)
			: new GeneEffectProfile();
		GeneEffectProfile after = GeneEffectCollector.Collect(sim.Genes.GenesListForReading, pawn, GeneOrigin.Xenogene);

		if (after.Aptitudes.TryGetValue(skill.def, out AptitudeNetEffect? afterEffect))
		{
			foreach (GeneDef source in afterEffect.Sources)
			{
				int aptitude = PreviewGeneRules.AptitudeFor(source, skill.def);
				if (aptitude != 0)
				{
					sb.AppendLine("  - " + source.label.CapitalizeFirst() + OtherEffectRules.AgeGateSuffix(source) + ": " + aptitude.ToString("+0;-0;0"));
				}
			}
		}
		AppendBackstorySkillLines(sb, pawn, skill.def);
		if (!skill.TotallyDisabled && !skill.PermanentlyDisabled)
		{
			int preview = PreviewSkillLevel(skill, after);
			Color color = preview > skill.Level
				? TooltipPreviewUp
				: (preview < skill.Level ? TooltipPreviewDown : TooltipPreviewSame);
			sb.AppendLine();
			sb.AppendLine(ColoredText.Colorize(
				TranslatorFormattedStringExtensions.Translate("Asq_GenePreview_SkillOriginalValue", skill.Level),
				TooltipOriginalLine));
			sb.AppendLine(ColoredText.Colorize(
				TranslatorFormattedStringExtensions.Translate("Asq_GenePreview_SkillAfterXenogerm", preview),
				color));
			AppendSkillAptitudePreview(sb, skill, before, after);
		}
		if (sim.PassionBySkill.TryGetValue(skill.def, out PassionPreview? passionPreview) && passionPreview != null)
		{
			AppendPassionPreview(sb, passionPreview);
		}
		return sb.ToString().TrimEnd();
	}

	/// <summary>
	/// 按生效 / 失效的基因逐个列出技能等级加成的变化。
	/// 技能加成不像兴趣那样按事件顺序结算，而是由最终生效基因的 aptitude 汇总，因此这里比较前后生效集合。
	/// </summary>
	private static void AppendSkillAptitudePreview(StringBuilder sb, SkillRecord skill, GeneEffectProfile before, GeneEffectProfile after)
	{
		Dictionary<GeneDef, int> beforeCounts = new();
		List<GeneDef> beforeOrder = new();
		int beforeTotal = CollectActiveAptitudes(before, skill.def, beforeCounts, beforeOrder);

		Dictionary<GeneDef, int> afterCounts = new();
		List<GeneDef> afterOrder = new();
		int afterTotal = CollectActiveAptitudes(after, skill.def, afterCounts, afterOrder);

		bool changed = beforeTotal != afterTotal;
		if (!changed)
		{
			foreach (KeyValuePair<GeneDef, int> pair in beforeCounts)
			{
				if (!afterCounts.TryGetValue(pair.Key, out int afterCount) || afterCount != pair.Value)
				{
					changed = true;
					break;
				}
			}
		}
		if (!changed)
		{
			foreach (KeyValuePair<GeneDef, int> pair in afterCounts)
			{
				if (!beforeCounts.TryGetValue(pair.Key, out int beforeCount) || beforeCount != pair.Value)
				{
					changed = true;
					break;
				}
			}
		}
		if (!changed)
		{
			return;
		}

		int delta = afterTotal - beforeTotal;
		Color deltaColor = delta > 0
			? TooltipPreviewUp
			: (delta < 0 ? TooltipPreviewDown : TooltipPreviewSame);
		string arrow = delta > 0 ? " ▲" : (delta < 0 ? " ▼" : "");
		sb.AppendLine();
		sb.AppendLine("Asq_Preview_SkillAptitudeLine".Translate(
			FormatAptitude(beforeTotal).Colorize(TooltipOriginalLine),
			FormatAptitude(afterTotal).Colorize(deltaColor),
			arrow.Colorize(deltaColor)));

		for (int i = 0; i < beforeOrder.Count; i++)
		{
			GeneDef def = beforeOrder[i];
			int beforeCount = beforeCounts[def];
			afterCounts.TryGetValue(def, out int afterCount);
			int lost = beforeCount - afterCount;
			if (lost <= 0)
			{
				continue;
			}
			int aptitude = PreviewGeneRules.AptitudeFor(def, skill.def);
			sb.AppendLine("  - " + "Asq_Preview_SkillAptitudeLost".Translate(
				LabelWithCount(def, lost),
				FormatAptitude(aptitude)));
		}
		for (int i = 0; i < afterOrder.Count; i++)
		{
			GeneDef def = afterOrder[i];
			int afterCount = afterCounts[def];
			beforeCounts.TryGetValue(def, out int beforeCount);
			int gained = afterCount - beforeCount;
			if (gained <= 0)
			{
				continue;
			}
			int aptitude = PreviewGeneRules.AptitudeFor(def, skill.def);
			sb.AppendLine("  - " + "Asq_Preview_SkillAptitudeGained".Translate(
				LabelWithCount(def, gained),
				FormatAptitude(aptitude)));
		}
	}

	private static int CollectActiveAptitudes(GeneEffectProfile profile, SkillDef skillDef,
		Dictionary<GeneDef, int> counts, List<GeneDef> order)
	{
		if (!profile.Aptitudes.TryGetValue(skillDef, out AptitudeNetEffect? effect))
		{
			return 0;
		}
		int total = 0;
		for (int i = 0; i < effect.Sources.Count; i++)
		{
			GeneDef def = effect.Sources[i];
			if (def == null)
			{
				continue;
			}
			int aptitude = PreviewGeneRules.AptitudeFor(def, skillDef);
			if (aptitude == 0)
			{
				continue;
			}
			if (counts.TryGetValue(def, out int count))
			{
				counts[def] = count + 1;
			}
			else
			{
				counts[def] = 1;
				order.Add(def);
			}
			total += aptitude;
		}
		return total;
	}

	private static string FormatAptitude(int aptitude)
	{
		return aptitude.ToString("+0;-0;0");
	}

	private static string LabelWithCount(GeneDef def, int count)
	{
		string label = def.label.CapitalizeFirst();
		return count > 1 ? label + " ×" + count : label;
	}

	private static void AppendPassionPreview(StringBuilder sb, PassionPreview preview)
	{
		sb.AppendLine();
		if (preview.Changed)
		{
			bool comparable = preview.TryGetComparableDirection(out bool up);
			string arrow = comparable ? (up ? " ▲" : " ▼") : " ●";
			Color afterColor = comparable
				? (up ? TooltipPreviewUp : TooltipPreviewDown)
				: TooltipPreviewOther;
			sb.AppendLine("Asq_Preview_PassionLine".Translate(
				preview.Before.GetLabel().Colorize(TooltipOriginalLine),
				preview.After.GetLabel().Colorize(afterColor),
				arrow.Colorize(afterColor)));
		}
		else
		{
			sb.AppendLine(("Asq_Preview_PassionLineUnchanged".Translate(preview.Before.GetLabel()))
				.Colorize(TooltipPreviewSame));
		}

		for (int i = 0; i < preview.Steps.Count; i++)
		{
			PassionStep step = preview.Steps[i];
			string stepKey = step.Kind == PassionStepKind.RemovedXenogerm
				? "Asq_Preview_PassionStepRemoved"
				: "Asq_Preview_PassionStepAdded";
			string line = stepKey.Translate(step.Gene.LabelCap, step.From.GetLabel(), step.To.GetLabel());
			if (step.From == step.To)
			{
				line += " " + "Asq_Preview_PassionNoChangeParen".Translate();
			}
			sb.AppendLine("  - " + line);
			if (step.GeneInactive)
			{
				sb.AppendLine("    - " + "Asq_Preview_PassionStepInactive".Translate()
					.Colorize(GeneAssemblerDrawUtil.WarnColor));
			}
		}
	}

	private static void AppendBackstorySkillLines(StringBuilder sb, Pawn? pawn, SkillDef def)
	{
		if (pawn == null)
		{
			return;
		}
		AppendFor(pawn.story?.Childhood);
		AppendFor(pawn.story?.Adulthood);

		void AppendFor(BackstoryDef? backstory)
		{
			if (backstory?.skillGains == null)
			{
				return;
			}
			foreach (SkillGain skillGain in backstory.skillGains)
			{
				if (skillGain.skill == def && skillGain.amount != 0)
				{
					sb.AppendLine("  - " + backstory.TitleShortFor(pawn.gender).CapitalizeFirst()
						+ " (" + Translator.Translate("Backstory") + "): " + skillGain.amount.ToString("+0;-0;0"));
				}
			}
		}
	}

	internal static string BuildTraitPillTooltip(GenePreviewTraits.TraitPillModel model, Pawn pawn)
	{
		if (model.Trait != null)
		{
			// 直接复用真实 Trait 的 TipString：原版只会重写其私有的临时 suppressedReasons 缓存（不参与存档），
			// 且需要用同一个 Trait 实例做 `allTrait != this` 比较；临时构造 Trait 会把真实 Trait 自身误列为抑制来源。
			string text = model.Trait.TipString(pawn).ToString();
			if (model.Kind == GenePreviewTraits.PillKind.WouldBeRemoved)
			{
				text = text + "\n\n" + "Asq_GenePreview_TraitRemovedByGenes".Translate().ToString();
			}
			return text;
		}
		if (model.Def != null)
		{
			string text = new Trait(model.Def, model.Degree, false).TipString(pawn).ToString();
			if (model.Kind == GenePreviewTraits.PillKind.WouldBeUnsuppressed)
			{
				return text + "\n\n" + "Asq_GenePreview_TraitUnsuppressedByGenes".Translate().ToString();
			}
			return text + "\n\n" + "Asq_GenePreview_TraitAddedByGenes".Translate().ToString();
		}
		return string.Empty;
	}

	internal static string BuildTargetGeneTooltip(Gene gene, bool isXenogerm, bool willBeReplaced, bool implant = false, bool randomConflict = false, bool alreadyOverridden = false, IReadOnlyList<GeneDef>? randomConflictOthers = null, bool missingPrerequisite = false)
	{
		GeneDef def = gene.def;
		StringBuilder sb = new();
		sb.Append(def.LabelCap.Colorize(ColoredText.TipSectionTitleColor));
		sb.Append("\n\n").Append(def.DescriptionFull);
		if (AgCompat.IsSelfReplacingDef(def))
		{
			// AG-02：加入后自我替换为随机基因 / 异种型，预览不模拟其 PostAdd 替换行为。
			sb.Append("\n").Append("Asq_Summary_Other_SelfReplacing_Note".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor));
		}
		if (AgCompat.IsCharacterCreationOnly(def))
		{
			// AG-06：携带 AG_OnlyOnCharacterCreation 标签的基因，仅角色创建 / 开局时生效，游戏中途加入不生效。
			sb.Append("\n").Append("Asq_Summary_Other_CharacterCreationOnly_Note".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor));
		}
		if (missingPrerequisite)
		{
			sb.Append("\n").Append(OtherEffectRules.PrerequisiteMissingText(def).Colorize(GeneAssemblerDrawUtil.WarnColor));
		}
		sb.Append("\n\n").Append((isXenogerm ? "Asq_Preview_GeneSource_Xenogerm" : "Asq_Preview_GeneSource_Germline")
			.Translate().Colorize(ColoredText.SubtleGrayColor));
		sb.Append("\n").Append("Asq_Preview_GeneMetabolic".Translate(def.biostatMet.ToStringWithSign()));
		sb.Append("\n").Append("Asq_Preview_GeneComplexity".Translate(def.biostatCpx));
		if (!alreadyOverridden && gene.overriddenByGene != null)
		{
			// BS-02：覆盖者为 BS DummyGene 占位时显示“前置 / 条件未满足”，不把占位基因名写进覆盖提示。
			if (BsCompat.IsBsDummyOverride(gene))
			{
				sb.Append("\n").Append("Asq_Summary_BsConditionNotMet".Translate()
					.Colorize(GeneAssemblerDrawUtil.WarnColor));
			}
			else
			{
				sb.Append("\n").Append("Asq_Preview_GeneOverridden".Translate(gene.overriddenByGene?.def?.label ?? "?")
					.Colorize(GeneAssemblerDrawUtil.OrangeColor));
			}
		}
		else if (!alreadyOverridden && gene.pawn?.ageTracker != null)
		{
			// 4.0.2：未满足年龄门槛时说明具体原因，不改用笼统的“未满足生效条件”。
			string? ageReason = OtherEffectRules.AgeInactiveReason(def, gene.pawn.ageTracker.AgeBiologicalYears);
			if (!ageReason.NullOrEmpty())
			{
				sb.Append("\n").Append(ageReason!.Colorize(GeneAssemblerDrawUtil.WarnColor));
			}
		}
		if (!alreadyOverridden && randomConflict)
		{
			sb.Append("\n").Append("Asq_Preview_GeneRandomConflict".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor));
			AppendRandomConflictOthers(sb, randomConflictOthers);
		}
		if (isXenogerm && willBeReplaced)
		{
			string replaceKey = implant ? "Asq_Preview_GeneWillBeReplacedByImplant" : "Asq_Preview_GeneWillBeReplaced";
			sb.Append("\n\n").Append(replaceKey.Translate().Colorize(GeneAssemblerDrawUtil.WarnColor));
		}
		return sb.ToString();
	}

	/// <summary>植入预览中“将植入的异种基因”迷你图标的提示：不依赖装配器对话框，只读展示来源与抑制/重复/随机冲突状态。</summary>
	internal static string BuildIncomingGeneTooltip(GeneDef gene, SelectionSummary selection, bool templatePreview = false, bool? simSuppressed = null, bool randomConflict = false, IReadOnlyList<GeneDef>? randomConflictOthers = null, bool rejected = false, bool missingPrerequisite = false, string? inactiveReason = null)
	{
		bool suppressed = simSuppressed ?? selection.SuppressedSet.Contains(gene);
		int copies = selection.CopiesOf(gene);
		StringBuilder sb = new();
		sb.Append(gene.LabelCap.Colorize(ColoredText.TipSectionTitleColor));
		sb.Append("\n\n").Append(gene.DescriptionFull);
		if (AgCompat.IsSelfReplacingDef(gene))
		{
			// AG-02：加入后自我替换为随机基因 / 异种型，预览不模拟其 PostAdd 替换行为。
			sb.Append("\n").Append("Asq_Summary_Other_SelfReplacing_Note".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor));
		}
		if (suppressed && AgCompat.IsConditionUnconfirmedDef(gene))
		{
			// AG-02：机械师 / 潜尸者身份条件依赖实时状态，无人物基线无法确认，未按生效计入。
			sb.Append("\n").Append("Asq_Summary_AgConditionUnconfirmed".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor));
		}
		if (AgCompat.IsCharacterCreationOnly(gene))
		{
			// AG-06：携带 AG_OnlyOnCharacterCreation 标签的基因，仅角色创建 / 开局时生效，游戏中途加入不生效。
			sb.Append("\n").Append("Asq_Summary_Other_CharacterCreationOnly_Note".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor));
		}
		if (missingPrerequisite)
		{
			sb.Append("\n").Append(OtherEffectRules.PrerequisiteMissingText(gene).Colorize(GeneAssemblerDrawUtil.WarnColor));
		}
		if (!inactiveReason.NullOrEmpty())
		{
			sb.Append("\n").Append(inactiveReason!.Colorize(GeneAssemblerDrawUtil.WarnColor));
		}
		if (OtherEffectRules.HasViolent(gene.disabledWorkTags))
		{
			sb.Append("\n").Append("Asq_Summary_ViolentSideEffect".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor));
		}
		sb.Append("\n\n");
		if (rejected)
		{
			sb.Append("Asq_GeneTooltip_RejectedByRace".Translate().Colorize(GeneAssemblerDrawUtil.FailColor));
			if (copies > 1)
			{
				sb.Append("\n").Append("Asq_GeneTooltip_Duplicate".Translate(gene.LabelCap, copies));
			}
		}
		else if (randomConflict)
		{
			sb.Append("Asq_GeneTooltip_RandomChosenConflict".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor));
			AppendRandomConflictOthers(sb, randomConflictOthers);
			if (copies > 1)
			{
				sb.Append("\n").Append("Asq_GeneTooltip_Duplicate".Translate(gene.LabelCap, copies));
			}
		}
		else if (suppressed)
		{
			sb.Append("Asq_GeneTooltip_SuppressedGeneric".Translate().Colorize(GeneAssemblerDrawUtil.OrangeColor));
		}
		else
		{
			StringBuilder status = new();
			status.Append("Asq_GeneTooltip_Selected".Translate());
			if (copies > 1)
			{
				status.Append("\n").Append("Asq_GeneTooltip_Duplicate".Translate(gene.LabelCap, copies));
			}
			sb.Append(status.ToString().Colorize(ColoredText.SubtleGrayColor));
		}
		sb.Append("\n\n").Append((templatePreview ? "Asq_Preview_GeneSource_Template" : "Asq_Preview_GeneSource_Implant").Translate().Colorize(ColoredText.SubtleGrayColor));
		return sb.ToString();
	}

	/// <summary>植入预览基因摘要行的悬停提示：最终生效基因列表 + 被抑制基因 + 随机生效冲突。</summary>
	private static void AppendRandomConflictOthers(StringBuilder sb, IReadOnlyList<GeneDef>? others)
	{
		if (others == null || others.Count == 0)
		{
			return;
		}
		sb.Append("\n").Append("Asq_GeneTooltip_RandomConflictOthers".Translate(GeneSimulationResult.JoinLabels(others))
			.Colorize(GeneAssemblerDrawUtil.WarnColor));
	}

	internal static string BuildImplantSummaryTooltip(SelectionSummary selection, GeneSetResolution? resolution = null)
	{
		StringBuilder sb = new();
		List<GeneDef> active = FilterRejected(selection.ActiveGenes, resolution);
		string activeNames = string.Join(", ", active.Select(g => g.LabelCap.ToString()));
		sb.Append("Asq_Implant_GenesSummaryTip".Translate(selection.AllGenes.Count, activeNames));
		AppendRejectedByRace(sb, resolution);
		if (selection.SuppressedGenes.Count > 0)
		{
			sb.Append("\n\n").Append("Asq_Selection_SuppressedGenes".Translate(selection.SuppressedGenes.Count));
			sb.Append(": ").Append(string.Join(", ", selection.SuppressedGenes.Select(g => g.LabelCap.ToString())));
		}
		if (selection.RandomConflictGroups.Count > 0)
		{
			sb.Append("\n\n").Append("Asq_Selection_RandomConflictTooltip".Translate());
			for (int i = 0; i < selection.RandomConflictGroups.Count; i++)
			{
				sb.Append("\n").Append("  • ").Append(GeneSimulationResult.JoinLabels(selection.RandomConflictGroups[i]));
			}
		}
		return sb.ToString();
	}

	/// <summary>从“生效基因名列表”中剔除被目标种族基因限制拒绝的基因。</summary>
	private static List<GeneDef> FilterRejected(List<GeneDef> genes, GeneSetResolution? resolution)
	{
		if (resolution == null || resolution.RejectedSet.Count == 0)
		{
			return genes;
		}
		List<GeneDef> filtered = new(genes.Count);
		for (int i = 0; i < genes.Count; i++)
		{
			GeneDef gene = genes[i];
			if (gene != null && !resolution.RejectedSet.Contains(gene))
			{
				filtered.Add(gene);
			}
		}
		return filtered;
	}

	/// <summary>追加被目标种族拒收的基因清单（HAR 基因限制，植入后不会生效）。</summary>
	private static void AppendRejectedByRace(StringBuilder sb, GeneSetResolution? resolution)
	{
		if (resolution == null || resolution.RejectedGenes.Count == 0)
		{
			return;
		}
		sb.Append("\n\n").Append("Asq_Selection_RejectedByRace".Translate(resolution.RejectedGenes.Count));
		sb.Append(": ").Append(string.Join(", ", resolution.RejectedGenes.Select(g => g.LabelCap.ToString())));
	}

	internal static string BuildMiniGeneTooltip(Dialog_CreateXenogerm dialog, GeneDef gene, bool suppressed, int copies, bool randomConflict = false, IReadOnlyList<GeneDef>? randomConflictOthers = null, bool rejected = false, bool missingPrerequisite = false)
	{
		string tip = gene.LabelCap.Colorize(ColoredText.TipSectionTitleColor) + "\n\n" + gene.DescriptionFull;
		if (AgCompat.IsSelfReplacingDef(gene))
		{
			tip += "\n" + "Asq_Summary_Other_SelfReplacing_Note".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor);
		}
		if (suppressed && AgCompat.IsConditionUnconfirmedDef(gene))
		{
			tip += "\n" + "Asq_Summary_AgConditionUnconfirmed".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor);
		}
		if (missingPrerequisite)
		{
			tip += "\n" + OtherEffectRules.PrerequisiteMissingText(gene).Colorize(GeneAssemblerDrawUtil.WarnColor);
		}
		if (OtherEffectRules.HasViolent(gene.disabledWorkTags))
		{
			tip += "\n" + "Asq_Summary_ViolentSideEffect".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor);
		}
		if (rejected)
		{
			StringBuilder rejectedNote = new();
			rejectedNote.Append("Asq_GeneTooltip_RejectedByRace".Translate());
			if (copies > 1)
			{
				rejectedNote.Append("\n").Append("Asq_GeneTooltip_Duplicate".Translate(gene.LabelCap, copies));
			}
			tip = tip + "\n\n" + rejectedNote.ToString().Colorize(GeneAssemblerDrawUtil.FailColor);
		}
		else if (randomConflict)
		{
			// 随机冲突按随机结果展示，不再提示“被另一个所选基因抑制”。
			StringBuilder randomNote = new();
			randomNote.Append("Asq_GeneTooltip_RandomChosenConflict".Translate());
			AppendRandomConflictOthers(randomNote, randomConflictOthers);
			if (copies > 1)
			{
				randomNote.Append("\n").Append("Asq_GeneTooltip_Duplicate".Translate(gene.LabelCap, copies));
			}
			tip = tip + "\n\n" + randomNote.ToString().Colorize(GeneAssemblerDrawUtil.WarnColor);
		}
		else
		{
			string status = suppressed
				? AssemblerTooltipUtil.BuildSuppressedGeneTooltip(dialog, gene)
				: AssemblerTooltipUtil.BuildActiveGeneTooltip(gene, copies);
			if (!status.NullOrEmpty())
			{
				tip = tip + "\n\n" + status.Colorize(suppressed ? GeneAssemblerDrawUtil.OrangeColor : ColoredText.SubtleGrayColor);
			}
		}
		tip = tip + "\n\n" + "Asq_Preview_GeneClickHint".Translate().Colorize(ColoredText.SubtleGrayColor);
		return tip;
	}

	internal static string BuildMiniSelectionTooltip(SelectionSummary selection, GeneSetResolution? resolution = null)
	{
		StringBuilder sb = new();
		List<GeneDef> active = FilterRejected(selection.ActiveGenes, resolution);
		sb.Append("Asq_Selection_Header".Translate(selection.Packs.Count, active.Count));
		if (active.Count > 0)
		{
			sb.Append("\n\n");
			sb.Append(string.Join(", ", active.Select(g => g.LabelCap.ToString())));
		}
		AppendRejectedByRace(sb, resolution);
		if (selection.SuppressedGenes.Count > 0)
		{
			sb.Append("\n\n").Append("Asq_Selection_SuppressedGenes".Translate(selection.SuppressedGenes.Count));
			sb.Append(": ");
			sb.Append(string.Join(", ", selection.SuppressedGenes.Select(g => g.LabelCap.ToString())));
		}
		if (selection.RandomConflictGroups.Count > 0)
		{
			sb.Append("\n\n").Append("Asq_Selection_RandomConflictTooltip".Translate());
			for (int i = 0; i < selection.RandomConflictGroups.Count; i++)
			{
				sb.Append("\n").Append("  • ").Append(GeneSimulationResult.JoinLabels(selection.RandomConflictGroups[i]));
			}
		}
		return sb.ToString();
	}

	internal static string BuildOverwrittenTooltip(GeneSimulationResult sim)
	{
		StringBuilder sb = new();
		if (sim.OverwrittenGenes.Count == 0)
		{
			sb.Append("Asq_Preview_NoOverwritten".Translate());
		}
		else
		{
			sb.Append("Asq_Preview_OverwrittenTooltipTitle".Translate());
			sb.Append("\n\n");
			for (int i = 0; i < sim.OverwrittenGenes.Count; i++)
			{
				Gene gene = sim.OverwrittenGenes[i];
				string overriderLabel = BsCompat.IsBsDummyOverride(gene)
					? "Asq_Summary_BsConditionNotMet".Translate().ToString()
					: gene.overriddenByGene?.def?.label ?? "?";
				sb.Append("• ").Append(gene.def?.label ?? "?").Append(" ← ").Append(overriderLabel);
				if (i < sim.OverwrittenGenes.Count - 1)
				{
					sb.Append("\n");
				}
			}
		}
		if (sim.RandomConflictSet.Count > 0)
		{
			sb.Append("\n\n").Append("Asq_Preview_RandomConflictTooltip".Translate()).Append(": ");
			sb.Append(GeneSimulationResult.JoinLabels(sim.RandomConflictGenes));
		}
		return sb.ToString();
	}

	internal static string BuildSelectionRandomConflictTooltip(SelectionSummary selection)
	{
		StringBuilder sb = new();
		sb.Append("Asq_Selection_RandomConflictTooltip".Translate());
		for (int i = 0; i < selection.RandomConflictGroups.Count; i++)
		{
			sb.Append("\n  • ").Append(GeneSimulationResult.JoinLabels(selection.RandomConflictGroups[i]));
		}
		return sb.ToString();
	}

	internal static string BuildMetabolismTooltip(GeneSimulationResult sim)
	{
		StringBuilder sb = new();
		sb.Append(GeneAssemblerDrawUtil.FinalMetabolismPrefix.Colorize(ColoredText.TipSectionTitleColor));
		sb.Append(GeneAssemblerDrawUtil.FinalMetabolismValue(sim.FinalMetabolism)
			.Colorize(GeneAssemblerDrawUtil.FinalMetabolismColor(sim.FinalMetabolism)));
		sb.Append(GeneAssemblerDrawUtil.FinalMetabolismHungerPart(sim.FinalMetabolism)
			.Colorize(ColoredText.TipSectionTitleColor));
		sb.Append("\n\n");
		sb.Append("Asq_Preview_MetabolismTooltip_Germline".Translate(sim.EndogeneMetabolism.ToStringWithSign()));
		sb.Append('\n').Append("Asq_Preview_MetabolismTooltip_Incoming".Translate(sim.IncomingMetabolism.ToStringWithSign()));
		sb.Append("\n\n").Append(BuildOverwrittenTooltip(sim));
		return sb.ToString();
	}

	internal static string BuildStatChangeTooltip(GenePreviewStats.StatChange change)
	{
		StringBuilder sb = new();
		sb.Append(change.Stat.LabelCap.Colorize(ColoredText.TipSectionTitleColor));
		if (!change.Stat.description.NullOrEmpty())
		{
			sb.Append("\n\n").Append(change.Stat.description);
		}
		sb.Append("\n\n").Append("Asq_Preview_StatTooltip_Current".Translate());
		AppendStatSources(sb, change.Stat, change.BeforeSources);
		sb.Append("\n").Append("Asq_Preview_StatTooltip_After".Translate());
		AppendStatSources(sb, change.Stat, change.AfterSources);
		sb.Append("\n\n").Append("Asq_Preview_StatTooltip_Note".Translate().Colorize(ColoredText.SubtleGrayColor));
		return sb.ToString();
	}

	internal static string BuildStatTotalTooltip(GenePreviewStats.StatTotalChange change)
	{
		StringBuilder sb = new();
		sb.Append(change.Stat.LabelCap.Colorize(ColoredText.TipSectionTitleColor));
		if (!change.Stat.description.NullOrEmpty())
		{
			sb.Append("\n\n").Append(change.Stat.description);
		}
		sb.Append("\n\n").Append("Asq_Preview_StatTooltip_CurrentTotal".Translate(
			GenePreviewStats.FormatStatValue(change.Stat, change.BeforeValue)));
		sb.Append("\n").Append("Asq_Preview_StatTooltip_AfterTotal".Translate(
			GenePreviewStats.FormatStatValue(change.Stat, change.AfterValue)));
		if (change.DirectChange != null)
		{
			sb.Append("\n\n").Append("Asq_Preview_StatTooltip_Current".Translate());
			AppendStatSources(sb, change.Stat, change.DirectChange.BeforeSources);
			sb.Append("\n").Append("Asq_Preview_StatTooltip_After".Translate());
			AppendStatSources(sb, change.Stat, change.DirectChange.AfterSources);
		}
		else
		{
			sb.Append("\n\n").Append("Asq_Preview_StatTooltip_Indirect".Translate().Colorize(ColoredText.SubtleGrayColor));
		}
		sb.Append("\n\n").Append("Asq_Preview_StatTooltip_NoteTotals".Translate().Colorize(ColoredText.SubtleGrayColor));
		return sb.ToString();
	}

	internal static string BuildCapacityChangeTooltip(GenePreviewStats.CapacityChange change)
	{
		StringBuilder sb = new();
		sb.Append(change.Capacity.LabelCap.Colorize(ColoredText.TipSectionTitleColor));
		if (!change.Capacity.description.NullOrEmpty())
		{
			sb.Append("\n\n").Append(change.Capacity.description);
		}
		sb.Append("\n\n").Append("Asq_Preview_StatTooltip_Current".Translate());
		AppendCapacitySources(sb, change.BeforeSources);
		sb.Append("\n").Append("Asq_Preview_StatTooltip_After".Translate());
		AppendCapacitySources(sb, change.AfterSources);
		sb.Append("\n\n").Append("Asq_Preview_CapTooltip_Note".Translate().Colorize(ColoredText.SubtleGrayColor));
		return sb.ToString();
	}

	internal static string BuildConditionalChangeTooltip(GenePreviewStats.ConditionalChange change)
	{
		StringBuilder sb = new();
		sb.Append(change.Stat.LabelCap.Colorize(ColoredText.TipSectionTitleColor));
		if (!change.Stat.description.NullOrEmpty())
		{
			sb.Append("\n\n").Append(change.Stat.description);
		}
		string condition = change.ConditionLabel.NullOrEmpty()
			? "Asq_Summary_ConditionFallback".Translate()
			: change.ConditionLabel!;
		string effect = GenePreviewStats.FormatConditionalEffect(change.Stat, change.Offset, change.Factor);
		sb.Append("\n\n").Append("Asq_Preview_ConditionalTooltip_Condition".Translate(condition));
		sb.Append("\n").Append("Asq_Preview_ConditionalTooltip_Effect".Translate(effect));
		string sourceKey = change.Added ? "Asq_Preview_ConditionalTooltip_AddedSource" : "Asq_Preview_ConditionalTooltip_RemovedSource";
		sb.Append("\n").Append(sourceKey.Translate(change.Gene.LabelCap + OtherEffectRules.AgeGateSuffix(change.Gene)));
		string statusKey;
		if (!change.Evaluated)
		{
			statusKey = "Asq_Preview_ConditionalTooltip_NotEvaluated";
		}
		else if (change.Added)
		{
			statusKey = change.Applies
				? "Asq_Preview_ConditionalTooltip_AddedApplied"
				: "Asq_Preview_ConditionalTooltip_AddedNotApplied";
		}
		else
		{
			statusKey = change.Applies
				? "Asq_Preview_ConditionalTooltip_RemovedApplied"
				: "Asq_Preview_ConditionalTooltip_RemovedNotApplied";
		}
		sb.Append("\n\n").Append(statusKey.Translate());
		return sb.ToString();
	}

	internal static string BuildDamageFactorChangeTooltip(GenePreviewStats.DamageFactorChange change)
	{
		StringBuilder sb = new();
		sb.Append(change.Damage.LabelCap.Colorize(ColoredText.TipSectionTitleColor));
		sb.Append("\n\n").Append("Asq_Preview_StatTooltip_Current".Translate());
		AppendDamageSources(sb, change.BeforeSources);
		sb.Append("\n").Append("Asq_Preview_StatTooltip_After".Translate());
		AppendDamageSources(sb, change.AfterSources);
		sb.Append("\n\n").Append("Asq_Preview_DamageFactorTooltip_Note".Translate().Colorize(ColoredText.SubtleGrayColor));
		return sb.ToString();
	}

	internal static string BuildAbilityChangeTooltip(GenePreviewStats.AbilityChange change)
	{
		StringBuilder sb = new();
		sb.Append(change.Ability.LabelCap.Colorize(ColoredText.TipSectionTitleColor));
		if (!change.Ability.description.NullOrEmpty())
		{
			sb.Append("\n\n").Append(change.Ability.description);
		}
		sb.Append("\n\n").Append(change.Added
			? "Asq_Preview_AbilityTooltip_Gained".Translate()
			: "Asq_Preview_AbilityTooltip_Lost".Translate());
		sb.Append("\n").Append("Asq_Summary_TooltipSources".Translate());
		for (int i = 0; i < change.Sources.Count; i++)
		{
			sb.Append("\n  - ").Append(change.Sources[i].LabelCap).Append(OtherEffectRules.AgeGateSuffix(change.Sources[i]));
		}
		return sb.ToString();
	}

	/// <summary>F-04：对比模式情绪 / 想法变化行的悬停提示。</summary>
	internal static string BuildThoughtChangeTooltip(GenePreviewStats.ThoughtChange change)
	{
		StringBuilder sb = new();
		sb.Append(change.Label.Colorize(ColoredText.TipSectionTitleColor));
		if (change.Stage != null && !change.Stage.description.NullOrEmpty())
		{
			sb.Append("\n\n").Append(change.Stage.description);
		}
		string mood = change.MoodText;
		string semanticKey;
		if (change.Kind == ThoughtEffectKind.Granted)
		{
			semanticKey = change.Added
				? "Asq_Preview_ThoughtTooltip_Gained"
				: "Asq_Preview_ThoughtTooltip_Lost";
		}
		else
		{
			semanticKey = change.Added
				? "Asq_Preview_ThoughtTooltip_Nullified"
				: "Asq_Preview_ThoughtTooltip_NoLongerNullified";
		}
		sb.Append("\n\n").Append(semanticKey.Translate(mood));
		if (change.Kind == ThoughtEffectKind.Nullified && change.MoodEffect < 0f)
		{
			sb.Append("\n").Append("Asq_Preview_ThoughtTooltip_NegativeRemoved".Translate());
		}
		if (change.Kind == ThoughtEffectKind.Nullified && change.AlsoGrantedBy.Count > 0)
		{
			sb.Append("\n").Append("Asq_Summary_Thought_AggregateNote".Translate(
				string.Join(", ", change.AlsoGrantedBy.Select(g => g.LabelCap.ToString())),
				string.Join(", ", change.Sources.Select(g => g.LabelCap.ToString()))));
		}
		sb.Append("\n\n").Append("Asq_Summary_TooltipSources".Translate());
		for (int i = 0; i < change.Sources.Count; i++)
		{
			sb.Append("\n  - ").Append(change.Sources[i].LabelCap).Append(OtherEffectRules.AgeGateSuffix(change.Sources[i]));
		}
		return sb.ToString();
	}

	private static void AppendDamageSources(StringBuilder sb, IReadOnlyList<GenePreviewStats.DamageFactorContribution> sources)
	{
		if (sources == null || sources.Count == 0)
		{
			sb.Append("\n  - ").Append("Asq_Preview_StatNone".Translate());
			return;
		}
		for (int i = 0; i < sources.Count; i++)
		{
			GenePreviewStats.DamageFactorContribution contribution = sources[i];
			string geneLabel = contribution.Gene?.LabelCap.ToString() ?? "?";
			sb.Append("\n  - ").Append(geneLabel).Append(": ")
				.Append(GeneEffectFormatting.FormatDamageFactor(contribution.Factor))
				.Append(OtherEffectRules.AgeGateSuffix(contribution.Gene));
		}
	}

	private static void AppendCapacitySources(StringBuilder sb, IReadOnlyList<GenePreviewStats.CapacityContribution> sources)
	{
		if (sources == null || sources.Count == 0)
		{
			sb.Append("\n  - ").Append("Asq_Preview_StatNone".Translate());
			return;
		}
		for (int i = 0; i < sources.Count; i++)
		{
			GenePreviewStats.CapacityContribution contribution = sources[i];
			string geneLabel = contribution.Gene?.LabelCap.ToString() ?? "?";
			sb.Append("\n  - ").Append(geneLabel).Append(": ")
				.Append(GenePreviewStats.FormatCapacityContribution(contribution))
				.Append(OtherEffectRules.AgeGateSuffix(contribution.Gene));
		}
	}

	private static void AppendStatSources(StringBuilder sb, StatDef stat, IReadOnlyList<GenePreviewStats.GeneContribution> sources)
	{
		if (sources == null || sources.Count == 0)
		{
			sb.Append("\n  - ").Append("Asq_Preview_StatNone".Translate());
			return;
		}
		for (int i = 0; i < sources.Count; i++)
		{
			GenePreviewStats.GeneContribution contribution = sources[i];
			string geneLabel = contribution.Gene?.LabelCap.ToString() ?? "?";
			if (!contribution.ConditionLabel.NullOrEmpty())
			{
				geneLabel += " (" + contribution.ConditionLabel + ")";
			}
			sb.Append("\n  - ").Append(geneLabel).Append(": ")
				.Append(GenePreviewStats.FormatContribution(stat, contribution))
				.Append(OtherEffectRules.AgeGateSuffix(contribution.Gene));
		}
	}
}