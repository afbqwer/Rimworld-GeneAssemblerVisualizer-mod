using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

public static class MetabolicCalculator
{
	public static GeneSimulationResult Simulate(Pawn? source, IEnumerable<GeneDef>? selected, bool emptySelectionClearsXenogenes)
	{
		GeneSimulationResult result = new();
		if (source?.genes == null)
		{
			return result;
		}

		List<GeneDef> selectedGenes = new();
		if (selected != null)
		{
			foreach (GeneDef geneDef in selected)
			{
				if (geneDef != null)
				{
					selectedGenes.Add(geneDef);
				}
			}
		}

		// 按原版 GeneUtility.ImplantXenogermItem 的真实顺序做纯数据模拟：
		// 1. SetXenotype(Baseliner) → ClearXenogenes()（逐个 RemoveGene，每个都会 CheckForOverrides + Notify_GenesChanged），
		//    再加入 Baseliner 自带基因（原版通常为空，但保持同流程）；
		// 2. 按基因集顺序逐个 AddGene(..., xenogene: true)，每个都会立即 CheckForOverrides + Notify_GenesChanged。
		// 顺序很重要：RandomChosen 的 SelectGene / OverrideAllConflicting 以及后续 CheckForOverrides 的清理都与加入次序相关。
		// 只有植入流程的空列表才代表“真的植入一个空胚芽”（清空现有异种基因）；
		// 装配器 / 模板选择器的空列表只是尚未选择，保持目标当前基因不变。
		MockGeneTracker tracker = result.Genes = new MockGeneTracker(source);
		// 记录植入前角色自身已经处于被覆盖状态的系谱基因；它们应只显示为灰色，不算本次植入新覆盖。
		List<Gene> sourceEndogenes = source.genes.Endogenes;
		for (int i = 0; i < sourceEndogenes.Count; i++)
		{
			Gene sourceGene = sourceEndogenes[i];
			if (sourceGene?.def != null && sourceGene.overriddenByGene != null)
			{
				result.PreOverriddenEndogenes.Add(sourceGene.def);
			}
		}
		tracker.LoadFromPawn(source);
		bool applyImplant = selectedGenes.Count > 0 || emptySelectionClearsXenogenes;
		if (applyImplant)
		{
			tracker.ClearXenogenes();

			XenotypeDef? baseliner = XenotypeDefOf.Baseliner;
			if (baseliner?.genes != null)
			{
				for (int i = 0; i < baseliner.genes.Count; i++)
				{
					GeneDef? def = baseliner.genes[i];
					if (def != null)
					{
						tracker.AddGene(def, xenogene: !baseliner.inheritable);
					}
				}
			}

			// 原版 Xenogerm.Initialize 用 GeneSet.AddGene 去重并保持首次出现顺序，模拟也按同样规则处理基因列表。
			HashSet<GeneDef> seen = new();
			for (int i = 0; i < selectedGenes.Count; i++)
			{
				GeneDef geneDef = selectedGenes[i];
				if (seen.Add(geneDef))
				{
					result.XenogermGenes.Add(geneDef);
					tracker.AddGene(geneDef, xenogene: true);
				}
			}
		}

		FinishSimulation(result, tracker, source, runPassion: true);
		return result;
	}

	/// <summary>
	/// DMSSR 基因农场操作的纯数据模拟：
	/// 基因窃取 = 按 DMSSR 的顺序逐个移除目标人物身上的第一枚同名基因；
	/// 基因重建 = 按输入顺序以 <c>xenogene: false</c> 追加系谱基因（原版 <c>AddGene</c> 自动按 <c>HasEndogene</c> 去重）。
	/// 不触发任何真实游戏状态变化或合成 Hook。
	/// </summary>
	/// <param name="source">目标人物（可处于停滞仓等容器中）。</param>
	/// <param name="removedGenes">要移除的基因定义（基因窃取）。</param>
	/// <param name="addedEndogenes">要追加为系谱基因的基因定义（基因重建）。</param>
	internal static GeneSimulationResult SimulateGeneFarmDelta(Pawn? source, IReadOnlyList<GeneDef>? removedGenes, IReadOnlyList<GeneDef>? addedEndogenes)
	{
		GeneSimulationResult result = new();
		if (source?.genes == null)
		{
			return result;
		}

		MockGeneTracker tracker = result.Genes = new MockGeneTracker(source);
		List<Gene> sourceEndogenes = source.genes.Endogenes;
		for (int i = 0; i < sourceEndogenes.Count; i++)
		{
			Gene sourceGene = sourceEndogenes[i];
			if (sourceGene?.def != null && sourceGene.overriddenByGene != null)
			{
				result.PreOverriddenEndogenes.Add(sourceGene.def);
			}
		}
		tracker.LoadFromPawn(source);

		if (removedGenes != null)
		{
			for (int i = 0; i < removedGenes.Count; i++)
			{
				GeneDef? def = removedGenes[i];
				if (def == null)
				{
					continue;
				}
				// 镜像 Pawn_GeneTracker.GetGene(def)：按 GenesListForReading 顺序取第一枚同名基因后 RemoveGene。
				Gene? found = null;
				List<Gene> current = tracker.GenesListForReading;
				for (int j = 0; j < current.Count; j++)
				{
					if (current[j]?.def == def)
					{
						found = current[j];
						break;
					}
				}
				if (found != null)
				{
					tracker.RemoveGene(found);
				}
				else if (!result.MissingRemovedGenes.Contains(def))
				{
					result.MissingRemovedGenes.Add(def);
				}
			}
		}

		HashSet<GeneDef> addedSet = new();
		if (addedEndogenes != null)
		{
			for (int i = 0; i < addedEndogenes.Count; i++)
			{
				GeneDef? def = addedEndogenes[i];
				if (def == null)
				{
					continue;
				}
				if (addedSet.Add(def))
				{
					// 页脚复杂度沿用“本次加入基因”的口径，只记录每个基因一次；重复项不再重复调用 AddGene，避免被误记为“已拥有而跳过”。
					result.XenogermGenes.Add(def);
					tracker.AddGene(def, xenogene: false);
				}
			}
		}

		FinishSimulation(result, tracker, source, runPassion: true, addedSet);
		return result;
	}

