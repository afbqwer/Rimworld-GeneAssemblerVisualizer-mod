using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// L2 汇总展示快照：由 L0 结算结果 + L1 效果画像一次性构建，
/// 本地化文案、方向标记与宽度缓存在构建期生成，tooltip 在首次悬停时按需生成并缓存，面板逐帧只读绘制。
/// 不实例化 Pawn、不修改真实游戏状态；既有 Pawn 汇总只读基因实例状态，P3-11 起可结合调用方持有的 Pawn 评估条件修正与动态上限。
/// </summary>
internal sealed class GeneSummarySnapshot
{
	// ------------------------------------------------------------ 基本信息

	/// <summary>true 表示构建过程出现异常，返回的是空快照。</summary>
	public bool Failed { get; }

	/// <summary>true 表示过滤后没有任何基因，未执行模拟。</summary>
	public bool IsEmpty { get; }

	/// <summary>本次快照的来源过滤范围。</summary>
	public GenePreviewScope Scope { get; }

	/// <summary>过滤后的来源是否同时包含系谱基因与异种基因（用于汇总基因区按来源分组）。</summary>
	public bool HasBothOrigins { get; }

	/// <summary>过滤后的输入条目（保持原始顺序）。</summary>
	public IReadOnlyList<GeneSourceEntry> FilteredGenes { get; }

	/// <summary>L0 结算结果；空 / 失败快照为 null。</summary>
	public GeneSetResolution? Resolution { get; }

	/// <summary>L1 效果画像；空 / 失败快照为 null。</summary>
	public GeneEffectProfile? Profile { get; }

	/// <summary>复杂度（按 Effective 生效基因口径，与最终基因集合一致）。</summary>
	public int Complexity { get; }

	/// <summary>代谢效率（按 Effective 生效基因口径）。</summary>
	public int Metabolism { get; }

	/// <summary>超凡胶囊（archites）数量（按 Effective 生效基因口径）。</summary>
	public int Archites { get; }

	// ------------------------------------------------------------ 分区行数据

	/// <summary>属性净修正行。</summary>
	public IReadOnlyList<StatRow> StatsRows { get; }

	/// <summary>能力修正行。</summary>
	public IReadOnlyList<CapacityRow> CapacityRows { get; }

	/// <summary>条件属性修正行（未评估、不计入净合计）。</summary>
	public IReadOnlyList<ConditionalRow> ConditionalRows { get; }

	/// <summary>技能适性行。</summary>
	public IReadOnlyList<AptitudeRow> AptitudeRows { get; }

	/// <summary>兴趣声明行。</summary>
	public IReadOnlyList<PassionRow> PassionRows { get; }

	/// <summary>特性赋予 / 抑制行。</summary>
	public IReadOnlyList<TraitRow> TraitRows { get; }

	/// <summary>能力赋予行。</summary>
	public IReadOnlyList<AbilityRow> AbilityRows { get; }

	/// <summary>伤害系数行。</summary>
	public IReadOnlyList<DamageRow> DamageRows { get; }

	/// <summary>其他效果行。</summary>
	public IReadOnlyList<OtherRow> OtherRows { get; }

	/// <summary>F-04：情绪 / 想法效果行（ThoughtDef 赋予或消除的心情想法）。</summary>
	public IReadOnlyList<ThoughtRow> ThoughtRows { get; }

	/// <summary>基因分区展示行：全部去重后的基因，按原版顺序排列；被抑制的基因以 Dimmed 标记呈现。</summary>
	public IReadOnlyList<SummaryGeneRow> GeneRows { get; }

	/// <summary>true 表示基因行来自 Pawn 上已经存在的基因实例（随机结果已确定，不显示随机冲突标记）。</summary>
	public bool UsesExistingState { get; }

	/// <summary>当前基因集合中存在的基因定义（用于 prerequisite 判定；既有 Pawn 时为整只 Pawn 的基因，不受范围页签过滤影响）。</summary>
	public IReadOnlyCollection<GeneDef> PresentGenes { get; }

	/// <summary>同字体下的文本宽度缓存（Text.CalcSize 较贵，行内文案复用）。</summary>
	private readonly Dictionary<string, float> textWidthCache = new();

	/// <summary>富文本截断结果缓存（本快照生命周期内有效，随快照重建丢弃；不跨窗口、无静态共享）。</summary>
	public readonly TruncationCache RichTextTruncation = new();

	private GeneSummarySnapshot(GenePreviewScope scope, IReadOnlyList<GeneSourceEntry> filtered,
		GeneSetResolution? resolution, GeneEffectProfile? profile,
		IReadOnlyList<GeneDef> countedGenes, Dictionary<GeneDef, GeneOrigin> originByGene,
		bool usesExistingState, bool failed, bool empty, HashSet<GeneDef>? presentGenes = null)
	{
		Scope = scope;
		FilteredGenes = filtered;
		Resolution = resolution;
		Profile = profile;
		Failed = failed;
		IsEmpty = empty;
		UsesExistingState = usesExistingState;
		PresentGenes = presentGenes ?? CollectGeneDefs(filtered);

		bool hasEndogene = false;
		bool hasXenogene = false;
		for (int i = 0; i < filtered.Count; i++)
		{
			if (filtered[i].Origin == GeneOrigin.Endogene)
			{
				hasEndogene = true;
			}
			else
			{
				hasXenogene = true;
			}
		}
		HasBothOrigins = hasEndogene && hasXenogene;

		if (resolution != null)
		{
			Complexity = resolution.Complexity;
			Metabolism = resolution.Metabolism;
			Archites = resolution.Archites;
		}

		StatsRows = BuildStats(profile);
		CapacityRows = BuildCapacities(profile);
		ConditionalRows = BuildConditionals(profile);
		AptitudeRows = BuildAptitudes(profile);
		PassionRows = BuildPassions(profile);
		TraitRows = BuildTraits(profile);
		AbilityRows = BuildAbilities(profile);
		DamageRows = BuildDamage(profile);
		OtherRows = BuildOthers(profile, PresentGenes, acquisitionContext: !usesExistingState);
		ThoughtRows = BuildThoughts(profile);
		GeneRows = BuildGeneRows(filtered, resolution, usesExistingState, PresentGenes);
	}

	private static HashSet<GeneDef> CollectGeneDefs(IReadOnlyList<GeneSourceEntry> entries)
	{
		HashSet<GeneDef> set = new();
		if (entries != null)
		{
			for (int i = 0; i < entries.Count; i++)
			{
				GeneDef? def = entries[i].Gene;
				if (def != null)
				{
					set.Add(def);
				}
			}
		}
		return set;
	}

	/// <summary>过滤后为空：不模拟，返回空快照。</summary>
	public static GeneSummarySnapshot CreateEmpty(GenePreviewScope scope, IReadOnlyList<GeneSourceEntry> filtered)
		=> new(scope, filtered, null, null, Array.Empty<GeneDef>(), new Dictionary<GeneDef, GeneOrigin>(),
			usesExistingState: false, failed: false, empty: true);

	/// <summary>构建失败：返回 Failed 空快照，不抛出到 UI。</summary>
	public static GeneSummarySnapshot CreateFailed(GenePreviewScope scope, IReadOnlyList<GeneSourceEntry> filtered)
		=> new(scope, filtered, null, null, Array.Empty<GeneDef>(), new Dictionary<GeneDef, GeneOrigin>(),
			usesExistingState: false, failed: true, empty: false);

	/// <summary>服务层在结算 + 画像完成后构建正式快照。</summary>
	public static GeneSummarySnapshot Build(GenePreviewScope scope, IReadOnlyList<GeneSourceEntry> filtered,
		GeneSetResolution resolution, GeneEffectProfile profile,
		IReadOnlyList<GeneDef> countedGenes, Dictionary<GeneDef, GeneOrigin> originByGene, bool usesExistingState,
		HashSet<GeneDef>? presentGenes = null)
		=> new(scope, filtered, resolution, profile, countedGenes, originByGene, usesExistingState,
			failed: false, empty: false, presentGenes);

	/// <summary>取文案在 Small 字体下的宽度（命中缓存则不重复 CalcSize）。</summary>
	public float GetTextWidth(string text)
	{
		string key = text ?? string.Empty;
		if (!textWidthCache.TryGetValue(key, out float width))
		{
			GameFont oldFont = Text.Font;
			Text.Font = GameFont.Small;
			width = Text.CalcSize(key).x;
			Text.Font = oldFont;
			textWidthCache[key] = width;
		}
		return width;
	}

	// ------------------------------------------------------------ 属性 / 能力

	private static List<StatRow> BuildStats(GeneEffectProfile? profile)
	{
		List<StatRow> rows = new();
		if (profile == null)
		{
			return rows;
		}
		List<StatDef> stats = new(profile.Stats.Keys);
		stats.Sort(GeneEffectFormatting.CompareStats);
		foreach (StatDef stat in stats)
		{
			StatNetEffect net = profile.Stats[stat];
			string valueText = CombineOffsetFactor(stat, net.Offset, net.Factor);
			int direction = NetDirection(net.Offset, net.Factor);
			List<GeneDef> sources = new(net.Sources.Count);
			foreach (GeneEffectSource source in net.Sources)
			{
				sources.Add(source.Gene);
			}
			rows.Add(new StatRow(stat, stat.LabelCap.ToString(), valueText, direction, net, sources));
		}
		return rows;
	}

