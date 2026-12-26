using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>调试会话进入时冻结的真实基因状态（用于尽力恢复与残留检测）。</summary>
internal sealed class FrozenGeneState
{
	public XenotypeDef? Xenotype;

	public string? XenotypeName;

	public XenotypeIconDef? IconDef;

	public bool Hybrid;

	/// <summary>Xenotype Descriptions 兼容：进入调试前该小人的自定义异种简介；它的 SetXenotypeDirect / ClearXenogenes 后置补丁会清掉简介，恢复时写回。</summary>
	public string? Description;

	/// <summary>异种基因定义（按原顺序）。</summary>
	public readonly List<GeneDef> XenogeneDefs = new();

	/// <summary>系谱基因定义（按原顺序）。</summary>
	public readonly List<GeneDef> EndogeneDefs = new();

	/// <summary>合并列表（原版 GenesListForReading 顺序：异种在前、系谱在后）每个基因的 def。</summary>
	public readonly List<GeneDef> CombinedDefs = new();

	/// <summary>合并列表每个基因被哪个下标的基因覆盖；-1 表示未被覆盖，-2 表示覆盖者不在列表内（用 DefName 记录）。</summary>
	public readonly List<int> OverrideTargets = new();

	public readonly List<string?> DetachedOverriderDefNames = new();

	public static FrozenGeneState? Capture(Pawn pawn)
	{
		Pawn_GeneTracker? tracker = pawn?.genes;
		if (tracker == null)
		{
			return null;
		}
		FrozenGeneState state = new()
		{
			Xenotype = PreviewAppearanceReflection.GetXenotype(tracker),
			XenotypeName = tracker.xenotypeName,
			IconDef = tracker.iconDef,
			Hybrid = tracker.hybrid,
			Description = XdCompat.GetDescription(tracker)
		};
		List<Gene> xeno = tracker.Xenogenes;
		List<Gene> endo = tracker.Endogenes;
		for (int i = 0; i < xeno.Count; i++)
		{
			if (xeno[i]?.def != null)
			{
				state.XenogeneDefs.Add(xeno[i].def);
			}
		}
		for (int i = 0; i < endo.Count; i++)
		{
			if (endo[i]?.def != null)
			{
				state.EndogeneDefs.Add(endo[i].def);
			}
		}
		List<Gene> all = tracker.GenesListForReading;
		Dictionary<Gene, int> indexOf = new();
		for (int i = 0; i < all.Count; i++)
		{
			if (all[i]?.def != null)
			{
				state.CombinedDefs.Add(all[i].def);
				indexOf[all[i]] = i;
			}
			else
			{
				state.CombinedDefs.Add(null!);
			}
		}
		for (int i = 0; i < all.Count; i++)
		{
			Gene gene = all[i];
			Gene? overrider = gene?.overriddenByGene;
			if (gene == null || overrider == null)
			{
				state.OverrideTargets.Add(-1);
				state.DetachedOverriderDefNames.Add(null);
			}
			else if (indexOf.TryGetValue(overrider, out int idx))
			{
				state.OverrideTargets.Add(idx);
				state.DetachedOverriderDefNames.Add(null);
			}
			else
			{
				state.OverrideTargets.Add(-2);
				state.DetachedOverriderDefNames.Add(overrider.def?.defName);
			}
		}
		return state;
	}

	public string XenogeneKey()
	{
		StringBuilder sb = new();
		for (int i = 0; i < XenogeneDefs.Count; i++)
		{
			if (i > 0)
			{
				sb.Append(',');
			}
			sb.Append(XenogeneDefs[i]?.defName ?? "null");
		}
		return sb.ToString();
	}

