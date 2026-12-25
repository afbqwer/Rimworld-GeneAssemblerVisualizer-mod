using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>“其他效果”分区内的固定分组顺序（汇总与对比共用）。</summary>
internal enum OtherEffectGroup
{
	ImmunityBody,
	WorkNeeds,
	ChemicalAddiction,
	BehaviorTendency,
	ResourceAge,
	CustomEffect,
	AppearanceDeclaration
}

/// <summary>
/// 汇总 / 对比共用的“其他效果”分组、排序、数值语义与文案规则。
/// 汇总输出净值 / 合并结果，对比输出前 → 后差异，两边共用同一套分组标题与短标签。
/// </summary>
internal static class OtherEffectRules
{
	public static readonly IReadOnlyList<OtherEffectGroup> GroupOrder = new[]
	{
		OtherEffectGroup.ImmunityBody,
		OtherEffectGroup.WorkNeeds,
		OtherEffectGroup.ChemicalAddiction,
		OtherEffectGroup.BehaviorTendency,
		OtherEffectGroup.ResourceAge,
		OtherEffectGroup.CustomEffect,
		OtherEffectGroup.AppearanceDeclaration
	};

	/// <summary>每组内的固定 Kind 顺序：原版 GetDescriptionFull 顺序在前，不在原版描述内的字段按现有 Kind 顺序排在组末尾。</summary>
	private static readonly OtherEffectKind[][] KindsByGroup =
	{
		new[]
		{
			OtherEffectKind.PainFactor,
			OtherEffectKind.PainOffset,
			OtherEffectKind.MakeImmuneTo,
			OtherEffectKind.HediffGiversCannotGive,
			OtherEffectKind.AttachedHediff,
			OtherEffectKind.ImmuneToToxGasExposure,
			OtherEffectKind.ImmuneToVacuumBurns,
			OtherEffectKind.PreventPermanentWounds,
			OtherEffectKind.DontMindRawFood,
			OtherEffectKind.Sterilize,
			OtherEffectKind.NeverGrayHair,
			OtherEffectKind.TattoosHidden
		},
		new[]
		{
			OtherEffectKind.EnablesNeed,
			OtherEffectKind.DisablesNeed,
			OtherEffectKind.IgnoreDarkness,
			OtherEffectKind.DisabledWorkTags
		},
		new[]
		{
			OtherEffectKind.AddictionChanceFactor,
			OtherEffectKind.OverdoseChanceFactor,
			OtherEffectKind.ToleranceBuildupFactor,
			OtherEffectKind.Chemical
		},
		new[]
		{
			OtherEffectKind.MissingGeneRomanceChanceFactor,
			OtherEffectKind.FoodPoisoningChanceFactor,
			OtherEffectKind.SocialFightChanceFactor,
			OtherEffectKind.AggroMentalBreakSelectionChanceFactor,
			OtherEffectKind.PrisonBreakMTBFactor,
			OtherEffectKind.LovinMTBFactor,
			OtherEffectKind.MentalBreakMtbDays,
			OtherEffectKind.MentalBreakDef,
			OtherEffectKind.DislikesSunlight
		},
		new[]
		{
			OtherEffectKind.ResourceLossPerDay,
			OtherEffectKind.BiologicalAgeCurve
		},
		new[]
		{
			OtherEffectKind.CustomEffectDescription,
			OtherEffectKind.UnsupportedExtension
		},
		new[]
		{
			OtherEffectKind.HairColorOverride,
			OtherEffectKind.SkinColorBase,
			OtherEffectKind.SkinColorOverride,
			OtherEffectKind.BodyType,
			OtherEffectKind.ForcedHeadTypes,
			OtherEffectKind.Fur,
			OtherEffectKind.SkinIsHairColor,
			OtherEffectKind.RenderNodeProperties,
			OtherEffectKind.HairTagFilter,
			OtherEffectKind.BeardTagFilter,
			OtherEffectKind.ForcedHair,
			OtherEffectKind.WomenCanHaveBeards
		}
	};

