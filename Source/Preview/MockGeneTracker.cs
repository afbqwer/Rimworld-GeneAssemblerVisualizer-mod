using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 预览用的“假”基因追踪器。与原版 Pawn_GeneTracker 不同，这里只做纯数据模拟：
/// 不申请全局唯一 ID（GeneMaker.MakeGene 会消耗 UniqueIDsManager），
/// 也不调用 Gene.PostMake / PostAdd / PostRemove / OverrideBy——这些方法（或被 Harmony 补丁挂上的
/// 后置逻辑）会作用到真实 Pawn 上：例如 VEF 给 Gene.OverrideBy 打了补丁，OverrideBy(null) 会调用
/// GeneUtils.ApplyGeneEffects 给真 pawn 加 hediff / 能力，OverrideBy(other) 则会移除这些 hediff / 能力；
/// 原版 Gene_ChemicalDependency 的 PostAdd/PostRemove 也会反复添加/移除健康状态。覆盖关系因此直接写字段。
///
/// 本类按原版 Pawn_GeneTracker 的真实流程逐个基因模拟：
/// AddGene → CheckForOverrides → Notify_GenesChanged（SelectGene / OverrideAllConflicting），
/// RemoveGene → CheckForOverrides → Notify_GenesChanged。
/// 原版 SelectGene 里用 Rand 随机挑选，这里取候选池中的第一个作为“一种可能结果”，并把多候选池记录到
/// <see cref="RandomChoices"/>，由界面标注为“随机生效冲突”；每个结果都对应游戏里确实可能发生的情况。
/// </summary>
internal enum GeneOperationKind
{
	Add,
	Remove
}

/// <summary>模拟中实际发生的基因加入 / 移除事件，按原版流程顺序记录，供兴趣结算重放。</summary>
internal readonly struct GeneOperation
{
	public readonly GeneOperationKind Kind;

	public readonly Gene Gene;

	public readonly bool Xenogene;

	public GeneOperation(GeneOperationKind kind, Gene gene, bool xenogene)
	{
		Kind = kind;
		Gene = gene;
		Xenogene = xenogene;
	}
}

public class MockGeneTracker
{
	public Pawn? pawn;

	/// <summary>
	/// 没有 Pawn 上下文（汇总模式）时用于 HAR 基因门禁的种族；有 pawn 时以 pawn.def 为准。
	/// </summary>
	public ThingDef? gateRace;

	/// <summary>本次模拟中被种族基因限制（HAR CanHaveGene）拒绝、未能加入的基因（按首次出现去重）。</summary>
	public readonly List<GeneDef> RejectedGenes = new();

	/// <summary>基因重建时因目标已拥有同名系谱基因而被原版 HasEndogene 去重跳过的基因（按首次出现去重）。</summary>
	public readonly HashSet<GeneDef> SkippedExistingEndogenes = new();

	private List<Gene> xenogenes = new();

	private List<Gene> endogenes = new();

	private List<Gene>? cachedGenes;

	/// <summary>原版 SelectGene 出现多候选时的候选池记录（预览只取了其中一个候选）。</summary>
	internal readonly List<RandomConflictGroup> RandomChoices = new();

	/// <summary>模拟中实际发生的基因加入 / 移除顺序，用于复刻原版兴趣的逐事件结算。</summary>
	internal readonly List<GeneOperation> Operations = new();

	public List<Gene> GenesListForReading
	{
		get
		{
			if (cachedGenes == null)
			{
				cachedGenes = new List<Gene>(xenogenes.Count + endogenes.Count);
				cachedGenes.AddRange(xenogenes);
				cachedGenes.AddRange(endogenes);
			}
			return cachedGenes;
		}
	}

	public List<Gene> Xenogenes => xenogenes;

	public List<Gene> Endogenes => endogenes;

	public MockGeneTracker()
	{
	}

	public MockGeneTracker(Pawn? pawn)
	{
		this.pawn = pawn;
	}