	private static List<CapacityRow> BuildCapacities(GeneEffectProfile? profile)
	{
		List<CapacityRow> rows = new();
		if (profile == null)
		{
			return rows;
		}
		List<PawnCapacityDef> capacities = new(profile.Capacities.Keys);
		capacities.Sort(GeneEffectFormatting.CompareCapacities);
		foreach (PawnCapacityDef capacity in capacities)
		{
			CapacityNetEffect net = profile.Capacities[capacity];
			string offsetText = GeneEffectFormatting.FormatCapacityOffset(net.Offset);
			string factorText = GeneEffectFormatting.FormatCapacityFactor(net.Factor);
			string setMaxText = net.SetMaxDynamic
				? "Asq_Summary_CapSetMaxDynamic".Translate()
				: GeneEffectFormatting.FormatCapacitySetMax(net.SetMax);
			int direction = NetDirection(net.Offset, net.Factor);
			List<GeneDef> sources = new(net.Sources.Count);
			foreach (CapacityEffectSource source in net.Sources)
			{
				sources.Add(source.Gene);
			}
			rows.Add(new CapacityRow(capacity, capacity.LabelCap.ToString(), offsetText, factorText,
				setMaxText, net.SetMaxDynamic, direction, net, sources)
			{
				OffsetChanged = !GeneEffectFormatting.IsZero(net.Offset),
				FactorChanged = !GeneEffectFormatting.IsOne(net.Factor),
				SetMaxChanged = net.SetMaxDynamic || Math.Abs(net.SetMax - 999f) > GeneEffectFormatting.Epsilon,
				OffsetDirection = GeneEffectFormatting.IsZero(net.Offset) ? 0 : (net.Offset > 0f ? 1 : -1),
				FactorDirection = GeneEffectFormatting.IsOne(net.Factor) ? 0 : (net.Factor > 1f ? 1 : -1),
				SetMaxDirection = net.SetMaxDynamic ? 0 : (Math.Abs(net.SetMax - 999f) <= GeneEffectFormatting.Epsilon ? 0 : -1)
			});
		}
		return rows;
	}

	private static string CombineOffsetFactor(StatDef stat, float offset, float factor)
	{
		string? off = GeneEffectFormatting.IsZero(offset) ? null : GeneEffectFormatting.FormatOffset(stat, offset);
		string? fac = GeneEffectFormatting.IsOne(factor) ? null : GeneEffectFormatting.FormatFactor(stat, factor);
		if (off == null && fac == null)
		{
			return "Asq_Preview_StatNone".Translate();
		}
		if (off == null)
		{
			return fac!;
		}
		if (fac == null)
		{
			return off;
		}
		return off + " · " + fac;
	}

	/// <summary>净修正方向：偏移量优先，其次系数；持平为 0。</summary>
	private static int NetDirection(float offset, float factor)
	{
		if (!GeneEffectFormatting.IsZero(offset))
		{
			return offset > 0f ? 1 : -1;
		}
		if (!GeneEffectFormatting.IsOne(factor))
		{
			return factor > 1f ? 1 : -1;
		}
		return 0;
	}

	internal static string BuildStatTooltip(StatDef stat, StatNetEffect net)
	{
		StringBuilder sb = new();
		sb.Append("Asq_Summary_TooltipSources".Translate());
		foreach (GeneEffectSource source in net.Sources)
		{
			sb.AppendLine();
			sb.Append("  ");
			sb.Append(source.Gene.LabelCap);
			string? off = GeneEffectFormatting.IsZero(source.Offset) ? null : GeneEffectFormatting.FormatOffset(stat, source.Offset);
			string? fac = GeneEffectFormatting.IsOne(source.Factor) ? null : GeneEffectFormatting.FormatFactor(stat, source.Factor);
			if (off != null || fac != null)
			{
				sb.Append(" (");
				if (off != null)
				{
					sb.Append(off);
				}
				if (off != null && fac != null)
				{
					sb.Append(", ");
				}
				if (fac != null)
				{
					sb.Append(fac);
				}
				sb.Append(")");
			}
			if (!source.ConditionLabel.NullOrEmpty())
			{
				sb.Append(" · ");
				sb.Append(source.ConditionLabel);
			}
			sb.Append(OtherEffectRules.AgeGateSuffix(source.Gene));
		}
		return sb.ToString();
	}

	internal static string BuildCapacityTooltip(PawnCapacityDef capacity, CapacityNetEffect net)
	{
		StringBuilder sb = new();
		sb.Append("Asq_Summary_TooltipSources".Translate());
		foreach (CapacityEffectSource source in net.Sources)
		{
			sb.AppendLine();
			sb.Append("  ");
			sb.Append(source.Gene.LabelCap);
			string? off = GeneEffectFormatting.IsZero(source.Offset) ? null : GeneEffectFormatting.FormatCapacityOffset(source.Offset);
			string? fac = GeneEffectFormatting.IsOne(source.Factor) ? null : GeneEffectFormatting.FormatCapacityFactor(source.Factor);
			string? max = source.SetMaxDynamic ? "Asq_Summary_CapSetMaxDynamic".Translate()
				: Math.Abs(source.SetMax - 999f) <= GeneEffectFormatting.Epsilon ? null
				: GeneEffectFormatting.FormatCapacitySetMax(source.SetMax);
			if (off != null || fac != null || max != null)
			{
				sb.Append(" (");
				if (off != null)
				{
					sb.Append(off);
				}
				if (off != null && (fac != null || max != null))
				{
					sb.Append(", ");
				}
				if (fac != null)
				{
					sb.Append(fac);
				}
				if (fac != null && max != null)
				{
					sb.Append(", ");
				}
				if (max != null)
				{
					sb.Append(max);
				}
				sb.Append(")");
			}
			sb.Append(OtherEffectRules.AgeGateSuffix(source.Gene));
		}
		return sb.ToString();
	}

	// ------------------------------------------------------------ 条件 / 适性 / 兴趣 / 特性 / 能力 / 伤害

	private static List<ConditionalRow> BuildConditionals(GeneEffectProfile? profile)
	{
		List<ConditionalRow> rows = new();
		if (profile == null)
		{
			return rows;
		}
		foreach (ConditionalStatEffect effect in profile.ConditionalStats)
		{
			if (effect.Stat == null)
			{
				continue;
			}
			string conditionLabel = effect.ConditionLabel.NullOrEmpty()
				? "Asq_Summary_ConditionFallback".Translate()
				: effect.ConditionLabel!;
			string valueText = CombineOffsetFactor(effect.Stat, effect.Offset, effect.Factor);
			rows.Add(new ConditionalRow(effect.Gene, conditionLabel, effect.Stat,
				effect.Stat.LabelCap.ToString(), valueText, effect.Evaluated, effect.Applies,
				NetDirection(effect.Offset, effect.Factor)));
		}
		return rows;
	}

	private static List<AptitudeRow> BuildAptitudes(GeneEffectProfile? profile)
	{
		List<AptitudeRow> rows = new();
		if (profile == null)
		{
			return rows;
		}
		List<SkillDef> skills = new(profile.Aptitudes.Keys);
		skills.Sort((a, b) => string.Compare(a?.label, b?.label, StringComparison.OrdinalIgnoreCase));
		foreach (SkillDef skill in skills)
		{
			AptitudeNetEffect aptitude = profile.Aptitudes[skill];
			string valueText = SignedInt(aptitude.Level);
			int direction = aptitude.Level > 0 ? 1 : aptitude.Level < 0 ? -1 : 0;
			List<GeneDef> sources = new(aptitude.Sources);
			rows.Add(new AptitudeRow(skill, skill.LabelCap.ToString(), valueText, direction, sources));
		}
		return rows;
	}

	private static List<PassionRow> BuildPassions(GeneEffectProfile? profile)
	{
		List<PassionRow> rows = new();
		if (profile == null)
		{
			return rows;
		}
		foreach (PassionEffect passion in profile.Passions)
		{
			// P3-06：原版 GetDescriptionFull 忽略 PassionModType.None，汇总不再为其生成多余行。
			if (passion.ModType == PassionMod.PassionModType.None)
			{
				continue;
			}
			string label = passion.Skill != null
				? passion.Skill.LabelCap.ToString()
				: "Asq_Summary_UnknownSkill".Translate();
			string statement = PassionStatement(passion.ModType);
			rows.Add(new PassionRow(passion.Gene, passion.Skill, label, statement,
				passion.ModType, passion.Mod));
		}
		return rows;
	}

	private static string PassionStatement(PassionMod.PassionModType type)
	{
		switch (type)
		{
			case PassionMod.PassionModType.AddOneLevel:
				return "Asq_Summary_PassionAddOneLevel".Translate();
			case PassionMod.PassionModType.DropAll:
				return "Asq_Summary_PassionDropAll".Translate();
			default:
				return "Asq_Summary_PassionNone".Translate();
		}
	}

	private static List<TraitRow> BuildTraits(GeneEffectProfile? profile)
	{
		List<TraitRow> rows = new();
		if (profile == null)
		{
			return rows;
		}
		foreach (TraitEffect trait in profile.Traits)
		{
			if (trait.Trait == null)
			{
				continue;
			}
			string statement = trait.Forced
				? "Asq_Summary_TraitForced".Translate()
				: "Asq_Summary_TraitSuppressed".Translate();
			// P3-03：特性名称与 tooltip 描述按 degree 取 DataAtDegree。
			rows.Add(new TraitRow(trait.Trait, trait.Gene, DegreeTraitLabel(trait.Trait, trait.Degree),
				trait.Forced, trait.Suppressed, statement, trait.Degree));
		}
		return rows;
	}

	private static string DegreeTraitLabel(TraitDef trait, int degree)
	{
		string? label = trait.DataAtDegree(degree)?.label;
		if (!label.NullOrEmpty())
		{
			return label!.CapitalizeFirst();
		}
		return trait.LabelCap.ToString();
	}

	internal static string DegreeTraitDescription(TraitDef trait, int degree)
	{
		string? description = trait.DataAtDegree(degree)?.description;
		if (!description.NullOrEmpty())
		{
			return description!;
		}
		return trait.description ?? string.Empty;
	}

	private static List<AbilityRow> BuildAbilities(GeneEffectProfile? profile)
	{
		List<AbilityRow> rows = new();
		if (profile == null)
		{
			return rows;
		}
		foreach (AbilityEffect ability in profile.Abilities)
		{
			rows.Add(new AbilityRow(ability.Ability, ability.Gene, ability.Ability.LabelCap.ToString()));
		}
		return rows;
	}