	public static IReadOnlyList<OtherEffectKind> KindsInGroup(OtherEffectGroup group)
	{
		return KindsByGroup[(int)group];
	}

	public static OtherEffectGroup GroupOf(OtherEffectKind kind)
	{
		for (int g = 0; g < KindsByGroup.Length; g++)
		{
			OtherEffectKind[] kinds = KindsByGroup[g];
			for (int i = 0; i < kinds.Length; i++)
			{
				if (kinds[i] == kind)
				{
					return (OtherEffectGroup)g;
				}
			}
		}
		return OtherEffectGroup.AppearanceDeclaration;
	}

	public static int KindOrderIndex(OtherEffectKind kind)
	{
		for (int g = 0; g < KindsByGroup.Length; g++)
		{
			OtherEffectKind[] kinds = KindsByGroup[g];
			for (int i = 0; i < kinds.Length; i++)
			{
				if (kinds[i] == kind)
				{
					return g * 100 + i;
				}
			}
		}
		return int.MaxValue;
	}

	public static string GroupTitleKey(OtherEffectGroup group)
	{
		return group switch
		{
			OtherEffectGroup.ImmunityBody => "Asq_Summary_OtherGroup_ImmunityBody",
			OtherEffectGroup.WorkNeeds => "Asq_Summary_OtherGroup_WorkNeeds",
			OtherEffectGroup.ChemicalAddiction => "Asq_Summary_OtherGroup_ChemicalAddiction",
			OtherEffectGroup.BehaviorTendency => "Asq_Summary_OtherGroup_BehaviorTendency",
			OtherEffectGroup.ResourceAge => "Asq_Summary_OtherGroup_ResourceAge",
			OtherEffectGroup.CustomEffect => "Asq_Summary_OtherGroup_CustomEffect",
			_ => "Asq_Summary_OtherGroup_AppearanceDeclaration"
		};
	}

	public static string GroupTitle(OtherEffectGroup group, int count)
	{
		return (GroupTitleKey(group) + "_WithCount").Translate(count);
	}

	public static string GroupName(OtherEffectGroup group)
	{
		return GroupTitleKey(group).Translate();
	}

	// ------------------------------------------------------------ 文本格式化

	/// <summary>数值上限截断：超过上限时显示“前 N 项 等 M 项”，完整清单与来源基因由调用方放 tooltip。</summary>
	public static string TruncateList(IReadOnlyList<string> items, int maxItems = 3)
	{
		if (items == null || items.Count == 0)
		{
			return string.Empty;
		}
		int show = Mathf.Min(items.Count, maxItems);
		StringBuilder sb = new();
		for (int i = 0; i < show; i++)
		{
			if (i > 0)
			{
				sb.Append(", ");
			}
			sb.Append(items[i]);
		}
		if (items.Count > show)
		{
			return "Asq_Summary_ListTruncated".Translate(sb.ToString(), items.Count);
		}
		return sb.ToString();
	}

	public static string FactorValue(float value)
	{
		return "Asq_Summary_FactorValue".Translate("x" + value.ToStringPercent("0.##"));
	}

	public static string PainOffsetValue(float value)
	{
		return (value * 100f).ToString("+###0;-###0") + "%";
	}

	public static string PlainNumber(float value)
	{
		return value.ToString("0.##");
	}

	public static string FlagOn()
	{
		return "Asq_Summary_FlagOn".Translate();
	}

	public static string NoneValue()
	{
		return "Asq_Preview_StatNone".Translate();
	}