	public bool HasEndogene(GeneDef geneDef)
	{
		for (int i = 0; i < endogenes.Count; i++)
		{
			if (endogenes[i].def == geneDef)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>模拟集内是否已存在指定基因定义（系谱 / 异种均查）。</summary>
	public bool HasGeneDef(GeneDef geneDef)
	{
		for (int i = 0; i < endogenes.Count; i++)
		{
			if (endogenes[i].def == geneDef)
			{
				return true;
			}
		}
		for (int i = 0; i < xenogenes.Count; i++)
		{
			if (xenogenes[i].def == geneDef)
			{
				return true;
			}
		}
		return false;
	}

	public bool IsXenogene(Gene gene)
	{
		return xenogenes.Contains(gene);
	}

	/// <summary>
	/// 按原版 Pawn_GeneTracker 的当前状态克隆一份模拟用基因列表（包括现有的异种基因与覆盖关系），
	/// 之后由调用方模拟 ClearXenogenes / SetXenotype / AddGene。所有写入都发生在克隆出的假 Gene 上。
	/// </summary>
	public void LoadFromPawn(Pawn source)
	{
		xenogenes.Clear();
		endogenes.Clear();
		cachedGenes = null;
		RandomChoices.Clear();
		Operations.Clear();
		RejectedGenes.Clear();
		SkippedExistingEndogenes.Clear();
		Pawn_GeneTracker? tracker = source?.genes;
		if (tracker == null)
		{
			return;
		}

		Dictionary<Gene, Gene> map = new();
		Dictionary<Gene, Gene?> detachedOverriders = new();
		List<Gene> sourceXenogenes = tracker.Xenogenes;
		for (int i = 0; i < sourceXenogenes.Count; i++)
		{
			Gene? sourceGene = sourceXenogenes[i];
			if (sourceGene?.def == null)
			{
				continue;
			}
			Gene? mock = CreateDetachedGene(sourceGene.def);
			if (mock != null)
			{
				// 原版 DropAll 基因移除时依赖加入时记录的 passionPreAdd；成长时刻等也会更新它，必须原样带入模拟。
				mock.passionPreAdd = sourceGene.passionPreAdd;
				xenogenes.Add(mock);
				map[sourceGene] = mock;
			}
		}
		List<Gene> sourceEndogenes = tracker.Endogenes;
		for (int i = 0; i < sourceEndogenes.Count; i++)
		{
			Gene? sourceGene = sourceEndogenes[i];
			if (sourceGene?.def == null)
			{
				continue;
			}
			Gene? mock = CreateDetachedGene(sourceGene.def);
			if (mock != null)
			{
				mock.passionPreAdd = sourceGene.passionPreAdd;
				endogenes.Add(mock);
				map[sourceGene] = mock;
			}
		}

		// 还原当前覆盖关系（按对象引用映射到假基因；指向已不在列表中的基因时也保留一个 detached 引用）。
		foreach (KeyValuePair<Gene, Gene> pair in map)
		{
			Gene? overrider = pair.Key.overriddenByGene;
			if (overrider == null)
			{
				continue;
			}
			if (!map.TryGetValue(overrider, out Gene? mockOverrider))
			{
				if (!detachedOverriders.TryGetValue(overrider, out mockOverrider))
				{
					mockOverrider = overrider.def == null ? null : CreateDetachedGene(overrider.def);
					detachedOverriders[overrider] = mockOverrider;
				}
			}
			if (mockOverrider != null)
			{
				pair.Value.overriddenByGene = mockOverrider;
			}
		}
	}

	// 已确认无法实例化的基因类型；失败结果按 Type 缓存，避免每帧重复抛异常 / 重复报错。
	private static readonly HashSet<Type> FailedGeneTypes = new();

	/// <summary>读档 / 换图时清空进程级缓存（无法实例化的基因类型重新尝试）。</summary>
	public static void ClearCaches()
	{
		FailedGeneTypes.Clear();
	}

	/// <summary>只构造对象并绑定 def / pawn，不走 GeneMaker（不取 ID）也不触发 PostMake。</summary>
	private Gene? CreateDetachedGene(GeneDef geneDef)
	{
		Type geneType = geneDef.geneClass ?? typeof(Gene);
		Gene? gene = null;
		if (!FailedGeneTypes.Contains(geneType))
		{
			try
			{
				gene = Activator.CreateInstance(geneType) as Gene;
			}
			catch (Exception ex)
			{
				FailedGeneTypes.Add(geneType);
				// 错误 Once 键用类型全名的稳定 FNV-1a 哈希，不再依赖 Type.GetHashCode()。
				Log.ErrorOnce($"[AsqGeneAssemblerPreview] 预览模拟无法实例化 {geneType}: {ex.Message}", StableNameHash(geneType.FullName));
			}
		}
		gene ??= new Gene();
		gene.def = geneDef;
		gene.pawn = pawn;
		return gene;
	}

	/// <summary>对类型全名做 FNV-1a 哈希，得到进程内稳定的整数键。</summary>
	private static int StableNameHash(string? name)
	{
		uint hash = 2166136261u;
		if (name != null)
		{
			for (int i = 0; i < name.Length; i++)
			{
				hash ^= name[i];
				hash *= 16777619u;
			}
		}
		return unchecked((int)hash);
	}

	/// <summary>按原版 AddGene 流程加入一枚假基因：入列 → CheckForOverrides → Notify_GenesChanged。</summary>
	public Gene? AddGene(GeneDef geneDef, bool xenogene)
	{
		if (geneDef == null)
		{
			return null;
		}
		if (xenogene && !ModLister.BiotechInstalled)
		{
			return null;
		}
		// 原版 AddGene(GeneDef, bool) 顺序：先查系谱重复（HasEndogene），再 MakeGene → 私有 AddGene（HAR 前缀挂在这里）。
		if (!xenogene && HasEndogene(geneDef))
		{
			SkippedExistingEndogenes.Add(geneDef);
			return null;
		}
		// HAR：镜像 Pawn_GeneTracker.AddGene 前缀 RaceRestrictionSettings.CanHaveGene 的种族基因限制。
		// 被拒绝的基因不入列，但要记进 RejectedGenes，供预览界面显示“该种族无法接受”。
		ThingDef? race = pawn?.def ?? gateRace;
		if (race != null && !HarCompat.CanHaveGene(race, geneDef, xenogene))
		{
			if (!RejectedGenes.Contains(geneDef))
			{
				RejectedGenes.Add(geneDef);
			}
			return null;
		}
		Gene? gene = CreateDetachedGene(geneDef);
		if (gene == null)
		{
			return null;
		}
		if (xenogene)
		{
			xenogenes.Add(gene);
		}
		else
		{
			endogenes.Add(gene);
		}
		cachedGenes = null;
		// 注意：这里刻意不调用 gene.PostAdd()，也不调用 Gene.OverrideBy；Gene.Active 仅由 PreviewGeneRules.IsActive 按需读取。
		if (ModLister.BiotechInstalled)
		{
			CheckForOverrides();
		}
		Operations.Add(new GeneOperation(GeneOperationKind.Add, gene, xenogene));
		NotifyGenesChanged(geneDef);
		return gene;
	}

	/// <summary>按原版 RemoveGene 的覆盖相关流程移除假基因：出列 → CheckForOverrides → Notify_GenesChanged。</summary>
	public void RemoveGene(Gene gene)
	{
		if (gene == null)
		{
			return;
		}
		bool removed = xenogenes.Remove(gene);
		bool removedFromXenogene = removed;
		if (!removed)
		{
			removed = endogenes.Remove(gene);
		}
		if (!removed)
		{
			return;
		}
		cachedGenes = null;
		if (ModLister.BiotechInstalled)
		{
			CheckForOverrides();
		}
		Operations.Add(new GeneOperation(GeneOperationKind.Remove, gene, removedFromXenogene));
		NotifyGenesChanged(gene.def);
	}

	public void ClearXenogenes()
	{
		for (int i = xenogenes.Count - 1; i >= 0; i--)
		{
			RemoveGene(xenogenes[i]);
		}
	}

	/// <summary>复刻 Pawn_GeneTracker.CheckForOverrides：先清除非 RandomChosen 基因的覆盖，再两两结算冲突。</summary>
	public void CheckForOverrides()
	{
		List<Gene> genes = GenesListForReading;
		for (int i = 0; i < genes.Count; i++)
		{
			Gene gene = genes[i];
			if (!PreviewGeneRules.IsRandomChosen(gene.def))
			{
				// BS-03：保留指向 BS DummyGene 占位的覆盖（前置 / 条件未满足），不要洗掉；
				// 后续真实冲突结算仍会正常覆盖它。BS 的前置 / 条件判定在模拟后基因集上不重算（已知限制）。
				if (!BsCompat.IsBsDummyOverride(gene))
				{
					SetOverridden(gene, null);
				}
			}
		}
		for (int i = 0; i < genes.Count; i++)
		{
			if (PreviewGeneRules.IsRandomChosen(genes[i].def))
			{
				continue;
			}
			for (int j = i + 1; j < genes.Count; j++)
			{
				GeneDef defI = genes[i].def;
				GeneDef defJ = genes[j].def;
				if (PreviewGeneRules.IsRandomChosen(defJ))
				{
					continue;
				}
				if (!PreviewGeneRules.ConflictsWith(defI, defJ))
				{
					continue;
				}
				if (PreviewGeneRules.Overrides(defI, defJ, IsXenogene(genes[i]), IsXenogene(genes[j])))
				{
					SetOverridden(genes[j], genes[i]);
				}
				else
				{
					SetOverridden(genes[i], genes[j]);
				}
			}
		}
	}

	/// <summary>
	/// 复刻 Pawn_GeneTracker.Notify_GenesChanged 中会改变覆盖关系的部分。
	/// 只做纯数据判断与字段写入，不碰真实 pawn 的外观 / 需求 / 技能缓存。
	/// </summary>
	private void NotifyGenesChanged(GeneDef addedOrRemovedGene)
	{
		if (addedOrRemovedGene == null)
		{
			return;
		}
		if (ModLister.BiotechInstalled && addedOrRemovedGene.skinIsHairColor)
		{
			Gene? chosen = SelectGene(g => g.def.skinIsHairColor);
			if (chosen != null)
			{
				OverrideAllConflicting(chosen);
			}
		}
		if (addedOrRemovedGene.hairColorOverride.HasValue)
		{
			Gene? chosen = SelectGene(g => g.def.hairColorOverride.HasValue);
			if (chosen != null)
			{
				OverrideAllConflicting(chosen);
			}
		}
		if (addedOrRemovedGene.skinColorBase.HasValue)
		{
			Gene? chosen = SelectGene(g => g.def.skinColorBase.HasValue);
			if (chosen != null)
			{
				OverrideAllConflicting(chosen);
			}
		}
		if (!ModLister.BiotechInstalled)
		{
			return;
		}
		if (addedOrRemovedGene.skinColorOverride.HasValue)
		{
			Gene? chosen = SelectGene(g => g.def.skinColorOverride.HasValue);
			if (chosen != null)
			{
				OverrideAllConflicting(chosen);
			}
		}
		if (addedOrRemovedGene.bodyType.HasValue && !(pawn?.DevelopmentalStage.Juvenile() ?? false))
		{
			Gene? chosen = SelectGene(g => g.def.bodyType.HasValue);
			if (chosen != null)
			{
				OverrideAllConflicting(chosen);
			}
		}
		if (!addedOrRemovedGene.forcedHeadTypes.NullOrEmpty())
		{
			Gene? chosen = SelectGene(g => !g.def.forcedHeadTypes.NullOrEmpty());
			if (chosen != null)
			{
				OverrideAllConflicting(chosen);
			}
		}
		if (addedOrRemovedGene.fur != null)
		{
			Gene? chosen = SelectGene(g => g.def.fur != null);
			if (chosen != null)
			{
				OverrideAllConflicting(chosen);
			}
		}
		if (PreviewGeneRules.IsRandomChosen(addedOrRemovedGene))
		{
			Gene? chosen = SelectGene(g => SimulatedActive(g) && PreviewGeneRules.ConflictsWith(g.def, addedOrRemovedGene));
			if (chosen != null)
			{
				OverrideAllConflicting(chosen);
			}
		}
	}

	/// <summary>
	/// 复刻原版 SelectGene 的纯数据版本：
	/// 先对所有 (Active || Overridden) 且满足条件的基因解除覆盖并收集候选，
	/// 候选中有异种基因时只从异种基因中选，否则从全部候选中选。
	/// 原版这里用 TryRandomElement 随机挑选；预览取候选池第一个作为代表结果，并在候选 &gt; 1 时记录随机冲突。
	/// </summary>
	private Gene? SelectGene(Predicate<Gene> validator)
	{
		List<Gene> genes = GenesListForReading;
		List<Gene> candidates = new();
		for (int i = 0; i < genes.Count; i++)
		{
			Gene gene = genes[i];
			if ((SimulatedActive(gene) || gene.overriddenByGene != null) && validator(gene))
			{
				// 原版调用 gene.OverrideBy(null)；这里直接清字段，避免触发外部 Harmony 补丁的副作用。
				SetOverridden(gene, null);
				candidates.Add(gene);
			}
		}
		if (candidates.Count == 0)
		{
			return null;
		}
		List<Gene> xenoCandidates = new();
		for (int i = 0; i < candidates.Count; i++)
		{
			if (IsXenogene(candidates[i]))
			{
				xenoCandidates.Add(candidates[i]);
			}
		}
		List<Gene> pool = xenoCandidates.Count > 0 ? xenoCandidates : candidates;
		Gene chosen = pool[0];
		if (pool.Count > 1)
		{
			RecordRandomChoice(pool, chosen);
		}
		return chosen;
	}

	/// <summary>复刻原版 OverrideAllConflicting：仅 RandomChosen 基因会覆盖所有与它冲突的基因。</summary>
	private void OverrideAllConflicting(Gene gene)
	{
		if (!ModLister.BiotechInstalled || gene?.def == null || !PreviewGeneRules.IsRandomChosen(gene.def))
		{
			return;
		}
		SetOverridden(gene, null);
		List<Gene> genes = GenesListForReading;
		for (int i = 0; i < genes.Count; i++)
		{
			Gene other = genes[i];
			if (other != gene && PreviewGeneRules.ConflictsWith(other.def, gene.def))
			{
				SetOverridden(other, gene);
			}
		}
	}

	private void RecordRandomChoice(List<Gene> pool, Gene chosen)
	{
		List<GeneDef> defs = new();
		HashSet<GeneDef> seen = new();
		for (int i = 0; i < pool.Count; i++)
		{
			GeneDef? def = pool[i]?.def;
			if (def != null && seen.Add(def))
			{
				defs.Add(def);
			}
		}
		if (defs.Count <= 1)
		{
			return;
		}
		RandomChoices.Add(new RandomConflictGroup
		{
			Candidates = defs,
			Chosen = chosen?.def
		});
	}

	/// <summary>
	/// 复制当前模拟基因列表并改写指定随机冲突组的生效者（仅供外形预览影子 Pawn 使用）：
	/// 选中的候选解除覆盖，同组其它候选与和它冲突的基因改为被它覆盖。
	/// </summary>
	public MockGeneTracker CloneWithRandomChoices(IReadOnlyList<RandomConflictGroup>? groups, IReadOnlyDictionary<int, GeneDef> chosenByGroup)
	{
		MockGeneTracker copy = new(pawn) { gateRace = gateRace };
		Dictionary<Gene, Gene> map = new();
		for (int i = 0; i < xenogenes.Count; i++)
		{
			Gene source = xenogenes[i];
			if (source?.def == null)
			{
				continue;
			}
			Gene? clone = copy.CreateDetachedGene(source.def);
			if (clone == null)
			{
				continue;
			}
			clone.passionPreAdd = source.passionPreAdd;
			copy.xenogenes.Add(clone);
			map[source] = clone;
		}
		for (int i = 0; i < endogenes.Count; i++)
		{
			Gene source = endogenes[i];
			if (source?.def == null)
			{
				continue;
			}
			Gene? clone = copy.CreateDetachedGene(source.def);
			if (clone == null)
			{
				continue;
			}
			clone.passionPreAdd = source.passionPreAdd;
			copy.endogenes.Add(clone);
			map[source] = clone;
		}
		Dictionary<Gene, Gene?> detached = new();
		foreach (KeyValuePair<Gene, Gene> pair in map)
		{
			Gene? overrider = pair.Key.overriddenByGene;
			if (overrider == null)
			{
				continue;
			}
			Gene? clonedOverrider;
			if (!map.TryGetValue(overrider, out clonedOverrider))
			{
				if (!detached.TryGetValue(overrider, out clonedOverrider))
				{
					clonedOverrider = overrider.def != null ? copy.CreateDetachedGene(overrider.def) : null;
					detached[overrider] = clonedOverrider;
				}
			}
			if (clonedOverrider != null)
			{
				pair.Value.overriddenByGene = clonedOverrider;
			}
		}
		if (groups != null && chosenByGroup != null && chosenByGroup.Count > 0)
		{
			List<Gene> all = copy.GenesListForReading;
			foreach (KeyValuePair<int, GeneDef> pair in chosenByGroup)
			{
				if (pair.Key < 0 || pair.Key >= groups.Count)
				{
					continue;
				}
				RandomConflictGroup? group = groups[pair.Key];
				GeneDef? chosenDef = pair.Value;
				if (group?.Candidates == null || chosenDef == null)
				{
					continue;
				}
				Gene? chosen = null;
				for (int i = 0; i < all.Count; i++)
				{
					if (all[i]?.def == chosenDef)
					{
						chosen = all[i];
						break;
					}
				}
				if (chosen == null)
				{
					continue;
				}
				chosen.overriddenByGene = null;
				for (int i = 0; i < all.Count; i++)
				{
					Gene gene = all[i];
					if (gene == null || gene == chosen || gene.def == null)
					{
						continue;
					}
					bool isMember = group.Candidates.Contains(gene.def);
					bool conflicts = PreviewGeneRules.ConflictsWith(gene.def, chosenDef);
					if (isMember || conflicts)
					{
						gene.overriddenByGene = chosen;
					}
					else if (gene.overriddenByGene?.def != null && group.Candidates.Contains(gene.overriddenByGene.def))
					{
						// 原本被落选候选覆盖、但不与新冠军冲突的基因恢复生效。
						gene.overriddenByGene = null;
					}
				}
			}
		}
		return copy;
	}

	private bool SimulatedActive(Gene gene)
	{
		return PreviewGeneRules.IsActive(gene, pawn, this);
	}

	/// <summary>对应原版 Gene.OverrideBy：只在 Biotech DLC 启用时写覆盖字段（不调用任何有副作用的方法）。</summary>
	private static void SetOverridden(Gene gene, Gene? overrider)
	{
		if (ModsConfig.BiotechActive)
		{
			gene.overriddenByGene = overrider;
		}
	}
}