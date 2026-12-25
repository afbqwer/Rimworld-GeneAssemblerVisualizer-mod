using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>被抑制的基因：被其它基因覆盖，或未被覆盖但受 Pawn 门禁（年龄 / 突变体 / ChemicalDependency 等）不生效。</summary>
internal sealed class SuppressedGene
{
	/// <summary>被抑制的基因定义。</summary>
	public GeneDef Gene = null!;

	/// <summary>基因来源（系谱 / 异种）。</summary>
	public GeneOrigin Origin;

	/// <summary>覆盖者基因定义；未被覆盖时为 null。</summary>
	public GeneDef? Overrider;

	/// <summary>true 表示未被覆盖，但受 Pawn 门禁不生效；false 表示被 Overrider 覆盖。</summary>
	public bool InactiveOnly;

	/// <summary>BS-02：覆盖者是 BS 的 DummyGene 占位，表示前置 / 条件未满足，而非被真实基因覆盖。</summary>
	public bool BsConditionNotMet;

	/// <summary>AG-02：加入后 PostAdd 自我替换为随机基因 / 异种型，预览结果不确定，未计入生效统计。</summary>
	public bool AgSelfReplacing;

	/// <summary>AG-02：生效条件依赖实时角色状态、无 pawn 上下文未确认，未按生效计入。</summary>
	public bool AgConditionUnconfirmed;
}

/// <summary>一次原版随机 SelectGene 冲突组在解析结果中的表示：候选池 + 代表生效基因。</summary>
internal sealed class RandomResolutionGroup
{
	/// <summary>同组候选基因，按稳定顺序排列。</summary>
	public List<GeneDef> Candidates = new();

	/// <summary>代表生效基因：取模拟记录的 Chosen；缺失时回退到第一个候选。对比与汇总共用同一代表规则。</summary>
	public GeneDef? Representative;
}

/// <summary>输入列表中重复出现的基因及出现次数（次数 &gt; 1）。</summary>
internal sealed class DuplicateEntry
{
	public GeneDef Gene = null!;

	public int Count;
}

/// <summary>
/// 从模拟后的 <see cref="MockGeneTracker"/> 推导生效 / 抑制 / 随机组的唯一入口：
/// 对比模式与汇总模式都从这里取生效基因，保证两套口径一致。
/// </summary>
internal sealed class GeneSetResolution
{
	/// <summary>最终生效基因：未被覆盖且通过 Pawn 门禁（pawn == null 时一律视为生效）。</summary>
	public List<Gene> ActiveGenes = new();

	/// <summary>被覆盖（带 Overrider）或受 Pawn 门禁不生效的基因。</summary>
	public List<SuppressedGene> SuppressedGenes = new();

	/// <summary>来自模拟随机冲突组的解析结果。</summary>
	public List<RandomResolutionGroup> RandomGroups = new();

	/// <summary>
	/// 生统 / 展示口径的生效基因定义：模拟路径等于 <see cref="ActiveGenes"/>；
	/// 已存在 Pawn 路径与 <see cref="ActiveGenes"/> 分离——仅排除 Overridden，受年龄等门禁不生效的基因仍计入生统
	/// （对齐原版 GeneUIUtility / ITab_Genes 的口径），按首次出现去重（已存在路径保留重复实例）。
	/// </summary>
	public List<GeneDef> EffectiveGenes = new();

	/// <summary>
	/// 效果画像口径的基因定义：只包含真正生效（未被覆盖且通过 Pawn 门禁）的基因。
	/// 汇总效果画像、对比 Before/After 画像与情绪想法扫描共用此列表，确保暗化 / 未生效的基因不贡献效果。
	/// </summary>
	public List<GeneDef> ProfileGenes = new();

	/// <summary>输入列表中重复出现的基因及次数（次数 &gt; 1）。</summary>
	public List<DuplicateEntry> Duplicates = new();

	/// <summary>生效基因定义的便捷集合。</summary>
	public HashSet<GeneDef> EffectiveSet = new();

	/// <summary>被目标种族基因限制（HAR CanHaveGene）拒绝、未能进入模拟的基因定义（按首次出现去重）。</summary>
	public List<GeneDef> RejectedGenes = new();

	/// <summary><see cref="RejectedGenes"/> 的便捷集合。</summary>
	public HashSet<GeneDef> RejectedSet = new();

	/// <summary>按 <see cref="EffectiveGenes"/> 累加的复杂度 / 代谢率 / 超凡胶囊数量。</summary>
	public int Complexity;

	public int Metabolism;

	public int Archites;