	/// <summary>特殊系数值的原版语义（免疫 / 永不 / 总是），其余按 x 倍数显示。</summary>
	public static string SpecialFactorValue(OtherEffectKind kind, float value)
	{
		switch (kind)
		{
			case OtherEffectKind.FoodPoisoningChanceFactor:
				return value <= 0f ? "Asq_Summary_Value_FoodPoisoningImmune".Translate() : FactorValue(value);
			case OtherEffectKind.SocialFightChanceFactor:
				return value <= 0f ? "Asq_Summary_Value_WillNeverSocialFight".Translate() : FactorValue(value);
			case OtherEffectKind.AggroMentalBreakSelectionChanceFactor:
				if (value >= 999f)
				{
					return "Asq_Summary_Value_AlwaysAggroMentalBreak".Translate();
				}
				if (value <= 0f)
				{
					return "Asq_Summary_Value_NeverAggroMentalBreak".Translate();
				}
				return FactorValue(value);
			case OtherEffectKind.PrisonBreakMTBFactor:
				return value < 0f ? "Asq_Summary_Value_WillNeverPrisonBreak".Translate() : FactorValue(value);
			case OtherEffectKind.AddictionChanceFactor:
				return value <= 0f ? "Asq_Summary_Value_AddictionImmune".Translate() : FactorValue(value);
			default:
				return FactorValue(value);
		}
	}

	/// <summary>汇总净值的升降方向；特殊语义按“免疫 / 永不”为降低、“总是”为升高。</summary>
	public static int SummaryDirection(OtherEffectKind kind, float value)
	{
		switch (kind)
		{
			case OtherEffectKind.PainOffset:
				return GeneEffectFormatting.IsZero(value) ? 0 : (value > 0f ? 1 : -1);
			case OtherEffectKind.FoodPoisoningChanceFactor:
			case OtherEffectKind.SocialFightChanceFactor:
			case OtherEffectKind.AggroMentalBreakSelectionChanceFactor:
			case OtherEffectKind.PrisonBreakMTBFactor:
			case OtherEffectKind.AddictionChanceFactor:
				if (value <= 0f)
				{
					return -1;
				}
				if (kind == OtherEffectKind.AggroMentalBreakSelectionChanceFactor && value >= 999f)
				{
					return 1;
				}
				return GeneEffectFormatting.IsOne(value) ? 0 : (value > 1f ? 1 : -1);
			default:
				return GeneEffectFormatting.IsOne(value) ? 0 : (value > 1f ? 1 : -1);
		}
	}

	public static int Direction(float before, float after)
	{
		if (after > before + GeneEffectFormatting.Epsilon)
		{
			return 1;
		}
		if (after < before - GeneEffectFormatting.Epsilon)
		{
			return -1;
		}
		return 0;
	}

	public static string AgeGateText(float age)
	{
		return "Asq_Summary_AgeGate".Translate(age.ToString("0.##"));
	}

	/// <summary>来源基因后的年龄门槛后缀（仅 minAgeActive &gt; 0 时追加，普通数字、不带正号）。</summary>
	public static string AgeGateSuffix(GeneDef? gene)
	{
		if (gene == null || gene.minAgeActive <= 0f)
		{
			return string.Empty;
		}
		return " · " + AgeGateText(gene.minAgeActive);
	}

	// ------------------------------------------------------------ 工作标签

	/// <summary>按原版口径展开 WorkTags：匹配 workTags 的 WorkTypeDef.labelShort，首字母大写、去重、按 DefDatabase 顺序。</summary>
	public static List<string> WorkTagNames(WorkTags tags)
	{
		List<string> names = new();
		if (tags == WorkTags.None)
		{
			return names;
		}
		HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
		List<WorkTypeDef> all = DefDatabase<WorkTypeDef>.AllDefsListForReading;
		for (int i = 0; i < all.Count; i++)
		{
			WorkTypeDef? workType = all[i];
			if (workType == null || (workType.workTags & tags) == WorkTags.None)
			{
				continue;
			}
			string? label = workType.labelShort.NullOrEmpty() ? workType.label : workType.labelShort;
			if (label.NullOrEmpty())
			{
				continue;
			}
			label = label.CapitalizeFirst();
			if (seen.Add(label))
			{
				names.Add(label);
			}
		}
		return names;
	}

