using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 从所选的基因包或扁平的基因列表构造预览用的选择摘要。
/// 装配器与异种胚芽植入预览共用同一套去重、抑制与排序逻辑。
/// </summary>
internal static class SelectionSummaryBuilder
{
	public static SelectionSummary FromGenepacks(List<Genepack> selectedPacks)
	{
		SelectionSummary summary = new();
		summary.Packs.AddRange(selectedPacks);

		for (int i = 0; i < selectedPacks.Count; i++)
		{
			Genepack? pack = selectedPacks[i];
			GeneSet? set = pack?.GeneSet;
			if (set == null)
			{
				continue;
			}
			List<GeneDef> genes = set.GenesListForReading;
			for (int j = 0; j < genes.Count; j++)
			{
				GeneDef? gene = genes[j];
				if (gene != null)
				{
					summary.AllGenes.Add(gene);
				}
			}
		}

		PopulateCommon(summary);
		BuildRedundantPacks(summary, selectedPacks);
		return summary;
	}

	public static SelectionSummary FromGenes(IReadOnlyList<GeneDef>? incomingGenes)
	{
		SelectionSummary summary = new();
		if (incomingGenes != null)
		{
			for (int i = 0; i < incomingGenes.Count; i++)
			{
				GeneDef? gene = incomingGenes[i];
				if (gene != null)
				{
					summary.AllGenes.Add(gene);
				}
			}
		}
		PopulateCommon(summary);
		return summary;
	}

	private static void PopulateCommon(SelectionSummary summary)
	{
		for (int i = 0; i < summary.AllGenes.Count; i++)
		{
			GeneDef gene = summary.AllGenes[i];
			summary.Copies[gene] = summary.Copies.TryGetValue(gene, out int count) ? count + 1 : 1;
		}

		// 原版 Xenogerm.Initialize 会把所选基因组里的基因去重（保留首次出现顺序）后加入 GeneSet；
		// 预览的生效 / 抑制判定要按去重后的基因列表算，否则重复定义会误报多次抑制。
		List<GeneDef> uniqueGenes = new();
		HashSet<GeneDef> uniqueSeen = new();
		for (int i = 0; i < summary.AllGenes.Count; i++)
		{
			GeneDef gene = summary.AllGenes[i];
			if (gene != null && uniqueSeen.Add(gene))
			{
				uniqueGenes.Add(gene);
			}
		}

		List<GeneDef> active = new();
		HashSet<GeneDef> activeSeen = new();
		List<GeneDef> suppressed = new();
		HashSet<GeneDef> suppressedSeen = new();
		if (ModLister.BiotechInstalled)
		{
			// 按原版植入顺序（Xenogerm GeneSet 顺序逐个 AddGene）模拟所选基因之间的覆盖关系，
			// 这样 RandomChosen 冲突的生效 / 被覆盖状态与游戏一致；只读模拟，不触碰真实 Pawn。
			MockGeneTracker tracker = new MockGeneTracker(null);
			for (int i = 0; i < uniqueGenes.Count; i++)
			{
				tracker.AddGene(uniqueGenes[i], xenogene: true);
			}
			// BS-03：内联模拟集上按前置校验抑制不满足的基因（无 pawn 上下文，种族强制 / 附带基因不在此路径补齐）。
			HashSet<GeneDef> bsSuppressed = BsSimulationPass.SuppressPrerequisiteFailuresOnly(tracker);
			// AG-02：自我替换基因结果随机不确定；条件门禁基因无 pawn 上下文未确认。两者均不计入生效，单列抑制。
			HashSet<GeneDef> agSelfReplacing = new();
			HashSet<GeneDef> agConditionUnconfirmed = new();
			for (int i = 0; i < uniqueGenes.Count; i++)
			{
				GeneDef? agGene = uniqueGenes[i];
				if (agGene == null)
				{
					continue;
				}
				if (AgCompat.IsSelfReplacingDef(agGene))
				{
					agSelfReplacing.Add(agGene);
				}
				else if (AgCompat.IsConditionUnconfirmedDef(agGene))
				{
					agConditionUnconfirmed.Add(agGene);
				}
			}
			Dictionary<GeneDef, Gene> simulatedByDef = new();
			for (int i = 0; i < tracker.Xenogenes.Count; i++)
			{
				Gene simulated = tracker.Xenogenes[i];
				if (simulated?.def != null)
				{
					simulatedByDef[simulated.def] = simulated;
				}
			}
			List<RandomConflictGroup> groups = GeneSimulationResult.MergeRandomGroups(tracker.RandomChoices);
			for (int i = 0; i < groups.Count; i++)
			{
				List<GeneDef> groupGenes = groups[i].Candidates;
				summary.RandomConflictGroups.Add(groupGenes);
				for (int j = 0; j < groupGenes.Count; j++)
				{
					summary.RandomConflictSet.Add(groupGenes[j]);
				}
			}
			for (int i = 0; i < uniqueGenes.Count; i++)
			{
				GeneDef gene = uniqueGenes[i];
				if (gene == null)
				{
					continue;
				}
				if (bsSuppressed.Contains(gene) || agSelfReplacing.Contains(gene) || agConditionUnconfirmed.Contains(gene))
				{
					if (!summary.RandomConflictSet.Contains(gene) && suppressedSeen.Add(gene))
					{
						suppressed.Add(gene);
					}
					continue;
				}
				if (simulatedByDef.TryGetValue(gene, out Gene? simulated) && simulated.overriddenByGene != null)
				{
					// 参与随机冲突的基因只按随机组报告，不显示为“被另一个所选基因抑制”。
					if (!summary.RandomConflictSet.Contains(gene) && suppressedSeen.Add(gene))
					{
						suppressed.Add(gene);
					}
				}
				else if (activeSeen.Add(gene))
				{
					active.Add(gene);
				}
			}
		}
		else
		{
			List<GeneDef> overridden = new();
			List<GeneDef> nonOverridden = PreviewGeneRules.NonOverriddenGenes(uniqueGenes, xenogene: true, overridden);
			for (int i = 0; i < nonOverridden.Count; i++)
			{
				GeneDef? gene = nonOverridden[i];
				if (gene != null && activeSeen.Add(gene))
				{
					active.Add(gene);
				}
			}
			for (int i = 0; i < overridden.Count; i++)
			{
				GeneDef? gene = overridden[i];
				if (gene != null && !activeSeen.Contains(gene) && suppressedSeen.Add(gene))
				{
					suppressed.Add(gene);
				}
			}
			List<List<GeneDef>> randomGroups = PreviewGeneRules.FindRandomConflictGroups(uniqueGenes);
			for (int i = 0; i < randomGroups.Count; i++)
			{
				summary.RandomConflictGroups.Add(randomGroups[i]);
				for (int j = 0; j < randomGroups[i].Count; j++)
				{
					summary.RandomConflictSet.Add(randomGroups[i][j]);
				}
			}
		}

		PreviewGeneRules.SortGeneDefs(active);
		PreviewGeneRules.SortGeneDefs(suppressed);
		summary.ActiveGenes.AddRange(active);
		summary.SuppressedGenes.AddRange(suppressed);
		summary.ActiveSet.UnionWith(active);
		summary.SuppressedSet.UnionWith(suppressed);

		int duplicateCopies = 0;
		foreach (KeyValuePair<GeneDef, int> pair in summary.Copies)
		{
			if (pair.Value > 1)
			{
				duplicateCopies += pair.Value - 1;
			}
		}
		summary.DuplicateCopies = duplicateCopies;
	}

