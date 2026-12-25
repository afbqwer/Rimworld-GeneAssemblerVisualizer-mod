using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 预览侧对 Gene / GeneDef 只读语义的纯数据复刻。
/// 不调用可能被其他模组 Harmony 补丁挂上副作用的原版方法：
/// 例如 Gene.OverrideBy（VEF / SmeltedLoong 会在这里给真 pawn 加/删 hediff 与能力）、
/// GeneDef.ConflictsWith、GeneUtility.Overrides、GeneUtility.GenesInOrder（SCP Anomaly 会直接改这个列表）
/// 以及 GeneSet.ComplexityTotal / MetabolismTotal（内部会走 NonOverriddenGenes → GenesInOrder 并写缓存）。
/// </summary>
internal static class PreviewGeneRules
{
	private struct OrderedGeneDef
	{
		public GeneDef def;
		public float priority;
		public string categoryLabel;
		public float order;
	}

	private static Dictionary<GeneDef, int>? geneOrderIndex;

	// 构建顺序索引时的 hideXaGGenes 开关快照；开关运行时可变，快照变化时重建索引。
	private static bool geneOrderIndexHideSnapshot;

	private static readonly Dictionary<Type, bool> ActiveOverrideCache = new();

	/// <summary>读档 / 换图 / 开发模式重载 Defs 时清空静态缓存（基因顺序索引、Active 覆写类型缓存）。</summary>
	public static void ClearCaches()
	{
		geneOrderIndex = null;
		geneOrderIndexHideSnapshot = false;
		ActiveOverrideCache.Clear();
	}

	/// <summary>原版 Gene.Active 的纯数据版本；自定义 Gene 子类的 Active 规则另行读取。</summary>
	public static bool IsActive(Gene? gene, Pawn? pawn)
	{
		return IsActive(gene, pawn, null);
	}