	public static string WorkTagFallbackLabel(WorkTags tags)
	{
		if (tags == WorkTags.None)
		{
			return string.Empty;
		}
		string label = tags.LabelTranslated();
		return label.NullOrEmpty() ? tags.ToString() : label.CapitalizeFirst();
	}

	/// <summary>汇总内联值：展开后的工作名；单个 WorkTag 时补标签名（如（全部工作））；无匹配 WorkTypeDef 时回退标签名。</summary>
	public static string FormatWorkTagsInline(WorkTags tags, int maxItems = 3)
	{
		if (tags == WorkTags.None)
		{
			return string.Empty;
		}
		List<string> names = WorkTagNames(tags);
		if (names.Count == 0)
		{
			return WorkTagFallbackLabel(tags);
		}
		string value = TruncateList(names, maxItems);
		if (tags.ExactlyOneWorkTagSet())
		{
			value += "Asq_Summary_WorkTagSuffix".Translate(WorkTagFallbackLabel(tags));
		}
		return value;
	}

	public static bool HasViolent(WorkTags tags)
	{
		return (tags & WorkTags.Violent) != 0;
	}

	// ------------------------------------------------------------ 化学物质

	public static string ChemicalFactorLabel(OtherEffectKind kind, ChemicalDef? chemical)
	{
		if (chemical == null)
		{
			return KindLabel(kind);
		}
		string key = kind switch
		{
			OtherEffectKind.AddictionChanceFactor => "AddictionChanceFactor",
			OtherEffectKind.OverdoseChanceFactor => "OverdoseChanceFactor",
			OtherEffectKind.ToleranceBuildupFactor => "ToleranceBuildupFactor",
			_ => string.Empty
		};
		if (key.NullOrEmpty())
		{
			return KindLabel(kind);
		}
		try
		{
			return key.Translate(chemical).CapitalizeFirst();
		}
		catch
		{
			return KindLabel(kind);
		}
	}

	// ------------------------------------------------------------ 其他短标签

	public static string MissingGeneRomanceLabel(GeneDef gene)
	{
		if (gene == null)
		{
			return KindLabel(OtherEffectKind.MissingGeneRomanceChanceFactor);
		}
		try
		{
			return "MissingGeneRomanceChance".Translate(gene.LabelCap.ToString().Named("GENE")).CapitalizeFirst();
		}
		catch
		{
			return KindLabel(OtherEffectKind.MissingGeneRomanceChanceFactor);
		}
	}

	public static string BodyTypeLabel(GeneticBodyType value)
	{
		return value switch
		{
			GeneticBodyType.Standard => "Asq_Summary_BodyType_Standard".Translate(),
			GeneticBodyType.Fat => "Asq_Summary_BodyType_Fat".Translate(),
			GeneticBodyType.Hulk => "Asq_Summary_BodyType_Hulk".Translate(),
			GeneticBodyType.Thin => "Asq_Summary_BodyType_Thin".Translate(),
			_ => value.ToString()
		};
	}

	public static string KindLabel(OtherEffectKind kind)
	{
		return KindLabelKeys.TryGetValue(kind, out string? key) ? key.Translate() : kind.ToString();
	}