	/// <summary>真实 Pawn 当前基因列表、顺序、覆盖关系与异种人元数据是否与冻结状态完全一致。</summary>
	public bool MatchesLive(Pawn pawn)
	{
		try
		{
			Pawn_GeneTracker? tracker = pawn?.genes;
			if (tracker == null)
			{
				return false;
			}
			if (tracker.xenotypeName != XenotypeName || tracker.iconDef != IconDef || tracker.hybrid != Hybrid)
			{
				return false;
			}
			if (PreviewAppearanceReflection.GetXenotype(tracker) != Xenotype)
			{
				return false;
			}
			List<Gene> all = tracker.GenesListForReading;
			if (all.Count != CombinedDefs.Count)
			{
				return false;
			}
			for (int i = 0; i < all.Count; i++)
			{
				if (all[i]?.def != CombinedDefs[i])
				{
					return false;
				}
			}
			for (int i = 0; i < all.Count; i++)
			{
				Gene? overrider = all[i]?.overriddenByGene;
				int target = OverrideTargets[i];
				if (target == -1)
				{
					if (overrider != null)
					{
						return false;
					}
				}
				else if (target == -2)
				{
					if (overrider == null || overrider.def?.defName != DetachedOverriderDefNames[i])
					{
						return false;
					}
				}
				else if (!ReferenceEquals(overrider, all[target]))
				{
					return false;
				}
			}
			return true;
		}
		catch
		{
			return false;
		}
	}

	/// <summary>按冻结状态恢复真实 Pawn（真实 API：SetXenotypeDirect + ClearXenogenes + AddGene）。</summary>
	public bool Restore(Pawn pawn)
	{
		Pawn_GeneTracker? tracker = pawn?.genes;
		if (pawn == null || tracker == null)
		{
			return false;
		}
		tracker.SetXenotypeDirect(Xenotype ?? XenotypeDefOf.Baseliner);
		tracker.xenotypeName = XenotypeName;
		tracker.iconDef = IconDef;
		tracker.hybrid = Hybrid;
		tracker.ClearXenogenes();
		// Xenotype Descriptions 的 SetXenotypeDirect / ClearXenogenes 后置补丁会清掉 DescriptionStore 里的简介，按冻结值写回。
		XdCompat.SetDescription(tracker, Description);
		for (int i = 0; i < XenogeneDefs.Count; i++)
		{
			if (XenogeneDefs[i] != null)
			{
				tracker.AddGene(XenogeneDefs[i], xenogene: true);
			}
		}
		List<Gene> all = tracker.GenesListForReading;
		if (all.Count != CombinedDefs.Count)
		{
			return false;
		}
		// 覆盖关系按冻结下标还原（含指向已不在列表中的 detached 覆盖者）。
		Dictionary<int, Gene> detached = new();
		for (int i = 0; i < all.Count; i++)
		{
			Gene gene = all[i];
			if (gene == null)
			{
				continue;
			}
			int target = OverrideTargets[i];
			if (target >= 0 && target < all.Count)
			{
				gene.overriddenByGene = all[target];
			}
			else if (target == -2)
			{
				string? defName = DetachedOverriderDefNames[i];
				GeneDef? def = string.IsNullOrEmpty(defName) ? null : DefDatabase<GeneDef>.GetNamedSilentFail(defName!);
				if (def == null)
				{
					gene.overriddenByGene = null;
				}
				else
				{
					if (!detached.TryGetValue(i, out Gene? placeholder))
					{
						placeholder = new Gene { def = def, pawn = pawn };
						detached[i] = placeholder;
					}
					gene.overriddenByGene = placeholder;
				}
			}
			else
			{
				gene.overriddenByGene = null;
			}
		}
		return MatchesLive(pawn);
	}