	/// <summary>
	/// 从一次模拟结果推导生效 / 抑制 / 随机组。
	/// </summary>
	/// <param name="sim">已完成加入 / 覆盖 / 冲突结算的模拟结果。</param>
	/// <param name="pawn">预览目标人物；汇总模式可为 null，此时不做任何门禁过滤。</param>
	/// <param name="input">原始输入条目，用于重复统计；为 null 时 <see cref="Duplicates"/> 为空。</param>
	public static GeneSetResolution FromSimulation(GeneSimulationResult sim, Pawn? pawn, IReadOnlyList<GeneSourceEntry>? input = null)
	{
		GeneSetResolution resolution = new();
		MockGeneTracker tracker = sim.Genes;
		if (sim.RejectedGenes != null)
		{
			for (int i = 0; i < sim.RejectedGenes.Count; i++)
			{
				GeneDef? rejected = sim.RejectedGenes[i];
				if (rejected != null && resolution.RejectedSet.Add(rejected))
				{
					resolution.RejectedGenes.Add(rejected);
				}
			}
		}
		List<Gene> genes = tracker.GenesListForReading;
		for (int i = 0; i < genes.Count; i++)
		{
			Gene gene = genes[i];
			if (gene?.def == null)
			{
				continue;
			}
			GeneOrigin origin = tracker.IsXenogene(gene) ? GeneOrigin.Xenogene : GeneOrigin.Endogene;
			// AG-02：自我替换基因（结果随机不确定）与无 pawn 上下文条件未确认的基因，按抑制处理，不进入生效 / 画像口径。
			if (sim.AgSuppressedSelfReplacing.Contains(gene.def))
			{
				resolution.SuppressedGenes.Add(new SuppressedGene
				{
					Gene = gene.def,
					Origin = origin,
					Overrider = null,
					InactiveOnly = true,
					AgSelfReplacing = true
				});
				continue;
			}
			if (sim.AgSuppressedConditionUnconfirmed.Contains(gene.def))
			{
				resolution.SuppressedGenes.Add(new SuppressedGene
				{
					Gene = gene.def,
					Origin = origin,
					Overrider = null,
					InactiveOnly = true,
					AgConditionUnconfirmed = true
				});
				continue;
			}
			// BS-03：模拟集上按前置校验判定为不满足的基因，按“前置未满足”抑制，不进入生效 / 画像口径。
			if (sim.BsSuppressedByPrerequisite.Contains(gene.def))
			{
				resolution.SuppressedGenes.Add(new SuppressedGene
				{
					Gene = gene.def,
					Origin = origin,
					Overrider = null,
					InactiveOnly = true,
					BsConditionNotMet = true
				});
				continue;
			}
			if (gene.overriddenByGene != null)
			{
				// BS-02：覆盖者为 BS DummyGene 占位时按“前置 / 条件未满足”处理，不作为真实基因覆盖。
				bool bsConditionNotMet = BsCompat.IsBsDummyOverride(gene);
				resolution.SuppressedGenes.Add(new SuppressedGene
				{
					Gene = gene.def,
					Origin = origin,
					Overrider = bsConditionNotMet ? null : gene.overriddenByGene.def,
					InactiveOnly = bsConditionNotMet,
					BsConditionNotMet = bsConditionNotMet
				});
				continue;
			}
			if (!IsActiveForResolution(gene, pawn, tracker))
			{
				resolution.SuppressedGenes.Add(new SuppressedGene
				{
					Gene = gene.def,
					Origin = origin,
					Overrider = null,
					InactiveOnly = true
				});
				continue;
			}
			resolution.ActiveGenes.Add(gene);
		}

		// 模拟路径：基因已全部通过门禁，生统口径与效果画像口径一致，都基于 ActiveGenes。
		FinalizeResolution(resolution, resolution.ActiveGenes, resolution.ActiveGenes, deduplicate: true);

		// 随机组：对比与汇总同一代表规则——取模拟记录的 Chosen，缺失时回退第一个候选。
		for (int i = 0; i < sim.RandomConflictGroups.Count; i++)
		{
			RandomConflictGroup group = sim.RandomConflictGroups[i];
			GeneDef? representative = group.Chosen;
			if (representative == null && group.Candidates.Count > 0)
			{
				representative = group.Candidates[0];
			}
			resolution.RandomGroups.Add(new RandomResolutionGroup
			{
				Candidates = group.Candidates,
				Representative = representative
			});
		}

		// 重复统计：只记录输入列表中出现次数 > 1 的基因。
		if (input != null)
		{
			Dictionary<GeneDef, int> counts = new();
			for (int i = 0; i < input.Count; i++)
			{
				GeneDef? def = input[i].Gene;
				if (def == null)
				{
					continue;
				}
				counts.TryGetValue(def, out int count);
				counts[def] = count + 1;
			}
			foreach (KeyValuePair<GeneDef, int> pair in counts)
			{
				if (pair.Value > 1)
				{
					resolution.Duplicates.Add(new DuplicateEntry
					{
						Gene = pair.Key,
						Count = pair.Value
					});
				}
			}
		}

		return resolution;
	}

