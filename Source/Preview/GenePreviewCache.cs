using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 基因预览的单槽缓存，由所属窗口的 <see cref="GenePreviewState"/> 持有（随窗口实例创建、随窗口关闭释放）。
/// 每帧会多次进入 OnGUI。这里把“读取选中的基因包 → 模拟 → 派生数据”的结果按
/// （预览对象，选中基因列表）缓存，内容没变就直接复用，不再每个事件重跑模拟。
/// 不跨窗口共享，也不再使用静态缓存，避免多个窗口同帧交替请求时互相覆盖。
/// </summary>
internal sealed class GenePreviewCache
{
	private readonly List<GeneDef> scratchSelected = new();

	private readonly List<GeneDef> cachedSelected = new();

	/// <summary>基因农场增量预览：待移除 / 待追加系谱基因的暂存与缓存副本。</summary>
	private readonly List<GeneDef> scratchFarmRemoved = new();

	private readonly List<GeneDef> scratchFarmAdded = new();

	private readonly List<GeneDef> cachedFarmRemoved = new();

	private readonly List<GeneDef> cachedFarmAdded = new();

	private bool cachedIsFarmDelta;

	private readonly GenePreviewSnapshot empty =
		new(null, new GeneSimulationResult());

	private Pawn? cachedPawn;

	private GenePreviewSnapshot? cachedSnapshot;

	/// <summary>缓存时 pawn 当前基因的指纹；打开期间 pawn 基因变化时用于判过期。</summary>
	private int cachedPawnFingerprint;

	/// <summary>缓存时空列表按“真的植入空胚芽（清空异种基因）”处理还是“无操作”处理。</summary>
	private bool cachedEmptySelectionClearsXenogenes;

	/// <summary>人物基因指纹的同帧缓存；多个 OnGUI 事件与多个取快照入口共享一次扫描。</summary>
	private Pawn? cachedFingerprintPawn;

	private int cachedFingerprintFrame = -1;

	private int cachedFingerprint;

	/// <summary>装配器模式：从装配器对话框的当前选择取基因列表；空选择只是初始状态，不改变目标当前基因。</summary>
	public GenePreviewSnapshot GetSnapshot(Pawn? pawn, Dialog_CreateXenogerm? dialog)
	{
		if (pawn == null || !GeneAssemblerUtil.IsValidOnCurrentMap(pawn))
		{
			Invalidate();
			return empty;
		}

		scratchSelected.Clear();
		if (dialog != null && GeneAssemblerDialogAccess.IsAvailable)
		{
			GeneAssemblerDialogAccess.AppendSelectedGenes(dialog, scratchSelected);
		}
		return GetSnapshotCore(pawn, emptySelectionClearsXenogenes: false);
	}

	/// <summary>
	/// 植入预览 / 模板预览模式：按“目标人物 + 传入基因列表”取快照，不依赖装配器对话框。
	/// <paramref name="emptySelectionClearsXenogenes"/> 仅在植入预览（空列表代表真的植入空胚芽）时为 true；
	/// 模板预览的空列表只是初始状态，保持目标当前基因。
	/// </summary>
	public GenePreviewSnapshot GetSnapshot(Pawn? pawn, IReadOnlyList<GeneDef>? incomingGenes, bool emptySelectionClearsXenogenes)
	{
		if (pawn == null || !GeneAssemblerUtil.IsValidOnCurrentMap(pawn))
		{
			Invalidate();
			return empty;
		}

		scratchSelected.Clear();
		if (incomingGenes != null)
		{
			for (int i = 0; i < incomingGenes.Count; i++)
			{
				GeneDef? gene = incomingGenes[i];
				if (gene != null)
				{
					scratchSelected.Add(gene);
				}
			}
		}
		return GetSnapshotCore(pawn, emptySelectionClearsXenogenes);
	}

	/// <summary>
	/// 基因农场增量预览（基因窃取 = 移除；基因重建 = 追加系谱基因）。
	/// 目标人物可能被停滞仓等容器持有（已 DeSpawn、不在当前地图），使用专门的容器感知有效性判断。
	/// </summary>
	public GenePreviewSnapshot GetFarmDeltaSnapshot(Pawn? pawn, IReadOnlyList<GeneDef>? removedGenes, IReadOnlyList<GeneDef>? addedGenes)
	{
		if (!IsValidFarmPawn(pawn) || pawn == null)
		{
			Invalidate();
			return empty;
		}

		scratchFarmRemoved.Clear();
		if (removedGenes != null)
		{
			for (int i = 0; i < removedGenes.Count; i++)
			{
				GeneDef? gene = removedGenes[i];
				if (gene != null)
				{
					scratchFarmRemoved.Add(gene);
				}
			}
		}
		scratchFarmAdded.Clear();
		if (addedGenes != null)
		{
			for (int i = 0; i < addedGenes.Count; i++)
			{
				GeneDef? gene = addedGenes[i];
				if (gene != null)
				{
					scratchFarmAdded.Add(gene);
				}
			}
		}
		return GetFarmDeltaSnapshotCore(pawn);
	}

