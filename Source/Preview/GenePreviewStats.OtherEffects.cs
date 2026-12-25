using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

internal static partial class GenePreviewStats
{
	/// <summary>对比模式“其他效果”的一条变化行：前 → 后，必带箭头。</summary>
	internal sealed class OtherChange
	{
		public OtherEffectGroup Group;
		public OtherEffectKind Kind;
		public string Label = string.Empty;
		public string BeforeText = string.Empty;
		public string AfterText = string.Empty;
		public int Direction;
		public string Tooltip = string.Empty;
		/// <summary>禁用工作标签：新增限制用警告色，移除用绿色。</summary>
		public bool UseWarningColor;
	}

	private sealed class OtherSideView
	{
		private readonly Dictionary<OtherEffectKind, List<OtherEffect>> byKind = new();

		public OtherSideView(GeneEffectProfile profile)
		{
			for (int i = 0; i < profile.OtherEffects.Count; i++)
			{
				OtherEffect effect = profile.OtherEffects[i];
				if (effect == null)
				{
					continue;
				}
				if (!byKind.TryGetValue(effect.Kind, out List<OtherEffect>? list))
				{
					list = new List<OtherEffect>();
					byKind[effect.Kind] = list;
				}
				list.Add(effect);
			}
		}

		public List<OtherEffect>? Get(OtherEffectKind kind)
		{
			return byKind.TryGetValue(kind, out List<OtherEffect>? list) && list.Count > 0 ? list : null;
		}
	}

	/// <summary>
	/// P3-08：求 BeforeProfile / AfterProfile 在“其他效果”上的差异。
	/// 数值类比较合并后的净值，标志类比较存在性，列表类按条目比较，每基因项按 (Kind, 基因 / 对象) 比较。
	/// </summary>
	public static List<OtherChange> BuildOtherChanges(GeneEffectProfile before, GeneEffectProfile after,
		IReadOnlyCollection<GeneDef>? presentBefore = null, IReadOnlyCollection<GeneDef>? presentAfter = null)
	{
		List<OtherChange> changes = new();
		if (before.OtherEffects.Count == 0 && after.OtherEffects.Count == 0)
		{
			return changes;
		}
		OtherSideView b = new(before);
		OtherSideView a = new(after);

		AddAggregateFactorChanges(changes, b, a);
		AddChemicalChanges(changes, b, a);
		AddFlagChanges(changes, b, a);
		AddDisabledWorkTagChange(changes, b, a);
		AddDefSetChanges(changes, b, a, OtherEffectKind.EnablesNeed);
		AddDefSetChanges(changes, b, a, OtherEffectKind.DisablesNeed);
		AddDefSetChanges(changes, b, a, OtherEffectKind.MakeImmuneTo);
		AddDefSetChanges(changes, b, a, OtherEffectKind.HediffGiversCannotGive);
		AddDefSetChanges(changes, b, a, OtherEffectKind.AttachedHediff);
		AddMissingRomanceChanges(changes, b, a);
		AddMentalBreakChanges(changes, b, a);
		AddResourceLossChanges(changes, b, a, presentBefore, presentAfter);
		AddAgeCurveChanges(changes, b, a);
		AddCustomDescriptionChanges(changes, b, a);
		AddUnsupportedExtensionChanges(changes, b, a);
		AddAppearanceChanges(changes, b, a);

		changes.Sort(CompareOtherChanges);
		return changes;
	}

	private static int CompareOtherChanges(OtherChange x, OtherChange y)
	{
		int compare = ((int)x.Group).CompareTo((int)y.Group);
		if (compare != 0)
		{
			return compare;
		}
		compare = OtherEffectRules.KindOrderIndex(x.Kind).CompareTo(OtherEffectRules.KindOrderIndex(y.Kind));
		if (compare != 0)
		{
			return compare;
		}
		compare = string.Compare(x.Label, y.Label, StringComparison.OrdinalIgnoreCase);
		if (compare != 0)
		{
			return compare;
		}
		return string.Compare(x.BeforeText, y.BeforeText, StringComparison.Ordinal);
	}

	// ------------------------------------------------------------ 全局合并数值

	private static readonly OtherEffectKind[] AggregateKinds =
	{
		OtherEffectKind.PainOffset,
		OtherEffectKind.PainFactor,
		OtherEffectKind.FoodPoisoningChanceFactor,
		OtherEffectKind.SocialFightChanceFactor,
		OtherEffectKind.AggroMentalBreakSelectionChanceFactor,
		OtherEffectKind.PrisonBreakMTBFactor,
		OtherEffectKind.LovinMTBFactor
	};

	private static void AddAggregateFactorChanges(List<OtherChange> changes, OtherSideView before, OtherSideView after)
	{
		foreach (OtherEffectKind kind in AggregateKinds)
		{
			List<OtherEffect>? bList = before.Get(kind);
			List<OtherEffect>? aList = after.Get(kind);
			if (bList == null && aList == null)
			{
				continue;
			}
			bool bNever;
			bool aNever;
			float bVal = AggregateValue(kind, bList, out bNever);
			float aVal = AggregateValue(kind, aList, out aNever);
			bool bBaseline = IsAggregateBaseline(kind, bVal, bNever, bList != null);
			bool aBaseline = IsAggregateBaseline(kind, aVal, aNever, aList != null);
			if (bBaseline && aBaseline)
			{
				continue;
			}
			if (bNever == aNever && !bNever && Math.Abs(aVal - bVal) <= GeneEffectFormatting.Epsilon)
			{
				continue;
			}
			if (bNever && aNever)
			{
				continue;
			}
			OtherEffectGroup group = OtherEffectRules.GroupOf(kind);
			string label = AggregateLabel(kind);
			string beforeText = bBaseline ? OtherEffectRules.NoneValue() : AggregateValueText(kind, bVal, bNever);
			string afterText = aBaseline ? OtherEffectRules.NoneValue() : AggregateValueText(kind, aVal, aNever);
			int direction = OtherEffectRules.Direction(AggregateDirectionValue(kind, bVal, bNever), AggregateDirectionValue(kind, aVal, aNever));
			List<string> beforeLines = SourceLines(bList, e => AggregatePerEffectText(kind, e));
			List<string> afterLines = SourceLines(aList, e => AggregatePerEffectText(kind, e));
			string tooltip = BuildChangeTooltip(label, null, beforeLines, afterLines);
			AddOtherChange(changes, group, kind, label, beforeText, afterText, direction, tooltip);
		}
	}