	public static string ShortKindLabel(OtherEffectKind kind)
	{
		return kind switch
		{
			OtherEffectKind.MakeImmuneTo => "ImmuneTo".Translate(),
			OtherEffectKind.EnablesNeed => "AddsNeed".Translate(),
			OtherEffectKind.DisablesNeed => "DisablesNeed".Translate(),
			OtherEffectKind.DisabledWorkTags => "DisabledWorkLabel".Translate(),
			OtherEffectKind.FoodPoisoningChanceFactor => "Stat_Hediff_FoodPoisoningChanceFactor_Name".Translate(),
			OtherEffectKind.SocialFightChanceFactor => "SocialFightChanceFactor".Translate(),
			OtherEffectKind.AggroMentalBreakSelectionChanceFactor => "AggroMentalBreakSelectionChanceFactor".Translate(),
			OtherEffectKind.PrisonBreakMTBFactor => "PrisonBreakIntervalFactor".Translate(),
			OtherEffectKind.CustomEffectDescription => "Asq_Summary_Other_CustomEffectDescription".Translate(),
			OtherEffectKind.UnsupportedExtension => "Asq_Summary_Other_UnsupportedExtension".Translate(),
			_ => KindLabel(kind)
		};
	}

	private static readonly Dictionary<OtherEffectKind, string> KindLabelKeys = new()
	{
		[OtherEffectKind.PainOffset] = "Asq_Summary_Other_PainOffset",
		[OtherEffectKind.PainFactor] = "Asq_Summary_Other_PainFactor",
		[OtherEffectKind.FoodPoisoningChanceFactor] = "Asq_Summary_Other_FoodPoisoningChanceFactor",
		[OtherEffectKind.LovinMTBFactor] = "Asq_Summary_Other_LovinMTBFactor",
		[OtherEffectKind.SocialFightChanceFactor] = "Asq_Summary_Other_SocialFightChanceFactor",
		[OtherEffectKind.AggroMentalBreakSelectionChanceFactor] = "Asq_Summary_Other_AggroMentalBreakSelectionChanceFactor",
		[OtherEffectKind.MentalBreakMtbDays] = "Asq_Summary_Other_MentalBreakMtbDays",
		[OtherEffectKind.MentalBreakDef] = "Asq_Summary_Other_MentalBreakDef",
		[OtherEffectKind.PrisonBreakMTBFactor] = "Asq_Summary_Other_PrisonBreakMTBFactor",
		[OtherEffectKind.MissingGeneRomanceChanceFactor] = "Asq_Summary_Other_MissingGeneRomanceChanceFactor",
		[OtherEffectKind.IgnoreDarkness] = "Asq_Summary_Other_IgnoreDarkness",
		[OtherEffectKind.DislikesSunlight] = "Asq_Summary_Other_DislikesSunlight",
		[OtherEffectKind.ImmuneToToxGasExposure] = "Asq_Summary_Other_ImmuneToToxGasExposure",
		[OtherEffectKind.ImmuneToVacuumBurns] = "Asq_Summary_Other_ImmuneToVacuumBurns",
		[OtherEffectKind.PreventPermanentWounds] = "Asq_Summary_Other_PreventPermanentWounds",
		[OtherEffectKind.DontMindRawFood] = "Asq_Summary_Other_DontMindRawFood",
		[OtherEffectKind.Sterilize] = "Asq_Summary_Other_Sterilize",
		[OtherEffectKind.EnablesNeed] = "Asq_Summary_Other_EnablesNeed",
		[OtherEffectKind.DisablesNeed] = "Asq_Summary_Other_DisablesNeed",
		[OtherEffectKind.DisabledWorkTags] = "Asq_Summary_Other_DisabledWorkTags",
		[OtherEffectKind.ResourceLossPerDay] = "Asq_Summary_Other_ResourceLossPerDay",
		[OtherEffectKind.Chemical] = "Asq_Summary_Other_Chemical",
		[OtherEffectKind.AddictionChanceFactor] = "Asq_Summary_Other_AddictionChanceFactor",
		[OtherEffectKind.OverdoseChanceFactor] = "Asq_Summary_Other_OverdoseChanceFactor",
		[OtherEffectKind.ToleranceBuildupFactor] = "Asq_Summary_Other_ToleranceBuildupFactor",
		[OtherEffectKind.CustomEffectDescription] = "Asq_Summary_Other_CustomEffectDescription",
		[OtherEffectKind.UnsupportedExtension] = "Asq_Summary_Other_UnsupportedExtension",
		[OtherEffectKind.HairColorOverride] = "Asq_Summary_Other_HairColorOverride",
		[OtherEffectKind.SkinColorBase] = "Asq_Summary_Other_SkinColorBase",
		[OtherEffectKind.SkinColorOverride] = "Asq_Summary_Other_SkinColorOverride",
		[OtherEffectKind.BodyType] = "Asq_Summary_Other_BodyType",
		[OtherEffectKind.ForcedHeadTypes] = "Asq_Summary_Other_ForcedHeadTypes",
		[OtherEffectKind.Fur] = "Asq_Summary_Other_Fur",
		[OtherEffectKind.SkinIsHairColor] = "Asq_Summary_Other_SkinIsHairColor",
		[OtherEffectKind.RenderNodeProperties] = "Asq_Summary_Other_RenderNodeProperties",
		[OtherEffectKind.HairTagFilter] = "Asq_Summary_Other_HairTagFilter",
		[OtherEffectKind.BeardTagFilter] = "Asq_Summary_Other_BeardTagFilter",
		[OtherEffectKind.ForcedHair] = "Asq_Summary_Other_ForcedHair",
	[OtherEffectKind.WomenCanHaveBeards] = "Asq_Summary_Other_WomenCanHaveBeards",
		[OtherEffectKind.MakeImmuneTo] = "Asq_Summary_Other_MakeImmuneTo",
		[OtherEffectKind.HediffGiversCannotGive] = "Asq_Summary_Other_HediffGiversCannotGive",
		[OtherEffectKind.AttachedHediff] = "Asq_Summary_Other_AttachedHediff",
		[OtherEffectKind.BiologicalAgeCurve] = "Asq_Summary_Other_BiologicalAgeCurve",
		[OtherEffectKind.NeverGrayHair] = "Asq_Summary_Other_NeverGrayHair",
		[OtherEffectKind.TattoosHidden] = "Asq_Summary_Other_TattoosHidden"
	};