	private static List<DamageRow> BuildDamage(GeneEffectProfile? profile)
	{
		List<DamageRow> rows = new();
		if (profile == null)
		{
			return rows;
		}
		List<DamageDef> damages = new(profile.DamageFactors.Keys);
		damages.Sort((a, b) => string.Compare(a?.LabelCap, b?.LabelCap, StringComparison.OrdinalIgnoreCase));
		foreach (DamageDef damage in damages)
		{
			DamageFactorNetEffect net = profile.DamageFactors[damage];
			string factorText = GeneEffectFormatting.FormatCapacityFactor(net.Factor);
			List<GeneDef> sources = new(net.Sources.Count);
			foreach (DamageFactorSource source in net.Sources)
			{
				sources.Add(source.Gene);
			}
			int direction = GeneEffectFormatting.IsOne(net.Factor) ? 0 : (net.Factor > 1f ? 1 : -1);
			rows.Add(new DamageRow(damage, damage.LabelCap.ToString(), factorText, net, sources, direction));
		}
		return rows;
	}

	// ------------------------------------------------------------ 其他效果

	private static List<OtherRow> BuildOthers(GeneEffectProfile? profile, IReadOnlyCollection<GeneDef> presentGenes, bool acquisitionContext)
	{
		List<OtherRow> rows = new();
		if (profile == null)
		{
			return rows;
		}

		Dictionary<OtherEffectKind, List<OtherEffect>> byKind = new();
		foreach (OtherEffect effect in profile.OtherEffects)
		{
			if (!byKind.TryGetValue(effect.Kind, out List<OtherEffect>? list))
			{
				list = new List<OtherEffect>();
				byKind[effect.Kind] = list;
			}
			list.Add(effect);
		}
		List<OtherEffect>? Get(OtherEffectKind kind) => byKind.TryGetValue(kind, out List<OtherEffect>? list) ? list : null;

		// 需求冲突：同一需求同时被启用和禁用时两行都保留，冲突写进 tooltip。
		HashSet<NeedDef> enabledNeeds = CollectDefs<NeedDef>(Get(OtherEffectKind.EnablesNeed));
		HashSet<NeedDef> disabledNeeds = CollectDefs<NeedDef>(Get(OtherEffectKind.DisablesNeed));

		// 有可见系数行的化学物质不再输出独立“化学物质”行。
		HashSet<ChemicalDef> visibleFactorChemicals = CollectVisibleFactorChemicals(byKind);

		foreach (OtherEffectGroup group in OtherEffectRules.GroupOrder)
		{
			foreach (OtherEffectKind kind in OtherEffectRules.KindsInGroup(group))
			{
				List<OtherEffect>? effects = Get(kind);
				if (effects == null || effects.Count == 0)
				{
					continue;
				}
				switch (kind)
				{
					case OtherEffectKind.PainFactor:
						AddProductRow(rows, group, kind, OtherEffectRules.KindLabel(kind), effects);
						break;
					case OtherEffectKind.PainOffset:
						AddPainOffsetRow(rows, group, effects);
						break;
					case OtherEffectKind.MakeImmuneTo:
					case OtherEffectKind.HediffGiversCannotGive:
					case OtherEffectKind.AttachedHediff:
						AddDefListRow(rows, group, kind, OtherEffectRules.ShortKindLabel(kind), effects, maxItems: 2);
						break;
					case OtherEffectKind.EnablesNeed:
					case OtherEffectKind.DisablesNeed:
						{
							HashSet<NeedDef> conflicts = kind == OtherEffectKind.EnablesNeed ? disabledNeeds : enabledNeeds;
							AddNeedRow(rows, group, kind, OtherEffectRules.ShortKindLabel(kind), effects, conflicts);
							break;
						}
					case OtherEffectKind.IgnoreDarkness:
						AddFlagRow(rows, group, kind, OtherEffectRules.ShortKindLabel(kind), effects,
							"UnaffectedByDarkness".Translate());
						break;
					case OtherEffectKind.DislikesSunlight:
					case OtherEffectKind.ImmuneToToxGasExposure:
					case OtherEffectKind.ImmuneToVacuumBurns:
					case OtherEffectKind.PreventPermanentWounds:
					case OtherEffectKind.DontMindRawFood:
					case OtherEffectKind.Sterilize:
					case OtherEffectKind.NeverGrayHair:
					case OtherEffectKind.TattoosHidden:
						AddFlagRow(rows, group, kind, OtherEffectRules.ShortKindLabel(kind), effects, null);
						break;
					case OtherEffectKind.DisabledWorkTags:
						AddDisabledWorkTagsRow(rows, group, effects, acquisitionContext);
						break;
					case OtherEffectKind.AddictionChanceFactor:
					case OtherEffectKind.OverdoseChanceFactor:
					case OtherEffectKind.ToleranceBuildupFactor:
						AddChemicalFactorRows(rows, group, kind, effects);
						break;
					case OtherEffectKind.Chemical:
						AddPureChemicalRows(rows, group, effects, visibleFactorChemicals);
						break;
					case OtherEffectKind.MissingGeneRomanceChanceFactor:
						foreach (OtherEffect effect in SortedEffects(effects, sortByDef: false))
						{
							string label = OtherEffectRules.MissingGeneRomanceLabel(effect.Gene);
							string value = OtherEffectRules.FactorValue(effect.Number);
							rows.Add(CreateOtherRow(group, effect.Kind, label, value,
								OtherEffectRules.SummaryDirection(effect.Kind, effect.Number),
								BuildSingleSourceTooltip(effect.Gene, value, label)));
						}
						break;
					case OtherEffectKind.FoodPoisoningChanceFactor:
					case OtherEffectKind.SocialFightChanceFactor:
					case OtherEffectKind.AggroMentalBreakSelectionChanceFactor:
					case OtherEffectKind.PrisonBreakMTBFactor:
					case OtherEffectKind.LovinMTBFactor:
						AddProductRow(rows, group, kind, OtherEffectRules.ShortKindLabel(kind), effects);
						break;
					case OtherEffectKind.MentalBreakMtbDays:
						foreach (OtherEffect effect in SortedEffects(effects, sortByDef: false))
						{
							string label = OtherEffectRules.KindLabel(kind) + " · " + effect.Gene.LabelCap;
							string value = OtherEffectRules.PlainNumber(effect.Number);
							rows.Add(CreateOtherRow(group, effect.Kind, label, value, 0,
								BuildSingleSourceTooltip(effect.Gene, value, label)));
						}
						break;
					case OtherEffectKind.MentalBreakDef:
						foreach (OtherEffect effect in SortedEffects(effects, sortByDef: false))
						{
							string label = OtherEffectRules.KindLabel(kind) + " · " + effect.Gene.LabelCap;
							string value = PreviewDefLabel.Inline(effect.RefDef);
							rows.Add(CreateOtherRow(group, effect.Kind, label, value, 0,
								BuildSingleSourceTooltip(effect.Gene, value, label), refDef: effect.RefDef));
						}
						break;
					case OtherEffectKind.ResourceLossPerDay:
						AddResourceLossRows(rows, group, effects, presentGenes);
						break;
					case OtherEffectKind.BiologicalAgeCurve:
						AddAgeCurveRows(rows, group, effects);
						break;
					case OtherEffectKind.CustomEffectDescription:
					{
						// BS-10：相同描述文本（如 metamorph 生成基因共享模板描述）合并成一行，tooltip 列出全部来源基因。
						Dictionary<string, List<OtherEffect>> byText = new(StringComparer.Ordinal);
						foreach (OtherEffect effect in SortedEffects(effects, sortByDef: false))
						{
							string resolved = effect.Text?.ResolveTags() ?? string.Empty;
							if (resolved.NullOrEmpty())
							{
								continue;
							}
							if (!byText.TryGetValue(resolved, out List<OtherEffect>? groupList))
							{
								groupList = new List<OtherEffect>();
								byText[resolved] = groupList;
							}
							groupList.Add(effect);
						}
						foreach (KeyValuePair<string, List<OtherEffect>> pair in byText)
						{
							List<OtherEffect> groupList = pair.Value;
							string firstLabel = groupList[0].Gene.LabelCap;
							string label = groupList.Count > 1
								? OtherEffectRules.KindLabel(kind) + " · "
									+ "Asq_Summary_CustomEffectMany".Translate(firstLabel, groupList.Count)
								: OtherEffectRules.KindLabel(kind) + " · " + firstLabel;
							string tooltip = BuildMultiSourceTooltip(OtherEffectRules.KindLabel(kind), pair.Key, groupList,
								_e => pair.Key);
							rows.Add(CreateOtherRow(group, kind, label, pair.Key, 0, tooltip,
								text: pair.Key, truncateValue: true));
						}
						break;
					}
					case OtherEffectKind.UnsupportedExtension:
					{
						// 兜底提示文本固定，按文本合并成一行，tooltip 列出全部来源基因。
						Dictionary<string, List<OtherEffect>> byText = new(StringComparer.Ordinal);
						foreach (OtherEffect effect in SortedEffects(effects, sortByDef: false))
						{
							string resolved = effect.Text?.ResolveTags() ?? string.Empty;
							if (resolved.NullOrEmpty())
							{
								continue;
							}
							if (!byText.TryGetValue(resolved, out List<OtherEffect>? groupList))
							{
								groupList = new List<OtherEffect>();
								byText[resolved] = groupList;
							}
							groupList.Add(effect);
						}
						foreach (KeyValuePair<string, List<OtherEffect>> pair in byText)
						{
							List<OtherEffect> groupList = pair.Value;
							string firstLabel = groupList[0].Gene.LabelCap;
							string label = groupList.Count > 1
								? OtherEffectRules.KindLabel(kind) + " · "
									+ "Asq_Summary_CustomEffectMany".Translate(firstLabel, groupList.Count)
								: OtherEffectRules.KindLabel(kind) + " · " + firstLabel;
							string tooltip = BuildMultiSourceTooltip(OtherEffectRules.KindLabel(kind), pair.Key, groupList,
								_e => pair.Key);
							rows.Add(CreateOtherRow(group, kind, label, pair.Key, 0, tooltip,
								text: pair.Key, truncateValue: true));
						}
						break;
					}
					case OtherEffectKind.HairColorOverride:
					case OtherEffectKind.SkinColorBase:
					case OtherEffectKind.SkinColorOverride:
						foreach (OtherEffect effect in SortedEffects(effects, sortByDef: false))
						{
							string value = PreviewDefLabel.Inline(effect.Gene);
							rows.Add(CreateOtherRow(group, effect.Kind, OtherEffectRules.KindLabel(kind), value, 0,
								BuildSingleSourceTooltip(effect.Gene, value, OtherEffectRules.KindLabel(kind)),
								color: effect.Color));
						}
						break;
					case OtherEffectKind.BodyType:
						foreach (OtherEffect effect in SortedEffects(effects, sortByDef: false))
						{
							string value = OtherEffectRules.BodyTypeLabel((GeneticBodyType)(int)effect.Number);
							rows.Add(CreateOtherRow(group, effect.Kind, OtherEffectRules.KindLabel(kind), value, 0,
								BuildSingleSourceTooltip(effect.Gene, value, OtherEffectRules.KindLabel(kind))));
						}
						break;
					case OtherEffectKind.ForcedHeadTypes:
					case OtherEffectKind.Fur:
					case OtherEffectKind.ForcedHair:
						foreach (OtherEffect effect in SortedEffects(effects, sortByDef: true))
						{
							string value = PreviewDefLabel.Inline(effect.RefDef);
							rows.Add(CreateOtherRow(group, effect.Kind, OtherEffectRules.KindLabel(kind), value, 0,
								BuildSingleSourceTooltip(effect.Gene, value, OtherEffectRules.KindLabel(kind)),
								refDef: effect.RefDef));
						}
						break;
					case OtherEffectKind.SkinIsHairColor:
					case OtherEffectKind.RenderNodeProperties:
					case OtherEffectKind.HairTagFilter:
					case OtherEffectKind.BeardTagFilter:
					case OtherEffectKind.WomenCanHaveBeards:
						AddFlagRow(rows, group, kind, OtherEffectRules.KindLabel(kind), effects, null);
						break;
					default:
						break;
				}
			}
		}
		return rows;
	}

