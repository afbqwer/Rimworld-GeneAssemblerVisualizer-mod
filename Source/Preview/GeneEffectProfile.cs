using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// L1 效果画像层：一组生效基因对角色各维度修正的纯数据快照。
/// 本层只记录数据，不生成本地化展示文案（由 L2 汇总快照负责），
/// 也不实例化 Pawn/Gene、不修改任何真实游戏状态。
/// </summary>
internal sealed class GeneEffectProfile
{
	/// <summary>各 StatDef 的净修正（直接修正 + 已评估生效的条件修正折入）。</summary>
	public readonly Dictionary<StatDef, StatNetEffect> Stats = new();

	/// <summary>条件属性修正：无论是否评估、是否生效都逐条保留，供界面标注条件未满足 / 依角色状态而定。</summary>
	public readonly List<ConditionalStatEffect> ConditionalStats = new();

	/// <summary>各 PawnCapacityDef 的净修正。</summary>
	public readonly Dictionary<PawnCapacityDef, CapacityNetEffect> Capacities = new();

	/// <summary>各 SkillDef 的技能适配等级合计与来源基因。</summary>
	public readonly Dictionary<SkillDef, AptitudeNetEffect> Aptitudes = new();

	/// <summary>兴趣修正声明（passionMod），按基因内出现顺序记录。</summary>
	public readonly List<PassionEffect> Passions = new();

	/// <summary>强制 / 抑制特性声明。</summary>
	public readonly List<TraitEffect> Traits = new();

	/// <summary>基因赋予的能力。</summary>
	public readonly List<AbilityEffect> Abilities = new();

	/// <summary>各 DamageDef 的伤害系数合计与来源基因。</summary>
	public readonly Dictionary<DamageDef, DamageFactorNetEffect> DamageFactors = new();

	/// <summary>复杂度 / 代谢 / 蛛丝（archites）累加。</summary>
	public BiostatTotals Biostats;

	/// <summary>其余数据化非数值 / 开关类效果，按出现顺序记录。</summary>
	public readonly List<OtherEffect> OtherEffects = new();

	/// <summary>F-04：由生效基因集合推导出的情绪 / 想法效果（ThoughtDef 赋予或消除的心情想法）。</summary>
	public readonly List<ThoughtEffect> Thoughts = new();
}

/// <summary>情绪 / 想法效果类别：基因使想法可获得（requiredGenes），或使想法被消除（nullifyingGenes）。</summary>
internal enum ThoughtEffectKind
{
	/// <summary>提供该想法（requiredGenes 全部生效）。</summary>
	Granted,

	/// <summary>消除该想法（任一 nullifyingGenes 命中，按生效基因口径）。</summary>
	Nullified
}

/// <summary>一条由基因集合产生的情绪 / 想法效果。</summary>
internal sealed class ThoughtEffect
{
	public ThoughtDef Thought = null!;

	/// <summary>第一个 baseMoodEffect 非零的阶段（与原版 GeneDef.GetDescriptionFull 取法一致）。</summary>
	public ThoughtStage Stage = null!;

	/// <summary><see cref="Stage"/> 的 baseMoodEffect。</summary>
	public float MoodEffect;

	public ThoughtEffectKind Kind;

	/// <summary>来源基因：Granted 为全部 requiredGenes；Nullified 为生效集合中命中的 nullifyingGenes。</summary>
	public readonly List<GeneDef> SourceGenes = new();

	/// <summary>
	/// P3-12：同一想法同时被 requiredGenes 提供、又被 nullifyingGenes 消除时，
	/// 记录提供方基因（当前仍按生效集合口径计为消除，仅用于 tooltip 说明）。
	/// </summary>
	public readonly List<GeneDef> AlsoGrantedBy = new();
}

/// <summary>单个 StatDef 上的净属性修正。</summary>
internal sealed class StatNetEffect
{
	/// <summary>偏移量求和。</summary>
	public float Offset;

	/// <summary>系数连乘。</summary>
	public float Factor = 1f;

	/// <summary>每条来源基因的单独修正（条件修正带条件标签）。</summary>
	public readonly List<GeneEffectSource> Sources = new();
}

/// <summary>属性修正的来源条目。</summary>
internal readonly struct GeneEffectSource
{
	public readonly GeneDef Gene;

	public readonly float Offset;

	public readonly float Factor;

	public readonly string? ConditionLabel;

	public GeneEffectSource(GeneDef gene, float offset, float factor, string? conditionLabel)
	{
		Gene = gene;
		Offset = offset;
		Factor = factor;
		ConditionLabel = conditionLabel;
	}
}

/// <summary>一条条件属性修正声明。</summary>
internal sealed class ConditionalStatEffect
{
	public GeneDef Gene = null!;