	// ------------------------------------------------------------ 前置基因 / 年龄原因

	/// <summary>缺少前置：prerequisite 不为 null 且不在当前基因集合中。</summary>
	public static bool IsPrerequisiteMissing(GeneDef? gene, IReadOnlyCollection<GeneDef>? presentGenes)
	{
		if (gene?.prerequisite == null)
		{
			return false;
		}
		if (presentGenes == null)
		{
			return true;
		}
		foreach (GeneDef present in presentGenes)
		{
			if (ReferenceEquals(present, gene.prerequisite))
			{
				return false;
			}
		}
		return true;
	}

	public static string PrerequisiteMissingText(GeneDef gene)
	{
		return "Asq_Summary_PrerequisiteMissing".Translate(gene.prerequisite?.LabelCap.ToString() ?? "?");
	}

	public static string PrerequisiteResourceWarning(GeneDef gene)
	{
		return "Asq_Summary_PrerequisiteResourceWarning".Translate(gene.prerequisite?.LabelCap.ToString() ?? "?");
	}

	/// <summary>原版 Gene.Active 的年龄门槛未满足时的具体原因文案（年龄比较口径与 PreviewGeneRules.IsActive 一致）。</summary>
	public static string? AgeInactiveReason(GeneDef? def, int currentAgeYears)
	{
		if (def == null || def.minAgeActive <= 0f)
		{
			return null;
		}
		if ((float)currentAgeYears >= def.minAgeActive)
		{
			return null;
		}
		return "Asq_Summary_SuppressedAge".Translate(def.minAgeActive.ToString("0.##"), currentAgeYears);
	}

	public static string AggregateTooltipLines(IReadOnlyList<string> lines)
	{
		StringBuilder sb = new();
		for (int i = 0; i < lines.Count; i++)
		{
			if (i > 0)
			{
				sb.AppendLine();
			}
			sb.Append(lines[i]);
		}
		return sb.ToString();
	}
}