	private static float AggregateValue(OtherEffectKind kind, List<OtherEffect>? effects, out bool never)
	{
		never = false;
		if (effects == null || effects.Count == 0)
		{
			return kind == OtherEffectKind.PainOffset ? 0f : 1f;
		}
		if (kind == OtherEffectKind.PainOffset)
		{
			float sum = 0f;
			for (int i = 0; i < effects.Count; i++)
			{
				sum += effects[i].Number;
			}
			return sum;
		}
		float product = 1f;
		for (int i = 0; i < effects.Count; i++)
		{
			float value = effects[i].Number;
			if (kind == OtherEffectKind.PrisonBreakMTBFactor && value < 0f)
			{
				never = true;
				continue;
			}
			product *= value;
		}
		return never ? -1f : product;
	}

	private static bool IsAggregateBaseline(OtherEffectKind kind, float value, bool never, bool present)
	{
		if (never)
		{
			return false;
		}
		if (!present)
		{
			return true;
		}
		if (kind == OtherEffectKind.PainOffset)
		{
			return GeneEffectFormatting.IsZero(value);
		}
		return GeneEffectFormatting.IsOne(value);
	}

	private static string AggregateLabel(OtherEffectKind kind)
	{
		return kind == OtherEffectKind.PainOffset || kind == OtherEffectKind.PainFactor
			? OtherEffectRules.KindLabel(kind)
			: OtherEffectRules.ShortKindLabel(kind);
	}

	private static string AggregateValueText(OtherEffectKind kind, float value, bool never)
	{
		if (kind == OtherEffectKind.PainOffset)
		{
			return OtherEffectRules.PainOffsetValue(value);
		}
		if (kind == OtherEffectKind.PrisonBreakMTBFactor && never)
		{
			return OtherEffectRules.SpecialFactorValue(kind, -1f);
		}
		return OtherEffectRules.SpecialFactorValue(kind, value);
	}

	private static string AggregatePerEffectText(OtherEffectKind kind, OtherEffect effect)
	{
		if (kind == OtherEffectKind.PainOffset)
		{
			return OtherEffectRules.PainOffsetValue(effect.Number);
		}
		if (kind == OtherEffectKind.PrisonBreakMTBFactor && effect.Number < 0f)
		{
			return OtherEffectRules.SpecialFactorValue(kind, -1f);
		}
		return OtherEffectRules.SpecialFactorValue(kind, effect.Number);
	}

	private static float AggregateDirectionValue(OtherEffectKind kind, float value, bool never)
	{
		if (kind == OtherEffectKind.PainOffset)
		{
			return value;
		}
		if (never)
		{
			return 0f;
		}
		return value;
	}

	// ------------------------------------------------------------ 化学与成瘾

	private static void AddChemicalChanges(List<OtherChange> changes, OtherSideView before, OtherSideView after)
	{
		HashSet<ChemicalDef> factorsWithChanges = new();
		OtherEffectKind[] factorKinds =
		{
			OtherEffectKind.AddictionChanceFactor,
			OtherEffectKind.OverdoseChanceFactor,
			OtherEffectKind.ToleranceBuildupFactor
		};
		foreach (OtherEffectKind kind in factorKinds)
		{
			List<OtherEffect>? bList = before.Get(kind);
			List<OtherEffect>? aList = after.Get(kind);
			List<ChemicalDef> chemicals = new();
			HashSet<ChemicalDef> seen = new();
			AddChemicals(bList, chemicals, seen);
			AddChemicals(aList, chemicals, seen);
			chemicals.Sort((x, y) => string.Compare(x?.LabelCap, y?.LabelCap, StringComparison.OrdinalIgnoreCase));
			foreach (ChemicalDef chemical in chemicals)
			{
				float bVal = ProductForChemical(bList, chemical);
				float aVal = ProductForChemical(aList, chemical);
				if (Math.Abs(aVal - bVal) <= GeneEffectFormatting.Epsilon)
				{
					continue;
				}
				factorsWithChanges.Add(chemical);
				OtherEffectGroup group = OtherEffectRules.GroupOf(kind);
				string label = OtherEffectRules.ChemicalFactorLabel(kind, chemical);
				string beforeText = GeneEffectFormatting.IsOne(bVal) ? OtherEffectRules.NoneValue()
					: OtherEffectRules.SpecialFactorValue(kind, bVal);
				string afterText = GeneEffectFormatting.IsOne(aVal) ? OtherEffectRules.NoneValue()
					: OtherEffectRules.SpecialFactorValue(kind, aVal);
				List<string> beforeLines = SourceLines(ForChemical(bList, chemical),
					e => OtherEffectRules.SpecialFactorValue(kind, e.Number));
				List<string> afterLines = SourceLines(ForChemical(aList, chemical),
					e => OtherEffectRules.SpecialFactorValue(kind, e.Number));
				string tooltip = BuildChangeTooltip(label, null, beforeLines, afterLines);
				AddOtherChange(changes, group, kind, label, beforeText, afterText,
					OtherEffectRules.Direction(bVal, aVal), tooltip);
			}
		}

		// 纯化学依赖：没有同化学物质系数变化时才显示。
		Dictionary<(GeneDef Gene, ChemicalDef Chemical), (OtherEffect? Before, OtherEffect? After)> dependencies = new();
		List<(GeneDef Gene, ChemicalDef Chemical)> order = new();
		CollectChemicalDependencies(before.Get(OtherEffectKind.Chemical), dependencies, order, isBefore: true);
		CollectChemicalDependencies(after.Get(OtherEffectKind.Chemical), dependencies, order, isBefore: false);
		foreach ((GeneDef Gene, ChemicalDef Chemical) key in order)
		{
			if (factorsWithChanges.Contains(key.Chemical))
			{
				continue;
			}
			(OtherEffect? bEffect, OtherEffect? aEffect) = dependencies[key];
			bool hasBefore = bEffect != null;
			bool hasAfter = aEffect != null;
			if (hasBefore == hasAfter)
			{
				continue;
			}
			string label = OtherEffectRules.KindLabel(OtherEffectKind.Chemical) + " · " + key.Gene.LabelCap;
			string chemicalLabel = PreviewDefLabel.Inline(key.Chemical);
			string beforeText = hasBefore ? chemicalLabel : OtherEffectRules.NoneValue();
			string afterText = hasAfter ? chemicalLabel : OtherEffectRules.NoneValue();
			List<string> beforeLines = hasBefore ? new List<string> { SourceLine(key.Gene, chemicalLabel) } : new List<string>();
			List<string> afterLines = hasAfter ? new List<string> { SourceLine(key.Gene, chemicalLabel) } : new List<string>();
			string tooltip = BuildChangeTooltip(label, null, beforeLines, afterLines);
			AddOtherChange(changes, OtherEffectRules.GroupOf(OtherEffectKind.Chemical), OtherEffectKind.Chemical,
				label, beforeText, afterText, hasAfter ? 1 : -1, tooltip);
		}
	}