	/// <summary>检测并描述残留；无残留返回 null。</summary>
	public string? DescribeResidual(Pawn pawn)
	{
		try
		{
			Pawn_GeneTracker? tracker = pawn?.genes;
			if (tracker == null)
			{
				return "genes tracker missing";
			}
			List<string> issues = new();
			if (tracker.xenotypeName != XenotypeName || tracker.iconDef != IconDef || tracker.hybrid != Hybrid || PreviewAppearanceReflection.GetXenotype(tracker) != Xenotype)
			{
				issues.Add("xenotype metadata");
			}
			List<Gene> all = tracker.GenesListForReading;
			if (all.Count != CombinedDefs.Count)
			{
				issues.Add($"gene count {all.Count} != {CombinedDefs.Count}");
				return string.Join("; ", issues);
			}
			for (int i = 0; i < all.Count; i++)
			{
				if (all[i]?.def != CombinedDefs[i])
				{
					issues.Add($"gene[{i}] {all[i]?.def?.defName ?? "null"} != {CombinedDefs[i]?.defName ?? "null"}");
				}
			}
			for (int i = 0; i < all.Count; i++)
			{
				Gene? overrider = all[i]?.overriddenByGene;
				int target = OverrideTargets[i];
				bool ok;
				if (target == -1)
				{
					ok = overrider == null;
				}
				else if (target == -2)
				{
					ok = overrider != null && overrider.def?.defName == DetachedOverriderDefNames[i];
				}
				else
				{
					ok = ReferenceEquals(overrider, all[target]);
				}
				if (!ok)
				{
					issues.Add($"override[{i}] mismatch");
				}
			}
			return issues.Count == 0 ? null : string.Join("; ", issues);
		}
		catch (Exception ex)
		{
			return "residual check error: " + ex.Message;
		}
	}
}

/// <summary>
/// 仅开发 / 测试使用的调试会话：直接通过真实 API 修改目标 Pawn 的基因并渲染真实 Pawn；
/// 退出时尽力恢复并检测残留。常规预览路径永远不会创建本会话。
/// </summary>
internal sealed class PreviewAppearanceDebugSession
{
	private const string LogPrefix = "[AsqGeneAssemblerPreview][AppearanceDebug] ";

	/// <summary>同一时间只允许存在一个活动调试会话。</summary>
	public static PreviewAppearanceDebugSession? Active;

	public PreviewAppearanceState OwnerState = null!;

	public Pawn Target = null!;

	public string TargetLabel = string.Empty;

	public PreviewAppearanceSpec FrozenBaselineSpec = null!;

	public Pawn FrozenBaselineShadow = null!;

	public List<GeneDef> FrozenBeforeActiveGenes = new();

	public FrozenGeneState FrozenGenes = null!;

	public int LastSeenFrame;

	private bool anyApplied;

	private string? lastAppliedKey;

	/// <summary>上次应用后实际观测到的真实异种基因集合；用于避免模组基因副作用导致每帧反复重试。</summary>
	private string? lastObservedLiveKey;

	public static bool IsActiveFor(PreviewAppearanceState state, Pawn pawn)
	{
		PreviewAppearanceDebugSession? session = Active;
		return session != null && session.OwnerState == state && session.Target == pawn;
	}

	public static PreviewAppearanceDebugSession? TryEnter(PreviewAppearanceState owner, Pawn target, PreviewAppearanceModel baselineModel, Pawn baselineShadow, PreviewAppearanceSpec rawBaselineSpec)
	{
		if (Active != null || target?.genes == null || baselineShadow == null || rawBaselineSpec == null)
		{
			return null;
		}
		FrozenGeneState? frozen = FrozenGeneState.Capture(target);
		if (frozen == null)
		{
			return null;
		}
		PreviewAppearanceDebugSession session = new()
		{
			OwnerState = owner,
			Target = target,
			TargetLabel = target.LabelShortCap,
			// 冻结未规范化的原始基线用于恢复真实 Pawn（Resolve 展示时会自行换算标称色）。
			FrozenBaselineSpec = rawBaselineSpec.Clone(),
			FrozenBaselineShadow = baselineShadow,
			FrozenBeforeActiveGenes = new List<GeneDef>(baselineModel.BeforeActiveGenes),
			FrozenGenes = frozen,
			LastSeenFrame = Time.frameCount
		};
		Active = session;
		Log.Message(LogPrefix + $"enter target={session.TargetLabel} xeno=[{frozen.XenogeneKey()}] endo={frozen.EndogeneDefs.Count}");
		return session;
	}

