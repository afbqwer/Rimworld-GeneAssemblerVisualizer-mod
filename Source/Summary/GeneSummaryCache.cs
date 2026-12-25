using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 汇总快照的单槽纯数据缓存，由窗口状态持有并随窗口释放（不使用静态缓存，不跨窗口共享）。
/// 失效条件：范围变化、来源列表内容变化（数量 / 逐项 GeneDef 引用 / Origin / 既有基因实例与覆盖者），
/// 或既有基因实例的 Active 判定结果发生变化（年龄增长、突变体、自定义 Gene.Active 等，F-13）。
/// 不要求列表是同一个实例：部分宿主（装配器、基因页签）每帧重建上下文，只要来源内容一致就直接复用。
/// 汇总读取既有基因实例上已经确定的覆盖 / 生效状态；P3-11 起既有 Pawn 汇总还会结合调用方持有的 Pawn 评估条件与动态上限。
/// </summary>
internal sealed class GeneSummaryCache
{
	/// <summary>缓存构建时逐项采集的既有基因状态快照；用于检测 Active 结果变化，不能只比较实时对象引用。</summary>
	private readonly struct EntryState
	{
		public readonly GeneDef? Gene;
		public readonly Gene? Instance;
		public readonly GeneOrigin Origin;
		public readonly Gene? Overrider;
		public readonly bool Active;

		public EntryState(GeneSourceEntry entry)
		{
			Gene = entry.Gene;
			Instance = entry.Instance;
			Origin = entry.Origin;
			Overrider = entry.Instance?.overriddenByGene;
			Active = entry.Instance != null && entry.Gene != null
				&& entry.Instance.overriddenByGene == null
				&& GeneSetResolution.IsActiveForResolution(entry.Instance, entry.Instance.pawn, null);
		}
	}

	/// <summary>上次缓存的来源列表内容；null 表示尚未构建。</summary>
	private List<EntryState>? cachedStates;

	/// <summary>上次缓存的过滤范围。</summary>
	private GenePreviewScope cachedScope;

	/// <summary>上次缓存的种族门禁（HAR 基因限制按目标人物所属种族生效；null 表示不做种族过滤）。</summary>
	private ThingDef? cachedRace;

	/// <summary>上次缓存的目标 Pawn（P3-11：既有 Pawn 汇总用于条件 / 动态上限评估）。</summary>
	private Pawn? cachedPawn;

	/// <summary>上次缓存的快照；null 表示尚未构建。</summary>
	private GeneSummarySnapshot? cachedSnapshot;

	/// <summary>
	/// 取汇总快照：来源内容、范围与目标 Pawn 未变则复用缓存，否则重新构建。
	/// 构建异常兜底为 Failed 快照，不抛出到 UI。
	/// </summary>
	/// <param name="race">目标人物所属种族（可为 null）：非 null 时汇总按该种族的 HAR 基因限制过滤。</param>
	/// <param name="pawn">目标 Pawn（可为 null）：P3-11 既有基因实例时用于评估条件修正与动态上限。</param>
	public GeneSummarySnapshot Get(IReadOnlyList<GeneSourceEntry> sources, GenePreviewScope scope, ThingDef? race = null, Pawn? pawn = null)
	{
		List<EntryState> states = CaptureStates(sources);
		if (cachedSnapshot != null
			&& cachedScope == scope
			&& ReferenceEquals(cachedRace, race)
			&& ReferenceEquals(cachedPawn, pawn)
			&& StatesEqual(cachedStates!, states))
		{
			return cachedSnapshot;
		}

		GeneSummarySnapshot snapshot;
		try
		{
			snapshot = GeneSummaryService.Build(sources, scope, race, pawn);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 汇总缓存构建失败：\n" + ex,
				GeneEffectFormatting.StableHash("AsqSummaryCacheFailure:" + ex.GetType().Name));
			snapshot = GeneSummarySnapshot.CreateFailed(scope, sources);
		}

		cachedStates = states;
		cachedScope = scope;
		cachedRace = race;
		cachedPawn = pawn;
		cachedSnapshot = snapshot;
		return snapshot;
	}

	private static List<EntryState> CaptureStates(IReadOnlyList<GeneSourceEntry>? sources)
	{
		int count = sources?.Count ?? 0;
		List<EntryState> states = new(count);
		if (sources == null)
		{
			return states;
		}
		for (int i = 0; i < count; i++)
		{
			states.Add(new EntryState(sources[i]));
		}
		return states;
	}

	/// <summary>比对两次采集的状态：数量一致且逐项 GeneDef / Origin / 实例 / 覆盖者 / Active 结果一致。</summary>
	private static bool StatesEqual(List<EntryState> a, List<EntryState> b)
	{
		if (a.Count != b.Count)
		{
			return false;
		}
		for (int i = 0; i < a.Count; i++)
		{
			EntryState x = a[i];
			EntryState y = b[i];
			if (!ReferenceEquals(x.Gene, y.Gene)
				|| x.Origin != y.Origin
				|| !ReferenceEquals(x.Instance, y.Instance)
				|| !ReferenceEquals(x.Overrider, y.Overrider)
				|| x.Active != y.Active)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>清空缓存；窗口关闭时随状态一起释放。</summary>
	public void Invalidate()
	{
		cachedStates = null;
		cachedScope = default;
		cachedRace = null;
		cachedPawn = null;
		cachedSnapshot = null;
	}
}