	/// <summary>组内每基因行按基因名（及对象名）稳定排序，避免同一基因集因来源顺序不同导致行顺序跳动。</summary>
	private static List<OtherEffect> SortedEffects(IReadOnlyList<OtherEffect> effects, bool sortByDef)
	{
		List<OtherEffect> copy = new(effects);
		// 原始索引作为最终 tiebreak：List.Sort 不稳定，键全部相等时保持输入顺序，避免同基因多行顺序抖动。
		Dictionary<OtherEffect, int> originalIndex = new(copy.Count);
		for (int i = 0; i < copy.Count; i++)
		{
			originalIndex[copy[i]] = i;
		}
		copy.Sort((a, b) =>
		{
			int compare = string.Compare(a.Gene?.label, b.Gene?.label, StringComparison.OrdinalIgnoreCase);
			if (compare != 0)
			{
				return compare;
			}
			// 标签相同（第三方基因重名 / 同标签）时用 defName 兜底。
			compare = string.Compare(a.Gene?.defName, b.Gene?.defName, StringComparison.Ordinal);
			if (compare != 0 || !sortByDef)
			{
				if (compare != 0)
				{
					return compare;
				}
				return originalIndex[a].CompareTo(originalIndex[b]);
			}
			compare = string.Compare(PreviewDefLabel.Inline(a.RefDef), PreviewDefLabel.Inline(b.RefDef), StringComparison.OrdinalIgnoreCase);
			return compare != 0 ? compare : originalIndex[a].CompareTo(originalIndex[b]);
		});
		return copy;
	}

	private static string BuildSingleSourceTooltip(GeneDef gene, string value, string? explanation)
	{
		StringBuilder sb = new();
		if (!explanation.NullOrEmpty())
		{
			sb.Append(explanation).AppendLine().AppendLine();
		}
		sb.Append("Asq_Summary_TooltipSources".Translate());
		sb.AppendLine().Append("  ").Append(gene.LabelCap).Append(OtherEffectRules.AgeGateSuffix(gene));
		if (!value.NullOrEmpty())
		{
			sb.Append(": ").Append(value);
		}
		return sb.ToString();
	}

