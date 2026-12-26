using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 单个预览宿主窗口 / 页签的外观对比状态：基线缓存、模拟模型、影子 Pawn、朝向与调试会话归属。
/// 度量阶段只算纯数据模型（不申请纹理）；绘制阶段（Repaint）才创建 / 刷新影子 Pawn 与读取肖像纹理。
/// </summary>
internal sealed class PreviewAppearanceState
{
	public Rot4 Rotation = Rot4.South;

	/// <summary>
	/// 快捷预览（持久化到 Mod 设置）：开启后把鼠标指向的基因视为额外加入进行外形预览。
	/// 外形调试模式下所有使用处都会屏蔽快捷预览，但不会修改这里保存的用户偏好。
	/// </summary>
	public bool QuickPreview
	{
		get => AsqGeneAssemblerPreviewSettings.appearanceQuickPreview;
		set => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.appearanceQuickPreview, value);
	}

	public PreviewAppearanceModel? Model;

	/// <summary>当前基线影子 Pawn（常规模式下左侧肖像）。</summary>
	public Pawn? BaselineShadow;

	/// <summary>模拟后影子 Pawn（常规模式下右侧肖像）。</summary>
	public Pawn? AfterShadow;

	public bool ModelFailed;

	/// <summary>宿主窗口已关闭：用于拦截关闭前弹出的确认框回调。</summary>
	public bool HostClosed;

	private bool renderFailedBefore;

	private bool renderFailedAfter;

	private Pawn? cachedPawn;

	private int cachedBaselineKey = -1;

	private PreviewAppearanceSpec? cachedBaselineSpec;

	private List<GeneDef>? cachedBeforeActiveGenes;

	private GenePreviewSnapshot? cachedSnapshot;

	private int cachedModelKey;

	private bool hasCachedModelKey;

	private MockGeneTracker? cachedSimGenes;

	/// <summary>随机生效切换记录所属的快照；快照变化时清空用户选择。</summary>
	private GenePreviewSnapshot? randomChoiceSnapshot;

	/// <summary>外形预览中用户切换的随机冲突组选择：key 为 Resolution.RandomGroups 下标，value 为候选下标。未记录表示使用默认代表。</summary>
	private readonly Dictionary<int, int> randomChoiceByGroup = new();

	private PreviewAppearanceModel? renderedAfterModel;

	private int renderAttemptedKeyBefore = -1;

	private int renderAttemptedKeyAfter = -1;

	private string lastError = string.Empty;

	/// <summary>该宿主是否支持调试直写（ITab_Genes 暂不开放）。</summary>
	public static bool IsDebugSupportedHost(GenePreviewContext? context)
	{
		return context != null && !context.IsGenesTab && !context.IsGeneFarm;
	}

	/// <summary>当前快照语义是否走“植入 / 清空异种基因”语义。</summary>
	public static bool IsImplantSemantics(GenePreviewContext? context)
	{
		return context != null && !context.IsGeneFarm && (context.IsImplant || context.ImplantCompare);
	}

	public bool IsDebugOwnedHere()
	{
		PreviewAppearanceDebugSession? session = PreviewAppearanceDebugSession.Active;
		return session != null && session.OwnerState == this;
	}

	/// <summary>调试按钮是否可用（开发者模式 + 宿主支持 + 目标有基因追踪器 + 无其他窗口会话）。</summary>
	public bool CanToggleDebug(Pawn? pawn, GenePreviewContext? context, out bool disabledByOtherSession)
	{
		disabledByOtherSession = false;
		if (!Prefs.DevMode || !IsDebugSupportedHost(context))
		{
			return false;
		}
		PreviewAppearanceDebugSession? session = PreviewAppearanceDebugSession.Active;
		if (session != null && session.OwnerState != this)
		{
			disabledByOtherSession = true;
			return false;
		}
		if (pawn == null || pawn.genes == null || !ModsConfig.BiotechActive)
		{
			return false;
		}
		return true;
	}

	/// <summary>度量与绘制前均可调用：按需重算基线 / 模型，并在调试直写开关开启时自动进入会话。</summary>
	public PreviewAppearanceModel? EnsureModel(Pawn? pawn, GenePreviewSnapshot? snapshot, GenePreviewContext? context)
	{
		HostClosed = false;
		if (pawn == null || snapshot == null || !GeneAssemblerUtil.IsValidOnCurrentMap(pawn))
		{
			CloseDebugIfOwned(persistDisable: false);
			ResetCachedData();
			return null;
		}
		SyncRandomChoices(snapshot);
		PreviewAppearanceDebugSession? session = PreviewAppearanceDebugSession.Active;
		if (session != null && session.OwnerState == this)
		{
			if (session.Target != pawn)
			{
				// 切换预览角色：退出旧会话、关闭持久化直写，新角色以常规只读模式打开。
				session.CloseAndRestore(persistDisable: true);
			}
			else if (!Prefs.DevMode || !AsqGeneAssemblerPreviewSettings.appearancePreviewDebugDirectEdit || !IsDebugSupportedHost(context))
			{
				session.CloseAndRestore(persistDisable: true);
			}
			else
			{
				session.Touch();
			}
		}
		session = PreviewAppearanceDebugSession.Active;
		bool debugActive = session != null && session.OwnerState == this && session.Target == pawn;

		if (debugActive)
		{
			// 调试模式直接把基因应用到真实角色，悬停基因会产生大量添加基因事件，因此调用处统一屏蔽快捷预览；
			// 这里不改写持久化的快捷预览偏好，退出调试后自动恢复。
			try
			{
				Dictionary<int, GeneDef>? overrides = BuildRandomChoiceOverrides(snapshot);
				Model = PreviewAppearanceResolver.Resolve(pawn, session!.FrozenBaselineSpec, session.FrozenBeforeActiveGenes,
					BuildEffectiveGenesWithOverrides(snapshot, overrides), snapshot, overrides);
				ModelFailed = false;
			}
			catch (Exception ex)
			{
				ModelFailed = true;
				Model = null;
				LogErrorOnce("调试模型推导异常: " + ex.Message, 0x5A170030);
				return null;
			}
			session.ApplyIfNeeded(snapshot, IsImplantSemantics(context));
			return Model;
		}

		int baselineKey = ComputeBaselineKey(pawn);
		bool baselineChanged = cachedPawn != pawn || cachedBaselineKey != baselineKey || cachedBaselineSpec == null || cachedBeforeActiveGenes == null;
		if (baselineChanged)
		{
			ReleaseShadows();
			cachedSnapshot = null;
			cachedSimGenes = null;
			renderedAfterModel = null;
			renderAttemptedKeyBefore = -1;
			renderAttemptedKeyAfter = -1;
			renderFailedBefore = false;
			renderFailedAfter = false;
			Model = null;
			hasCachedModelKey = false;
			try
			{
				List<GeneDef> before = PreviewAppearanceResolver.ExtractActiveGenes(pawn);
				cachedBaselineSpec = PreviewAppearanceResolver.ExtractBaseline(pawn, before);
				cachedBeforeActiveGenes = before;
				cachedPawn = pawn;
				cachedBaselineKey = baselineKey;
			}
			catch (Exception ex)
			{
				ModelFailed = true;
				Model = null;
				LogErrorOnce("基线外形提取异常: " + ex.Message, 0x5A170031);
				return null;
			}
		}

		if (Model != null && cachedSnapshot == snapshot)
		{
			// 输入未变，直接复用已算模型；尝试自动进入调试（若开关已开启但之前因故未进入）。
			TryAutoEnterDebug(pawn, snapshot, context);
			return Model;
		}

		try
		{
			Dictionary<int, GeneDef>? overrides = BuildRandomChoiceOverrides(snapshot);
			List<GeneDef> effectiveGenes = BuildEffectiveGenesWithOverrides(snapshot, overrides);
			int modelKey = PreviewAppearanceResolver.ComputeModelKey(effectiveGenes, snapshot.Resolution, overrides);
			if (Model != null && hasCachedModelKey && cachedModelKey == modelKey)
			{
				// 生效基因中与外形无关的变化不触发重新推导：复用模型，仅更新快照归属。
				cachedSnapshot = snapshot;
				if (AfterShadow == null)
				{
					cachedSimGenes = BuildAppearanceSimGenes(snapshot, overrides);
				}
				TryAutoEnterDebug(pawn, snapshot, context);
				return Model;
			}
			Model = PreviewAppearanceResolver.Resolve(pawn, cachedBaselineSpec!, cachedBeforeActiveGenes!,
				effectiveGenes, snapshot, overrides);
			ModelFailed = false;
			cachedSnapshot = snapshot;
			cachedModelKey = modelKey;
			hasCachedModelKey = true;
			cachedSimGenes = BuildAppearanceSimGenes(snapshot, overrides);
			renderedAfterModel = null;
			renderAttemptedKeyBefore = -1;
			renderAttemptedKeyAfter = -1;
			renderFailedBefore = false;
			renderFailedAfter = false;
		}
		catch (Exception ex)
		{
			ModelFailed = true;
			Model = null;
			LogErrorOnce("模拟外形推导异常: " + ex.Message, 0x5A170032);
			return null;
		}

		TryAutoEnterDebug(pawn, snapshot, context);
		return Model;
	}

	private void TryAutoEnterDebug(Pawn pawn, GenePreviewSnapshot snapshot, GenePreviewContext? context)
	{
		if (PreviewAppearanceDebugSession.Active != null || Model == null || ModelFailed)
		{
			return;
		}
		if (!Prefs.DevMode || !AsqGeneAssemblerPreviewSettings.appearancePreviewDebugAcknowledged
			|| !AsqGeneAssemblerPreviewSettings.appearancePreviewDebugDirectEdit
			|| !IsDebugSupportedHost(context) || pawn.genes == null || !ModsConfig.BiotechActive)
		{
			return;
		}
		Pawn? baselineShadow = EnsureBaselineShadow();
		if (baselineShadow == null)
		{
			return;
		}
		PreviewAppearanceDebugSession? entered = PreviewAppearanceDebugSession.TryEnter(this, pawn, Model, baselineShadow, cachedBaselineSpec!);
		if (entered != null)
		{
			entered.ApplyIfNeeded(snapshot, IsImplantSemantics(context));
			// 调试模式右侧是真实角色，随机结果由游戏实际决定：丢弃手动切换，回到默认代表口径。
			// 快捷预览偏好保持不变，调试期间由调用处屏蔽。
			ClearRandomChoices();
			cachedSnapshot = null;
			cachedSimGenes = null;
			renderedAfterModel = null;
		}
	}

	/// <summary>用户确认后手动进入调试会话并立即按当前预览语义应用基因。</summary>
	public bool TryEnterDebugNow(Pawn pawn, GenePreviewSnapshot snapshot, GenePreviewContext? context)
	{
		if (PreviewAppearanceDebugSession.Active != null || pawn?.genes == null || !IsDebugSupportedHost(context) || !ModsConfig.BiotechActive)
		{
			return false;
		}
		// 快捷预览偏好保持不变，调试期间由调用处屏蔽。
		ClearRandomChoices();
		Model = null;
		hasCachedModelKey = false;
		cachedSnapshot = null;
		cachedSimGenes = null;
		renderedAfterModel = null;
		renderAttemptedKeyAfter = -1;
		renderFailedAfter = false;
		PreviewAppearanceModel? model = EnsureModel(pawn, snapshot, context);
		if (model == null)
		{
			return false;
		}
		Pawn? baselineShadow = EnsureBaselineShadow();
		if (baselineShadow == null)
		{
			return false;
		}
		PreviewAppearanceDebugSession? entered = PreviewAppearanceDebugSession.TryEnter(this, pawn, model, baselineShadow, cachedBaselineSpec!);
		if (entered == null)
		{
			return false;
		}
		entered.ApplyIfNeeded(snapshot, IsImplantSemantics(context));
		cachedSnapshot = null;
		return true;
	}

	public void ExitDebug(bool persistDisable)
	{
		PreviewAppearanceDebugSession? session = PreviewAppearanceDebugSession.Active;
		if (session != null && session.OwnerState == this)
		{
			session.CloseAndRestore(persistDisable);
		}
		cachedSnapshot = null;
		Model = null;
		hasCachedModelKey = false;
	}

	/// <summary>强制刷新影子外观：丢弃基线 / 模拟缓存与旧影子，下一帧按当前真实人物状态重建；调试模式下刷新真实目标与冻结基线影子。</summary>
	public void RefreshShadows(Pawn? pawn)
	{
		ClearRandomChoices();
		PreviewAppearanceDebugSession? session = PreviewAppearanceDebugSession.Active;
		if (session != null && session.OwnerState == this && session.Target == pawn)
		{
			PreviewAppearanceShadowPawn.ApplyAppearance(session.FrozenBaselineShadow, session.FrozenBaselineSpec);
			HarCompat.SyncAlienChannels(session.FrozenBaselineShadow, session.FrozenBaselineSpec);
			PreviewAppearanceShadowPawn.MarkDirty(session.FrozenBaselineShadow);
			if (pawn != null)
			{
				PreviewAppearanceShadowPawn.MarkDirty(pawn);
			}
			renderAttemptedKeyBefore = -1;
			renderAttemptedKeyAfter = -1;
			renderFailedBefore = false;
			renderFailedAfter = false;
			return;
		}
		ReleaseShadows();
		Model = null;
		hasCachedModelKey = false;
		ModelFailed = false;
		cachedPawn = null;
		cachedBaselineKey = -1;
		cachedBaselineSpec = null;
		cachedBeforeActiveGenes = null;
		cachedSnapshot = null;
		cachedSimGenes = null;
		renderedAfterModel = null;
		renderAttemptedKeyBefore = -1;
		renderAttemptedKeyAfter = -1;
		renderFailedBefore = false;
		renderFailedAfter = false;
		lastError = string.Empty;
	}

	/// <summary>调试会话被外部关闭时的回调：丢弃冻结基线相关缓存，下一帧按常规基线重建。</summary>
	public void OnDebugSessionClosed(PreviewAppearanceDebugSession session)
	{
		ClearRandomChoices();
		cachedSnapshot = null;
		Model = null;
		hasCachedModelKey = false;
		renderedAfterModel = null;
		renderAttemptedKeyBefore = -1;
		renderAttemptedKeyAfter = -1;
		ResetCachedData();
	}

	/// <summary>宿主关闭 / 切换目标 / 页面失活时调用：关闭归属本状态的调试会话并释放缓存与影子 Pawn。</summary>
	public void CloseDebugIfOwned(bool persistDisable)
	{
		PreviewAppearanceDebugSession? session = PreviewAppearanceDebugSession.Active;
		if (session != null && session.OwnerState == this)
		{
			session.CloseAndRestore(persistDisable);
		}
	}

	public void Clear()
	{
		HostClosed = true;
		CloseDebugIfOwned(persistDisable: false);
		ResetCachedData();
	}

	private void ResetCachedData()
	{
		ClearRandomChoices();
		ReleaseShadows();
		Model = null;
		hasCachedModelKey = false;
		ModelFailed = false;
		renderFailedBefore = false;
		renderFailedAfter = false;
		cachedPawn = null;
		cachedBaselineKey = -1;
		cachedBaselineSpec = null;
		cachedBeforeActiveGenes = null;
		cachedSnapshot = null;
		cachedSimGenes = null;
		renderedAfterModel = null;
		renderAttemptedKeyBefore = -1;
		renderAttemptedKeyAfter = -1;
		lastError = string.Empty;
	}

	private void ReleaseShadows()
	{
		BaselineShadow = null;
		AfterShadow = null;
	}

	private Pawn? EnsureBaselineShadow()
	{
		if (BaselineShadow != null)
		{
			return BaselineShadow;
		}
		if (cachedPawn == null || cachedBaselineSpec == null)
		{
			return null;
		}
		try
		{
			BaselineShadow = PreviewAppearanceShadowPawn.CreateBaseline(cachedPawn, cachedBaselineSpec);
		}
		catch (Exception ex)
		{
			BaselineShadow = null;
			lastError = ex.Message;
			LogErrorOnce("创建基线影子角色失败: " + ex.Message, 0x5A170033);
		}
		return BaselineShadow;
	}

	/// <summary>绘制前准备肖像用 Pawn（常规模式返回左右影子；调试模式返回冻结基线影子与真实目标 Pawn）。</summary>
	public bool EnsurePortraitPawns(out Pawn? beforePawn, out Pawn? afterPawn, out bool debugMode)
	{
		beforePawn = null;
		afterPawn = null;
		debugMode = false;
		if (Model == null || cachedPawn == null)
		{
			return false;
		}
		PreviewAppearanceDebugSession? session = PreviewAppearanceDebugSession.Active;
		if (session != null && session.OwnerState == this && session.Target == cachedPawn)
		{
			debugMode = true;
			beforePawn = session.FrozenBaselineShadow;
			afterPawn = session.Target;
			return beforePawn != null && afterPawn != null;
		}
		beforePawn = EnsureBaselineShadow();
		if (beforePawn == null)
		{
			return false;
		}
		try
		{
			MockGeneTracker? simGenes = cachedSimGenes;
			if (simGenes == null)
			{
				return false;
			}
			if (AfterShadow == null)
			{
				AfterShadow = PreviewAppearanceShadowPawn.CreateAfter(cachedPawn, Model.After, simGenes);
				renderedAfterModel = Model;
			}
			else if (!ReferenceEquals(renderedAfterModel, Model))
			{
				PreviewAppearanceShadowPawn.RefreshAfter(cachedPawn, AfterShadow, Model.After, simGenes);
				renderedAfterModel = Model;
			}
			afterPawn = AfterShadow;
			return true;
		}
		catch (Exception ex)
		{
			AfterShadow = null;
			renderedAfterModel = null;
			renderFailedAfter = true;
			renderAttemptedKeyAfter = -1;
			lastError = ex.Message;
			LogErrorOnce("创建 / 刷新模拟后影子角色失败: " + ex.Message, 0x5A170034);
			return false;
		}
	}

	/// <summary>Repaint 阶段读取肖像纹理；左右两侧各自记录失败，避免一侧失败把另一侧也屏蔽（模型变化后会重试）。</summary>
	public RenderTexture? GetPortraitForDraw(Pawn pawn, Vector2 size, bool afterSide)
	{
		if (Model == null)
		{
			return null;
		}
		int key = Model.ContentKey ^ Model.Baseline.GetFingerprint() ^ (Rotation.AsInt * 397);
		if (afterSide)
		{
			if (renderAttemptedKeyAfter == key && renderFailedAfter)
			{
				return null;
			}
		}
		else if (renderAttemptedKeyBefore == key && renderFailedBefore)
		{
			return null;
		}
		try
		{
			RenderTexture? texture = PreviewAppearanceShadowPawn.GetPortrait(pawn, size, Rotation);
			if (texture == null)
			{
				MarkRenderFailed(afterSide, key, "null texture");
				LogErrorOnce("肖像渲染返回空纹理。", 0x5A170035);
			}
			return texture;
		}
		catch (Exception ex)
		{
			MarkRenderFailed(afterSide, key, ex.Message);
			LogErrorOnce("肖像渲染异常: " + ex.Message, 0x5A170036);
			return null;
		}
	}

	private void MarkRenderFailed(bool afterSide, int key, string error)
	{
		if (afterSide)
		{
			renderAttemptedKeyAfter = key;
			renderFailedAfter = true;
		}
		else
		{
			renderAttemptedKeyBefore = key;
			renderFailedBefore = true;
		}
		lastError = error;
	}

	public string LastError => lastError;

	private void ClearRandomChoices()
	{
		randomChoiceSnapshot = null;
		randomChoiceByGroup.Clear();
	}

	private void SyncRandomChoices(GenePreviewSnapshot snapshot)
	{
		if (!ReferenceEquals(randomChoiceSnapshot, snapshot))
		{
			randomChoiceSnapshot = snapshot;
			randomChoiceByGroup.Clear();
		}
	}

	private static int GetDefaultRandomChoiceIndex(RandomResolutionGroup group)
	{
		if (group?.Candidates == null || group.Candidates.Count == 0)
		{
			return -1;
		}
		if (group.Representative != null)
		{
			int idx = group.Candidates.IndexOf(group.Representative);
			if (idx >= 0)
			{
				return idx;
			}
		}
		return 0;
	}

	/// <summary>当前展示的候选下标（未手动切换时返回默认代表下标）。</summary>
	public int GetRandomChoiceIndex(GenePreviewSnapshot snapshot, int groupIndex)
	{
		List<RandomResolutionGroup>? groups = snapshot?.Resolution?.RandomGroups;
		if (groups == null || groupIndex < 0 || groupIndex >= groups.Count)
		{
			return -1;
		}
		RandomResolutionGroup group = groups[groupIndex];
		int count = group.Candidates?.Count ?? 0;
		if (count == 0)
		{
			return -1;
		}
		if (ReferenceEquals(randomChoiceSnapshot, snapshot) && randomChoiceByGroup.TryGetValue(groupIndex, out int stored) && stored >= 0 && stored < count)
		{
			return stored;
		}
		int defaultIndex = GetDefaultRandomChoiceIndex(group);
		return defaultIndex >= 0 ? defaultIndex : 0;
	}

	/// <summary>外形预览中点击随机生效胶囊：循环切换到下一个候选基因，并刷新外形模型与模拟后影子。</summary>
	public void CycleRandomChoice(GenePreviewSnapshot snapshot, int groupIndex)
	{
		if (snapshot == null)
		{
			return;
		}
		List<RandomResolutionGroup>? groups = snapshot.Resolution?.RandomGroups;
		if (groups == null || groupIndex < 0 || groupIndex >= groups.Count)
		{
			return;
		}
		SyncRandomChoices(snapshot);
		RandomResolutionGroup group = groups[groupIndex];
		int count = group.Candidates?.Count ?? 0;
		if (count < 2)
		{
			return;
		}
		int current = GetRandomChoiceIndex(snapshot, groupIndex);
		if (current < 0)
		{
			current = 0;
		}
		int next = (current + 1) % count;
		int defaultIndex = GetDefaultRandomChoiceIndex(group);
		if (next == defaultIndex)
		{
			randomChoiceByGroup.Remove(groupIndex);
		}
		else
		{
			randomChoiceByGroup[groupIndex] = next;
		}
		// 只让外形模型与模拟后影子按新选择重算 / 刷新；基线影子与快照本身不变。
		Model = null;
		hasCachedModelKey = false;
		cachedSnapshot = null;
		cachedSimGenes = null;
		renderedAfterModel = null;
		renderAttemptedKeyAfter = -1;
		renderFailedAfter = false;
	}

	/// <summary>把用户切换的随机选择整理成 组下标 → 生效基因 的字典；没有非默认选择时返回 null。</summary>
	private Dictionary<int, GeneDef>? BuildRandomChoiceOverrides(GenePreviewSnapshot snapshot)
	{
		if (randomChoiceByGroup.Count == 0 || !ReferenceEquals(randomChoiceSnapshot, snapshot))
		{
			return null;
		}
		List<RandomResolutionGroup>? groups = snapshot.Resolution.RandomGroups;
		Dictionary<int, GeneDef>? overrides = null;
		foreach (KeyValuePair<int, int> pair in randomChoiceByGroup)
		{
			if (pair.Key < 0 || pair.Key >= groups.Count)
			{
				continue;
			}
			RandomResolutionGroup group = groups[pair.Key];
			if (pair.Value < 0 || pair.Value >= group.Candidates.Count)
			{
				continue;
			}
			GeneDef chosen = group.Candidates[pair.Value];
			if (chosen == null || chosen == group.Representative)
			{
				continue;
			}
			overrides ??= new Dictionary<int, GeneDef>();
			overrides[pair.Key] = chosen;
		}
		return overrides;
	}

	/// <summary>
	/// 外形推导用的生效基因列表：应用随机选择后，把同组其它候选从生效列表里移出，
	/// 在原代表的位置替换为选中的候选；没有切换时直接复用快照原列表。
	/// </summary>
	private static List<GeneDef> BuildEffectiveGenesWithOverrides(GenePreviewSnapshot snapshot, Dictionary<int, GeneDef>? overrides)
	{
		List<GeneDef> baseGenes = snapshot.Resolution.EffectiveGenes;
		if (overrides == null || overrides.Count == 0)
		{
			return baseGenes;
		}
		List<GeneDef> result = new(baseGenes);
		List<RandomResolutionGroup> groups = snapshot.Resolution.RandomGroups;
		foreach (KeyValuePair<int, GeneDef> pair in overrides)
		{
			if (pair.Key < 0 || pair.Key >= groups.Count)
			{
				continue;
			}
			RandomResolutionGroup group = groups[pair.Key];
			GeneDef chosen = pair.Value;
			bool inserted = false;
			for (int i = 0; i < result.Count; i++)
			{
				if (!group.Candidates.Contains(result[i]))
				{
					continue;
				}
				if (!inserted)
				{
					result[i] = chosen;
					inserted = true;
				}
				else
				{
					result.RemoveAt(i);
					i--;
				}
			}
			if (!inserted)
			{
				result.Add(chosen);
			}
		}
		return result;
	}

	/// <summary>模拟后影子用的基因追踪器：有随机选择时构建改写覆盖关系的副本，否则直接复用快照原追踪器。</summary>
	private static MockGeneTracker BuildAppearanceSimGenes(GenePreviewSnapshot snapshot, Dictionary<int, GeneDef>? overrides)
	{
		if (overrides == null || overrides.Count == 0)
		{
			return snapshot.Sim.Genes;
		}
		return snapshot.Sim.Genes.CloneWithRandomChoices(snapshot.Sim.RandomConflictGroups, overrides);
	}

	private static void LogErrorOnce(string message, int key)
	{
		Log.ErrorOnce("[AsqGeneAssemblerPreview] 外形对比：" + message, key);
	}

	/// <summary>基线渲染相关状态的纯数据指纹：用于判断是否需要重建基线与影子 Pawn。</summary>
	private static int ComputeBaselineKey(Pawn pawn)
	{
		unchecked
		{
			int hash = 17;
			hash = hash * 31 + pawn.thingIDNumber;
			hash = hash * 31 + (pawn.def?.GetHashCode() ?? 0);
			hash = hash * 31 + (pawn.kindDef?.GetHashCode() ?? 0);
			hash = hash * 31 + (int)pawn.gender;
			hash = hash * 31 + (int)pawn.DevelopmentalStage;
			// 不纳入 AgeBiologicalTicks：未暂停时它每 tick 变化，会导致整条影子 / 肖像缓存被频繁重建。
			hash = hash * 31 + PreviewAppearanceReflection.GetCachedLifeStageIndex(pawn.ageTracker);
			Pawn_StoryTracker? story = pawn.story;
			if (story != null)
			{
				hash = hash * 31 + (story.bodyType?.GetHashCode() ?? 0);
				hash = hash * 31 + (story.headType?.GetHashCode() ?? 0);
				hash = hash * 31 + (story.hairDef?.GetHashCode() ?? 0);
				hash = hash * 31 + (story.furDef?.GetHashCode() ?? 0);
				hash = hash * 31 + story.skinColorOverride.GetHashCode();
				hash = hash * 31 + PreviewAppearanceReflection.GetStoryHairColor(story).GetHashCode();
				Color? skinBase = PreviewAppearanceReflection.GetStorySkinColorBase(story);
				hash = hash * 31 + (skinBase.HasValue ? skinBase.Value.GetHashCode() : 0);
				BackstoryDef? childhood = PreviewAppearanceReflection.GetChildhood(story);
				BackstoryDef? adulthood = PreviewAppearanceReflection.GetAdulthood(story);
				hash = hash * 31 + (childhood?.GetHashCode() ?? 0);
				hash = hash * 31 + (adulthood?.GetHashCode() ?? 0);
				TraitSet? traits = story.traits;
				if (traits?.allTraits != null)
				{
					for (int i = 0; i < traits.allTraits.Count; i++)
					{
						Trait t = traits.allTraits[i];
						if (t?.def != null)
						{
							hash = hash * 31 + t.def.GetHashCode();
							hash = hash * 31 + t.Degree;
						}
					}
				}
			}
			Pawn_StyleTracker? style = pawn.style;
			if (style != null)
			{
				hash = hash * 31 + (style.beardDef?.GetHashCode() ?? 0);
				hash = hash * 31 + (PreviewAppearanceReflection.GetFaceTattoo(style)?.GetHashCode() ?? 0);
				hash = hash * 31 + (PreviewAppearanceReflection.GetBodyTattoo(style)?.GetHashCode() ?? 0);
			}
			Pawn_MutantTracker? mutant = pawn.mutant;
			if (mutant != null)
			{
				hash = hash * 31 + (PreviewAppearanceReflection.GetMutantDef(mutant)?.GetHashCode() ?? 0);
				hash = hash * 31 + (int)mutant.rotStage;
				hash = hash * 31 + (PreviewAppearanceReflection.GetMutantHasTurned(mutant) ? 1 : 0);
			}
			List<Hediff>? hediffs = pawn.health?.hediffSet?.hediffs;
			if (hediffs != null)
			{
				for (int i = 0; i < hediffs.Count; i++)
				{
					Hediff h = hediffs[i];
					if (h?.def == null)
					{
						continue;
					}
					if (h is Hediff_MissingPart || h.def.HasDefinedGraphicProperties || h.def.skinColorTint.HasValue || h.def.skinColorOverride.HasValue)
					{
						hash = hash * 31 + h.def.GetHashCode();
						hash = hash * 31 + (h.Part?.def != null ? h.Part.def.GetHashCode() : -1);
						hash = hash * 31 + h.Severity.GetHashCode();
					}
				}
			}
			Pawn_GeneTracker? genes = pawn.genes;
			if (genes != null)
			{
				List<Gene> all = genes.GenesListForReading;
				for (int i = 0; i < all.Count; i++)
				{
					Gene gene = all[i];
					if (gene?.def == null)
					{
						continue;
					}
					hash = hash * 31 + gene.def.GetHashCode();
					hash = hash * 31 + (gene.overriddenByGene != null ? 1 : 0);
					hash = hash * 31 + (PreviewGeneRules.IsActive(gene, pawn) ? 2 : 0);
				}
			}
			return hash;
		}
	}
}