	private static void AddChemicals(List<OtherEffect>? effects, List<ChemicalDef> chemicals, HashSet<ChemicalDef> seen)
	{
		if (effects == null)
		{
			return;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			if (effects[i].RefDef is ChemicalDef chemical && seen.Add(chemical))
			{
				chemicals.Add(chemical);
			}
		}
	}

	private static float ProductForChemical(List<OtherEffect>? effects, ChemicalDef chemical)
	{
		float product = 1f;
		if (effects == null)
		{
			return product;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			if (ReferenceEquals(effects[i].RefDef, chemical))
			{
				product *= effects[i].Number;
			}
		}
		return product;
	}

	private static List<OtherEffect> ForChemical(List<OtherEffect>? effects, ChemicalDef chemical)
	{
		List<OtherEffect> result = new();
		if (effects == null)
		{
			return result;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			if (ReferenceEquals(effects[i].RefDef, chemical))
			{
				result.Add(effects[i]);
			}
		}
		return result;
	}

	private static void CollectChemicalDependencies(List<OtherEffect>? effects,
		Dictionary<(GeneDef Gene, ChemicalDef Chemical), (OtherEffect? Before, OtherEffect? After)> map,
		List<(GeneDef Gene, ChemicalDef Chemical)> order, bool isBefore)
	{
		if (effects == null)
		{
			return;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			if (effect.RefDef is not ChemicalDef chemical)
			{
				continue;
			}
			var key = (effect.Gene, chemical);
			if (!map.TryGetValue(key, out var pair))
			{
				pair = (null, null);
				order.Add(key);
			}
			map[key] = isBefore ? (effect, pair.After) : (pair.Before, effect);
		}
	}

	// ------------------------------------------------------------ 标志 / 工作标签 / 列表

	private static readonly OtherEffectKind[] FlagKinds =
	{
		OtherEffectKind.IgnoreDarkness,
		OtherEffectKind.DislikesSunlight,
		OtherEffectKind.ImmuneToToxGasExposure,
		OtherEffectKind.ImmuneToVacuumBurns,
		OtherEffectKind.PreventPermanentWounds,
		OtherEffectKind.DontMindRawFood,
		OtherEffectKind.Sterilize,
		OtherEffectKind.NeverGrayHair,
		OtherEffectKind.TattoosHidden,
		OtherEffectKind.SkinIsHairColor,
		OtherEffectKind.RenderNodeProperties,
		OtherEffectKind.HairTagFilter,
		OtherEffectKind.BeardTagFilter,
		OtherEffectKind.WomenCanHaveBeards
	};

	private static void AddFlagChanges(List<OtherChange> changes, OtherSideView before, OtherSideView after)
	{
		foreach (OtherEffectKind kind in FlagKinds)
		{
			List<OtherEffect>? bList = before.Get(kind);
			List<OtherEffect>? aList = after.Get(kind);
			bool hasBefore = bList != null;
			bool hasAfter = aList != null;
			if (hasBefore == hasAfter)
			{
				continue;
			}
			OtherEffectGroup group = OtherEffectRules.GroupOf(kind);
			string label = OtherEffectRules.ShortKindLabel(kind);
			string beforeText = hasBefore ? OtherEffectRules.FlagOn() : OtherEffectRules.NoneValue();
			string afterText = hasAfter ? OtherEffectRules.FlagOn() : OtherEffectRules.NoneValue();
			string? explanation = kind == OtherEffectKind.IgnoreDarkness
				? "UnaffectedByDarkness".Translate()
				: null;
			List<string> beforeLines = SourceLines(bList, _ => OtherEffectRules.FlagOn());
			List<string> afterLines = SourceLines(aList, _ => OtherEffectRules.FlagOn());
			string tooltip = BuildChangeTooltip(label, explanation, beforeLines, afterLines);
			AddOtherChange(changes, group, kind, label, beforeText, afterText, hasAfter ? 1 : -1, tooltip);
		}
	}

	private static void AddDisabledWorkTagChange(List<OtherChange> changes, OtherSideView before, OtherSideView after)
	{
		List<OtherEffect>? bList = before.Get(OtherEffectKind.DisabledWorkTags);
		List<OtherEffect>? aList = after.Get(OtherEffectKind.DisabledWorkTags);
		WorkTags beforeTags = CombineWorkTags(bList);
		WorkTags afterTags = CombineWorkTags(aList);
		if (beforeTags == afterTags)
		{
			return;
		}
		OtherEffectGroup group = OtherEffectRules.GroupOf(OtherEffectKind.DisabledWorkTags);
		string label = OtherEffectRules.ShortKindLabel(OtherEffectKind.DisabledWorkTags);
		string beforeText = beforeTags == WorkTags.None ? OtherEffectRules.NoneValue() : OtherEffectRules.FormatWorkTagsInline(beforeTags, 3);
		string afterText = afterTags == WorkTags.None ? OtherEffectRules.NoneValue() : OtherEffectRules.FormatWorkTagsInline(afterTags, 3);
		WorkTags added = afterTags & ~beforeTags;
		WorkTags removed = beforeTags & ~afterTags;
		int direction = added != WorkTags.None && removed == WorkTags.None ? 1
			: (removed != WorkTags.None && added == WorkTags.None ? -1 : 0);
		string? explanation = OtherEffectRules.HasViolent(added) ? "Asq_Summary_ViolentSideEffect".Translate() : null;
		List<string> beforeLines = WorkTagSourceLines(bList);
		List<string> afterLines = WorkTagSourceLines(aList);
		string tooltip = BuildChangeTooltip(label, explanation, beforeLines, afterLines);
		OtherChange change = AddOtherChange(changes, group, OtherEffectKind.DisabledWorkTags, label, beforeText, afterText,
			direction, tooltip);
		change.UseWarningColor = true;
	}