	private static string BuildMultiSourceTooltip(string? explanation, string? initialLine, IReadOnlyList<OtherEffect> effects,
		Func<OtherEffect, string> valueOf, string? extraLine = null)
	{
		StringBuilder sb = new();
		if (!explanation.NullOrEmpty())
		{
			sb.Append(explanation).AppendLine().AppendLine();
		}
		if (!initialLine.NullOrEmpty())
		{
			sb.Append(initialLine).AppendLine().AppendLine();
		}
		if (!extraLine.NullOrEmpty())
		{
			sb.Append(extraLine).AppendLine();
		}
		sb.Append("Asq_Summary_TooltipSources".Translate());
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			sb.AppendLine().Append("  ").Append(effect.Gene.LabelCap).Append(OtherEffectRules.AgeGateSuffix(effect.Gene));
			string value = valueOf(effect);
			if (!value.NullOrEmpty())
			{
				sb.Append(": ").Append(value);
			}
		}
		return sb.ToString();
	}

	private static HashSet<TDef> CollectDefs<TDef>(List<OtherEffect>? effects) where TDef : Def
	{
		HashSet<TDef> set = new();
		if (effects != null)
		{
			for (int i = 0; i < effects.Count; i++)
			{
				if (effects[i].RefDef is TDef def)
				{
					set.Add(def);
				}
			}
		}
		return set;
	}

	private static HashSet<ChemicalDef> CollectVisibleFactorChemicals(Dictionary<OtherEffectKind, List<OtherEffect>> byKind)
	{
		HashSet<ChemicalDef> result = new();
		OtherEffectKind[] factorKinds =
		{
			OtherEffectKind.AddictionChanceFactor,
			OtherEffectKind.OverdoseChanceFactor,
			OtherEffectKind.ToleranceBuildupFactor
		};
		foreach (OtherEffectKind kind in factorKinds)
		{
			if (!byKind.TryGetValue(kind, out List<OtherEffect>? effects))
			{
				continue;
			}
			Dictionary<ChemicalDef, float> products = new();
			foreach (OtherEffect effect in effects)
			{
				if (effect.RefDef is not ChemicalDef chemical)
				{
					continue;
				}
				products.TryGetValue(chemical, out float product);
				products[chemical] = product * effect.Number;
			}
			foreach (KeyValuePair<ChemicalDef, float> pair in products)
			{
				if (!GeneEffectFormatting.IsOne(pair.Value))
				{
					result.Add(pair.Key);
				}
			}
		}
		return result;
	}

	private static void AddProductRow(List<OtherRow> rows, OtherEffectGroup group, OtherEffectKind kind, string label,
		IReadOnlyList<OtherEffect> effects)
	{
		float product = 1f;
		bool never = false;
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
		if (!never && GeneEffectFormatting.IsOne(product))
		{
			return;
		}
		float displayValue = never ? -1f : product;
		string valueText = OtherEffectRules.SpecialFactorValue(kind, displayValue);
		string tooltip = BuildMultiSourceTooltip(null, null, effects,
			effect => OtherEffectRules.SpecialFactorValue(kind, effect.Number));
		rows.Add(CreateOtherRow(group, kind, label, valueText,
			OtherEffectRules.SummaryDirection(kind, displayValue), tooltip));
	}

	private static void AddPainOffsetRow(List<OtherRow> rows, OtherEffectGroup group, IReadOnlyList<OtherEffect> effects)
	{
		float sum = 0f;
		for (int i = 0; i < effects.Count; i++)
		{
			sum += effects[i].Number;
		}
		if (GeneEffectFormatting.IsZero(sum))
		{
			return;
		}
		string valueText = OtherEffectRules.PainOffsetValue(sum);
		string tooltip = BuildMultiSourceTooltip(null, null, effects, effect => OtherEffectRules.PainOffsetValue(effect.Number));
		rows.Add(CreateOtherRow(group, OtherEffectKind.PainOffset, OtherEffectRules.KindLabel(OtherEffectKind.PainOffset),
			valueText, OtherEffectRules.SummaryDirection(OtherEffectKind.PainOffset, sum), tooltip));
	}

	private static void AddFlagRow(List<OtherRow> rows, OtherEffectGroup group, OtherEffectKind kind, string label,
		IReadOnlyList<OtherEffect> effects, string? explanation)
	{
		string tooltip = BuildMultiSourceTooltip(explanation, null, effects, _ => string.Empty);
		rows.Add(CreateOtherRow(group, kind, label, OtherEffectRules.FlagOn(), 0, tooltip));
	}

	private static void AddDefListRow(List<OtherRow> rows, OtherEffectGroup group, OtherEffectKind kind, string label,
		IReadOnlyList<OtherEffect> effects, int maxItems)
	{
		List<Def> defs = new();
		HashSet<Def> seen = new();
		for (int i = 0; i < effects.Count; i++)
		{
			Def? def = effects[i].RefDef;
			if (def != null && seen.Add(def))
			{
				defs.Add(def);
			}
		}
		if (defs.Count == 0)
		{
			return;
		}
		List<string> inline = new(defs.Count);
		List<string> full = new(defs.Count);
		for (int i = 0; i < defs.Count; i++)
		{
			inline.Add(PreviewDefLabel.Inline(defs[i]));
			full.Add(PreviewDefLabel.Full(defs[i]));
		}
		string valueText = OtherEffectRules.TruncateList(inline, maxItems);
		string fullLine = label + ": " + string.Join(", ", full);
		// 按来源基因拆开列出各自导致的条目。
		List<string> lines = new();
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			string refLabel = PreviewDefLabel.Full(effect.RefDef);
			if (!refLabel.NullOrEmpty())
			{
				lines.Add("  " + effect.Gene.LabelCap + OtherEffectRules.AgeGateSuffix(effect.Gene) + ": " + refLabel);
			}
		}
		StringBuilder sb = new();
		sb.Append(fullLine);
		sb.AppendLine().AppendLine();
		sb.Append("Asq_Summary_TooltipSources".Translate());
		for (int i = 0; i < lines.Count; i++)
		{
			sb.AppendLine().Append(lines[i]);
		}
		rows.Add(CreateOtherRow(group, kind, label, valueText, 0, sb.ToString()));
	}

	private static void AddNeedRow(List<OtherRow> rows, OtherEffectGroup group, OtherEffectKind kind, string label,
		IReadOnlyList<OtherEffect> effects, HashSet<NeedDef> conflicts)
	{
		List<NeedDef> defs = new();
		HashSet<NeedDef> seen = new();
		for (int i = 0; i < effects.Count; i++)
		{
			if (effects[i].RefDef is NeedDef def && seen.Add(def))
			{
				defs.Add(def);
			}
		}
		if (defs.Count == 0)
		{
			return;
		}
		List<string> inline = new(defs.Count);
		for (int i = 0; i < defs.Count; i++)
		{
			inline.Add(PreviewDefLabel.Inline(defs[i]));
		}
		string valueText = OtherEffectRules.TruncateList(inline, 3);
		List<string> conflictNames = new();
		for (int i = 0; i < defs.Count; i++)
		{
			if (conflicts.Contains(defs[i]))
			{
				conflictNames.Add(PreviewDefLabel.Inline(defs[i]));
			}
		}
		string conflictLine = conflictNames.Count > 0
			? "Asq_Summary_NeedsConflict".Translate(string.Join(", ", conflictNames))
			: string.Empty;
		StringBuilder sb = new();
		sb.Append(label).Append(": ").Append(string.Join(", ", defs.ConvertAll(d => PreviewDefLabel.Full(d))));
		if (!conflictLine.NullOrEmpty())
		{
			sb.AppendLine().Append(conflictLine);
		}
		sb.AppendLine().AppendLine();
		sb.Append("Asq_Summary_TooltipSources".Translate());
		Dictionary<GeneDef, List<string>> byGene = new();
		List<GeneDef> geneOrder = new();
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			if (effect.RefDef == null)
			{
				continue;
			}
			if (!byGene.TryGetValue(effect.Gene, out List<string>? names))
			{
				names = new List<string>();
				byGene[effect.Gene] = names;
				geneOrder.Add(effect.Gene);
			}
			names.Add(PreviewDefLabel.Inline(effect.RefDef));
		}
		for (int i = 0; i < geneOrder.Count; i++)
		{
			GeneDef gene = geneOrder[i];
			sb.AppendLine().Append("  ").Append(gene.LabelCap).Append(OtherEffectRules.AgeGateSuffix(gene))
				.Append(": ").Append(string.Join(", ", byGene[gene]));
		}
		rows.Add(CreateOtherRow(group, kind, label, valueText, 0, sb.ToString()));
	}

	private static void AddDisabledWorkTagsRow(List<OtherRow> rows, OtherEffectGroup group,
		IReadOnlyList<OtherEffect> effects, bool acquisitionContext)
	{
		WorkTags combined = WorkTags.None;
		for (int i = 0; i < effects.Count; i++)
		{
			combined |= effects[i].WorkTags;
		}
		if (combined == WorkTags.None)
		{
			return;
		}
		string label = OtherEffectRules.ShortKindLabel(OtherEffectKind.DisabledWorkTags);
		string valueText = OtherEffectRules.FormatWorkTagsInline(combined);
		StringBuilder sb = new();
		if (acquisitionContext && OtherEffectRules.HasViolent(combined))
		{
			sb.Append("Asq_Summary_ViolentSideEffect".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor));
			sb.AppendLine().AppendLine();
		}
		sb.Append(label).Append(": ").Append(OtherEffectRules.FormatWorkTagsInline(combined, 99));
		sb.AppendLine().AppendLine().Append("Asq_Summary_TooltipSources".Translate());
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			List<string> names = OtherEffectRules.WorkTagNames(effect.WorkTags);
			string text = names.Count > 0 ? string.Join(", ", names) : OtherEffectRules.WorkTagFallbackLabel(effect.WorkTags);
			sb.AppendLine().Append("  ").Append(effect.Gene.LabelCap).Append(OtherEffectRules.AgeGateSuffix(effect.Gene))
				.Append(": ").Append(text);
		}
		rows.Add(CreateOtherRow(group, OtherEffectKind.DisabledWorkTags, label, valueText, 0, sb.ToString()));
	}

	private static void AddChemicalFactorRows(List<OtherRow> rows, OtherEffectGroup group, OtherEffectKind kind,
		IReadOnlyList<OtherEffect> effects)
	{
		Dictionary<ChemicalDef, List<OtherEffect>> byChemical = new();
		List<ChemicalDef> chemicals = new();
		for (int i = 0; i < effects.Count; i++)
		{
			if (effects[i].RefDef is not ChemicalDef chemical)
			{
				continue;
			}
			if (!byChemical.TryGetValue(chemical, out List<OtherEffect>? list))
			{
				list = new List<OtherEffect>();
				byChemical[chemical] = list;
				chemicals.Add(chemical);
			}
			list.Add(effects[i]);
		}
		chemicals.Sort((a, b) => string.Compare(a?.LabelCap, b?.LabelCap, StringComparison.OrdinalIgnoreCase));
		foreach (ChemicalDef chemical in chemicals)
		{
			List<OtherEffect> sources = byChemical[chemical];
			float product = 1f;
			for (int i = 0; i < sources.Count; i++)
			{
				product *= sources[i].Number;
			}
			if (GeneEffectFormatting.IsOne(product))
			{
				// 净乘积回到 1：不生成系数行，由纯化学依赖行兜底。
				continue;
			}
			string label = OtherEffectRules.ChemicalFactorLabel(kind, chemical);
			string valueText = OtherEffectRules.SpecialFactorValue(kind, product);
			string tooltip = BuildMultiSourceTooltip(null, null, sources,
				effect => OtherEffectRules.SpecialFactorValue(kind, effect.Number));
			rows.Add(CreateOtherRow(group, kind, label, valueText,
				OtherEffectRules.SummaryDirection(kind, product), tooltip, refDef: chemical));
		}
	}

	private static void AddPureChemicalRows(List<OtherRow> rows, OtherEffectGroup group,
		IReadOnlyList<OtherEffect> effects, HashSet<ChemicalDef> visibleFactorChemicals)
	{
		HashSet<(GeneDef, ChemicalDef)> seen = new();
		foreach (OtherEffect effect in SortedEffects(effects, sortByDef: true))
		{
			if (effect.RefDef is not ChemicalDef chemical || visibleFactorChemicals.Contains(chemical))
			{
				continue;
			}
			if (!seen.Add((effect.Gene, chemical)))
			{
				continue;
			}
			string label = OtherEffectRules.KindLabel(OtherEffectKind.Chemical) + " · " + effect.Gene.LabelCap;
			string valueText = PreviewDefLabel.Inline(chemical);
			rows.Add(CreateOtherRow(group, OtherEffectKind.Chemical, label, valueText, 0,
				BuildSingleSourceTooltip(effect.Gene, valueText, label), refDef: chemical));
		}
	}

	private static void AddResourceLossRows(List<OtherRow> rows, OtherEffectGroup group,
		IReadOnlyList<OtherEffect> effects, IReadOnlyCollection<GeneDef> presentGenes)
	{
		// 按 resourceLabel 合并求和，来源基因放 tooltip。
		Dictionary<string, float> sums = new();
		List<string> order = new();
		for (int i = 0; i < effects.Count; i++)
		{
			string resource = effects[i].Text ?? string.Empty;
			if (!sums.ContainsKey(resource))
			{
				order.Add(resource);
				sums[resource] = 0f;
			}
			sums[resource] += effects[i].Number;
		}
		order.Sort((x, y) => string.Compare(x, y, StringComparison.OrdinalIgnoreCase));
		List<string> inlineParts = new();
		int totalLoss = 0;
		for (int i = 0; i < order.Count; i++)
		{
			string resource = order[i];
			int loss = -Mathf.RoundToInt(sums[resource] * 100f);
			if (loss == 0)
			{
				continue;
			}
			totalLoss += loss;
			inlineParts.Add("Asq_Summary_ResourceLossShort".Translate(resource, loss.ToStringWithSign()));
		}
		if (inlineParts.Count == 0)
		{
			return;
		}
		string valueText = OtherEffectRules.TruncateList(inlineParts, 3);
		StringBuilder sb = new();
		for (int i = 0; i < effects.Count; i++)
		{
			OtherEffect effect = effects[i];
			int loss = -Mathf.RoundToInt(effect.Number * 100f);
			string resource = effect.Text ?? string.Empty;
			string line = "  " + effect.Gene.LabelCap + OtherEffectRules.AgeGateSuffix(effect.Gene) + ": "
				+ "Asq_Summary_ResourceLossShort".Translate(resource, loss.ToStringWithSign());
			if (OtherEffectRules.IsPrerequisiteMissing(effect.Gene, presentGenes))
			{
				line += " · " + OtherEffectRules.PrerequisiteResourceWarning(effect.Gene);
			}
			sb.AppendLine().Append(line);
		}
		StringBuilder tip = new();
		tip.Append("Asq_Summary_TooltipSources".Translate()).Append(sb);
		int direction = totalLoss > 0 ? -1 : (totalLoss < 0 ? 1 : 0);
		rows.Add(CreateOtherRow(group, OtherEffectKind.ResourceLossPerDay,
			OtherEffectRules.KindLabel(OtherEffectKind.ResourceLossPerDay), valueText, direction, tip.ToString()));
	}

	private static void AddAgeCurveRows(List<OtherRow> rows, OtherEffectGroup group, IReadOnlyList<OtherEffect> effects)
	{
		foreach (OtherEffect effect in SortedEffects(effects, sortByDef: false))
		{
			List<CurvePoint>? points = effect.CurvePoints;
			if (points == null || points.Count == 0)
			{
				continue;
			}
			StringBuilder ageExplanation = new();
			ageExplanation.Append("AgeFactors".Translate()).Append(":");
			for (int p = 0; p < points.Count; p++)
			{
				CurvePoint point = points[p];
				ageExplanation.AppendLine().Append("  - ").Append("PeriodYears".Translate(point.x))
					.Append(": x").Append(point.y.ToStringPercent());
			}
			string explanation = ageExplanation.ToString();
			for (int p = 0; p < points.Count; p++)
			{
				CurvePoint point = points[p];
				string period = "PeriodYears".Translate(point.x);
				string label = OtherEffectRules.KindLabel(OtherEffectKind.BiologicalAgeCurve)
					+ " · " + effect.Gene.LabelCap + " · " + period;
				string value = "x" + point.y.ToStringPercent();
				rows.Add(CreateOtherRow(group, OtherEffectKind.BiologicalAgeCurve, label, value, 0,
					BuildSingleSourceTooltip(effect.Gene, value, null), extraTooltip: explanation));
			}
		}
	}

	private static OtherRow CreateOtherRow(OtherEffectGroup group, OtherEffectKind kind, string label, string valueText,
		int direction, string? tooltip, string? text = null, Def? refDef = null, Color? color = null,
		bool truncateValue = false, string? extraTooltip = null)
	{
		string? finalTooltip = tooltip;
		if (!extraTooltip.NullOrEmpty())
		{
			finalTooltip = extraTooltip + "\n\n" + tooltip;
		}
		return new OtherRow(group, kind, label, valueText, direction, finalTooltip, text, refDef, color, truncateValue);
	}

	// ------------------------------------------------------------ 情绪 / 想法（F-04）

	private static List<ThoughtRow> BuildThoughts(GeneEffectProfile? profile)
	{
		List<ThoughtRow> rows = new();
		if (profile == null || profile.Thoughts.Count == 0)
		{
			return rows;
		}
		for (int i = 0; i < profile.Thoughts.Count; i++)
		{
			ThoughtEffect effect = profile.Thoughts[i];
			if (effect?.Thought == null)
			{
				continue;
			}
			rows.Add(BuildThoughtRow(effect));
		}
		return rows;
	}

	private static ThoughtRow BuildThoughtRow(ThoughtEffect effect)
	{
		string baseLabel = GeneEffectFormatting.ThoughtLabel(effect);
		string label = effect.Kind == ThoughtEffectKind.Nullified
			? "Asq_Summary_Thought_NullifiedLabel".Translate(baseLabel)
			: baseLabel;
		string moodText = GeneEffectFormatting.FormatMoodEffect(effect.MoodEffect);
		GeneDef[] sources = new GeneDef[effect.SourceGenes.Count];
		for (int i = 0; i < effect.SourceGenes.Count; i++)
		{
			sources[i] = effect.SourceGenes[i];
		}
		return new ThoughtRow(effect.Thought, effect.Stage, effect.MoodEffect, effect.Kind, baseLabel, label, moodText,
			sources, effect.AlsoGrantedBy.ToArray());
	}

	/// <summary>同字体（Small）下的文本尺寸缓存（胶囊流按高度换行时需要 y）。</summary>
	private readonly Dictionary<string, Vector2> textSizeCache = new();

	/// <summary>取文案在 Small 字体下的尺寸（命中缓存则不重复 CalcSize）。</summary>
	public Vector2 GetTextSize(string text)
	{
		string key = text ?? string.Empty;
		if (!textSizeCache.TryGetValue(key, out Vector2 size))
		{
			GameFont oldFont = Text.Font;
			Text.Font = GameFont.Small;
			size = Text.CalcSize(key);
			Text.Font = oldFont;
			textSizeCache[key] = size;
		}
		return size;
	}

	/// <summary>基因迷你瓦片悬停提示：名称 + 简短描述 + 附加说明（已本地化）。用于非基因瓦片行。</summary>
	internal static string BuildGeneTooltip(GeneDef gene, string? suffix = null)
	{
		StringBuilder sb = new();
		sb.Append(gene.LabelCap).Append(OtherEffectRules.AgeGateSuffix(gene));
		if (!gene.description.NullOrEmpty())
		{
			sb.AppendLine();
			sb.Append(gene.description);
		}
		if (!suffix.NullOrEmpty())
		{
			sb.AppendLine();
			sb.AppendLine();
			sb.Append(suffix);
		}
		return sb.ToString();
	}

	/// <summary>
	/// 汇总基因瓦片统一基础文本：与对比模式一致的原版基因提示（Colored LabelCap + DescriptionFull + 代谢/复杂度），
	/// 再追加汇总来源与状态（生效 / 被抑制及抑制者 / 随机组候选与计入项 / 重复等）。
	/// 生效、被抑制、随机组、重复四类瓦片全部调用本方法生成提示。
	/// </summary>
	internal static string BuildSummaryGeneTileTooltip(GeneDef gene, GeneOrigin origin, string? status)
	{
		StringBuilder sb = new();
		sb.Append(gene.LabelCap.Colorize(ColoredText.TipSectionTitleColor));
		sb.Append("\n\n").Append(gene.DescriptionFull);
		sb.Append("\n\n").Append(OriginLabel(origin).Colorize(ColoredText.SubtleGrayColor));
		sb.Append("\n").Append("Asq_Preview_GeneMetabolic".Translate(gene.biostatMet.ToStringWithSign()));
		sb.Append("\n").Append("Asq_Preview_GeneComplexity".Translate(gene.biostatCpx));
		if (!status.NullOrEmpty())
		{
			sb.Append("\n\n").Append(status);
		}
		return sb.ToString();
	}

	private static string SignedInt(int value)
	{
		return (value >= 0 ? "+" : string.Empty) + value.ToString();
	}

	// ------------------------------------------------------------ 基因组信息

	private static string OriginLabel(GeneOrigin origin)
	{
		return origin == GeneOrigin.Endogene
			? "Asq_SummaryUI_OriginEndogene".Translate()
			: "Asq_SummaryUI_OriginXenogene".Translate();
	}

	/// <summary>
	/// 展示行：按原版顺序排列；被覆盖或不生效的基因仍保留在同一流中（界面用暗化表示）。
	/// 已存在的 Pawn 基因与 ITab_Genes 一致：不去重，按实例逐条展示（含重复异种基因、系谱与异种同基因），
	/// 随机结果直接读取实例当前状态；将要加入的基因集才按最终 GeneSet 去重并标注随机冲突。
	/// </summary>
	private static List<SummaryGeneRow> BuildGeneRows(IReadOnlyList<GeneSourceEntry> filtered,
		GeneSetResolution? resolution, bool usesExistingState, IReadOnlyCollection<GeneDef> presentGenes)
	{
		List<SummaryGeneRow> rows = new();
		if (resolution == null)
		{
			return rows;
		}
		if (usesExistingState)
		{
			for (int i = 0; i < filtered.Count; i++)
			{
				GeneSourceEntry entry = filtered[i];
				GeneDef? def = entry.Gene;
				Gene? gene = entry.Instance;
				if (def == null || gene == null)
				{
					continue;
				}
				// BS-02：覆盖者为 BS DummyGene 占位时按“前置 / 条件未满足”处理，不作为真实基因覆盖。
				bool bsConditionNotMet = BsCompat.IsBsDummyOverride(gene);
				bool overridden = gene.overriddenByGene != null && !bsConditionNotMet;
				bool inactiveOnly = !overridden && !PreviewGeneRules.IsActive(gene, gene.pawn);
				bool suppressed = overridden || inactiveOnly;
				GeneDef? overrider = overridden ? gene.overriddenByGene!.def : null;
				string status;
				if (suppressed)
				{
					string reason = overrider != null
						? "Asq_Summary_SuppressedBy".Translate(overrider.LabelCap)
						: bsConditionNotMet ? "Asq_Summary_BsConditionNotMet".Translate() : InactiveStatusReason(gene, def);
					status = "Asq_Summary_StatusSuppressed".Translate() + "\n" + reason;
				}
				else
				{
					status = "Asq_Summary_StatusEffective".Translate();
				}
				bool missingPrerequisite = OtherEffectRules.IsPrerequisiteMissing(def, presentGenes);
				if (missingPrerequisite)
				{
					status += "\n" + OtherEffectRules.PrerequisiteMissingText(def);
				}
				rows.Add(new SummaryGeneRow(def, entry.Origin, suppressed, overrider, inactiveOnly,
					randomConflict: false, existing: true, status: status, missingPrerequisite: missingPrerequisite));
			}
			TagSourceOrder(rows);
			rows.Sort(CompareExistingRows);
			return rows;
		}
		Dictionary<GeneDef, SuppressedGene> suppressedByGene = new();
		for (int i = 0; i < resolution.SuppressedGenes.Count; i++)
		{
			SuppressedGene suppressed = resolution.SuppressedGenes[i];
			if (suppressed.Gene != null && !suppressedByGene.ContainsKey(suppressed.Gene))
			{
				suppressedByGene[suppressed.Gene] = suppressed;
			}
		}
		Dictionary<GeneDef, string> randomStatus = BuildRandomGeneStatuses(resolution);
		HashSet<GeneDef> unique = new();
		for (int i = 0; i < filtered.Count; i++)
		{
			GeneSourceEntry entry = filtered[i];
			GeneDef? def = entry.Gene;
			if (def == null || !unique.Add(def))
			{
				continue;
			}
			bool suppressed = suppressedByGene.TryGetValue(def, out SuppressedGene? state);
			bool rejected = resolution.RejectedSet.Contains(def);
			string status;
			if (rejected)
			{
				status = "Asq_Summary_StatusRejected".Translate() + "\n" + "Asq_Summary_RejectedByRace".Translate();
			}
			else if (suppressed)
			{
				string reason = state!.Overrider != null
					? "Asq_Summary_SuppressedBy".Translate(state.Overrider.LabelCap)
					: state.BsConditionNotMet ? "Asq_Summary_BsConditionNotMet".Translate()
					: state.AgSelfReplacing ? "Asq_Summary_AgSelfReplacing".Translate()
					: state.AgConditionUnconfirmed ? "Asq_Summary_AgConditionUnconfirmed".Translate()
					: "Asq_Summary_SuppressedInactive".Translate();
				status = "Asq_Summary_StatusSuppressed".Translate() + "\n" + reason;
			}
			else
			{
				status = "Asq_Summary_StatusEffective".Translate();
			}
			bool missingPrerequisite = OtherEffectRules.IsPrerequisiteMissing(def, presentGenes);
			if (missingPrerequisite)
			{
				status += "\n" + OtherEffectRules.PrerequisiteMissingText(def);
			}
			if (OtherEffectRules.HasViolent(def.disabledWorkTags))
			{
				status += "\n" + "Asq_Summary_ViolentSideEffect".Translate().Colorize(GeneAssemblerDrawUtil.WarnColor);
			}
			string? randomLine = null;
			bool randomConflict = !rejected && !usesExistingState && randomStatus.TryGetValue(def, out randomLine);
			if (randomConflict)
			{
				status += "\n\n" + randomLine!;
			}
			rows.Add(new SummaryGeneRow(def, entry.Origin, suppressed, state?.Overrider,
				state?.InactiveOnly ?? false, randomConflict, usesExistingState,
				status: status, rejected: rejected, missingPrerequisite: missingPrerequisite));
		}
		TagSourceOrder(rows);
		if (usesExistingState)
		{
			rows.Sort(CompareExistingRows);
		}
		else
		{
			rows.Sort(CompareGeneSetRows);
		}
		return rows;
	}

	private static string InactiveStatusReason(Gene gene, GeneDef def)
	{
		Pawn? pawn = gene.pawn;
		if (pawn?.ageTracker != null)
		{
			string? ageReason = OtherEffectRules.AgeInactiveReason(def, pawn.ageTracker.AgeBiologicalYears);
			if (!ageReason.NullOrEmpty())
			{
				return ageReason!;
			}
		}
		return "Asq_Summary_SuppressedInactive".Translate();
	}

	/// <summary>记录每行在源列表中的原始下标，供稳定排序的最终 tiebreak 使用。</summary>
	private static void TagSourceOrder(List<SummaryGeneRow> rows)
	{
		for (int i = 0; i < rows.Count; i++)
		{
			rows[i].SourceOrder = i;
		}
	}

	/// <summary>按原版 GeneSet 展示顺序（GeneUtility.SortGeneDefs）比较。</summary>
	private static int CompareGeneSetRows(SummaryGeneRow a, SummaryGeneRow b)
	{
		int compare = PreviewGeneRules.CompareGeneDefs(a.Gene, b.Gene);
		return compare != 0 ? compare : a.SourceOrder.CompareTo(b.SourceOrder);
	}

	/// <summary>按原版 Pawn 基因列表顺序（GeneUtility.SortGenes）比较：生效在前，再按分类优先级与分类内顺序。</summary>
	private static int CompareExistingRows(SummaryGeneRow a, SummaryGeneRow b)
	{
		int compare = PreviewGeneRules.CompareGeneDisplayOrder(!a.Suppressed, a.Gene, !b.Suppressed, b.Gene);
		if (compare != 0)
		{
			return compare;
		}
		compare = string.Compare(a.Gene?.label, b.Gene?.label, StringComparison.Ordinal);
		if (compare != 0)
		{
			return compare;
		}
		compare = string.Compare(a.Gene?.defName, b.Gene?.defName, StringComparison.Ordinal);
		return compare != 0 ? compare : a.SourceOrder.CompareTo(b.SourceOrder);
	}

	/// <summary>每个随机冲突候选基因对应的 tooltip 说明行（代表 / 候选 + 同组清单）。</summary>
	private static Dictionary<GeneDef, string> BuildRandomGeneStatuses(GeneSetResolution resolution)
	{
		Dictionary<GeneDef, string> result = new();
		for (int g = 0; g < resolution.RandomGroups.Count; g++)
		{
			RandomResolutionGroup group = resolution.RandomGroups[g];
			StringBuilder groupSb = new();
			for (int i = 0; i < group.Candidates.Count; i++)
			{
				GeneDef? member = group.Candidates[i];
				if (member == null)
				{
					continue;
				}
				if (groupSb.Length > 0)
				{
					groupSb.Append(", ");
				}
				groupSb.Append(member == group.Representative
					? "Asq_Summary_RandomMemberIncluded".Translate(member.LabelCap)
					: member.LabelCap.ToString());
			}
			string groupLine = "Asq_Summary_RandomGroupList".Translate(groupSb.ToString());
			for (int i = 0; i < group.Candidates.Count; i++)
			{
				GeneDef? candidate = group.Candidates[i];
				if (candidate == null || result.ContainsKey(candidate))
				{
					continue;
				}
				string tag = candidate == group.Representative
					? "Asq_Summary_RandomRepresentative".Translate()
					: "Asq_Summary_RandomCandidate".Translate();
				result[candidate] = tag + "\n" + groupLine;
			}
		}
		return result;
	}
}