	/// <summary>带模拟集上下文的重载：tracker 用于核对 WVC 主控依附子基因的主控是否在模拟集内。</summary>
	internal static bool IsActive(Gene? gene, Pawn? pawn, MockGeneTracker? tracker)
	{
		if (gene?.def == null)
		{
			return false;
		}
		if (gene.overriddenByGene != null)
		{
			return false;
		}
		if (pawn?.ageTracker != null && (float)pawn.ageTracker.AgeBiologicalYears < gene.def.minAgeActive)
		{
			return false;
		}
		if (pawn?.mutant != null && pawn.mutant.Def.disablesGenes.Contains(gene.def))
		{
			return false;
		}
		if (gene is Gene_ChemicalDependency)
		{
			return pawn != null && !pawn.IsGhoul;
		}
		Type type = gene.GetType();
		if (type == typeof(Gene) || !OverridesActive(type))
		{
			return true;
		}
		// WVC 主控依附子基因：Active 取决于主控基因是否在模拟集内。按 IGeneDisconnectable.MasterClass 结构
		// 自行核对模拟集，不调用 WVC 自定义 Active getter（其主控查找走真实 pawn.genes，模拟集里取不到）。
		if (WvcCompat.TryGetMasterGeneType(gene, out Type? masterType))
		{
			return MasterPresentInSet(tracker, gene, masterType!);
		}
		// WVC 不可核验的纯全局状态依赖（当前仅 Gene_Hivemind_Dependant）：其 Active 判定走私有静态蜂巢归属缓存，
		// 预览 pawn 不在其中，getter 会静默判 false 造成少计；按最小保守旁路直接视为生效，依据与口径见 WvcCompat。
		if (WvcCompat.IsHivemindDependantConservativeActive(type))
		{
			return true;
		}
		// 其余第三方 / WVC 自定义 Active：多依赖 pawn 实时状态（妊娠、机械师、异常状态等），
		// 模拟 pawn 无法复刻；求值 getter，异常时按生效兜底（既有口径，偏差见文档限制说明）。
		try
		{
			return gene.Active;
		}
		catch (Exception ex)
		{
			// 自定义 Gene 子类的 Active 可能依赖未初始化状态。
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 预览求值基因 Active 失败 (" + type.FullName + ")，按生效处理：\n" + ex,
				StableHash(type.FullName));
			return true;
		}
	}

	/// <summary>主控基因类型是否已在模拟集内（含 geneClass 基类链匹配）；无模拟集上下文时保守回退为生效。</summary>
	private static bool MasterPresentInSet(MockGeneTracker? tracker, Gene self, Type masterType)
	{
		if (tracker != null)
		{
			List<Gene> genes = tracker.GenesListForReading;
			for (int i = 0; i < genes.Count; i++)
			{
				Gene? other = genes[i];
				if (other == null || other == self || other.def?.geneClass == null)
				{
					continue;
				}
				if (masterType.IsAssignableFrom(other.def.geneClass))
				{
					return true;
				}
			}
			return false;
		}
		return true;
	}

	private static int StableHash(string? text)
	{
		if (text == null)
		{
			return 0;
		}
		int hash = 23;
		for (int i = 0; i < text.Length; i++)
		{
			hash = hash * 31 + text[i];
		}
		return hash;
	}

	private static bool OverridesActive(Type type)
	{
		if (!ActiveOverrideCache.TryGetValue(type, out bool overrides))
		{
			PropertyInfo? property = type.GetProperty("Active", BindingFlags.Public | BindingFlags.Instance);
			MethodInfo? getter = property?.GetGetMethod();
			overrides = getter != null && getter.DeclaringType != typeof(Gene);
			ActiveOverrideCache[type] = overrides;
		}
		return overrides;
	}

	public static bool IsRandomChosen(GeneDef? def)
	{
		if (def == null)
		{
			return false;
		}
		if (def.randomChosen)
		{
			return true;
		}
		if (def.biostatArc > 0 || def.biostatCpx != 0 || def.biostatMet != 0)
		{
			return false;
		}
		if (!def.hairColorOverride.HasValue && !def.skinColorBase.HasValue && !def.skinColorOverride.HasValue
			&& !def.bodyType.HasValue && def.forcedHeadTypes.NullOrEmpty()
			&& def.hairTagFilter == null && def.beardTagFilter == null)
		{
			return !def.renderNodeProperties.NullOrEmpty();
		}
		return true;
	}

	public static bool ConflictsWith(GeneDef? a, GeneDef? b)
	{
		if (a == null || b == null)
		{
			return false;
		}
		if (a == b)
		{
			return true;
		}
		if (a.exclusionTags != null && b.exclusionTags != null)
		{
			for (int i = 0; i < a.exclusionTags.Count; i++)
			{
				if (b.exclusionTags.Contains(a.exclusionTags[i]))
				{
					return true;
				}
			}
		}
		return false;
	}

	public static bool Overrides(GeneDef? gene, GeneDef? other, bool isXenogene, bool otherIsXenogene)
	{
		if (IsRandomChosen(gene) || IsRandomChosen(other) || !ConflictsWith(gene, other))
		{
			return false;
		}
		bool vanillaGeneWins;
		if (isXenogene == otherIsXenogene)
		{
			vanillaGeneWins = OrderIndex(gene!) <= OrderIndex(other!);
		}
		else
		{
			vanillaGeneWins = isXenogene;
		}
		// WVC OverOverridable 反向覆盖（反编译核对：Gene_OverOverridable.Notify_OverriddenBy，接口 IGeneUnoverridable）：
		// 无数值 tier / 层级字段；条件为机制开关开启、胜者未实现 IGeneUnoverridable、overrideTries < 100、双方冲突。
		// 满足时落败方解除自身覆盖并反向覆盖胜者；反向后胜者再回调落败方，但胜者非 IGeneUnoverridable，链止于一层。
		// 预览按同一两两规则复刻：落败方实现接口而胜者没有时，胜者反被压制。
		if (WvcCompat.ReverseOverrideActive())
		{
			GeneDef vanillaWinner = vanillaGeneWins ? gene! : other!;
			GeneDef vanillaLoser = vanillaGeneWins ? other! : gene!;
			if (WvcCompat.IsUnverridableDef(vanillaLoser) && !WvcCompat.IsUnverridableDef(vanillaWinner))
			{
				return !vanillaGeneWins;
			}
		}
		return vanillaGeneWins;
	}

	/// <summary>
	/// candidate 是否有可能在同一异种基因集合里压制 / 抵消 target：
	/// 两者必须冲突；任一方是 RandomChosen 时原版会随机挑选胜者，双方都有可能压制对方；
	/// 否则按原版 GenesInOrder 顺序，只有顺序不晚于 target 的一方会覆盖 target。
	/// </summary>
	public static bool CanSuppress(GeneDef? candidate, GeneDef? target)
	{
		if (candidate == null || target == null || candidate == target)
		{
			return false;
		}
		if (!ConflictsWith(candidate, target))
		{
			return false;
		}
		return SuppressesWhenConflicting(candidate, target);
	}

	/// <summary>
	/// 候选与目标已确定冲突（例如来自同一 exclusionTag 桶）时的判定，跳过重复的 <see cref="ConflictsWith"/>。
	/// </summary>
	internal static bool SuppressesWhenConflicting(GeneDef candidate, GeneDef target)
	{
		if (IsRandomChosen(candidate) || IsRandomChosen(target))
		{
			return true;
		}
		bool candidateWins = OrderIndex(candidate) <= OrderIndex(target);
		// WVC OverOverridable 反向覆盖：与 Overrides 同一口径，落败的不可覆盖基因会反压胜者（链止于一层，详见 Overrides 注释）。
		if (WvcCompat.ReverseOverrideActive())
		{
			GeneDef vanillaWinner = candidateWins ? candidate : target;
			GeneDef vanillaLoser = candidateWins ? target : candidate;
			if (WvcCompat.IsUnverridableDef(vanillaLoser) && !WvcCompat.IsUnverridableDef(vanillaWinner))
			{
				candidateWins = !candidateWins;
			}
		}
		return candidateWins;
	}

	private static int OrderIndex(GeneDef def)
	{
		EnsureGeneOrderIndex();
		if (geneOrderIndex!.TryGetValue(def, out int index))
		{
			return index;
		}
		// 可能是开发模式热重载 Defs 后出现的新 GeneDef 实例（旧字典里全是旧引用）。
		// 查不到时重建一次索引再查，避免新旧 def 都返回 -1 导致同类型冲突退化为“先加入者胜”。
		geneOrderIndex = null;
		EnsureGeneOrderIndex();
		return geneOrderIndex!.TryGetValue(def, out index) ? index : -1;
	}

	/// <summary>
	/// 复刻 GeneUtility.GenesInOrder：遍历所有 GeneDef
	/// 按 -displayPriorityInXenotype、displayCategory.label、displayOrderInCategory 排序。
	/// 自己建索引，避免触碰被补丁改写或缓存的原版静态列表。
	/// WVC hideXaGGenes=true 时，主包基因被 WVC 后置补丁从 GenesInOrder 过滤（原版 IndexOf 得 -1）；
	/// 我方同口径把这类基因记为 -1，其余可见基因按过滤后列表的紧凑位置排序。
	/// </summary>
	private static void EnsureGeneOrderIndex()
	{
		bool hideSnapshot = WvcCompat.HideGenesSettingActive();
		if (geneOrderIndex != null && geneOrderIndexHideSnapshot == hideSnapshot)
		{
			return;
		}
		List<OrderedGeneDef> ordered = new();
		List<GeneDef> allDefs = DefDatabase<GeneDef>.AllDefsListForReading;
		for (int i = 0; i < allDefs.Count; i++)
		{
			GeneDef def = allDefs[i];
			if (def != null && def.endogeneCategory != EndogeneCategory.Melanin)
			{
				ordered.Add(new OrderedGeneDef
				{
					def = def,
					priority = 0f - def.displayCategory.displayPriorityInXenotype,
					categoryLabel = def.displayCategory.label,
					order = def.displayOrderInCategory
				});
			}
		}
		ordered.Sort((x, y) =>
		{
			int compare = x.priority.CompareTo(y.priority);
			if (compare != 0)
			{
				return compare;
			}
			compare = x.categoryLabel.CompareTo(y.categoryLabel);
			if (compare != 0)
			{
				return compare;
			}
			return x.order.CompareTo(y.order);
		});
		Dictionary<GeneDef, int> index = new(ordered.Count);
		int visiblePos = 0;
		for (int i = 0; i < ordered.Count; i++)
		{
			GeneDef def = ordered[i].def;
			if (hideSnapshot && WvcCompat.IsMainPackGene(def))
			{
				index[def] = -1;
			}
			else
			{
				index[def] = visiblePos++;
			}
		}
		geneOrderIndex = index;
		geneOrderIndexHideSnapshot = hideSnapshot;
	}

	public static int AptitudeFor(GeneDef? def, SkillDef? skill)
	{
		if (def?.aptitudes == null || skill == null)
		{
			return 0;
		}
		int aptitude = 0;
		for (int i = 0; i < def.aptitudes.Count; i++)
		{
			if (def.aptitudes[i].skill == skill)
			{
				aptitude += def.aptitudes[i].level;
			}
		}
		return aptitude;
	}

	/// <summary>复刻 GeneDefWithType.NonOverriddenGenes（统一按 xenogene 标记处理）。</summary>
	public static List<GeneDef> NonOverriddenGenes(IReadOnlyList<GeneDef> genes, bool xenogene, List<GeneDef>? overriddenOut = null)
	{
		List<GeneDef> result = new();
		if (!ModsConfig.BiotechActive || genes.Count == 0)
		{
			return result;
		}
		// 原版 tmpOverriddenGenes 是 HashSet<GeneDefWithType>，同一定义只会被移除一次。
		List<GeneDef> overridden = new();
		HashSet<GeneDef> overriddenSeen = new();
		FillNonOverriddenGenes(genes, xenogene, result, overridden, overriddenSeen);
		overriddenOut?.AddRange(overridden);
		return result;
	}

	/// <summary>NonOverriddenGenes 的主体：写入调用方提供的缓冲区，避免热路径上重复分配集合。</summary>
	private static void FillNonOverriddenGenes(IReadOnlyList<GeneDef> genes, bool xenogene,
		List<GeneDef> result, List<GeneDef> overridden, HashSet<GeneDef> overriddenSeen)
	{
		for (int i = 0; i < genes.Count; i++)
		{
			if (IsRandomChosen(genes[i]))
			{
				continue;
			}
			for (int j = i + 1; j < genes.Count; j++)
			{
				if (IsRandomChosen(genes[j]) || !ConflictsWith(genes[i], genes[j]))
				{
					continue;
				}
				GeneDef loser = Overrides(genes[i], genes[j], xenogene, xenogene) ? genes[j] : genes[i];
				if (overriddenSeen.Add(loser))
				{
					overridden.Add(loser);
				}
			}
		}
		result.AddRange(genes);
		for (int i = 0; i < overridden.Count; i++)
		{
			result.Remove(overridden[i]);
		}
	}

	/// <summary>
	/// 复刻原版“随机生效”冲突关系：任意一对冲突基因中只要有一方是 RandomChosen，
	/// 原版就会在 Notify_GenesChanged → SelectGene 中随机选择生效者（而不是按 GenesInOrder 固定抑制）。
	/// 返回去重后的连通分量，供界面标注“随机生效冲突”。
	/// </summary>
	public static List<List<GeneDef>> FindRandomConflictGroups(IReadOnlyList<GeneDef> genes)
	{
		List<List<GeneDef>> groups = new();
		if (genes == null || genes.Count == 0)
		{
			return groups;
		}
		List<GeneDef> unique = new();
		HashSet<GeneDef> seen = new();
		for (int i = 0; i < genes.Count; i++)
		{
			GeneDef? def = genes[i];
			if (def != null && seen.Add(def))
			{
				unique.Add(def);
			}
		}
		int count = unique.Count;
		if (count < 2)
		{
			return groups;
		}
		int[] parent = new int[count];
		for (int i = 0; i < count; i++)
		{
			parent[i] = i;
		}
		int Find(int x)
		{
			while (parent[x] != x)
			{
				parent[x] = parent[parent[x]];
				x = parent[x];
			}
			return x;
		}
		void Union(int a, int b)
		{
			int ra = Find(a);
			int rb = Find(b);
			if (ra != rb)
			{
				parent[rb] = ra;
			}
		}
		for (int i = 0; i < count; i++)
		{
			for (int j = i + 1; j < count; j++)
			{
				if ((IsRandomChosen(unique[i]) || IsRandomChosen(unique[j])) && ConflictsWith(unique[i], unique[j]))
				{
					Union(i, j);
				}
			}
		}
		Dictionary<int, List<GeneDef>> components = new();
		for (int i = 0; i < count; i++)
		{
			int root = Find(i);
			if (!components.TryGetValue(root, out List<GeneDef>? list))
			{
				list = new List<GeneDef>();
				components[root] = list;
			}
			list.Add(unique[i]);
		}
		foreach (KeyValuePair<int, List<GeneDef>> pair in components)
		{
			if (pair.Value.Count >= 2)
			{
				SortGeneDefs(pair.Value);
				groups.Add(pair.Value);
			}
		}
		return groups;
	}

	public static void GetGeneSetBiostats(GeneSet? set, out int complexity, out int metabolism, out int archites)
	{
		GetGeneListBiostats(set?.GenesListForReading, out complexity, out metabolism, out archites);
	}

	internal static void GetGeneSetBiostats(GeneSet? set, BiostatScratch? scratch, out int complexity, out int metabolism, out int archites)
	{
		GetGeneListBiostats(set?.GenesListForReading, scratch, out complexity, out metabolism, out archites);
	}

	/// <summary>
	/// <see cref="GetGeneListBiostats"/> 的可复用缓冲区：同一线程内顺序使用，调用前会自行 Clear。
	/// 供遍历大量基因包的循环（如装配器视图重建）复用它，避免每个基因包都新分配集合。
	/// </summary>
	internal sealed class BiostatScratch
	{
		public readonly List<GeneDef> Unique = new();

		public readonly HashSet<GeneDef> Seen = new();

		public readonly List<GeneDef> Active = new();

		public readonly List<GeneDef> Overridden = new();

		public readonly HashSet<GeneDef> OverriddenSeen = new();

		public void Clear()
		{
			Unique.Clear();
			Seen.Clear();
			Active.Clear();
			Overridden.Clear();
			OverriddenSeen.Clear();
		}
	}

	/// <summary>按最终 Xenogerm 的 GeneSet 口径计算：先按首次出现去重，再走 NonOverriddenGenes 累加。</summary>
	public static void GetGeneListBiostats(IReadOnlyList<GeneDef>? genes, out int complexity, out int metabolism, out int archites)
	{
		GetGeneListBiostats(genes, scratch: null, out complexity, out metabolism, out archites);
	}

	/// <summary>
	/// 带可复用缓冲区的重载（<paramref name="scratch"/> 为 null 时按需新建）。
	/// 单基因 / 去重后仅剩单个基因的常见情形直接累加，跳过去重集合与两两冲突判断。
	/// </summary>
	internal static void GetGeneListBiostats(IReadOnlyList<GeneDef>? genes, BiostatScratch? scratch, out int complexity, out int metabolism, out int archites)
	{
		complexity = 0;
		metabolism = 0;
		archites = 0;
		if (genes == null || genes.Count == 0)
		{
			return;
		}
		// 与 NonOverriddenGenes 一致：未启用 Biotech 时该口径统计为 0。
		if (!ModsConfig.BiotechActive)
		{
			return;
		}
		if (genes.Count == 1)
		{
			AddBiostats(genes[0], ref complexity, ref metabolism, ref archites);
			return;
		}
		BiostatScratch s = scratch ?? new BiostatScratch();
		s.Clear();
		for (int i = 0; i < genes.Count; i++)
		{
			GeneDef? gene = genes[i];
			if (gene != null && s.Seen.Add(gene))
			{
				s.Unique.Add(gene);
			}
		}
		if (s.Unique.Count == 0)
		{
			return;
		}
		if (s.Unique.Count == 1)
		{
			AddBiostats(s.Unique[0], ref complexity, ref metabolism, ref archites);
			return;
		}
		FillNonOverriddenGenes(s.Unique, xenogene: true, s.Active, s.Overridden, s.OverriddenSeen);
		for (int i = 0; i < s.Active.Count; i++)
		{
			AddBiostats(s.Active[i], ref complexity, ref metabolism, ref archites);
		}
	}

	private static void AddBiostats(GeneDef? def, ref int complexity, ref int metabolism, ref int archites)
	{
		if (def != null)
		{
			complexity += def.biostatCpx;
			metabolism += def.biostatMet;
			archites += def.biostatArc;
		}
	}

	/// <summary>合并多个基因包的 GenesListForReading 后按最终 Xenogerm 口径统一计算，避免跨包重复/冲突被重复累加。</summary>
	public static void GetGeneSetsBiostats(IReadOnlyList<GeneSet>? sets, out int complexity, out int metabolism, out int archites)
	{
		complexity = 0;
		metabolism = 0;
		archites = 0;
		if (sets == null || sets.Count == 0)
		{
			return;
		}
		List<GeneDef> merged = new();
		for (int i = 0; i < sets.Count; i++)
		{
			GeneSet? set = sets[i];
			if (set == null)
			{
				continue;
			}
			List<GeneDef>? genes = set.GenesListForReading;
			if (genes == null)
			{
				continue;
			}
			for (int j = 0; j < genes.Count; j++)
			{
				GeneDef? gene = genes[j];
				if (gene != null)
				{
					merged.Add(gene);
				}
			}
		}
		GetGeneListBiostats(merged, out complexity, out metabolism, out archites);
	}

	/// <summary>复刻 List&lt;Gene&gt;.SortGenes，但不调用被补丁可能拦截的 Gene.Active。</summary>
	public static void SortGenes(List<Gene> genes, Pawn? pawn)
	{
		genes.Sort((a, b) =>
		{
			bool activeA = IsActive(a, pawn);
			bool activeB = IsActive(b, pawn);
			if (activeA != activeB)
			{
				return activeA ? -1 : 1;
			}
			int compare = CompareCategoryPriority(a?.def, b?.def);
			if (compare != 0)
			{
				return compare;
			}
			compare = (a?.def?.displayOrderInCategory ?? 0f).CompareTo(b?.def?.displayOrderInCategory ?? 0f);
			if (compare != 0)
			{
				return compare;
			}
			compare = string.Compare(a?.def?.label ?? string.Empty, b?.def?.label ?? string.Empty, StringComparison.Ordinal);
			if (compare != 0)
			{
				return compare;
			}
			return string.Compare(a?.def?.defName ?? string.Empty, b?.def?.defName ?? string.Empty, StringComparison.Ordinal);
		});
	}

	/// <summary>复刻 GeneUtility.SortGeneDefs，纯排序，不经过原版扩展方法。</summary>
	public static void SortGeneDefs(List<GeneDef> genes)
	{
		genes.Sort(CompareGeneDefs);
	}

	/// <summary>
	/// 原版 GeneUtility.SortGeneDefs 的比较器（用于 GeneSet 展示顺序）：
	/// 先按 -displayPriorityInXenotype，再按 displayOrderInCategory，最后按 label。
	/// </summary>
	public static int CompareGeneDefs(GeneDef? a, GeneDef? b)
	{
		int compare = CompareCategoryPriority(a, b);
		if (compare != 0)
		{
			return compare;
		}
		compare = (a?.displayOrderInCategory ?? 0f).CompareTo(b?.displayOrderInCategory ?? 0f);
		if (compare != 0)
		{
			return compare;
		}
		compare = (a?.label ?? string.Empty).CompareTo(b?.label ?? string.Empty);
		if (compare != 0)
		{
			return compare;
		}
		// 标签相同（如多个第三方基因共用标签 / 默认名）时用 defName 兜底，保证排序稳定。
		return string.Compare(a?.defName ?? string.Empty, b?.defName ?? string.Empty, StringComparison.Ordinal);
	}

	/// <summary>
	/// 原版 GeneUtility.SortGenes 的展示顺序（用于 Pawn 的系谱 / 异种基因列表）：
	/// 生效基因在前、未生效基因在后，再按 -displayPriorityInXenotype 与 displayOrderInCategory 排序。
	/// </summary>
	public static int CompareGeneDisplayOrder(bool activeA, GeneDef? a, bool activeB, GeneDef? b)
	{
		if (activeA != activeB)
		{
			return activeA ? -1 : 1;
		}
		int compare = CompareCategoryPriority(a, b);
		if (compare != 0)
		{
			return compare;
		}
		compare = (a?.displayOrderInCategory ?? 0f).CompareTo(b?.displayOrderInCategory ?? 0f);
		if (compare != 0)
		{
			return compare;
		}
		compare = string.Compare(a?.label ?? string.Empty, b?.label ?? string.Empty, StringComparison.Ordinal);
		if (compare != 0)
		{
			return compare;
		}
		return string.Compare(a?.defName ?? string.Empty, b?.defName ?? string.Empty, StringComparison.Ordinal);
	}

	public static int CompareCategoryPriority(GeneDef? a, GeneDef? b)
	{
		float priorityA = 0f - (a?.displayCategory?.displayPriorityInXenotype ?? 0f);
		float priorityB = 0f - (b?.displayCategory?.displayPriorityInXenotype ?? 0f);
		return priorityA.CompareTo(priorityB);
	}
}