	/// <summary>
	/// 汇总模式的无人物空基线入口：<see cref="MockGeneTracker(Pawn?)"/> 传 null，
	/// 不调用 LoadFromPawn、不加 Baseliner、不调用 PassionSimulator；
	/// 全程只做纯数据写入，不触发任何可能修改真实游戏状态或 Harmony 副作用的方法。
	/// </summary>
	/// <param name="genes">带来源的输入条目，按原始顺序逐条加入。</param>
	/// <param name="race">汇总模式可选的目标种族：非 null 时镜像 HAR 的种族基因限制门禁；null 不做种族过滤。</param>
	internal static GeneSimulationResult SimulateBaseline(IReadOnlyList<GeneSourceEntry> genes, ThingDef? race = null)
	{
		GeneSimulationResult result = new();
		MockGeneTracker tracker = result.Genes = new MockGeneTracker(pawn: null) { gateRace = race };

		bool hasXenogene = false;
		if (genes != null)
		{
			for (int i = 0; i < genes.Count; i++)
			{
				if (genes[i].IsXenogene)
				{
					hasXenogene = true;
					break;
				}
			}
		}
		if (hasXenogene)
		{
			// 空列表无副作用；这里仅保持与植入流程一致的清理步骤。
			tracker.ClearXenogenes();
		}

		// 按输入原始顺序逐条加入；异种基因按首次出现去重后记录进 XenogermGenes；系谱重复由 AddGene 自然拒绝。
		HashSet<GeneDef> seenXenogene = new();
		if (genes != null)
		{
			for (int i = 0; i < genes.Count; i++)
			{
				GeneSourceEntry entry = genes[i];
				if (entry.Gene == null)
				{
					continue;
				}
				if (entry.IsXenogene)
				{
					if (seenXenogene.Add(entry.Gene))
					{
						result.XenogermGenes.Add(entry.Gene);
						tracker.AddGene(entry.Gene, xenogene: true);
					}
				}
				else
				{
					tracker.AddGene(entry.Gene, xenogene: false);
				}
			}
		}

		FinishSimulation(result, tracker, null, runPassion: false);
		return result;
	}

