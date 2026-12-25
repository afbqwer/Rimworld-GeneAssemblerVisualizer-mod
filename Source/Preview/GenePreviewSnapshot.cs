using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 一次模拟结果 + 由它派生的界面数据（特性胶囊、技能适配、复杂度等）。
/// 只在“选中的基因包”或“预览对象”变化时重建，避免每次 OnGUI 事件都重算。
/// 同时缓存各行的悬浮提示文本，只在鼠标真正悬停时懒生成一次。
/// </summary>
internal sealed class GenePreviewSnapshot
{
	public readonly Pawn? Pawn;

	public readonly GeneSimulationResult Sim;

	/// <summary>由模拟结果推导的生效 / 抑制 / 随机组解析结果；对比模式所有“模拟后生效基因”取自这里。</summary>
	public readonly GeneSetResolution Resolution;

	/// <summary>当前（预览前）基因效果画像：读取真实 Pawn 基因列表，带 Instance，pawn 非空评估。</summary>
	public readonly GeneEffectProfile BeforeProfile;

	/// <summary>模拟后基因效果画像：取自 <see cref="Resolution.ActiveGenes"/>，带 Instance，pawn 非空评估。</summary>
	public readonly GeneEffectProfile AfterProfile;

	public readonly List<GenePreviewTraits.TraitPillModel> TraitPills;

	public readonly int Complexity;

	public readonly int Archites;

	/// <summary>最终兴趣有净变化的技能数量（用于技能分组标题计数）。</summary>
	public readonly int PassionChangeCount;

	private readonly Dictionary<SkillDef, int> skillAptitudes = new();

	public readonly string?[] SkillTooltips;

	public readonly string?[] TraitTooltips;

	public readonly List<GenePreviewStats.StatChange> StatChanges;

	public readonly List<GenePreviewStats.CapacityChange> CapacityChanges;

	/// <summary>对比模式下条件属性修正声明的增减。</summary>
	public readonly List<GenePreviewStats.ConditionalChange> ConditionalChanges;

	/// <summary>对比模式下伤害系数的变化。</summary>
	public readonly List<GenePreviewStats.DamageFactorChange> DamageFactorChanges;

	/// <summary>对比模式下赋予能力的获得 / 失去。</summary>
	public readonly List<GenePreviewStats.AbilityChange> AbilityChanges;

	/// <summary>对比模式下情绪 / 想法效果的获得 / 失去（F-04）。</summary>
	public readonly List<GenePreviewStats.ThoughtChange> ThoughtChanges;

	/// <summary>P3-08：对比模式下“其他效果”的差异变化行。</summary>
	public readonly List<GenePreviewStats.OtherChange> OtherChanges;

	/// <summary>当前（预览前）Pawn 基因定义集合，用于 prerequisite 与资源消耗提示。</summary>
	public readonly HashSet<GeneDef> BeforeGeneDefs;

	/// <summary>模拟后基因定义集合（含被覆盖 / 未生效的模拟基因），用于 prerequisite 判定。</summary>
	public readonly HashSet<GeneDef> AfterGeneDefs;

	public readonly string?[] StatTooltips;

	public readonly string?[] ConditionalTooltips;

	public readonly string?[] DamageFactorTooltips;

	public readonly string?[] AbilityChangeTooltips;

	public readonly string?[] ThoughtChangeTooltips;

	/// <summary>开启“显示总值”后懒计算并缓存的完整属性变化；null 表示计算失败或尚未计算。</summary>
	public List<GenePreviewStats.StatTotalChange>? StatTotalChanges;

	private bool statTotalsComputed;

	public string? OverwrittenTooltip;

	/// <summary>底栏最终代谢率的悬停提示，懒生成一次。</summary>
	public string? MetabolismTooltip;

	/// <summary>快照内排序后的胚芽基因；首次访问时计算并缓存。</summary>
	public List<Gene>? SortedEndogenes;

	/// <summary>快照内排序后的当前胚芽基因；首次访问时计算并缓存。</summary>
	public List<Gene>? SortedXenogenes;

	/// <summary>技能行的文案 / 宽度缓存，按技能键控。</summary>
	public readonly Dictionary<SkillDef, (string Label, float Width)> SkillCache = new();

	/// <summary>目标基因分区标题宽度缓存（小于 0 表示尚未计算）。</summary>
	public float SectionTitleWidth = -1f;

	/// <summary>装配信息区“待办 / 提示”行缓存（与快照的选择、模拟结果及对应 BuildSummary 实例绑定，实例变化时重建）。</summary>
	public List<(string text, Color color, string? tooltip)>? BuildInfoLines;

	/// <summary>BuildInfoLines 对应的 BuildSummary 实例；外部状态变化触发视图重建后 BuildSummary 会换新，需要据此重建缓存。</summary>
	public BuildSummary? BuildInfoLinesBuild;

	/// <summary>模拟后异种基因按 def 的首次出现索引（避免逐个瓦片线性扫描 Xenogenes）。</summary>
	private Dictionary<GeneDef, Gene>? xenogeneByDef;

