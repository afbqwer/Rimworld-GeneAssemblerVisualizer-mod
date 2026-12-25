using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 原版 ITab_Genes 的目标解析与来源构造，语义对齐反编译 <c>ITab_Genes.ThingWithGenes</c> /
/// <c>PawnForGenes</c>：Pawn（含尸体内在 Pawn）、GeneSetHolderBase（Xenogerm / Genepack /
/// HumanEmbryo 等）、GrowthVat 内选中的胚胎。只读选中物及其基因集合，不实例化 Pawn、不写入游戏状态。
/// </summary>
internal static class GenesTabSources
{
	/// <summary>解析当前选中物；无法对应任何可显示基因的目标时返回 false。</summary>
	public static bool TryResolve(out Pawn? pawn, out List<GeneSourceEntry> sources, out Thing? target)
	{
		pawn = null;
		sources = new List<GeneSourceEntry>();
		target = Find.Selector.SingleSelectedThing;

		Pawn? selectedPawn = PawnForGenes(target);
		if (selectedPawn != null)
		{
			pawn = selectedPawn;
			target = selectedPawn;
			BuildPawnSources(selectedPawn, sources);
			return true;
		}

		if (target is GeneSetHolderBase holder)
		{
			BuildHolderSources(holder, sources);
			return true;
		}

		if (target is Building_GrowthVat vat)
		{
			target = vat.selectedEmbryo;
			if (target is GeneSetHolderBase embryoHolder)
			{
				BuildHolderSources(embryoHolder, sources);
				return true;
			}
		}

		target = null;
		return false;
	}

	private static Pawn? PawnForGenes(Thing? thing)
	{
		if (thing is Pawn { genes: not null } pawn)
		{
			return pawn;
		}
		if (thing is Corpse corpse && corpse.InnerPawn.genes != null)
		{
			return corpse.InnerPawn;
		}
		return null;
	}

	private static void BuildPawnSources(Pawn pawn, List<GeneSourceEntry> sources)
	{
		Pawn_GeneTracker? tracker = pawn.genes;
		if (tracker == null)
		{
			return;
		}
		// P3-10：对齐原版 GeneUIUtility.RecacheGenes——存在带 skinColorOverride 的系谱基因时隐藏 Melanin 系谱基因。
		bool hideMelanin = false;
		List<Gene> endogenes = tracker.Endogenes;
		for (int i = 0; i < endogenes.Count; i++)
		{
			if (endogenes[i]?.def?.skinColorOverride != null)
			{
				hideMelanin = true;
				break;
			}
		}
		for (int i = 0; i < endogenes.Count; i++)
		{
			Gene? gene = endogenes[i];
			if (gene?.def == null || (hideMelanin && gene.def.endogeneCategory == EndogeneCategory.Melanin))
			{
				continue;
			}
			sources.Add(new GeneSourceEntry(gene.def, GeneOrigin.Endogene, gene));
		}
		sources.AddRange(GeneSourceEntry.FromGeneInstances(tracker.Xenogenes, GeneOrigin.Xenogene));
	}

	private static void BuildHolderSources(GeneSetHolderBase holder, List<GeneSourceEntry> sources)
	{
		GeneSet? set = holder.GeneSet;
		if (set == null)
		{
			return;
		}
		sources.AddRange(GeneSourceEntry.FromGenes(set.GenesListForReading, GeneOrigin.Xenogene));
	}
}