	public void Touch()
	{
		LastSeenFrame = Time.frameCount;
	}

	/// <summary>
	/// 按当前预览语义推导目标基因并应用到真实 Pawn：植入语义（或选择非空）时使用模拟后的异种基因列表；
	/// 非植入语义且未选择基因时回到冻结基线。仅当与上次应用 / 真实状态不同才执行真实 API，避免每帧重复触发副作用。
	/// </summary>
	public void ApplyIfNeeded(GenePreviewSnapshot snapshot, bool implantSemantics)
	{
		if (Target == null || snapshot?.Sim == null || Target.genes == null)
		{
			return;
		}
		List<GeneDef> desired = new();
		bool simClearsOrAdds = implantSemantics || snapshot.Sim.XenogermGenes.Count > 0;
		if (simClearsOrAdds)
		{
			List<Gene> simXeno = snapshot.Sim.Genes.Xenogenes;
			for (int i = 0; i < simXeno.Count; i++)
			{
				GeneDef? def = simXeno[i]?.def;
				if (def != null)
				{
					desired.Add(def);
				}
			}
		}
		else
		{
			desired.AddRange(FrozenGenes.XenogeneDefs);
		}
		string desiredKey = CanonicalDefKey(desired);
		string frozenKey = CanonicalDefKey(FrozenGenes.XenogeneDefs);
		if (desiredKey == frozenKey && !anyApplied && FrozenGenes.MatchesLive(Target))
		{
			// 尚未改动且目标仍与冻结基线一致：不执行任何真实 API。
			return;
		}
		string currentKey = CanonicalLiveXenoKey(Target.genes);
		if (currentKey == desiredKey)
		{
			// 实际基因集合已与目标一致（可能顺序不同或由模组/外部改动达成）：无需再调用真实 API。
			lastAppliedKey = desiredKey;
			lastObservedLiveKey = currentKey;
			return;
		}
		if (desiredKey == lastAppliedKey && currentKey == lastObservedLiveKey)
		{
			// 上次已经按差异应用过，真实集合仍是应用后的观测值（例如模组基因的 PostAdd 追加了额外基因）：
			// 不再每帧重试，等目标或实际集合再次变化。
			return;
		}
		try
		{
			ApplyGenes(Target, desired);
			lastAppliedKey = desiredKey;
			lastObservedLiveKey = CanonicalLiveXenoKey(Target.genes);
			anyApplied = true;
			Touch();
			PreviewAppearanceShadowPawn.MarkDirty(Target);
			Log.Message(LogPrefix + $"apply target={TargetLabel} xeno=[{desiredKey}]");
		}
		catch (Exception ex)
		{
			// 写入中途异常可能留下半套基因：立即关闭会话并走完整恢复路径（恢复失败也会记录残留）。
			Log.Error(LogPrefix + $"apply failed target={TargetLabel} xeno=[{desiredKey}]\n{ex}");
			try
			{
				CloseAndRestore(persistDisable: true, silent: true);
			}
			catch (Exception restoreEx)
			{
				Log.Error(LogPrefix + $"apply failure restore failed target={TargetLabel}\n{restoreEx}");
			}
		}
	}

