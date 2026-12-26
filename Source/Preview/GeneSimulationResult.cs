using System.Collections.Generic;
using System.Text;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>原版一次随机 SelectGene 的候选池：植入时会在这些候选里随机选一个，预览取了其中一个作为代表结果。</summary>
public sealed class RandomConflictGroup
{
	public List<GeneDef> Candidates = new();

	public GeneDef? Chosen;
}

public class GeneSimulationResult
{
	/// <summary>最终代谢效率 = 未被覆盖的系谱基因贡献 + 生效的本次基因贡献（按预览代表结果计算）。</summary>
	public int FinalMetabolism;

	/// <summary>本次装配/植入的异种胚芽基因（按出现顺序去重，对应 Xenogerm.Initialize → GeneSet.AddGene 的最终基因集合）。</summary>
	public List<GeneDef> XenogermGenes = new();

	/// <summary>植入/模拟后仍生效的系谱基因代谢贡献。</summary>
	public int EndogeneMetabolism;

	/// <summary>模拟中按 BS 前置校验（PrerequisiteSet）判定为不满足、被抑制的基因定义（不调用 BS 方法，纯定义数据比较）。</summary>
	public readonly HashSet<GeneDef> BsSuppressedByPrerequisite = new();

	/// <summary>AG-02：加入后 PostAdd 自我替换为随机基因 / 随机异种型的基因定义；预览不模拟其替换结果，不计入任何生效统计。</summary>
	public readonly HashSet<GeneDef> AgSuppressedSelfReplacing = new();

	/// <summary>
	/// AG-02：生效条件依赖实时角色状态（机械师身份 / 潜尸者身份）、无 pawn 上下文无法确认的基因定义。
	/// 仅在无人物基线（汇总空基线）路径抑制；有 pawn 路径走既有 <c>PreviewGeneRules.IsActive</c> 读取真实 Active。
	/// </summary>
	public readonly HashSet<GeneDef> AgSuppressedConditionUnconfirmed = new();

	/// <summary>植入/模拟后生效的本次基因代谢贡献。</summary>
	public int IncomingMetabolism;

	public List<Gene> OverwrittenGenes = new();

	/// <summary>植入前就已经被当前角色自身基因覆盖的系谱基因定义（这些不是本次植入新造成的覆盖）。</summary>
	public HashSet<GeneDef> PreOverriddenEndogenes = new();

	public MockGeneTracker Genes = new();

	/// <summary>本次模拟中被目标种族基因限制（HAR CanHaveGene）拒绝、未能加入的基因（按首次出现去重）。</summary>
	public List<GeneDef> RejectedGenes => Genes.RejectedGenes;

	/// <summary>基因重建时因目标已有同名系谱基因而被 AddGene 去重跳过的基因。</summary>
	public HashSet<GeneDef> SkippedExistingEndogenes => Genes.SkippedExistingEndogenes;

	/// <summary>基因窃取时目标人物身上已经不存在、因而无法移除的所选基因（按首次出现去重）。</summary>
	public readonly List<GeneDef> MissingRemovedGenes = new();

	/// <summary>
	/// 本次胚芽基因中排除被抑制基因（AG 自我替换 / 条件未确认 / BS 前置未满足）后的清单，
	/// 供复杂度 / 胶囊聚合使用，口径与汇总面板（<see cref="GeneSetResolution.Complexity"/>）一致。
	/// </summary>
	public List<GeneDef> ActiveXenogermGenes()
	{
		List<GeneDef> active = new(XenogermGenes.Count);
		for (int i = 0; i < XenogermGenes.Count; i++)
		{
			GeneDef? def = XenogermGenes[i];
			if (def == null)
			{
				continue;
			}
			if (AgSuppressedSelfReplacing.Contains(def)
				|| AgSuppressedConditionUnconfirmed.Contains(def)
				|| BsSuppressedByPrerequisite.Contains(def))
			{
				continue;
			}
			active.Add(def);
		}
		return active;
	}

	/// <summary>按技能记录的兴趣预览（只包含至少有一个 passionMod 基因触及的技能）。</summary>
		public readonly Dictionary<SkillDef, PassionPreview> PassionBySkill = new();

	/// <summary>模拟过程中原版 SelectGene 出现多候选的随机冲突组（已按重叠关系合并为连通分量）。</summary>
	public List<RandomConflictGroup> RandomConflictGroups = new();