// ------------------------------------------------------------ 分区行类型

/// <summary>汇总行 tooltip 提供者：首次悬停时按需构造并缓存，避免快照构建期一次性生成所有行的提示。</summary>
internal interface ISummaryTooltipProvider
{
	string? Tooltip { get; }
}

/// <summary>属性净修正行。</summary>
internal sealed class StatRow : ISummaryTooltipProvider
{
	public readonly StatDef Stat;
	public readonly string Label;
	public readonly string ValueText;
	public readonly int Direction;
	public readonly IReadOnlyList<GeneDef> Sources;
	private readonly StatNetEffect net;
	private string? tooltip;

	public StatRow(StatDef stat, string label, string valueText, int direction, StatNetEffect net, IReadOnlyList<GeneDef> sources)
	{
		Stat = stat;
		Label = label;
		ValueText = valueText;
		Direction = direction;
		this.net = net;
		Sources = sources;
	}

	public string? Tooltip => tooltip ??= GeneSummarySnapshot.BuildStatTooltip(Stat, net);
}

/// <summary>能力修正行。</summary>
internal sealed class CapacityRow : ISummaryTooltipProvider
{
	public readonly PawnCapacityDef Capacity;
	public readonly string Label;
	public readonly string OffsetText;
	public readonly string FactorText;
	public readonly string SetMaxText;
	public readonly bool SetMaxDynamic;
	public readonly int Direction;
	public readonly IReadOnlyList<GeneDef> Sources;
	private readonly CapacityNetEffect net;
	private string? tooltip;

