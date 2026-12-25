using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 预览目标殖民者的选择逻辑与选择菜单。选择值（跨窗口记忆）存放在装配器根窗口的
/// <see cref="AssemblerUIState"/> 上（ConditionalWeakTable 挂在 Dialog_CreateXenogerm 上，窗口关闭即释放），
/// 子窗口通过与根窗口共享的 AssemblerUIState 读写。
/// 另外在每局组件上以 thingIDNumber 记录上次选择的预览目标（LastOpenedPawnId，不存 Pawn 引用），
/// 供关闭根窗口后从普通入口重新打开时恢复到上次的人物。
/// </summary>
internal static class PreviewPawnSelection
{
	/// <summary>读取某个装配器根窗口当前的预览目标；该窗口还没有状态时返回 null。</summary>
	public static Pawn? GetSelected(Dialog_CreateXenogerm dialog)
	{
		return AssemblerUIState.Peek(dialog)?.PreviewPawn;
	}

	/// <summary>显式设置某个装配器窗口的预览目标（例如从基因标签页点击“打开基因装配器”时传入初始目标）。</summary>
	public static void Select(Dialog_CreateXenogerm dialog, Pawn? pawn)
	{
		if (pawn == null || pawn.genes == null || !GeneAssemblerUtil.IsValidOnCurrentMap(pawn))
		{
			return;
		}
		AssemblerUIState state = AssemblerUIState.GetOrCreate(dialog);
		state.PreviewPawn = pawn;
		RecordLastOpenedPawn(pawn);
	}

	public static void EnsureSelected(Dialog_CreateXenogerm dialog, AssemblerUIState? state = null)
	{
		state ??= AssemblerUIState.GetOrCreate(dialog);
		// 先校验残留：已销毁、死亡、未生成或不在当前地图时丢弃。
		if (!GeneAssemblerUtil.IsValidOnCurrentMap(state.PreviewPawn))
		{
			state.PreviewPawn = null;
		}
		if (state.PreviewPawn != null)
		{
			RecordLastOpenedPawn(state.PreviewPawn);
			return;
		}
		// 新打开的根窗口先尝试恢复本局上一次选择的预览目标（按 thingIDNumber 在当前地图候选里找回）。
		Pawn? lastOpened = ResolveLastOpenedPawn();
		if (lastOpened != null)
		{
			state.PreviewPawn = lastOpened;
			return;
		}
		Map? map = Find.CurrentMap;
		if (map != null)
		{
			Pawn? picked = EnumerateCandidates(map)
				.OrderBy(SortGroup)
				.ThenBy(p => p.LabelShortCap)
				.FirstOrDefault();
			state.PreviewPawn = picked;
			if (picked != null)
			{
				RecordLastOpenedPawn(picked);
			}
		}
	}

	private static void RecordLastOpenedPawn(Pawn pawn)
	{
		GeneAssemblerPreviewGameComponent? component = GeneAssemblerPreviewGameComponent.Instance;
		if (component != null)
		{
			component.LastOpenedPawnId = pawn.thingIDNumber;
		}
	}

	/// <summary>按 thingIDNumber 在当前地图的已生成候选里找回上次的预览目标；找不到则清掉过期的 ID。</summary>
	private static Pawn? ResolveLastOpenedPawn()
	{
		GeneAssemblerPreviewGameComponent? component = GeneAssemblerPreviewGameComponent.Instance;
		int lastId = component?.LastOpenedPawnId ?? -1;
		if (lastId < 0)
		{
			return null;
		}
		Map? map = Find.CurrentMap;
		if (map != null)
		{
			foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
			{
				if (pawn.thingIDNumber == lastId && IsPreviewCandidate(pawn))
				{
					return pawn;
				}
			}
		}
		component!.LastOpenedPawnId = -1;
		return null;
	}

	/// <summary>在装配器窗口内打开人物选择窗口，选中后写回该窗口的 AssemblerUIState。</summary>
	public static void ShowWindow(Dialog_CreateXenogerm dialog)
	{
		Pawn? current = GetSelected(dialog);
		Dialog_XenogermImplantTargetSelect window = new(p => Select(dialog, p), current);
		Find.WindowStack.Add(window);
	}

	/// <summary>给定 Pawn 是否仍是当前地图上可选的预览候选（存活、已生成、有人类基因追踪器）。</summary>
	public static bool IsCandidate(Pawn? pawn)
	{
		Map? map = Find.CurrentMap;
		return pawn != null && map != null && pawn.Map == map && IsPreviewCandidate(pawn);
	}

	private static IEnumerable<Pawn> EnumerateCandidates(Map map)
	{
		return map.mapPawns.AllPawnsSpawned.Where(IsPreviewCandidate);
	}

	private static bool IsPreviewCandidate(Pawn pawn)
	{
		if (pawn.Destroyed || pawn.Dead || !pawn.Spawned || !pawn.RaceProps.Humanlike || pawn.genes == null)
		{
			return false;
		}
		return pawn.IsColonist || pawn.IsPrisonerOfColony || pawn.IsSlaveOfColony || (pawn.IsColonySubhuman && pawn.IsGhoul);
	}

	private static int SortGroup(Pawn pawn)
	{
		if (pawn.IsColonist)
		{
			return 0;
		}
		return pawn.IsPrisonerOfColony || pawn.IsSlaveOfColony ? 1 : 2;
	}
}