	/// <summary>
	/// 直接从 Pawn 上已经存在的基因实例构造解析：只读实例当前的覆盖关系与生效状态，
	/// 不重新模拟、不产生随机冲突组（已存在的系谱 / 异种基因的随机结果在角色身上已经确定）。
	/// </summary>
	public static GeneSetResolution FromExistingEntries(IReadOnlyList<GeneSourceEntry> entries)
	{
		GeneSetResolution resolution = new();
		if (entries == null)
		{
			return resolution;
		}
		// F-01：生统口径（EffectiveGenes）与效果画像口径（ProfileGenes）分离。
		// 生统对齐原版 GeneUIUtility：只排除 Overridden，受年龄等门禁不生效的基因仍计入；
		// 效果画像只纳入真正 Active 的基因，使汇总暗化的基因不再贡献效果。
		List<Gene> biostatGenes = new(entries.Count);
		List<Gene> profileGenes = new(entries.Count);
		for (int i = 0; i < entries.Count; i++)
		{
			GeneSourceEntry entry = entries[i];
			Gene? gene = entry.Instance;
			GeneDef? def = entry.Gene;
			if (gene?.def == null || def == null)
			{
				continue;
			}
			GeneOrigin origin = entry.Origin;
			if (gene.overriddenByGene != null)
			{
				// BS-02：覆盖者为 BS DummyGene 占位时按“前置 / 条件未满足”处理，不作为真实基因覆盖。
				bool bsConditionNotMet = BsCompat.IsBsDummyOverride(gene);
				resolution.SuppressedGenes.Add(new SuppressedGene
				{
					Gene = def,
					Origin = origin,
					Overrider = bsConditionNotMet ? null : gene.overriddenByGene.def,
					InactiveOnly = bsConditionNotMet,
					BsConditionNotMet = bsConditionNotMet
				});
				continue;
			}
			biostatGenes.Add(gene);
			if (!IsActiveForResolution(gene, gene.pawn, null))
			{
				// 展示上按原版 ITab 的口径暗化并排在生效基因之后；
				// 生统概览沿用原版口径仍计入 Effective，但效果画像不含它。
				resolution.SuppressedGenes.Add(new SuppressedGene
				{
					Gene = def,
					Origin = origin,
					Overrider = null,
					InactiveOnly = true
				});
				continue;
			}
			resolution.ActiveGenes.Add(gene);
			profileGenes.Add(gene);
		}
		// 原版 ITab_Genes 不过滤重复：同一 GeneDef 的多个实例（如异种基因重复 / 系谱与异种同基因）
		// 各自显示并各自计入生统与画像。
		FinalizeResolution(resolution, biostatGenes, profileGenes, deduplicate: false);
		return resolution;
	}

	/// <summary>
	/// 分别按生统口径基因列表填充 <see cref="EffectiveGenes"/> / <see cref="EffectiveSet"/> / 生统合计，
	/// 按画像口径基因列表填充 <see cref="ProfileGenes"/>；deduplicate 为 false 时保留同基因的多个实例。
	/// </summary>
	private static void FinalizeResolution(GeneSetResolution resolution, List<Gene> biostatGenes, List<Gene> profileGenes,
		bool deduplicate)
	{
		FillGeneDefs(biostatGenes, resolution.EffectiveGenes, resolution.EffectiveSet, deduplicate);
		FillGeneDefs(profileGenes, resolution.ProfileGenes, set: null, deduplicate);

		for (int i = 0; i < resolution.EffectiveGenes.Count; i++)
		{
			GeneDef def = resolution.EffectiveGenes[i];
			resolution.Complexity += def.biostatCpx;
			resolution.Metabolism += def.biostatMet;
			resolution.Archites += def.biostatArc;
		}
	}

	private static void FillGeneDefs(List<Gene> genes, List<GeneDef> target, HashSet<GeneDef>? set, bool deduplicate)
	{
		HashSet<GeneDef> seen = new();
		for (int i = 0; i < genes.Count; i++)
		{
			GeneDef? def = genes[i].def;
			if (def == null)
			{
				continue;
			}
			if (deduplicate && !seen.Add(def))
			{
				continue;
			}
			seen.Add(def);
			target.Add(def);
			set?.Add(def);
		}
	}

	/// <summary>
	/// 门禁判断：pawn == null 时无人物基线一律视为生效（<see cref="PreviewGeneRules.IsActive"/> 对
	/// ChemicalDependency 等门禁会因 pawn == null 返回 false，这里必须放行）；
	/// pawn != null 时统一走 <see cref="PreviewGeneRules.IsActive"/> 的原版门禁规则
	/// （覆盖者、minAgeActive、突变体禁用基因、ChemicalDependency 排除食尸鬼、自定义 Gene.Active）。
	/// </summary>
	internal static bool IsActiveForResolution(Gene gene, Pawn? pawn, MockGeneTracker? tracker)
	{
		if (pawn == null)
		{
			return true;
		}
		return PreviewGeneRules.IsActive(gene, pawn, tracker);
	}
}