	/// <summary>偏移量分量是否非零（用于按对比模式的能力多行布局逐行绘制）。</summary>
	public bool OffsetChanged { get; init; }

	/// <summary>系数分量是否非 1。</summary>
	public bool FactorChanged { get; init; }

	/// <summary>上限分量是否生效（动态上限或 SetMax != 999）。</summary>
	public bool SetMaxChanged { get; init; }

	/// <summary>偏移量现值方向（正/负/持平）。</summary>
	public int OffsetDirection { get; init; }

	/// <summary>系数现值方向（>1 为正、<1 为负）。</summary>
	public int FactorDirection { get; init; }

	/// <summary>上限现值方向（低于默认 999 上限视为负向）。</summary>
	public int SetMaxDirection { get; init; }

	public CapacityRow(PawnCapacityDef capacity, string label, string offsetText, string factorText,
		string setMaxText, bool setMaxDynamic, int direction, CapacityNetEffect net, IReadOnlyList<GeneDef> sources)
	{
		Capacity = capacity;
		Label = label;
		OffsetText = offsetText;
		FactorText = factorText;
		SetMaxText = setMaxText;
		SetMaxDynamic = setMaxDynamic;
		Direction = direction;
		this.net = net;
		Sources = sources;
	}

	public string? Tooltip => tooltip ??= GeneSummarySnapshot.BuildCapacityTooltip(Capacity, net);
}

/// <summary>条件属性修正行：不评估条件、不计入净合计。</summary>
internal sealed class ConditionalRow : ISummaryTooltipProvider
{
	public readonly GeneDef Gene;
	public readonly string? ConditionLabel;
	public readonly StatDef Stat;
	public readonly string Label;
	public readonly string ValueText;
	public readonly bool Evaluated;
	public readonly bool Applies;
	public readonly int Direction;
	private string? tooltip;

	public ConditionalRow(GeneDef gene, string? conditionLabel, StatDef stat, string label,
		string valueText, bool evaluated, bool applies, int direction = 0)
	{
		Gene = gene;
		ConditionLabel = conditionLabel;
		Stat = stat;
		Label = label;
		ValueText = valueText;
		Evaluated = evaluated;
		Applies = applies;
		Direction = direction;
	}

	public string? Tooltip
	{
		get
		{
			if (tooltip != null)
			{
				return tooltip;
			}
			StringBuilder sb = new();
			sb.Append(Gene.LabelCap).Append(OtherEffectRules.AgeGateSuffix(Gene));
			sb.Append(" · ");
			sb.Append(ConditionLabel);
			sb.AppendLine().AppendLine();
			string stateKey = !Evaluated
				? "Asq_Summary_ConditionalTooltip_NotEvaluated"
				: (Applies ? "Asq_Summary_ConditionalTooltip_Applies" : "Asq_Summary_ConditionalTooltip_NotApplies");
			sb.Append(stateKey.Translate());
			return tooltip = sb.ToString();
		}
	}
}

/// <summary>技能适性行。</summary>
internal sealed class AptitudeRow : ISummaryTooltipProvider
{
	public readonly SkillDef? Skill;
	public readonly string Label;
	public readonly string ValueText;
	public readonly int Direction;
	public readonly IReadOnlyList<GeneDef> Sources;
	private string? tooltip;

	public AptitudeRow(SkillDef? skill, string label, string valueText, int direction, IReadOnlyList<GeneDef> sources)
	{
		Skill = skill;
		Label = label;
		ValueText = valueText;
		Direction = direction;
		Sources = sources;
	}

	public string? Tooltip
	{
		get
		{
			if (tooltip != null)
			{
				return tooltip;
			}
			StringBuilder sb = new();
			sb.Append("Asq_Summary_TooltipSources".Translate());
			for (int i = 0; i < Sources.Count; i++)
			{
				GeneDef source = Sources[i];
				sb.AppendLine();
				sb.Append("  ");
				sb.Append(source.LabelCap);
				sb.Append(OtherEffectRules.AgeGateSuffix(source));
			}
			return tooltip = sb.ToString();
		}
	}
}

/// <summary>兴趣声明行。</summary>
internal sealed class PassionRow : ISummaryTooltipProvider
{
	public readonly GeneDef Gene;
	public readonly SkillDef? Skill;
	public readonly string Label;
	public readonly string StatementText;
	public readonly PassionMod.PassionModType ModType;
	public readonly PassionMod? Mod;
	private string? tooltip;