	/// <summary>所有处于随机生效冲突中的基因。</summary>
	public HashSet<GeneDef> RandomConflictSet = new();

	public List<GeneDef> RandomConflictGenes = new();

	internal static List<RandomConflictGroup> MergeRandomGroups(List<RandomConflictGroup> raw)
	{
		List<RandomConflictGroup> merged = new();
		for (int i = 0; i < raw.Count; i++)
		{
			List<GeneDef> candidates = raw[i].Candidates;
			if (candidates == null || candidates.Count < 2)
			{
				continue;
			}
			RandomConflictGroup? target = null;
			for (int j = 0; j < merged.Count; j++)
			{
				if (SharesAny(merged[j].Candidates, candidates))
				{
					target = merged[j];
					break;
				}
			}
			if (target == null)
			{
				target = new RandomConflictGroup { Chosen = raw[i].Chosen };
				target.Candidates.AddRange(candidates);
				merged.Add(target);
			}
			else
			{
				for (int j = 0; j < candidates.Count; j++)
				{
					if (!target.Candidates.Contains(candidates[j]))
					{
						target.Candidates.Add(candidates[j]);
					}
				}
				if (target.Chosen == null)
				{
					target.Chosen = raw[i].Chosen;
				}
			}
			// 合并后新的 target 可能与更早的其它组产生重叠，继续收敛。
			for (int j = merged.Count - 1; j >= 0; j--)
			{
				if (merged[j] == target)
				{
					continue;
				}
				if (SharesAny(merged[j].Candidates, target.Candidates))
				{
					for (int k = 0; k < merged[j].Candidates.Count; k++)
					{
						if (!target.Candidates.Contains(merged[j].Candidates[k]))
						{
							target.Candidates.Add(merged[j].Candidates[k]);
						}
					}
					merged.RemoveAt(j);
				}
			}
		}
		for (int i = 0; i < merged.Count; i++)
		{
			PreviewGeneRules.SortGeneDefs(merged[i].Candidates);
		}
		merged.Sort((a, b) =>
		{
			string labelA = a.Candidates.Count > 0 ? a.Candidates[0].label : string.Empty;
			string labelB = b.Candidates.Count > 0 ? b.Candidates[0].label : string.Empty;
			return string.Compare(labelA, labelB, System.StringComparison.Ordinal);
		});
		return merged;
	}

	private static bool SharesAny(List<GeneDef> a, List<GeneDef> b)
	{
		for (int i = 0; i < a.Count; i++)
		{
			if (b.Contains(a[i]))
			{
				return true;
			}
		}
		return false;
	}

	public static string JoinLabels(IEnumerable<GeneDef> defs)
	{
		StringBuilder sb = new();
		bool first = true;
		foreach (GeneDef def in defs)
		{
			if (def == null)
			{
				continue;
			}
			if (!first)
			{
				sb.Append(", ");
			}
			sb.Append(def.LabelCap.ToString());
			first = false;
		}
		return sb.ToString();
	}

	/// <summary>从模拟结果的随机冲突组中取出与指定基因同组的其他候选基因。</summary>
	public static List<GeneDef> GetOtherMembers(GeneDef gene, IReadOnlyList<RandomConflictGroup>? groups)
	{
		List<GeneDef> others = new();
		if (gene == null || groups == null)
		{
			return others;
		}
		for (int i = 0; i < groups.Count; i++)
		{
			List<GeneDef> candidates = groups[i].Candidates;
			if (!candidates.Contains(gene))
			{
				continue;
			}
			for (int j = 0; j < candidates.Count; j++)
			{
				GeneDef candidate = candidates[j];
				if (candidate != null && candidate != gene)
				{
					others.Add(candidate);
				}
			}
			break;
		}
		return others;
	}

	/// <summary>从选择摘要的随机冲突组中取出与指定基因同组的其他候选基因。</summary>
	public static List<GeneDef> GetOtherMembers(GeneDef gene, IReadOnlyList<List<GeneDef>>? groups)
	{
		List<GeneDef> others = new();
		if (gene == null || groups == null)
		{
			return others;
		}
		for (int i = 0; i < groups.Count; i++)
		{
			List<GeneDef> candidates = groups[i];
			if (!candidates.Contains(gene))
			{
				continue;
			}
			for (int j = 0; j < candidates.Count; j++)
			{
				GeneDef candidate = candidates[j];
				if (candidate != null && candidate != gene)
				{
					others.Add(candidate);
				}
			}
			break;
		}
		return others;
	}
}