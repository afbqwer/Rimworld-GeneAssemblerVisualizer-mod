using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// L2 汇总用例服务：以基因集合本身为输入；无 Pawn 时不对比目标 Pawn 属性、不评估条件；
/// 既有 Pawn 汇总结合调用方持有的 Pawn 评估 conditionalStatAffecters 与动态 setMax（P3-11），
/// 同时只读取已有基因实例上确定的覆盖与 Active 状态（F-01：生统口径沿用原版只排除 Overridden，
/// 效果画像只纳入 Active 基因）。
/// 依次完成范围过滤 → L0 结算 → L1 画像，产出一次性展示快照。
/// 本类不含字段读取或数值公式；所有异常兜底为 Failed 快照，绝不抛出到 UI。
/// </summary>
internal static class GeneSummaryService
{
	/// <summary>构建失败日志的稳定哈希前缀（按异常类型区分，避免进程内哈希不稳定）。</summary>
	private const string FailureHashPrefix = "AsqSummaryBuildFailure:";

	/// <summary>
	/// 构建汇总快照。
	/// </summary>
	/// <param name="sources">原始基因条目（可含系谱 / 异种）。</param>
	/// <param name="scope">来源过滤范围：全部 / 系谱 / 异种。</param>
	/// <param name="race">目标人物所属种族（可为 null）：非 null 时汇总按该种族的 HAR 基因限制过滤被拒基因。</param>
	/// <param name="pawn">调用方持有的目标 Pawn（可为 null）：P3-11 仅有既有基因实例时用于评估条件修正与动态上限。</param>
	public static GeneSummarySnapshot Build(IReadOnlyList<GeneSourceEntry> sources, GenePreviewScope scope,
		ThingDef? race = null, Pawn? pawn = null)
	{
		List<GeneSourceEntry> filtered = Filter(sources, scope);
		if (filtered.Count == 0)
		{
			return GeneSummarySnapshot.CreateEmpty(scope, filtered);
		}

		try
		{
			Dictionary<GeneDef, GeneOrigin> originByGene = BuildOriginMap(filtered);
			HashSet<GeneDef> presentGenes = CollectGeneDefs(sources);
			bool usesExistingState = UsesExistingState(filtered);
			GeneSetResolution resolution;
			List<GeneDef> countedGenes = new();
			if (usesExistingState)
			{
				// 已存在的系谱 / 异种基因：直接读取实例当前的覆盖与生效状态，
				// 不重新模拟、不生成随机冲突组（随机结果在角色身上已经确定）。
				// F-01：生统概览（resolution.EffectiveGenes）沿用原版只排除 Overridden 的口径，
				// 效果画像只纳入真正 Active 的基因（resolution.ProfileGenes），与汇总暗化状态一致。
				resolution = GeneSetResolution.FromExistingEntries(filtered);
				countedGenes.AddRange(resolution.ProfileGenes);
			}
			else
			{
				// 1. 无人物空基线模拟：去重 / 覆盖 / 随机冲突 / 代表规则与植入模拟共用同一流程；
				//    race 非 null 时同时镜像 HAR 的种族基因限制（被拒基因进 resolution.RejectedGenes，不计入生效与画像）。
				GeneSimulationResult sim = MetabolicCalculator.SimulateBaseline(filtered, race);

				// 2. L0 结算：pawn 传 null，不做任何门禁过滤（种族限制已由模拟层的 RejectedGenes 记录）。
				resolution = GeneSetResolution.FromSimulation(sim, pawn: null, input: filtered);

				// 3. 随机冲突组：仅 Representative 计入净合计；同组其它候选保留为候选信息，不计入画像。
				HashSet<GeneDef> excluded = BuildRandomExclusions(resolution);

				// 4. 生效基因 → 画像条目：Origin 取 filtered 中首个匹配，Instance 传 null（按基因自身生效）。
				for (int i = 0; i < resolution.EffectiveGenes.Count; i++)
				{
					GeneDef def = resolution.EffectiveGenes[i];
					if (def == null || excluded.Contains(def))
					{
						continue;
					}
					countedGenes.Add(def);
				}
			}

			// 5. 画像：用生效基因列表构造条目，Instance 传 null；既有 Pawn 汇总传入 Pawn 评估条件 / 动态上限，
			//    无 Pawn 时条件 Evaluated=false、动态 setMax 标注 SetMaxDynamic。
			Pawn? evalPawn = pawn != null && usesExistingState ? pawn : null;
			List<GeneSourceEntry> profileEntries = new(countedGenes.Count);
			for (int i = 0; i < countedGenes.Count; i++)
			{
				GeneDef def = countedGenes[i];
				GeneOrigin origin = originByGene.TryGetValue(def, out GeneOrigin originValue)
					? originValue
					: GeneOrigin.Endogene;
				profileEntries.Add(new GeneSourceEntry(def, origin, instance: null));
			}
			GeneEffectProfile profile = GeneEffectCollector.Collect(profileEntries, evalPawn);
			return GeneSummarySnapshot.Build(scope, filtered, resolution, profile, countedGenes, originByGene,
				usesExistingState, presentGenes);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 汇总构建失败：\n" + ex,
				GeneEffectFormatting.StableHash(FailureHashPrefix + ex.GetType().Name));
			return GeneSummarySnapshot.CreateFailed(scope, filtered);
		}
	}

	/// <summary>收集原始来源（不受范围页签过滤）中的基因定义，用于 prerequisite 判定。</summary>
	private static HashSet<GeneDef> CollectGeneDefs(IReadOnlyList<GeneSourceEntry>? sources)
	{
		HashSet<GeneDef> set = new();
		if (sources == null)
		{
			return set;
		}
		for (int i = 0; i < sources.Count; i++)
		{
			GeneDef? def = sources[i].Gene;
			if (def != null)
			{
				set.Add(def);
			}
		}
		return set;
	}

	/// <summary>过滤结果是否代表 Pawn 身上已经存在的基因（全部条目都带 Gene 实例）。</summary>
	private static bool UsesExistingState(IReadOnlyList<GeneSourceEntry> filtered)
	{
		if (filtered.Count == 0)
		{
			return false;
		}
		for (int i = 0; i < filtered.Count; i++)
		{
			if (filtered[i].Instance == null)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>按范围过滤：保持原顺序；null 条目跳过。</summary>
	private static List<GeneSourceEntry> Filter(IReadOnlyList<GeneSourceEntry> sources, GenePreviewScope scope)
	{
		List<GeneSourceEntry> result = new();
		if (sources == null)
		{
			return result;
		}
		for (int i = 0; i < sources.Count; i++)
		{
			GeneSourceEntry entry = sources[i];
			if (entry.Gene == null)
			{
				continue;
			}
			switch (scope)
			{
				case GenePreviewScope.Endogenes:
					if (entry.Origin != GeneOrigin.Endogene)
					{
						continue;
					}
					break;
				case GenePreviewScope.Xenogenes:
					if (entry.Origin != GeneOrigin.Xenogene)
					{
						continue;
					}
					break;
				default:
					break;
			}
			result.Add(entry);
		}
		return result;
	}

	/// <summary>
	/// 收集随机冲突组中“仍在生效集合内、但不是代表”的候选：
	/// 这些候选不计入净合计，仅在快照的随机组信息中列出。
	/// </summary>
	private static HashSet<GeneDef> BuildRandomExclusions(GeneSetResolution resolution)
	{
		HashSet<GeneDef> excluded = new();
		// 跨组重叠时，某基因可能是另一组的代表：只要在任意一组中计入，就不排除。
		HashSet<GeneDef> representatives = new();
		for (int i = 0; i < resolution.RandomGroups.Count; i++)
		{
			GeneDef? representative = resolution.RandomGroups[i].Representative;
			if (representative != null)
			{
				representatives.Add(representative);
			}
		}
		for (int i = 0; i < resolution.RandomGroups.Count; i++)
		{
			RandomResolutionGroup group = resolution.RandomGroups[i];
			for (int j = 0; j < group.Candidates.Count; j++)
			{
				GeneDef? candidate = group.Candidates[j];
				if (candidate != null && !representatives.Contains(candidate) && resolution.EffectiveSet.Contains(candidate))
				{
					excluded.Add(candidate);
				}
			}
		}
		return excluded;
	}

	/// <summary>按基因定义记录来源；同 def 重复出现时保留首个来源。</summary>
	private static Dictionary<GeneDef, GeneOrigin> BuildOriginMap(IReadOnlyList<GeneSourceEntry> filtered)
	{
		Dictionary<GeneDef, GeneOrigin> originByGene = new();
		for (int i = 0; i < filtered.Count; i++)
		{
			GeneDef? def = filtered[i].Gene;
			if (def == null)
			{
				continue;
			}
			if (!originByGene.ContainsKey(def))
			{
				originByGene[def] = filtered[i].Origin;
			}
		}
		return originByGene;
	}
}