	public PassionRow(GeneDef gene, SkillDef? skill, string label, string statementText,
		PassionMod.PassionModType modType, PassionMod? mod)
	{
		Gene = gene;
		Skill = skill;
		Label = label;
		StatementText = statementText;
		ModType = modType;
		Mod = mod;
	}

	public string? Tooltip => tooltip ??= GeneSummarySnapshot.BuildGeneTooltip(Gene, StatementText);
}

/// <summary>特性赋予 / 抑制行。</summary>
internal sealed class TraitRow : ISummaryTooltipProvider
{
	public readonly TraitDef Trait;
	public readonly GeneDef Gene;
	public readonly string Label;
	public readonly bool Forced;
	public readonly bool Suppressed;
	public readonly string StatementText;
	public readonly int Degree;
	private string? tooltip;

	public TraitRow(TraitDef trait, GeneDef gene, string label, bool forced, bool suppressed, string statementText, int degree)
	{
		Trait = trait;
		Gene = gene;
		Label = label;
		Forced = forced;
		Suppressed = suppressed;
		StatementText = statementText;
		Degree = degree;
	}

	public string? Tooltip => tooltip ??= GeneSummarySnapshot.BuildGeneTooltip(Gene,
		StatementText + DegreeDescriptionSuffix());

	private string DegreeDescriptionSuffix()
	{
		string description = GeneSummarySnapshot.DegreeTraitDescription(Trait, Degree);
		return !description.NullOrEmpty() ? "\n\n" + description : string.Empty;
	}
}

/// <summary>能力赋予行。</summary>
internal sealed class AbilityRow : ISummaryTooltipProvider
{
	public readonly AbilityDef Ability;
	public readonly GeneDef Gene;
	public readonly string Label;
	private string? tooltip;

	public AbilityRow(AbilityDef ability, GeneDef gene, string label)
	{
		Ability = ability;
		Gene = gene;
		Label = label;
	}

	public string? Tooltip
	{
		get
		{
			if (tooltip != null)
			{
				return tooltip;
			}
			string text = Ability.LabelCap;
			if (!Ability.description.NullOrEmpty())
			{
				text += "\n" + Ability.description;
			}
			text += "\n\n" + "Asq_Summary_TooltipSources".Translate() + "\n  " + Gene.LabelCap + OtherEffectRules.AgeGateSuffix(Gene);
			return tooltip = text;
		}
	}
}

/// <summary>伤害系数行。</summary>
internal sealed class DamageRow : ISummaryTooltipProvider
{
	public readonly DamageDef Damage;
	public readonly string Label;
	public readonly string FactorText;
	public readonly IReadOnlyList<GeneDef> Sources;
	public readonly int Direction;
	private readonly DamageFactorNetEffect net;
	private string? tooltip;

	public DamageRow(DamageDef damage, string label, string factorText, DamageFactorNetEffect net, IReadOnlyList<GeneDef> sources,
		int direction = 0)
	{
		Damage = damage;
		Label = label;
		FactorText = factorText;
		this.net = net;
		Sources = sources;
		Direction = direction;
	}

	public string? Tooltip
	{
		get
		{
			if (tooltip != null)
			{
				return tooltip;
			}
			StringBuilder sb = new();
			sb.Append("Asq_Summary_TooltipSources".Translate());
			for (int i = 0; i < net.Sources.Count; i++)
			{
				DamageFactorSource source = net.Sources[i];
				sb.AppendLine();
				sb.Append("  ");
				sb.Append(source.Gene.LabelCap);
				sb.Append(OtherEffectRules.AgeGateSuffix(source.Gene));
				sb.Append(": ");
				sb.Append(GeneEffectFormatting.FormatCapacityFactor(source.Factor));
			}
			return tooltip = sb.ToString();
		}
	}
}

/// <summary>汇总“其他效果”行：按固定分组排列，数值已按原版口径合并为净值。</summary>
internal sealed class OtherRow : ISummaryTooltipProvider
{
	public readonly OtherEffectGroup Group;
	public readonly OtherEffectKind Kind;
	/// <summary>行内短标签（合并行可能带化学名 / 基因名）。</summary>
	public readonly string KindLabel;
	public readonly string ValueText;
	/// <summary>自定义效果全文（已 ResolveTags），完整内容放 tooltip。</summary>
	public readonly string? Text;
	public readonly Def? RefDef;
	public readonly Color? Color;
	public readonly int Direction;
	/// <summary>值过长时按可用宽度截断（自定义效果描述）。</summary>
	public readonly bool TruncateValue;
	private readonly string? tooltipText;

	public OtherRow(OtherEffectGroup group, OtherEffectKind kind, string kindLabel, string valueText, int direction,
		string? tooltip, string? text = null, Def? refDef = null, Color? color = null, bool truncateValue = false)
	{
		Group = group;
		Kind = kind;
		KindLabel = kindLabel;
		ValueText = valueText;
		Direction = direction;
		tooltipText = tooltip;
		Text = text;
		RefDef = refDef;
		Color = color;
		TruncateValue = truncateValue;
	}

	public string? Tooltip => tooltipText;
}

/// <summary>汇总情绪 / 想法行：一条 ThoughtDef 赋予或消除效果。</summary>
internal sealed class ThoughtRow : ISummaryTooltipProvider
{
	public readonly ThoughtDef Thought;
	public readonly ThoughtStage? Stage;
	public readonly float MoodEffect;
	public readonly ThoughtEffectKind Kind;
	public readonly string BaseLabel;
	public readonly string Label;
	public readonly string ValueText;
	public readonly IReadOnlyList<GeneDef> Sources;
	/// <summary>P3-12：同一想法同时被提供与消除时的提供方基因。</summary>
	public readonly IReadOnlyList<GeneDef> AlsoGrantedBy;
	private string? tooltip;

	public ThoughtRow(ThoughtDef thought, ThoughtStage? stage, float moodEffect, ThoughtEffectKind kind,
		string baseLabel, string label, string valueText, IReadOnlyList<GeneDef> sources,
		IReadOnlyList<GeneDef>? alsoGrantedBy = null)
	{
		Thought = thought;
		Stage = stage;
		MoodEffect = moodEffect;
		Kind = kind;
		BaseLabel = baseLabel;
		Label = label;
		ValueText = valueText;
		Sources = sources;
		AlsoGrantedBy = alsoGrantedBy ?? Array.Empty<GeneDef>();
	}

	public string? Tooltip
	{
		get
		{
			if (tooltip != null)
			{
				return tooltip;
			}
			StringBuilder sb = new();
			sb.Append(BaseLabel.Colorize(ColoredText.TipSectionTitleColor));
			if (Stage != null && !Stage.description.NullOrEmpty())
			{
				sb.Append("\n\n").Append(Stage.description);
			}
			string semantic = Kind == ThoughtEffectKind.Granted
				? "Asq_Summary_Thought_GrantedTooltip".Translate(ValueText)
				: MoodEffect < 0f
					? "Asq_Summary_Thought_NullifiedNegativeTooltip".Translate(ValueText)
					: "Asq_Summary_Thought_NullifiedTooltip".Translate(ValueText);
			sb.Append("\n\n").Append(semantic);
			if (Kind == ThoughtEffectKind.Nullified && AlsoGrantedBy.Count > 0)
			{
				sb.Append("\n").Append("Asq_Summary_Thought_AggregateNote".Translate(
					string.Join(", ", AlsoGrantedBy.Select(g => g.LabelCap.ToString())),
					string.Join(", ", Sources.Select(g => g.LabelCap.ToString()))));
			}
			sb.Append("\n").Append("Asq_Summary_TooltipSources".Translate());
			for (int i = 0; i < Sources.Count; i++)
			{
				sb.Append("\n  - ").Append(Sources[i].LabelCap).Append(OtherEffectRules.AgeGateSuffix(Sources[i]));
			}
			return tooltip = sb.ToString();
		}
	}
}

/// <summary>汇总基因分区展示行：全部基因平铺展示，被抑制时暗化。</summary>
internal sealed class SummaryGeneRow : ISummaryTooltipProvider
{
	public readonly GeneDef Gene;
	public readonly GeneOrigin Origin;
	public readonly bool Suppressed;
	public readonly GeneDef? Overrider;
	public readonly bool InactiveOnly;
	public readonly bool RandomConflict;
	public readonly bool Existing;

	/// <summary>true 表示被目标种族的基因限制（HAR CanHaveGene）拒绝，植入后不会生效且不计入效果画像。</summary>
	public readonly bool Rejected;

	/// <summary>P3-01 / P3-09：缺少 prerequisite，瓦片显示警告状态并在 tooltip 列出缺失前置。</summary>
	public readonly bool MissingPrerequisite;

	/// <summary>排序前在源列表中的原始下标；稳定排序的最终 tiebreak（List.Sort 本身不稳定）。</summary>
	internal int SourceOrder;

	/// <summary>可直接传给 DrawMiniGeneTile 的 tooltip 委托（每行只分配一次，悬停时才真正生成文案）。</summary>
	public readonly Func<string> TooltipProvider;

	private readonly string status;
	private string? tooltip;

	public SummaryGeneRow(GeneDef gene, GeneOrigin origin, bool suppressed, GeneDef? overrider, bool inactiveOnly,
		bool randomConflict, bool existing, string? status = null, bool rejected = false,
		bool missingPrerequisite = false)
	{
		Gene = gene;
		Origin = origin;
		Suppressed = suppressed;
		Overrider = overrider;
		InactiveOnly = inactiveOnly;
		RandomConflict = randomConflict;
		Existing = existing;
		this.status = status ?? string.Empty;
		Rejected = rejected;
		MissingPrerequisite = missingPrerequisite;
		TooltipProvider = GetTooltipText;
	}

	public string? Tooltip => tooltip ??= GeneSummarySnapshot.BuildSummaryGeneTileTooltip(Gene, Origin, status);

	private string GetTooltipText()
	{
		return Tooltip ?? string.Empty;
	}
}