	private void ApplyGenes(Pawn target, List<GeneDef> desired)
	{
		Pawn_GeneTracker tracker = target.genes;
		// 不再调用 SetXenotype(Baseliner)：其内部会 ClearXenogenes + 重新添加该异种全部基因，
		// 每次切换预览基因都触发全部模组基因的 PostRemove/PostAdd 副作用。
		// 改为保留当前外源基因集合，只增删差异基因，仅在必要时校正异种元数据。
		if (PreviewAppearanceReflection.GetXenotype(tracker) != XenotypeDefOf.Baseliner)
		{
			tracker.SetXenotypeDirect(XenotypeDefOf.Baseliner);
		}
		tracker.xenotypeName = FrozenGenes.XenotypeName;
		tracker.iconDef = FrozenGenes.IconDef;
		tracker.hybrid = FrozenGenes.Hybrid;
		// 直写期间预览不同的基因集合：保留进入调试前的自定义简介，避免被 XD 的 SetXenotypeDirect 后置补丁清空。
		if (FrozenGenes.Description != null)
		{
			XdCompat.SetDescription(tracker, FrozenGenes.Description);
		}
		ApplyXenoDiff(tracker, desired);
	}

	/// <summary>按多重集合差异同步外源基因：移除多余实例、按目标顺序补齐缺失实例，相同基因不重复触发移除/添加。</summary>
	private static void ApplyXenoDiff(Pawn_GeneTracker tracker, IReadOnlyList<GeneDef> desired)
	{
		List<GeneDef> desiredDefs = new(desired.Count);
		Dictionary<GeneDef, int> want = new();
		for (int i = 0; i < desired.Count; i++)
		{
			GeneDef? def = desired[i];
			if (def == null)
			{
				continue;
			}
			desiredDefs.Add(def);
			want.TryGetValue(def, out int count);
			want[def] = count + 1;
		}
		Dictionary<GeneDef, int> keepBudget = new(want);
		List<Gene> current = new(tracker.Xenogenes);
		List<Gene> toRemove = new();
		for (int i = 0; i < current.Count; i++)
		{
			Gene gene = current[i];
			GeneDef? def = gene?.def;
			if (def != null && keepBudget.TryGetValue(def, out int left) && left > 0)
			{
				keepBudget[def] = left - 1;
				continue;
			}
			if (gene != null)
			{
				toRemove.Add(gene);
			}
		}
		for (int i = 0; i < toRemove.Count; i++)
		{
			tracker.RemoveGene(toRemove[i]);
		}
		// 补齐差异；每次添加前重新计算缺口，容忍 PostAdd 副作用顺手增删其他基因。
		for (int i = 0; i < desiredDefs.Count; i++)
		{
			GeneDef def = desiredDefs[i];
			if (want.TryGetValue(def, out int targetCount) && targetCount <= 1)
			{
				if (!HasXenogene(tracker, def))
				{
					tracker.AddGene(def, xenogene: true);
				}
				continue;
			}
			int need = 1;
			if (want.TryGetValue(def, out int total))
			{
				need = total;
			}
			int have = CountXenogene(tracker, def);
			for (int n = have; n < need; n++)
			{
				tracker.AddGene(def, xenogene: true);
			}
		}
	}

	private static bool HasXenogene(Pawn_GeneTracker tracker, GeneDef def)
	{
		return CountXenogene(tracker, def) > 0;
	}

	private static int CountXenogene(Pawn_GeneTracker tracker, GeneDef def)
	{
		int count = 0;
		List<Gene> xeno = tracker.Xenogenes;
		for (int i = 0; i < xeno.Count; i++)
		{
			if (xeno[i]?.def == def)
			{
				count++;
			}
		}
		return count;
	}