	private static WorkTags CombineWorkTags(List<OtherEffect>? effects)
	{
		WorkTags tags = WorkTags.None;
		if (effects != null)
		{
			for (int i = 0; i < effects.Count; i++)
			{
				tags |= effects[i].WorkTags;
			}
		}
		return tags;
	}

	private static List<string> WorkTagSourceLines(List<OtherEffect>? effects)
	{
		List<string> lines = new();
		if (effects == null)
		{
			return lines;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			List<string> names = OtherEffectRules.WorkTagNames(effect.WorkTags);
			string text = names.Count > 0 ? string.Join(", ", names) : OtherEffectRules.WorkTagFallbackLabel(effect.WorkTags);
			lines.Add(SourceLine(effect.Gene, text));
		}
		return lines;
	}

	private static void AddDefSetChanges(List<OtherChange> changes, OtherSideView before, OtherSideView after, OtherEffectKind kind)
	{
		List<OtherEffect>? bList = before.Get(kind);
		List<OtherEffect>? aList = after.Get(kind);
		if (bList == null && aList == null)
		{
			return;
		}
		Dictionary<Def, List<OtherEffect>> beforeMap = GroupByDef(bList);
		Dictionary<Def, List<OtherEffect>> afterMap = GroupByDef(aList);
		List<Def> order = new();
		HashSet<Def> seen = new();
		foreach (Def def in beforeMap.Keys)
		{
			if (seen.Add(def))
			{
				order.Add(def);
			}
		}
		foreach (Def def in afterMap.Keys)
		{
			if (seen.Add(def))
			{
				order.Add(def);
			}
		}
		order.Sort((x, y) => string.Compare(PreviewDefLabel.Inline(x), PreviewDefLabel.Inline(y), StringComparison.OrdinalIgnoreCase));
		OtherEffectGroup group = OtherEffectRules.GroupOf(kind);
		string kindLabel = OtherEffectRules.ShortKindLabel(kind);
		foreach (Def def in order)
		{
			bool hasBefore = beforeMap.TryGetValue(def, out List<OtherEffect>? bSources);
			bool hasAfter = afterMap.TryGetValue(def, out List<OtherEffect>? aSources);
			if (hasBefore == hasAfter)
			{
				continue;
			}
			string defLabel = PreviewDefLabel.Inline(def);
			string label = kindLabel + " · " + defLabel;
			string beforeText = hasBefore ? OtherEffectRules.FlagOn() : OtherEffectRules.NoneValue();
			string afterText = hasAfter ? OtherEffectRules.FlagOn() : OtherEffectRules.NoneValue();
			string? explanation = kind == OtherEffectKind.HediffGiversCannotGive
				? "Asq_Summary_Other_HediffGiversTooltip".Translate(PreviewDefLabel.Full(def))
				: null;
			List<string> beforeLines = SourceLines(bSources, _ => defLabel);
			List<string> afterLines = SourceLines(aSources, _ => defLabel);
			string tooltip = BuildChangeTooltip(label, explanation, beforeLines, afterLines);
			AddOtherChange(changes, group, kind, label, beforeText, afterText, hasAfter ? 1 : -1, tooltip);
		}
	}

	private static Dictionary<Def, List<OtherEffect>> GroupByDef(List<OtherEffect>? effects)
	{
		Dictionary<Def, List<OtherEffect>> map = new();
		if (effects == null)
		{
			return map;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			Def? def = effects[i].RefDef;
			if (def == null)
			{
				continue;
			}
			if (!map.TryGetValue(def, out List<OtherEffect>? list))
			{
				list = new List<OtherEffect>();
				map[def] = list;
			}
			list.Add(effects[i]);
		}
		return map;
	}

	// ------------------------------------------------------------ 每基因 / 每对象项

	private static void AddMissingRomanceChanges(List<OtherChange> changes, OtherSideView before, OtherSideView after)
	{
		Dictionary<GeneDef, float> beforeMap = MapNumberByGene(before.Get(OtherEffectKind.MissingGeneRomanceChanceFactor));
		Dictionary<GeneDef, float> afterMap = MapNumberByGene(after.Get(OtherEffectKind.MissingGeneRomanceChanceFactor));
		List<GeneDef> genes = UnionGenes(beforeMap.Keys, afterMap.Keys);
		foreach (GeneDef gene in genes)
		{
			bool hasBefore = beforeMap.TryGetValue(gene, out float bVal);
			bool hasAfter = afterMap.TryGetValue(gene, out float aVal);
			if (hasBefore == hasAfter && (!hasBefore || Math.Abs(aVal - bVal) <= GeneEffectFormatting.Epsilon))
			{
				continue;
			}
			string label = OtherEffectRules.MissingGeneRomanceLabel(gene);
			string beforeText = !hasBefore || GeneEffectFormatting.IsOne(bVal) ? OtherEffectRules.NoneValue() : OtherEffectRules.FactorValue(bVal);
			string afterText = !hasAfter || GeneEffectFormatting.IsOne(aVal) ? OtherEffectRules.NoneValue() : OtherEffectRules.FactorValue(aVal);
			float bCompare = hasBefore ? bVal : 1f;
			float aCompare = hasAfter ? aVal : 1f;
			List<string> beforeLines = hasBefore ? new List<string> { SourceLine(gene, OtherEffectRules.FactorValue(bVal)) } : new List<string>();
			List<string> afterLines = hasAfter ? new List<string> { SourceLine(gene, OtherEffectRules.FactorValue(aVal)) } : new List<string>();
			string tooltip = BuildChangeTooltip(label, null, beforeLines, afterLines);
			AddOtherChange(changes, OtherEffectRules.GroupOf(OtherEffectKind.MissingGeneRomanceChanceFactor),
				OtherEffectKind.MissingGeneRomanceChanceFactor, label, beforeText, afterText,
				OtherEffectRules.Direction(bCompare, aCompare), tooltip);
		}
	}