	/// <summary>条件展示标签（取自 ConditionalStatAffecter.Label，异常时为 null）。</summary>
	public string? ConditionLabel;

	public StatDef Stat = null!;

	public float Offset;

	public float Factor = 1f;

	/// <summary>本次收集是否结合 Pawn 评估过条件；pawn == null 时为 false。</summary>
	public bool Evaluated;

	/// <summary>条件是否满足；未评估时为 false。</summary>
	public bool Applies;
}

/// <summary>单个 PawnCapacityDef 上的净能力修正。</summary>
internal sealed class CapacityNetEffect
{
	public float Offset;

	public float Factor = 1f;

	/// <summary>上限取所有来源中的最小值；未定义上限时为 999。</summary>
	public float SetMax = 999f;

	/// <summary>setMax 依赖角色状态（曲线 / 属性求值）且未传入 Pawn 评估，界面需标注“依角色状态而定”。</summary>
	public bool SetMaxDynamic;

	public readonly List<CapacityEffectSource> Sources = new();
}

/// <summary>能力修正的来源条目。</summary>
internal readonly struct CapacityEffectSource
{
	public readonly GeneDef Gene;

	public readonly float Offset;

	public readonly float Factor;

	public readonly float SetMax;

	public readonly bool SetMaxDynamic;

	public CapacityEffectSource(GeneDef gene, float offset, float factor, float setMax, bool setMaxDynamic)
	{
		Gene = gene;
		Offset = offset;
		Factor = factor;
		SetMax = setMax;
		SetMaxDynamic = setMaxDynamic;
	}
}

/// <summary>单个 SkillDef 的技能适配合计。</summary>
internal sealed class AptitudeNetEffect
{
	/// <summary>等价 PreviewGeneRules.AptitudeFor 的累加结果。</summary>
	public int Level;

	public readonly List<GeneDef> Sources = new();
}

/// <summary>一条兴趣修正声明（对应 GeneDef.passionMod）。</summary>
internal sealed class PassionEffect
{
	public GeneDef Gene = null!;

	/// <summary>兴趣技能；原版 PassionMod.skill 允许为 null。</summary>
	public SkillDef? Skill;

	public PassionMod.PassionModType ModType;

	/// <summary>原始声明引用，供 L2 读取其余字段。</summary>
	public PassionMod? Mod;
}

/// <summary>一条特性声明（强制赋予或抑制）。</summary>
internal sealed class TraitEffect
{
	public TraitDef Trait = null!;

	public GeneDef Gene = null!;

	public int Degree;

	/// <summary>来自 forcedTraits。</summary>
	public bool Forced;

	/// <summary>来自 suppressedTraits。</summary>
	public bool Suppressed;
}

/// <summary>一条能力赋予声明。</summary>
internal sealed class AbilityEffect
{
	public AbilityDef Ability = null!;

	public GeneDef Gene = null!;
}

/// <summary>单个 DamageDef 的伤害系数合计。</summary>
internal sealed class DamageFactorNetEffect
{
	public float Factor = 1f;

	public readonly List<DamageFactorSource> Sources = new();
}

/// <summary>伤害系数来源条目。</summary>
internal readonly struct DamageFactorSource
{
	public readonly GeneDef Gene;

	public readonly float Factor;

	public DamageFactorSource(GeneDef gene, float factor)
	{
		Gene = gene;
		Factor = factor;
	}
}

/// <summary>三项生物统计累加值。</summary>
internal struct BiostatTotals
{
	public int Complexity;

	public int Metabolism;

	public int Archites;
}

/// <summary>其余数据化效果的类别；字段名以反编译 GeneDef 实际字段为准。</summary>
internal enum OtherEffectKind
{
	/// <summary>painOffset。</summary>
	PainOffset,

	/// <summary>painFactor。</summary>
	PainFactor,

	/// <summary>foodPoisoningChanceFactor。</summary>
	FoodPoisoningChanceFactor,

	/// <summary>lovinMTBFactor。</summary>
	LovinMTBFactor,

	/// <summary>socialFightChanceFactor。</summary>
	SocialFightChanceFactor,

	/// <summary>aggroMentalBreakSelectionChanceFactor。</summary>
	AggroMentalBreakSelectionChanceFactor,

	/// <summary>mentalBreakMtbDays。</summary>
	MentalBreakMtbDays,

	/// <summary>mentalBreakDef。</summary>
	MentalBreakDef,

	/// <summary>prisonBreakMTBFactor。</summary>
	PrisonBreakMTBFactor,

	/// <summary>missingGeneRomanceChanceFactor。</summary>
	MissingGeneRomanceChanceFactor,

	/// <summary>ignoreDarkness。</summary>
	IgnoreDarkness,