	/// <summary>
	/// 基因农场预览目标有效性：允许当前地图上已生成的人物，或当前地图上某建筑 / 物品容器中持有的已 DeSpawn 人物（停滞仓占用者）。
	/// </summary>
	internal static bool IsValidFarmPawn(Pawn? pawn)
	{
		if (pawn == null || pawn.Destroyed || pawn.Dead || pawn.genes == null)
		{
			return false;
		}
		if (GeneAssemblerUtil.IsValidOnCurrentMap(pawn))
		{
			return true;
		}
		Map? currentMap = Find.CurrentMap;
		if (currentMap == null)
		{
			return false;
		}
		IThingHolder? holder = pawn.ParentHolder;
		for (int depth = 0; holder != null && depth < 8; depth++)
		{
			if (holder is Thing holderThing && !holderThing.Destroyed && holderThing.Spawned && holderThing.Map == currentMap)
			{
				return true;
			}
			holder = holder.ParentHolder;
		}
		return false;
	}

	private GenePreviewSnapshot GetFarmDeltaSnapshotCore(Pawn pawn)
	{
		int pawnFingerprint = PawnGeneFingerprintCached(pawn);
		if (cachedSnapshot != null && cachedIsFarmDelta && cachedPawn == pawn && cachedPawnFingerprint == pawnFingerprint
			&& GeneListEquals(cachedFarmRemoved, scratchFarmRemoved) && GeneListEquals(cachedFarmAdded, scratchFarmAdded))
		{
			return cachedSnapshot;
		}

		cachedSnapshot = null;
		cachedPawn = pawn;
		cachedPawnFingerprint = pawnFingerprint;
		cachedIsFarmDelta = true;
		cachedEmptySelectionClearsXenogenes = false;
		cachedSelected.Clear();
		cachedFarmRemoved.Clear();
		cachedFarmRemoved.AddRange(scratchFarmRemoved);
		cachedFarmAdded.Clear();
		cachedFarmAdded.AddRange(scratchFarmAdded);

		GeneSimulationResult sim = MetabolicCalculator.SimulateGeneFarmDelta(pawn, scratchFarmRemoved, scratchFarmAdded);
		List<GeneSourceEntry> inputEntries = new(scratchFarmAdded.Count);
		for (int i = 0; i < scratchFarmAdded.Count; i++)
		{
			GeneDef? added = scratchFarmAdded[i];
			if (added != null)
			{
				inputEntries.Add(new GeneSourceEntry(added, GeneOrigin.Endogene));
			}
		}
		cachedSnapshot = new GenePreviewSnapshot(pawn, sim, inputEntries);
		return cachedSnapshot;
	}

	private static bool GeneListEquals(List<GeneDef> a, List<GeneDef> b)
	{
		if (a.Count != b.Count)
		{
			return false;
		}
		for (int i = 0; i < a.Count; i++)
		{
			if (!ReferenceEquals(a[i], b[i]))
			{
				return false;
			}
		}
		return true;
	}

	private GenePreviewSnapshot GetSnapshotCore(Pawn pawn, bool emptySelectionClearsXenogenes)
	{
		int pawnFingerprint = PawnGeneFingerprintCached(pawn);
		if (cachedSnapshot != null && !cachedIsFarmDelta && cachedPawn == pawn && cachedPawnFingerprint == pawnFingerprint
			&& cachedEmptySelectionClearsXenogenes == emptySelectionClearsXenogenes && SelectedEqualsCached())
		{
			return cachedSnapshot;
		}

		// 先清空旧快照：若 Simulate 或快照构造抛异常，下次调用会重新计算，不会把旧人物的结果当成新缓存返回。
		cachedSnapshot = null;
		cachedPawn = pawn;
		cachedPawnFingerprint = pawnFingerprint;
		cachedIsFarmDelta = false;
		cachedEmptySelectionClearsXenogenes = emptySelectionClearsXenogenes;
		cachedSelected.Clear();
		cachedSelected.AddRange(scratchSelected);
		cachedFarmRemoved.Clear();
		cachedFarmAdded.Clear();
		GeneSimulationResult sim = MetabolicCalculator.Simulate(pawn, scratchSelected, emptySelectionClearsXenogenes);
		// 本次选中基因作为解析输入条目（异种来源，不带实例）：仅用于 Resolution.Duplicates 与来源信息。
		List<GeneSourceEntry> inputEntries = new(scratchSelected.Count);
		for (int i = 0; i < scratchSelected.Count; i++)
		{
			GeneDef? selected = scratchSelected[i];
			if (selected != null)
			{
				inputEntries.Add(new GeneSourceEntry(selected, GeneOrigin.Xenogene));
			}
		}
		cachedSnapshot = new GenePreviewSnapshot(pawn, sim, inputEntries);
		return cachedSnapshot;
	}

