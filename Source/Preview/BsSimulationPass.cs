using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// BS-03 预览模拟补全：在模拟基因集上按 BS 规则重算前置 / 附带基因 / 强制基因。
/// 全部为纯定义数据比较 + 我方模拟集写入，不反射调用 BS 方法、不构造 BS 对象、不写 BS 静态状态。
/// 条件（ConditionalStatAffecter）、hediff 扩展、geneFilters 依赖真实 pawn / 地图 / hediff 状态，
/// 本阶段不重算，保守保留为生效；相关限制见兼容层文档。
/// </summary>
internal static class BsSimulationPass
{
	/// <summary>在模拟集上依次补齐种族强制基因 → 连带 bundledGenes → 按前置校验抑制不满足的基因。</summary>
	public static void Apply(MockGeneTracker tracker, GeneSimulationResult result, ThingDef? race)
	{
		if (!BsCompat.IsAvailable)
		{
			return;
		}
		AddRaceForcedGenes(tracker, race);
		AddBundledGenes(tracker);
		SuppressPrerequisiteFailures(tracker, result.BsSuppressedByPrerequisite);
	}

	/// <summary>仅跑前置抑制（无 result 的内联模拟路径使用），返回被抑制的基因定义。</summary>
	public static HashSet<GeneDef> SuppressPrerequisiteFailuresOnly(MockGeneTracker tracker)
	{
		HashSet<GeneDef> suppressed = new();
		if (BsCompat.IsAvailable)
		{
			SuppressPrerequisiteFailures(tracker, suppressed);
		}
		return suppressed;
	}

	private static void AddRaceForcedGenes(MockGeneTracker tracker, ThingDef? race)
	{
		foreach (GeneDef gene in BsCompat.GetRaceForcedEndogenes(race))
		{
			if (!tracker.HasGeneDef(gene))
			{
				tracker.AddGene(gene, xenogene: false);
			}
		}
		foreach (GeneDef gene in BsCompat.GetRaceForcedXenogenes(race))
		{
			if (!tracker.HasGeneDef(gene))
			{
				tracker.AddGene(gene, xenogene: true);
			}
		}
	}

	private static void AddBundledGenes(MockGeneTracker tracker)
	{
		// 连带基因可能再带连带基因；HasGeneDef 去重防止成环。
		bool changed = true;
		while (changed)
		{
			changed = false;
			List<Gene> genes = tracker.GenesListForReading;
			for (int i = 0; i < genes.Count; i++)
			{
				Gene? gene = genes[i];
				if (gene?.def == null)
				{
					continue;
				}
				bool originXenogene = tracker.IsXenogene(gene);
				foreach (GeneDef bundled in BsCompat.GetBundledGenes(gene.def))
				{
					if (bundled == null || tracker.HasGeneDef(bundled))
					{
						continue;
					}
					tracker.AddGene(bundled, originXenogene);
					changed = true;
				}
			}
		}
	}

	private static void SuppressPrerequisiteFailures(MockGeneTracker tracker, HashSet<GeneDef> suppressed)
	{
		// 被抑制基因不再计入其它基因的前置候选；迭代到稳定为止。
		bool changed = true;
		while (changed)
		{
			changed = false;
			List<Gene> genes = tracker.GenesListForReading;
			HashSet<string> activeNames = BuildActiveNames(tracker, suppressed);
			for (int i = 0; i < genes.Count; i++)
			{
				Gene? gene = genes[i];
				if (gene?.def == null || suppressed.Contains(gene.def))
				{
					continue;
				}
				bool? satisfied = BsCompat.PrerequisitesSatisfied(gene.def, activeNames);
				if (satisfied == false)
				{
					suppressed.Add(gene.def);
					changed = true;
				}
			}
		}
	}

	private static HashSet<string> BuildActiveNames(MockGeneTracker tracker, HashSet<GeneDef> suppressed)
	{
		HashSet<string> names = new();
		List<Gene> genes = tracker.GenesListForReading;
		for (int i = 0; i < genes.Count; i++)
		{
			Gene? gene = genes[i];
			if (gene?.def == null || gene.overriddenByGene != null || suppressed.Contains(gene.def))
			{
				continue;
			}
			if (!gene.def.defName.NullOrEmpty())
			{
				names.Add(gene.def.defName);
			}
		}
		return names;
	}
}