	/// <summary>最终仍生效的模拟异种基因 def 集合（按快照缓存）。</summary>
	public HashSet<GeneDef>? ActiveXenogeneDefs;

	/// <summary>同字体下的文本宽度缓存（Text.CalcSize 较贵，属性 / 能力行等每帧复用）。</summary>
	public readonly Dictionary<string, float> TextWidthCache = new();

	/// <summary>富文本截断结果缓存（本快照生命周期内有效，随快照重建丢弃；不跨窗口、无静态共享）。</summary>
	public readonly TruncationCache RichTextTruncation = new();

	/// <summary>悬停提示缓存：基因瓦片、迷你基因包图标、目标基因瓦片等只在首次悬停时构建一次。</summary>
	public readonly Dictionary<(GeneDef Gene, bool TemplatePreview, bool Suppressed, bool RandomConflict, bool Rejected, bool MissingPrerequisite, string? InactiveReason), string> IncomingGeneTooltips = new();

	public readonly Dictionary<(GeneDef Gene, bool Suppressed, int Copies, bool RandomConflict, bool Rejected, bool MissingPrerequisite), string> MiniGeneTooltips = new();

	public readonly Dictionary<(GeneDef Gene, bool IsXenogerm, bool WillBeReplaced, bool Implant, bool RandomConflict, bool AlreadyOverridden, bool MissingPrerequisite), string> TargetGeneTooltips = new();

	public readonly Dictionary<(int ThingId, bool Redundant), string> SelectedChipTooltips = new();

	public string? ImplantSummaryTooltip;

	public string? MiniSelectionTooltip;

	/// <summary>预览基因区“摘要 + 问题行”缓存；按选择摘要实例与植入模式绑定，避免每个 OnGUI 事件重新翻译拼接。</summary>
	public SelectionSummary? GenesSummarySelection;

	public bool GenesSummaryImplant;

	public string? GenesSummaryText;

	public string? GenesIssuesText;

	public float GenesSummaryDisplayWidth = -1f;

	public string? GenesSummaryDisplay;

	public float GenesIssuesDisplayWidth = -1f;

	public string? GenesIssuesDisplay;

	/// <summary>该基因是否被目标种族的基因限制（HAR CanHaveGene）拒绝、不会在模拟后生效。</summary>
	public bool IsRejected(GeneDef? def)
	{
		return def != null && Resolution.RejectedSet.Contains(def);
	}

	/// <summary>取模拟后的异种基因实例（同 def 多个时取列表首个，与顺序遍历语义一致）。</summary>
	public Gene? FindXenogene(GeneDef? def)
	{
		if (def == null)
		{
			return null;
		}
		if (xenogeneByDef == null)
		{
			xenogeneByDef = new Dictionary<GeneDef, Gene>();
			List<Gene> xenos = Sim.Genes.Xenogenes;
			for (int i = 0; i < xenos.Count; i++)
			{
				Gene gene = xenos[i];
				GeneDef? geneDef = gene?.def;
				if (gene != null && geneDef != null && !xenogeneByDef.ContainsKey(geneDef))
				{
					xenogeneByDef[geneDef] = gene;
				}
			}
		}
		return xenogeneByDef.TryGetValue(def, out Gene? result) ? result : null;
	}

