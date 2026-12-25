using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>基因来源：系谱基因或异种基因。汇总模式按此过滤，并用于原版覆盖顺序的判定。</summary>
internal enum GeneOrigin
{
	Endogene,
	Xenogene
}

/// <summary>
/// 汇总模式的唯一输入条目：基因定义 + 来源。
/// <see cref="Instance"/> 在对比模式 / 页签读取真实 Pawn 时提供，供 Gene.Active / 既有基因覆盖与生效状态使用；
/// 无人物基线汇总时为 null，表示按基因自身生效处理，不读取任何 Pawn。
/// 说明：既有 Pawn 的汇总读取基因实例上已经确定的覆盖 / Active 状态；
/// P3-11 起调用方持有 Pawn 时还会结合 Pawn 评估条件属性修正与动态上限。
/// </summary>
internal readonly struct GeneSourceEntry
{
	public readonly GeneDef Gene;

	public readonly GeneOrigin Origin;

	public readonly Gene? Instance;

	public GeneSourceEntry(GeneDef gene, GeneOrigin origin, Gene? instance = null)
	{
		Gene = gene;
		Origin = origin;
		Instance = instance;
	}

	public bool IsXenogene => Origin == GeneOrigin.Xenogene;

	public static List<GeneSourceEntry> FromGenes(IReadOnlyList<GeneDef>? genes, GeneOrigin origin)
	{
		List<GeneSourceEntry> entries = new();
		if (genes == null)
		{
			return entries;
		}
		for (int i = 0; i < genes.Count; i++)
		{
			GeneDef? gene = genes[i];
			if (gene != null)
			{
				entries.Add(new GeneSourceEntry(gene, origin));
			}
		}
		return entries;
	}

	public static List<GeneSourceEntry> FromGeneInstances(IReadOnlyList<Gene>? genes, GeneOrigin origin)
	{
		List<GeneSourceEntry> entries = new();
		if (genes == null)
		{
			return entries;
		}
		for (int i = 0; i < genes.Count; i++)
		{
			Gene? gene = genes[i];
			if (gene?.def != null)
			{
				entries.Add(new GeneSourceEntry(gene.def, origin, gene));
			}
		}
		return entries;
	}
}