	private static void AddMentalBreakChanges(List<OtherChange> changes, OtherSideView before, OtherSideView after)
	{
		List<OtherEffect>? bMtb = before.Get(OtherEffectKind.MentalBreakMtbDays);
		List<OtherEffect>? aMtb = after.Get(OtherEffectKind.MentalBreakMtbDays);
		Dictionary<GeneDef, float> bMtbMap = MapNumberByGene(bMtb);
		Dictionary<GeneDef, float> aMtbMap = MapNumberByGene(aMtb);
		foreach (GeneDef gene in UnionGenes(bMtbMap.Keys, aMtbMap.Keys))
		{
			bool hasBefore = bMtbMap.TryGetValue(gene, out float bVal);
			bool hasAfter = aMtbMap.TryGetValue(gene, out float aVal);
			if (hasBefore == hasAfter && (!hasBefore || Math.Abs(aVal - bVal) <= GeneEffectFormatting.Epsilon))
			{
				continue;
			}
			string label = OtherEffectRules.KindLabel(OtherEffectKind.MentalBreakMtbDays) + " · " + gene.LabelCap;
			string beforeText = hasBefore ? OtherEffectRules.PlainNumber(bVal) : OtherEffectRules.NoneValue();
			string afterText = hasAfter ? OtherEffectRules.PlainNumber(aVal) : OtherEffectRules.NoneValue();
			List<string> beforeLines = hasBefore ? new List<string> { SourceLine(gene, OtherEffectRules.PlainNumber(bVal)) } : new List<string>();
			List<string> afterLines = hasAfter ? new List<string> { SourceLine(gene, OtherEffectRules.PlainNumber(aVal)) } : new List<string>();
			string tooltip = BuildChangeTooltip(label, null, beforeLines, afterLines);
			AddOtherChange(changes, OtherEffectRules.GroupOf(OtherEffectKind.MentalBreakMtbDays),
				OtherEffectKind.MentalBreakMtbDays, label, beforeText, afterText,
				OtherEffectRules.Direction(hasBefore ? bVal : 0f, hasAfter ? aVal : 0f), tooltip);
		}

		Dictionary<GeneDef, Def> bDefMap = MapDefByGene(before.Get(OtherEffectKind.MentalBreakDef));
		Dictionary<GeneDef, Def> aDefMap = MapDefByGene(after.Get(OtherEffectKind.MentalBreakDef));
		foreach (GeneDef gene in UnionGenes(bDefMap.Keys, aDefMap.Keys))
		{
			bool hasBefore = bDefMap.TryGetValue(gene, out Def? bDef);
			bool hasAfter = aDefMap.TryGetValue(gene, out Def? aDef);
			if (hasBefore == hasAfter && (!hasBefore || ReferenceEquals(bDef, aDef)))
			{
				continue;
			}
			string label = OtherEffectRules.KindLabel(OtherEffectKind.MentalBreakDef) + " · " + gene.LabelCap;
			string beforeValue = hasBefore ? PreviewDefLabel.Inline(bDef) : OtherEffectRules.NoneValue();
			string afterValue = hasAfter ? PreviewDefLabel.Inline(aDef) : OtherEffectRules.NoneValue();
			List<string> beforeLines = hasBefore ? new List<string> { SourceLine(gene, PreviewDefLabel.Inline(bDef)) } : new List<string>();
			List<string> afterLines = hasAfter ? new List<string> { SourceLine(gene, PreviewDefLabel.Inline(aDef)) } : new List<string>();
			string tooltip = BuildChangeTooltip(label, null, beforeLines, afterLines);
			AddOtherChange(changes, OtherEffectRules.GroupOf(OtherEffectKind.MentalBreakDef),
				OtherEffectKind.MentalBreakDef, label, beforeValue, afterValue, hasAfter ? 1 : -1, tooltip);
		}
	}

	private static void AddResourceLossChanges(List<OtherChange> changes, OtherSideView before, OtherSideView after,
		IReadOnlyCollection<GeneDef>? presentBefore, IReadOnlyCollection<GeneDef>? presentAfter)
	{
		List<OtherEffect>? bList = before.Get(OtherEffectKind.ResourceLossPerDay);
		List<OtherEffect>? aList = after.Get(OtherEffectKind.ResourceLossPerDay);
		if (bList == null && aList == null)
		{
			return;
		}
		Dictionary<string, List<OtherEffect>> beforeMap = GroupByResource(bList);
		Dictionary<string, List<OtherEffect>> afterMap = GroupByResource(aList);
		List<string> resources = new();
		HashSet<string> seen = new();
		foreach (string key in beforeMap.Keys)
		{
			if (seen.Add(key))
			{
				resources.Add(key);
			}
		}
		foreach (string key in afterMap.Keys)
		{
			if (seen.Add(key))
			{
				resources.Add(key);
			}
		}
		foreach (string resource in resources)
		{
			bool hasBefore = beforeMap.TryGetValue(resource, out List<OtherEffect>? bEffects);
			bool hasAfter = afterMap.TryGetValue(resource, out List<OtherEffect>? aEffects);
			float bSum = SumNumbers(bEffects);
			float aSum = SumNumbers(aEffects);
			if (Math.Abs(aSum - bSum) <= GeneEffectFormatting.Epsilon)
			{
				continue;
			}
			string label = OtherEffectRules.KindLabel(OtherEffectKind.ResourceLossPerDay);
			string beforeText = hasBefore && !GeneEffectFormatting.IsZero(bSum)
				? "Asq_Summary_ResourceLossShort".Translate(resource, (-Mathf.RoundToInt(bSum * 100f)).ToStringWithSign())
				: OtherEffectRules.NoneValue();
			string afterText = hasAfter && !GeneEffectFormatting.IsZero(aSum)
				? "Asq_Summary_ResourceLossShort".Translate(resource, (-Mathf.RoundToInt(aSum * 100f)).ToStringWithSign())
				: OtherEffectRules.NoneValue();
			int direction = OtherEffectRules.Direction(Mathf.RoundToInt(bSum * 100f), Mathf.RoundToInt(aSum * 100f));
			List<string> beforeLines = ResourceSourceLines(bEffects, presentBefore);
			List<string> afterLines = ResourceSourceLines(aEffects, presentAfter);
			string tooltip = BuildChangeTooltip(label, "Asq_Summary_Other_ResourceLossTooltip".Translate(), beforeLines, afterLines);
			AddOtherChange(changes, OtherEffectRules.GroupOf(OtherEffectKind.ResourceLossPerDay),
				OtherEffectKind.ResourceLossPerDay, label, beforeText, afterText, direction, tooltip);
		}
	}