	public GenePreviewSnapshot(Pawn? pawn, GeneSimulationResult sim, IReadOnlyList<GeneSourceEntry>? inputEntries = null)
	{
		Pawn = pawn;
		Sim = sim;
		Resolution = GeneSetResolution.FromSimulation(sim, pawn, inputEntries);

		BeforeGeneDefs = CollectGeneDefs(pawn?.genes?.GenesListForReading);
		AfterGeneDefs = CollectGeneDefs(sim.Genes.GenesListForReading);
		BeforeProfile = pawn?.genes != null
			? GeneEffectCollector.Collect(pawn.genes.GenesListForReading, pawn, GeneOrigin.Endogene)
			: new GeneEffectProfile();
		AfterProfile = GeneEffectCollector.Collect(Resolution.ActiveGenes, pawn, GeneOrigin.Xenogene);

		TraitPills = pawn != null
			? GenePreviewTraits.BuildPillModels(pawn, BeforeProfile, AfterProfile, Resolution, sim.Genes)
			: new List<GenePreviewTraits.TraitPillModel>();

		// 对齐最终 Xenogerm 的 GeneSet.ComplexityTotal / ArchitesTotal：
		// 只统计本次胚芽基因集合，不读取模拟后人物的 Xenogenes（装配器空选择时那里会保留目标原有异种基因）。
		// 按首次出现去重后走 NonOverriddenGenes；RandomChosen 基因不会被两两冲突剔除。
		// 口径与汇总面板一致：排除被抑制的 AG 自我替换 / 条件未确认 / BS 前置未满足基因。
		PreviewGeneRules.GetGeneListBiostats(sim.ActiveXenogermGenes(), out int complexity, out _, out int archites);
		Complexity = complexity;
		Archites = archites;

		List<SkillRecord>? skills = pawn?.skills?.skills;
		int passionChangeCount = 0;
		if (skills != null)
		{
			for (int i = 0; i < skills.Count; i++)
			{
				SkillRecord skillRecord = skills[i];
				SkillDef skillDef = skillRecord.def;
				if (skillDef != null)
				{
					skillAptitudes[skillDef] = GenePreviewTooltip.SimulatedGeneAptitude(skillDef, AfterProfile);
					if (!skillRecord.TotallyDisabled && !skillRecord.PermanentlyDisabled
						&& Sim.PassionBySkill.TryGetValue(skillDef, out PassionPreview? passionPreview)
						&& passionPreview != null && passionPreview.Changed)
					{
						passionChangeCount++;
					}
				}
			}
			SkillTooltips = new string?[skills.Count];
		}
		else
		{
			SkillTooltips = Array.Empty<string?>();
		}
		PassionChangeCount = passionChangeCount;

		TraitTooltips = new string?[TraitPills.Count];
		TraitPillLabels = new string?[TraitPills.Count];
		TraitPillSizes = new Vector2?[TraitPills.Count];

		bool hasGenes = pawn?.genes != null && ModsConfig.BiotechActive;
		StatChanges = hasGenes
			? GenePreviewStats.Build(BeforeProfile, AfterProfile)
			: new List<GenePreviewStats.StatChange>();
		StatTooltips = new string?[StatChanges.Count];
		CapacityChanges = hasGenes
			? GenePreviewStats.BuildCapacityChanges(BeforeProfile, AfterProfile)
			: new List<GenePreviewStats.CapacityChange>();
		ConditionalChanges = hasGenes
			? GenePreviewStats.BuildConditionalChanges(BeforeProfile, AfterProfile)
			: new List<GenePreviewStats.ConditionalChange>();
		DamageFactorChanges = hasGenes
			? GenePreviewStats.BuildDamageFactorChanges(BeforeProfile, AfterProfile)
			: new List<GenePreviewStats.DamageFactorChange>();
		AbilityChanges = hasGenes
			? GenePreviewStats.BuildAbilityChanges(BeforeProfile, AfterProfile)
			: new List<GenePreviewStats.AbilityChange>();
		ThoughtChanges = hasGenes
			? GenePreviewStats.BuildThoughtChanges(BeforeProfile, AfterProfile)
			: new List<GenePreviewStats.ThoughtChange>();
		OtherChanges = hasGenes
			? GenePreviewStats.BuildOtherChanges(BeforeProfile, AfterProfile, BeforeGeneDefs, AfterGeneDefs)
			: new List<GenePreviewStats.OtherChange>();
		ConditionalTooltips = new string?[ConditionalChanges.Count];
		DamageFactorTooltips = new string?[DamageFactorChanges.Count];
		AbilityChangeTooltips = new string?[AbilityChanges.Count];
		ThoughtChangeTooltips = new string?[ThoughtChanges.Count];
	}

	private static HashSet<GeneDef> CollectGeneDefs(IEnumerable<Gene>? genes)
	{
		HashSet<GeneDef> set = new();
		if (genes != null)
		{
			foreach (Gene gene in genes)
			{
				if (gene?.def != null)
				{
					set.Add(gene.def);
				}
			}
		}
		return set;
	}

	/// <summary>P3-01 / P3-09：按模拟后基因集合判断前置是否缺失。</summary>
	public bool IsPrerequisiteMissing(GeneDef? def)
	{
		return OtherEffectRules.IsPrerequisiteMissing(def, AfterGeneDefs);
	}

	/// <summary>4.0.2：目标 Pawn 年龄不足时的具体原因文案；无年龄门槛 / 已满足返回 null。</summary>
	public string? GetAgeInactiveReason(GeneDef? def)
	{
		if (def == null || Pawn?.ageTracker == null)
		{
			return null;
		}
		return OtherEffectRules.AgeInactiveReason(def, Pawn.ageTracker.AgeBiologicalYears);
	}

	/// <summary>特质药丸文案缓存，按下标懒填充。</summary>
	public string?[] TraitPillLabels;

	/// <summary>特质药丸文案尺寸缓存，按下标懒填充。</summary>
	public Vector2?[] TraitPillSizes;

	public int GetAptitude(SkillDef skillDef)
	{
		return skillDef != null && skillAptitudes.TryGetValue(skillDef, out int aptitude) ? aptitude : 0;
	}

	/// <summary>取该技能的兴趣预览；没有任何 passionMod 基因触及该技能时返回 null。</summary>
	public PassionPreview? GetPassionPreview(SkillDef? skillDef)
	{
		if (skillDef != null && Sim.PassionBySkill.TryGetValue(skillDef, out PassionPreview? preview))
		{
			return preview;
		}
		return null;
	}

	/// <summary>按需计算完整属性对比；成功返回 true（即使没有变化），失败返回 false。</summary>
	public bool EnsureStatTotals()
	{
		if (!statTotalsComputed)
		{
			statTotalsComputed = true;
			if (Pawn != null)
			{
				StatTotalChanges = GenePreviewStats.BuildTotalChanges(Pawn, Sim, StatChanges);
			}
		}
		return StatTotalChanges != null;
	}
}