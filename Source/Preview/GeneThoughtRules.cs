using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// F-04：情绪 / 想法扫描的共享规则（汇总与对比只此一份）。
/// 对齐原版 <c>GeneDef.GetDescriptionFull</c> 的想法展示条件：
/// 只关心 stages 中存在 baseMoodEffect != 0 的 ThoughtDef，并取第一个非零阶段。
/// 口径说明：P1（F-01）后全工程效果画像统一按“真正生效的基因集合”评估，
/// 因此 requiredGenes 要求全部位于生效集合、nullifyingGenes 要求至少一个位于生效集合；
/// 这与原版 <c>ThoughtUtility.NullifyingGene</c> 用 GetGene 判断原始存在性的实现略有差异（被覆盖的基因不再抵消想法）。
/// </summary>
internal static class GeneThoughtRules
{
	/// <summary>按生效基因集合向 profile 追加情绪 / 想法效果，顺序遵循 DefDatabase 加载顺序。</summary>
	public static void Collect(GeneEffectProfile profile, IReadOnlyList<GeneDef> activeGenes)
	{
		if (profile == null || activeGenes == null || activeGenes.Count == 0)
		{
			return;
		}
		HashSet<GeneDef> activeSet = new();
		for (int i = 0; i < activeGenes.Count; i++)
		{
			if (activeGenes[i] != null)
			{
				activeSet.Add(activeGenes[i]);
			}
		}
		if (activeSet.Count == 0)
		{
			return;
		}

		List<ThoughtDef> allThoughts = DefDatabase<ThoughtDef>.AllDefsListForReading;
		for (int i = 0; i < allThoughts.Count; i++)
		{
			ThoughtDef? thought = allThoughts[i];
			if (thought == null)
			{
				continue;
			}
			ThoughtStage? stage = FindMoodStage(thought);
			if (stage == null)
			{
				continue;
			}

			List<GeneDef>? nullifiers = CollectMatchedGenes(thought.nullifyingGenes, activeSet);
			if (nullifiers != null && nullifiers.Count > 0)
			{
				ThoughtEffect effect = new()
				{
					Thought = thought,
					Stage = stage,
					MoodEffect = stage.baseMoodEffect,
					Kind = ThoughtEffectKind.Nullified
				};
				effect.SourceGenes.AddRange(nullifiers);
				// P3-12：同一想法同时被提供与消除时，当前口径计为消除；记录提供方用于 tooltip 说明。
				List<GeneDef>? grantedTogether = CollectAllRequiredGenes(thought.requiredGenes, activeSet);
				if (grantedTogether != null)
				{
					effect.AlsoGrantedBy.AddRange(grantedTogether);
				}
				profile.Thoughts.Add(effect);
				// 已被抵消的想法不会实际生效，不再同时报告为“提供”。
				continue;
			}
			List<GeneDef>? granted = CollectAllRequiredGenes(thought.requiredGenes, activeSet);
			if (granted != null && granted.Count > 0)
			{
				ThoughtEffect effect = new()
				{
					Thought = thought,
					Stage = stage,
					MoodEffect = stage.baseMoodEffect,
					Kind = ThoughtEffectKind.Granted
				};
				effect.SourceGenes.AddRange(granted);
				profile.Thoughts.Add(effect);
			}
		}
	}

	/// <summary>取第一个 baseMoodEffect 非零的阶段；没有任何心情影响时返回 null（不展示）。</summary>
	public static ThoughtStage? FindMoodStage(ThoughtDef thought)
	{
		List<ThoughtStage>? stages = thought?.stages;
		if (stages == null)
		{
			return null;
		}
		for (int i = 0; i < stages.Count; i++)
		{
			ThoughtStage? stage = stages[i];
			if (stage != null && stage.baseMoodEffect != 0f)
			{
				return stage;
			}
		}
		return null;
	}

	/// <summary>命中的 nullifyingGenes（按声明顺序、去重）；没有命中返回 null。</summary>
	private static List<GeneDef>? CollectMatchedGenes(List<GeneDef>? candidates, HashSet<GeneDef> activeSet)
	{
		if (candidates == null)
		{
			return null;
		}
		List<GeneDef>? matched = null;
		for (int i = 0; i < candidates.Count; i++)
		{
			GeneDef? gene = candidates[i];
			if (gene == null || !activeSet.Contains(gene))
			{
				continue;
			}
			matched ??= new List<GeneDef>();
			if (!matched.Contains(gene))
			{
				matched.Add(gene);
			}
		}
		return matched;
	}

	/// <summary>requiredGenes 全部位于生效集合时返回该组来源基因（去重）；列表为空或未全部满足返回 null。</summary>
	private static List<GeneDef>? CollectAllRequiredGenes(List<GeneDef>? required, HashSet<GeneDef> activeSet)
	{
		if (required == null || required.Count == 0)
		{
			return null;
		}
		List<GeneDef> result = new(required.Count);
		for (int i = 0; i < required.Count; i++)
		{
			GeneDef? gene = required[i];
			if (gene == null)
			{
				continue;
			}
			if (!activeSet.Contains(gene))
			{
				return null;
			}
			if (!result.Contains(gene))
			{
				result.Add(gene);
			}
		}
		return result;
	}
}