	/// <summary>随机冲突组合并排序与代谢结算，对比 / 汇总两种入口共用同一口径。</summary>
	/// <param name="extraIncoming">非植入入口（基因农场追加系谱基因）本次新加入的基因定义，参与随机冲突组归属判断。</param>
	private static void FinishSimulation(GeneSimulationResult result, MockGeneTracker tracker, Pawn? source, bool runPassion, HashSet<GeneDef>? extraIncoming = null)
	{
		// 随机冲突组只适用于将要加入的异种基因：已存在的系谱 / 异种基因的随机结果在角色身上已经确定，
		// 不把模拟中因清理旧异种基因或重新选择而产生的既存基因候选池当成新的随机冲突组。
		HashSet<GeneDef> incomingGenes = new();
		// 植入 / 空基线流程中，模拟结束时的异种基因就是本次将要加入的异种基因
		// （植入前已有的异种基因已先被 ClearXenogenes 清掉；非植入流程没有新加入步骤，不会产生随机记录）。
		List<Gene> simulatedXenogenes = tracker.Xenogenes;
		for (int i = 0; i < simulatedXenogenes.Count; i++)
		{
			GeneDef? def = simulatedXenogenes[i]?.def;
			if (def != null)
			{
				incomingGenes.Add(def);
			}
		}
		if (extraIncoming != null && extraIncoming.Count > 0)
		{
			foreach (GeneDef def in extraIncoming)
			{
				if (def != null)
				{
					incomingGenes.Add(def);
				}
			}
		}
		List<RandomConflictGroup> mergedGroups = GeneSimulationResult.MergeRandomGroups(tracker.RandomChoices);
		for (int i = 0; i < mergedGroups.Count; i++)
		{
			RandomConflictGroup group = mergedGroups[i];
			bool onlyIncoming = true;
			for (int j = 0; j < group.Candidates.Count; j++)
			{
				if (!incomingGenes.Contains(group.Candidates[j]))
				{
					onlyIncoming = false;
					break;
				}
			}
			if (onlyIncoming)
			{
				result.RandomConflictGroups.Add(group);
			}
		}
		for (int i = 0; i < result.RandomConflictGroups.Count; i++)
		{
			List<GeneDef> candidates = result.RandomConflictGroups[i].Candidates;
			for (int j = 0; j < candidates.Count; j++)
			{
				if (candidates[j] != null && result.RandomConflictSet.Add(candidates[j]))
				{
					result.RandomConflictGenes.Add(candidates[j]);
				}
			}
		}
		PreviewGeneRules.SortGeneDefs(result.RandomConflictGenes);

		// BS-03：模拟集上补齐 BS 种族强制基因 / bundledGenes，并按前置校验抑制不满足的基因。
		// 条件 / hediff / geneFilters 依赖真实状态，本阶段不重算（保守保留为生效）。
		BsSimulationPass.Apply(tracker, result, source?.def ?? tracker.gateRace);

		// AG-02：自我替换基因在任何路径都不计入最终生效统计（其 PostAdd 会移除自身并替换为随机结果，预览不模拟）；
		// 条件门禁基因仅在无人物基线（source == null）路径判定为“条件未确认”，有 pawn 路径按真实 Active 取值。
		bool noPawn = source == null;
		List<Gene> agSimulatedGenes = tracker.GenesListForReading;
		for (int i = 0; i < agSimulatedGenes.Count; i++)
		{
			GeneDef? agDef = agSimulatedGenes[i]?.def;
			if (agDef == null)
			{
				continue;
			}
			if (AgCompat.IsSelfReplacingDef(agDef))
			{
				result.AgSuppressedSelfReplacing.Add(agDef);
			}
			else if (noPawn && AgCompat.IsConditionUnconfirmedDef(agDef))
			{
				result.AgSuppressedConditionUnconfirmed.Add(agDef);
			}
		}

		// 与原版代谢口径一致：GeneSet.MetabolismTotal / GeneUtility.MetabolismAfterImplanting 走 NonOverriddenGenes，
		// 活体 StatPart_MetabolismTotal 则是累加所有 !gene.Overridden 的基因。两者都不按 Gene.Active 的年龄 / 突变体门禁过滤，
		// 因此这里只按 overriddenByGene == null 求和，不调用 IsActive，避免预览代谢与原版实际值不一致。
		List<Gene> simEndogenes = tracker.Endogenes;
		for (int i = 0; i < simEndogenes.Count; i++)
		{
			Gene gene = simEndogenes[i];
			// BS 前置抑制 / AG 自我替换 / 条件未确认的基因不计代谢，也不算“被真实基因覆盖”。
			if (result.BsSuppressedByPrerequisite.Contains(gene.def)
				|| result.AgSuppressedSelfReplacing.Contains(gene.def)
				|| result.AgSuppressedConditionUnconfirmed.Contains(gene.def))
			{
				continue;
			}
			if (gene.overriddenByGene == null)
			{
				result.EndogeneMetabolism += gene.def.biostatMet;
			}
			// BS-02：覆盖者为 BS DummyGene 占位时不列入“被覆盖基因”清单。
			else if (source != null && !result.PreOverriddenEndogenes.Contains(gene.def)
				&& !BsCompat.IsBsDummyOverride(gene))
			{
				result.OverwrittenGenes.Add(gene);
			}
		}
		List<Gene> simXenogenes = tracker.Xenogenes;
		for (int i = 0; i < simXenogenes.Count; i++)
		{
			Gene gene = simXenogenes[i];
			if (result.BsSuppressedByPrerequisite.Contains(gene.def)
				|| result.AgSuppressedSelfReplacing.Contains(gene.def)
				|| result.AgSuppressedConditionUnconfirmed.Contains(gene.def))
			{
				continue;
			}
			if (gene.overriddenByGene == null)
			{
				result.IncomingMetabolism += gene.def.biostatMet;
			}
		}
		result.FinalMetabolism = result.EndogeneMetabolism + result.IncomingMetabolism;
		if (runPassion)
		{
			PassionSimulator.Simulate(source, tracker, result);
		}
	}
}