	/// <summary>关闭会话并尽力恢复；persistDisable 为 true 时把持久化调试开关置为 false 并立即落盘。</summary>
	public void CloseAndRestore(bool persistDisable, bool silent = false)
	{
		if (Active == this)
		{
			Active = null;
		}
		if (persistDisable)
		{
			AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.appearancePreviewDebugDirectEdit, false);
			AsqGeneAssemblerPreviewSettings.Flush();
		}
		bool restored = false;
		string? residual = null;
		bool targetLost = Target == null || Target.Destroyed || Target.Dead || Target.genes == null;
		try
		{
			if (targetLost)
			{
				Log.Message(LogPrefix + $"exit target={TargetLabel} (target lost, skip restore)");
			}
			else if (Target is { genes: not null } liveTarget && (anyApplied || !FrozenGenes.MatchesLive(liveTarget)))
			{
				restored = FrozenGenes.Restore(liveTarget);
				// 基因 API 的 Notify_GenesChanged 不会撤销已随基因写入的发色 / 肤色等外观；再把进入调试时冻结的原始外形字段写回真实 Pawn。
				PreviewAppearanceShadowPawn.ApplyAppearance(liveTarget, FrozenBaselineSpec, restoreRealPawn: true);
				PreviewAppearanceShadowPawn.MarkDirty(liveTarget);
				residual = restored ? null : FrozenGenes.DescribeResidual(liveTarget);
			}
		}
		catch (Exception ex)
		{
			residual = "restore exception: " + ex.Message;
			Log.Error(LogPrefix + $"restore failed target={TargetLabel}\n{ex}");
		}
		if (!anyApplied)
		{
			Log.Message(LogPrefix + $"exit target={TargetLabel} (no real edits applied)");
		}
		if (residual == null || targetLost)
		{
			if (!targetLost)
			{
				Log.Message(LogPrefix + $"exit target={TargetLabel} restore=ok genes=[{FrozenGenes.XenogeneKey()}]");
			}
		}
		else
		{
			Log.Error(LogPrefix + $"exit target={TargetLabel} restore=residual residual={residual}");
			if (!silent)
			{
				Messages.Message("Asq_Appearance_Debug_ResidualText".Translate(TargetLabel, residual),
					MessageTypeDefOf.NegativeEvent, historical: false);
			}
		}
		PreviewAppearanceState? owner = OwnerState;
		OwnerState = null!;
		owner?.OnDebugSessionClosed(this);
	}

	/// <summary>宿主失活时由每局组件驱动：面板超过约半秒没再绘制就自动退出并恢复。</summary>
	public static void GameTick()
	{
		PreviewAppearanceDebugSession? session = Active;
		if (session == null)
		{
			return;
		}
		try
		{
			if (session.Target == null || session.Target.Destroyed || session.Target.Dead || session.Target.genes == null)
			{
				session.CloseAndRestore(persistDisable: true);
				return;
			}
			if (Time.frameCount - session.LastSeenFrame > 30)
			{
				session.CloseAndRestore(persistDisable: false);
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce(LogPrefix + "GameTick failed: " + ex.Message, 0x5A170020);
		}
	}

	/// <summary>读档 / 新游戏 / 退出前调用：丢弃会话并尽力恢复（不弹消息）。</summary>
	public static void CloseActiveOnGameReset()
	{
		PreviewAppearanceDebugSession? session = Active;
		if (session == null)
		{
			return;
		}
		try
		{
			session.CloseAndRestore(persistDisable: false, silent: true);
		}
		catch (Exception ex)
		{
			Active = null;
			Log.Error(LogPrefix + "CloseActiveOnGameReset failed: " + ex.Message);
		}
	}

	private static string CanonicalDefKey(IReadOnlyList<GeneDef> defs)
	{
		List<string> names = new(defs.Count);
		for (int i = 0; i < defs.Count; i++)
		{
			if (defs[i] != null)
			{
				names.Add(defs[i].defName);
			}
		}
		names.Sort(StringComparer.Ordinal);
		return string.Join(",", names);
	}

	private static string CanonicalLiveXenoKey(Pawn_GeneTracker tracker)
	{
		List<string> names = new();
		List<Gene> xeno = tracker.Xenogenes;
		for (int i = 0; i < xeno.Count; i++)
		{
			GeneDef? def = xeno[i]?.def;
			if (def != null)
			{
				names.Add(def.defName);
			}
		}
		names.Sort(StringComparer.Ordinal);
		return string.Join(",", names);
	}

	}