	private static Dictionary<string, List<OtherEffect>> GroupByResource(List<OtherEffect>? effects)
	{
		Dictionary<string, List<OtherEffect>> map = new();
		if (effects == null)
		{
			return map;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			string resource = effects[i].Text ?? string.Empty;
			if (!map.TryGetValue(resource, out List<OtherEffect>? list))
			{
				list = new List<OtherEffect>();
				map[resource] = list;
			}
			list.Add(effects[i]);
		}
		return map;
	}

	private static List<string> ResourceSourceLines(List<OtherEffect>? effects, IReadOnlyCollection<GeneDef>? presentGenes)
	{
		List<string> lines = new();
		if (effects == null)
		{
			return lines;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			int loss = -Mathf.RoundToInt(effect.Number * 100f);
			string value = "Asq_Summary_ResourceLossShort".Translate(effect.Text ?? string.Empty, loss.ToStringWithSign());
			if (presentGenes != null && OtherEffectRules.IsPrerequisiteMissing(effect.Gene, presentGenes))
			{
				value += " · " + OtherEffectRules.PrerequisiteResourceWarning(effect.Gene);
			}
			lines.Add(SourceLine(effect.Gene, value));
		}
		return lines;
	}

	private static void AddAgeCurveChanges(List<OtherChange> changes, OtherSideView before, OtherSideView after)
	{
		Dictionary<GeneDef, List<CurvePoint>> bMap = MapCurveByGene(before.Get(OtherEffectKind.BiologicalAgeCurve));
		Dictionary<GeneDef, List<CurvePoint>> aMap = MapCurveByGene(after.Get(OtherEffectKind.BiologicalAgeCurve));
		foreach (GeneDef gene in UnionGenes(bMap.Keys, aMap.Keys))
		{
			bMap.TryGetValue(gene, out List<CurvePoint>? bPoints);
			aMap.TryGetValue(gene, out List<CurvePoint>? aPoints);
			Dictionary<float, float> bDict = ToPointMap(bPoints);
			Dictionary<float, float> aDict = ToPointMap(aPoints);
			List<float> xs = UnionXs(bDict.Keys, aDict.Keys);
			foreach (float x in xs)
			{
				bool hasBefore = bDict.TryGetValue(x, out float bY);
				bool hasAfter = aDict.TryGetValue(x, out float aY);
				if (hasBefore == hasAfter && (!hasBefore || Math.Abs(aY - bY) <= GeneEffectFormatting.Epsilon))
				{
					continue;
				}
				string period = "PeriodYears".Translate(x);
				string label = OtherEffectRules.KindLabel(OtherEffectKind.BiologicalAgeCurve)
					+ " · " + gene.LabelCap + " · " + period;
				string beforeText = hasBefore ? "x" + bY.ToStringPercent() : OtherEffectRules.NoneValue();
				string afterText = hasAfter ? "x" + aY.ToStringPercent() : OtherEffectRules.NoneValue();
				List<string> beforeLines = hasBefore ? new List<string> { SourceLine(gene, period + ": x" + bY.ToStringPercent()) } : new List<string>();
				List<string> afterLines = hasAfter ? new List<string> { SourceLine(gene, period + ": x" + aY.ToStringPercent()) } : new List<string>();
				string explanation = "AgeFactors".Translate();
				string tooltip = BuildChangeTooltip(label, explanation, beforeLines, afterLines);
				AddOtherChange(changes, OtherEffectRules.GroupOf(OtherEffectKind.BiologicalAgeCurve),
					OtherEffectKind.BiologicalAgeCurve, label, beforeText, afterText,
					OtherEffectRules.Direction(hasBefore ? bY : 1f, hasAfter ? aY : 1f), tooltip);
			}
		}
	}

	private static Dictionary<GeneDef, List<CurvePoint>> MapCurveByGene(List<OtherEffect>? effects)
	{
		Dictionary<GeneDef, List<CurvePoint>> map = new();
		if (effects == null)
		{
			return map;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			if (effect.CurvePoints == null || effect.CurvePoints.Count == 0)
			{
				continue;
			}
			if (!map.TryGetValue(effect.Gene, out List<CurvePoint>? list))
			{
				list = new List<CurvePoint>();
				map[effect.Gene] = list;
			}
			list.AddRange(effect.CurvePoints);
		}
		return map;
	}

	private static Dictionary<float, float> ToPointMap(List<CurvePoint>? points)
	{
		Dictionary<float, float> map = new();
		if (points != null)
		{
			for (int i = 0; i < points.Count; i++)
			{
				map[points[i].x] = points[i].y;
			}
		}
		return map;
	}

	private static List<float> UnionXs(IEnumerable<float> a, IEnumerable<float> b)
	{
		List<float> xs = new();
		HashSet<float> seen = new();
		foreach (float x in a)
		{
			if (seen.Add(x))
			{
				xs.Add(x);
			}
		}
		foreach (float x in b)
		{
			if (seen.Add(x))
			{
				xs.Add(x);
			}
		}
		xs.Sort();
		return xs;
	}

	private static void AddCustomDescriptionChanges(List<OtherChange> changes, OtherSideView before, OtherSideView after)
	{
		Dictionary<(GeneDef Gene, string Text), string> bMap = MapCustomTexts(before.Get(OtherEffectKind.CustomEffectDescription));
		Dictionary<(GeneDef Gene, string Text), string> aMap = MapCustomTexts(after.Get(OtherEffectKind.CustomEffectDescription));
		HashSet<(GeneDef, string)> seen = new();
		List<(GeneDef Gene, string Text)> order = new();
		foreach (var key in bMap.Keys)
		{
			if (seen.Add(key))
			{
				order.Add(key);
			}
		}
		foreach (var key in aMap.Keys)
		{
			if (seen.Add(key))
			{
				order.Add(key);
			}
		}
		foreach ((GeneDef Gene, string Text) key in order)
		{
			bool hasBefore = bMap.ContainsKey(key);
			bool hasAfter = aMap.ContainsKey(key);
			if (hasBefore && hasAfter)
			{
				continue;
			}
			string label = OtherEffectRules.KindLabel(OtherEffectKind.CustomEffectDescription) + " · " + key.Gene.LabelCap;
			string beforeText = hasBefore ? key.Text : OtherEffectRules.NoneValue();
			string afterText = hasAfter ? key.Text : OtherEffectRules.NoneValue();
			List<string> beforeLines = hasBefore ? new List<string> { SourceLine(key.Gene, key.Text) } : new List<string>();
			List<string> afterLines = hasAfter ? new List<string> { SourceLine(key.Gene, key.Text) } : new List<string>();
			string tooltip = BuildChangeTooltip(label, null, beforeLines, afterLines);
			AddOtherChange(changes, OtherEffectRules.GroupOf(OtherEffectKind.CustomEffectDescription),
				OtherEffectKind.CustomEffectDescription, label, beforeText, afterText, hasAfter ? 1 : -1, tooltip);
		}
	}