	/// <summary>
	/// 从后往前贪心移除：只有当一个包里的每个基因都还能由其他保留包提供时才标为冗余，
	/// 避免两个完全相同的包互相“证明”对方冗余而把两份都删掉。
	/// </summary>
	private static void BuildRedundantPacks(SelectionSummary summary, List<Genepack> selectedPacks)
	{
		Dictionary<GeneDef, int> remainingCopies = new(summary.Copies);
		for (int i = selectedPacks.Count - 1; i >= 0; i--)
		{
			Genepack pack = selectedPacks[i];
			if (pack?.GeneSet == null)
			{
				continue;
			}
			List<GeneDef> genes = pack.GeneSet.GenesListForReading;
			bool hasGene = false;
			bool canRemove = true;
			for (int j = 0; j < genes.Count; j++)
			{
				GeneDef? gene = genes[j];
				if (gene == null)
				{
					continue;
				}
				hasGene = true;
				if (!remainingCopies.TryGetValue(gene, out int copies) || copies <= 1)
				{
					canRemove = false;
					break;
				}
			}
			if (!hasGene || !canRemove)
			{
				continue;
			}
			summary.RedundantPacks.Add(pack);
			summary.RedundantPackList.Insert(0, pack);
			for (int j = 0; j < genes.Count; j++)
			{
				GeneDef? gene = genes[j];
				if (gene != null)
				{
					remainingCopies[gene] = remainingCopies[gene] - 1;
				}
			}
		}
	}
}