	/// <summary>dislikesSunlight。</summary>
	DislikesSunlight,

	/// <summary>immuneToToxGasExposure。</summary>
	ImmuneToToxGasExposure,

	/// <summary>immuneToVacuumBurns。</summary>
	ImmuneToVacuumBurns,

	/// <summary>preventPermanentWounds。</summary>
	PreventPermanentWounds,

	/// <summary>dontMindRawFood。</summary>
	DontMindRawFood,

	/// <summary>sterilize。</summary>
	Sterilize,

	/// <summary>enablesNeeds（每条 NeedDef 一条）。</summary>
	EnablesNeed,

	/// <summary>disablesNeeds（每条 NeedDef 一条）。</summary>
	DisablesNeed,

	/// <summary>disabledWorkTags。</summary>
	DisabledWorkTags,

	/// <summary>resourceLossPerDay / resourceLabel。</summary>
	ResourceLossPerDay,

	/// <summary>chemical。</summary>
	Chemical,

	/// <summary>addictionChanceFactor（仅 chemical 非空时记录）。</summary>
	AddictionChanceFactor,

	/// <summary>overdoseChanceFactor（仅 chemical 非空时记录）。</summary>
	OverdoseChanceFactor,

	/// <summary>toleranceBuildupFactor（仅 chemical 非空时记录）。</summary>
	ToleranceBuildupFactor,

	/// <summary>customEffectDescriptions 中的自定义描述文本。</summary>
	CustomEffectDescription,

	/// <summary>BS-04：我方未建模的第三方扩展（PawnExtension / GenePrerequisites / ProductionGeneSettings）兜底提示行。</summary>
	UnsupportedExtension,

	/// <summary>hairColorOverride。</summary>
	HairColorOverride,

	/// <summary>skinColorBase。</summary>
	SkinColorBase,

	/// <summary>skinColorOverride。</summary>
	SkinColorOverride,

	/// <summary>bodyType。</summary>
	BodyType,

	/// <summary>forcedHeadTypes（每条 HeadTypeDef 一条）。</summary>
	ForcedHeadTypes,

	/// <summary>fur。</summary>
	Fur,

	/// <summary>skinIsHairColor。</summary>
	SkinIsHairColor,

	/// <summary>renderNodeProperties。</summary>
	RenderNodeProperties,

	/// <summary>hairTagFilter。</summary>
	HairTagFilter,

	/// <summary>beardTagFilter。</summary>
	BeardTagFilter,

	/// <summary>forcedHair。</summary>
	ForcedHair,

	/// <summary>womenCanHaveBeards。</summary>
	WomenCanHaveBeards,

	/// <summary>makeImmuneTo（每条 HediffDef 一条）。</summary>
	MakeImmuneTo,

	/// <summary>hediffGiversCannotGive（每条 HediffDef 一条）。</summary>
	HediffGiversCannotGive,

	/// <summary>AG-03：VEF 扩展挂载的附带 Hediff（每条 HediffDef 一条）；仅作文字提示，不计入任何统计。</summary>
	AttachedHediff,

	/// <summary>biologicalAgeTickFactorFromAgeCurve。</summary>
	BiologicalAgeCurve,

	/// <summary>neverGrayHair。</summary>
	NeverGrayHair,

	/// <summary>tattoosVisible（默认 true，仅显式为 false 时记录）。</summary>
	TattoosHidden
}

/// <summary>
/// 其余数据化非数值 / 开关类效果的结构化条目。
/// 数值类用 <see cref="Number"/>；定义引用用 <see cref="RefDef"/>；
/// 文本 / 颜色 / 工作标签按类别取用对应字段。
/// </summary>
internal sealed class OtherEffect
{
	public GeneDef Gene = null!;

	public OtherEffectKind Kind;

	/// <summary><see cref="Number"/> 是否有值（纯开关类为 false）。</summary>
	public bool HasNumber;

	public float Number;

	/// <summary>附加文本（如 resourceLabel、自定义描述）。</summary>
	public string? Text;

	/// <summary>关联的定义引用（NeedDef / HediffDef / ChemicalDef / FurDef / HairDef / HeadTypeDef / MentalBreakDef 等）。</summary>
	public Def? RefDef;

	/// <summary>工作标签位（仅 DisabledWorkTags 使用）。</summary>
	public WorkTags WorkTags;

	/// <summary>颜色覆盖（HairColorOverride / SkinColorBase / SkinColorOverride 使用）。</summary>
	public Color? Color;

	/// <summary>P3-04：biologicalAgeTickFactorFromAgeCurve 的曲线点（按原版顺序保存）。</summary>
	public List<CurvePoint>? CurvePoints;
}