	private static void AddUnsupportedExtensionChanges(List<OtherChange> changes, OtherSideView before, OtherSideView after)
	{
		List<OtherEffect>? bList = before.Get(OtherEffectKind.UnsupportedExtension);
		List<OtherEffect>? aList = after.Get(OtherEffectKind.UnsupportedExtension);
		Dictionary<GeneDef, string> bMap = MapValueByGene(bList, e => e.Text?.ResolveTags() ?? string.Empty);
		Dictionary<GeneDef, string> aMap = MapValueByGene(aList, e => e.Text?.ResolveTags() ?? string.Empty);
		foreach (GeneDef gene in UnionGenes(bMap.Keys, aMap.Keys))
		{
			bool hasBefore = bMap.TryGetValue(gene, out string? bVal);
			bool hasAfter = aMap.TryGetValue(gene, out string? aVal);
			if (hasBefore == hasAfter)
			{
				continue;
			}
			string label = OtherEffectRules.KindLabel(OtherEffectKind.UnsupportedExtension) + " · " + gene.LabelCap;
			string beforeText = hasBefore ? bVal! : OtherEffectRules.NoneValue();
			string afterText = hasAfter ? aVal! : OtherEffectRules.NoneValue();
			List<string> beforeLines = hasBefore ? new List<string> { SourceLine(gene, bVal!) } : new List<string>();
			List<string> afterLines = hasAfter ? new List<string> { SourceLine(gene, aVal!) } : new List<string>();
			string tooltip = BuildChangeTooltip(label, null, beforeLines, afterLines);
			AddOtherChange(changes, OtherEffectRules.GroupOf(OtherEffectKind.UnsupportedExtension),
				OtherEffectKind.UnsupportedExtension, label, beforeText, afterText, hasAfter ? 1 : -1, tooltip);
		}
	}

	private static Dictionary<(GeneDef Gene, string Text), string> MapCustomTexts(List<OtherEffect>? effects)
	{
		Dictionary<(GeneDef Gene, string Text), string> map = new();
		if (effects == null)
		{
			return map;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			string? resolved = effect.Text?.ResolveTags();
			if (resolved.NullOrEmpty())
			{
				continue;
			}
			map[(effect.Gene, resolved!)] = resolved!;
		}
		return map;
	}

	private static void AddAppearanceChanges(List<OtherChange> changes, OtherSideView before, OtherSideView after)
	{
		AddPerGeneValueChanges(changes, before.Get(OtherEffectKind.HairColorOverride), after.Get(OtherEffectKind.HairColorOverride),
			OtherEffectKind.HairColorOverride, effect => PreviewDefLabel.Inline(effect.Gene));
		AddPerGeneValueChanges(changes, before.Get(OtherEffectKind.SkinColorBase), after.Get(OtherEffectKind.SkinColorBase),
			OtherEffectKind.SkinColorBase, effect => PreviewDefLabel.Inline(effect.Gene));
		AddPerGeneValueChanges(changes, before.Get(OtherEffectKind.SkinColorOverride), after.Get(OtherEffectKind.SkinColorOverride),
			OtherEffectKind.SkinColorOverride, effect => PreviewDefLabel.Inline(effect.Gene));
		AddPerGeneValueChanges(changes, before.Get(OtherEffectKind.BodyType), after.Get(OtherEffectKind.BodyType),
			OtherEffectKind.BodyType, effect => OtherEffectRules.BodyTypeLabel((GeneticBodyType)(int)effect.Number));
		AddPerGeneDefChanges(changes, before.Get(OtherEffectKind.ForcedHeadTypes), after.Get(OtherEffectKind.ForcedHeadTypes),
			OtherEffectKind.ForcedHeadTypes);
		AddPerGeneDefChanges(changes, before.Get(OtherEffectKind.Fur), after.Get(OtherEffectKind.Fur),
			OtherEffectKind.Fur);
		AddPerGeneDefChanges(changes, before.Get(OtherEffectKind.ForcedHair), after.Get(OtherEffectKind.ForcedHair),
			OtherEffectKind.ForcedHair);
	}

	private static void AddPerGeneValueChanges(List<OtherChange> changes, List<OtherEffect>? bList, List<OtherEffect>? aList,
		OtherEffectKind kind, Func<OtherEffect, string> valueOf)
	{
		Dictionary<GeneDef, string> bMap = MapValueByGene(bList, valueOf);
		Dictionary<GeneDef, string> aMap = MapValueByGene(aList, valueOf);
		foreach (GeneDef gene in UnionGenes(bMap.Keys, aMap.Keys))
		{
			bool hasBefore = bMap.TryGetValue(gene, out string? bVal);
			bool hasAfter = aMap.TryGetValue(gene, out string? aVal);
			if (hasBefore == hasAfter && (!hasBefore || string.Equals(bVal, aVal, StringComparison.Ordinal)))
			{
				continue;
			}
			string label = OtherEffectRules.KindLabel(kind) + " · " + gene.LabelCap;
			string beforeText = hasBefore ? bVal! : OtherEffectRules.NoneValue();
			string afterText = hasAfter ? aVal! : OtherEffectRules.NoneValue();
			List<string> beforeLines = hasBefore ? new List<string> { SourceLine(gene, bVal!) } : new List<string>();
			List<string> afterLines = hasAfter ? new List<string> { SourceLine(gene, aVal!) } : new List<string>();
			string tooltip = BuildChangeTooltip(label, null, beforeLines, afterLines);
			AddOtherChange(changes, OtherEffectRules.GroupOf(kind), kind, label, beforeText, afterText, hasAfter ? 1 : -1, tooltip);
		}
	}