	/// <summary>供其他按条目缓存模拟结果的界面复用，判断预览对象或当前基因是否发生变化。</summary>
	public static int GetPawnFingerprint(Pawn pawn)
	{
		return PawnGeneFingerprint(pawn);
	}

	/// <summary>
	/// 同一帧内 Layout / Repaint / 输入事件会重复校验快照；Pawn 基因在 UI 事件之间不会变化，
	/// 按帧复用指纹，避免每个事件都遍历基因与技能并调用 IsActive（可能触发自定义 Gene.Active）。
	/// 选中基因变化仍由调用方的 SelectedEqualsCached 立即检测。
	/// </summary>
	private int PawnGeneFingerprintCached(Pawn pawn)
	{
		if (ReferenceEquals(cachedFingerprintPawn, pawn) && cachedFingerprintFrame == Time.frameCount)
		{
			return cachedFingerprint;
		}
		int fingerprint = PawnGeneFingerprint(pawn);
		cachedFingerprintPawn = pawn;
		cachedFingerprintFrame = Time.frameCount;
		cachedFingerprint = fingerprint;
		return fingerprint;
	}

	private static int PawnGeneFingerprint(Pawn pawn)
	{
		Pawn_GeneTracker? tracker = pawn.genes;
		if (tracker == null)
		{
			return 0;
		}
		int hash = 0;
		// 年龄与突变体会影响 Gene.Active 的年龄门禁 / disablesGenes 门禁，一并纳入指纹，变化后重新模拟。
		hash = Gen.HashCombine(hash, pawn.ageTracker?.AgeBiologicalYears ?? -1);
		MutantDef? mutantDef = pawn.mutant?.Def;
		hash = Gen.HashCombine(hash, mutantDef != null ? mutantDef.GetHashCode() : 0);
		List<Gene>? genes = tracker.GenesListForReading;
		if (genes == null || genes.Count == 0)
		{
			return hash;
		}
		for (int i = 0; i < genes.Count; i++)
		{
			Gene? gene = genes[i];
			if (gene?.def == null)
			{
				continue;
			}
			hash = Gen.HashCombine(hash, gene.def.GetHashCode());
			// 覆盖关系（被谁覆盖）与生效状态变化时，预览结果也必须失效。
			Gene? overrider = gene.overriddenByGene;
			hash = Gen.HashCombine(hash, overrider != null ? 1 : 0);
			if (overrider?.def != null)
			{
				hash = Gen.HashCombine(hash, overrider.def.GetHashCode());
			}
			hash = Gen.HashCombine(hash, PreviewGeneRules.IsActive(gene, pawn) ? 1 : 0);
			// 兴趣基线来自当前 SkillRecord.passion，DropAll 基因移除时还依赖自身 passionPreAdd；
			// 成长时刻等流程会改这两个值，一并纳入指纹，避免窗口打开期间沿用旧快照。
			hash = Gen.HashCombine(hash, gene.passionPreAdd.HasValue ? (int)gene.passionPreAdd.Value + 1 : 0);
		}
		List<SkillRecord>? skills = pawn.skills?.skills;
		if (skills != null)
		{
			for (int i = 0; i < skills.Count; i++)
			{
				SkillRecord? skill = skills[i];
				if (skill != null)
				{
					hash = Gen.HashCombine(hash, (int)skill.passion);
				}
			}
		}
		return hash;
	}

	private bool SelectedEqualsCached()
	{
		if (cachedSelected.Count != scratchSelected.Count)
		{
			return false;
		}
		for (int i = 0; i < cachedSelected.Count; i++)
		{
			if (!ReferenceEquals(cachedSelected[i], scratchSelected[i]))
			{
				return false;
			}
		}
		return true;
	}

	public void Invalidate()
	{
		cachedPawn = null;
		cachedSnapshot = null;
		cachedPawnFingerprint = 0;
		cachedIsFarmDelta = false;
		cachedEmptySelectionClearsXenogenes = false;
		cachedSelected.Clear();
		scratchSelected.Clear();
		cachedFarmRemoved.Clear();
		cachedFarmAdded.Clear();
		scratchFarmRemoved.Clear();
		scratchFarmAdded.Clear();
		cachedFingerprintPawn = null;
		cachedFingerprintFrame = -1;
		cachedFingerprint = 0;
	}
}