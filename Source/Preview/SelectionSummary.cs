using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

internal sealed class SelectionSummary
{
	public List<Genepack> Packs = new();

	public List<GeneDef> AllGenes = new();

	public List<GeneDef> ActiveGenes = new();

	public List<GeneDef> SuppressedGenes = new();

	public Dictionary<GeneDef, int> Copies = new();

	public HashSet<GeneDef> ActiveSet = new();

	public HashSet<GeneDef> SuppressedSet = new();

	/// <summary>选中基因之间因 RandomChosen 机制而“随机决定谁生效”的冲突组。</summary>
	public List<List<GeneDef>> RandomConflictGroups = new();

	/// <summary>处于随机生效冲突中的选中基因。</summary>
	public HashSet<GeneDef> RandomConflictSet = new();

	public HashSet<Genepack> RedundantPacks = new();

	public List<Genepack> RedundantPackList = new();

	public int TotalGenes => AllGenes.Count;

	public int DuplicateCopies { get; set; }

	public int CopiesOf(GeneDef geneDef)
	{
		return Copies.TryGetValue(geneDef, out int count) ? count : 0;
	}

	public bool IsRedundant(Genepack pack)
	{
		return RedundantPacks.Contains(pack);
	}
}