	private static void AddPerGeneDefChanges(List<OtherChange> changes, List<OtherEffect>? bList, List<OtherEffect>? aList,
		OtherEffectKind kind)
	{
		Dictionary<(GeneDef Gene, Def? Def), string> bMap = MapDefValueByGene(bList);
		Dictionary<(GeneDef Gene, Def? Def), string> aMap = MapDefValueByGene(aList);
		HashSet<(GeneDef, Def?)> seen = new();
		List<(GeneDef Gene, Def? Def)> order = new();
		foreach (var key in bMap.Keys)
		{
			if (seen.Add(key))
			{
				order.Add(key);
			}
		}
		foreach (var key in aMap.Keys)
		{
			if (seen.Add(key))
			{
				order.Add(key);
			}
		}
		foreach ((GeneDef Gene, Def? Def) key in order)
		{
			bool hasBefore = bMap.TryGetValue(key, out string? bVal);
			bool hasAfter = aMap.TryGetValue(key, out string? aVal);
			if (hasBefore == hasAfter && (!hasBefore || string.Equals(bVal, aVal, StringComparison.Ordinal)))
			{
				continue;
			}
			string label = OtherEffectRules.KindLabel(kind) + " · " + key.Gene.LabelCap;
			string beforeText = hasBefore ? bVal! : OtherEffectRules.NoneValue();
			string afterText = hasAfter ? aVal! : OtherEffectRules.NoneValue();
			List<string> beforeLines = hasBefore ? new List<string> { SourceLine(key.Gene, bVal!) } : new List<string>();
			List<string> afterLines = hasAfter ? new List<string> { SourceLine(key.Gene, aVal!) } : new List<string>();
			string tooltip = BuildChangeTooltip(label, null, beforeLines, afterLines);
			AddOtherChange(changes, OtherEffectRules.GroupOf(kind), kind, label, beforeText, afterText, hasAfter ? 1 : -1, tooltip);
		}
	}

	// ------------------------------------------------------------ 通用辅助

	private static OtherChange AddOtherChange(List<OtherChange> changes, OtherEffectGroup group, OtherEffectKind kind,
		string label, string beforeText, string afterText, int direction, string tooltip)
	{
		OtherChange change = new()
		{
			Group = group,
			Kind = kind,
			Label = label,
			BeforeText = beforeText,
			AfterText = afterText,
			Direction = direction,
			Tooltip = tooltip
		};
		changes.Add(change);
		return change;
	}

	private static string BuildChangeTooltip(string title, string? explanation, IReadOnlyList<string> beforeLines,
		IReadOnlyList<string> afterLines)
	{
		StringBuilder sb = new();
		sb.Append(title.CapitalizeFirst());
		if (!explanation.NullOrEmpty())
		{
			sb.Append("\n\n").Append(explanation);
		}
		sb.Append("\n\n").Append("Asq_Preview_StatTooltip_Current".Translate());
		AppendTooltipSourceLines(sb, beforeLines);
		sb.Append("\n").Append("Asq_Preview_StatTooltip_After".Translate());
		AppendTooltipSourceLines(sb, afterLines);
		return sb.ToString();
	}

	private static void AppendTooltipSourceLines(StringBuilder sb, IReadOnlyList<string> lines)
	{
		if (lines == null || lines.Count == 0)
		{
			sb.Append("\n  - ").Append(OtherEffectRules.NoneValue());
			return;
		}
		for (int i = 0; i < lines.Count; i++)
		{
			sb.Append("\n  - ").Append(lines[i]);
		}
	}

	private static string SourceLine(GeneDef gene, string value)
	{
		string label = gene?.LabelCap.ToString() ?? "?";
		label += OtherEffectRules.AgeGateSuffix(gene);
		return value.NullOrEmpty() ? label : label + ": " + value;
	}

	private static List<string> SourceLines(List<OtherEffect>? effects, Func<OtherEffect, string> valueOf)
	{
		List<string> lines = new();
		if (effects == null)
		{
			return lines;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			lines.Add(SourceLine(effect.Gene, valueOf(effect)));
		}
		return lines;
	}

	private static Dictionary<GeneDef, float> MapNumberByGene(List<OtherEffect>? effects)
	{
		Dictionary<GeneDef, float> map = new();
		if (effects == null)
		{
			return map;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			map.TryGetValue(effect.Gene, out float value);
			map[effect.Gene] = value + effect.Number;
		}
		return map;
	}

	private static Dictionary<GeneDef, Def> MapDefByGene(List<OtherEffect>? effects)
	{
		Dictionary<GeneDef, Def> map = new();
		if (effects == null)
		{
			return map;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			if (effect.RefDef != null)
			{
				map[effect.Gene] = effect.RefDef;
			}
		}
		return map;
	}

	private static Dictionary<GeneDef, string> MapValueByGene(List<OtherEffect>? effects, Func<OtherEffect, string> valueOf)
	{
		Dictionary<GeneDef, string> map = new();
		if (effects == null)
		{
			return map;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			map[effects[i].Gene] = valueOf(effects[i]);
		}
		return map;
	}

	private static Dictionary<(GeneDef Gene, Def? Def), string> MapDefValueByGene(List<OtherEffect>? effects)
	{
		Dictionary<(GeneDef Gene, Def? Def), string> map = new();
		if (effects == null)
		{
			return map;
		}
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			map[(effect.Gene, effect.RefDef)] = PreviewDefLabel.Inline(effect.RefDef);
		}
		return map;
	}

	private static List<GeneDef> UnionGenes(IEnumerable<GeneDef> a, IEnumerable<GeneDef> b)
	{
		List<GeneDef> genes = new();
		HashSet<GeneDef> seen = new();
		foreach (GeneDef gene in a)
		{
			if (seen.Add(gene))
			{
				genes.Add(gene);
			}
		}
		foreach (GeneDef gene in b)
		{
			if (seen.Add(gene))
			{
				genes.Add(gene);
			}
		}
		return genes;
	}

	private static float SumNumbers(List<OtherEffect>? effects)
	{
		float sum = 0f;
		if (effects != null)
		{
			for (int i = 0; i < effects.Count; i++)
			{
				sum += effects[i].Number;
			}
		}
		return sum;
	}
}
