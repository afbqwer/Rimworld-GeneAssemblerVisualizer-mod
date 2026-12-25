using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

public static class GeneAssemblerUtil
{
	public static bool IsValidOnCurrentMap(Pawn? pawn)
	{
		if (pawn == null || pawn.Destroyed || pawn.Dead || !pawn.Spawned)
		{
			return false;
		}
		Map? map = Find.CurrentMap;
		return map != null && pawn.Map == map;
	}

	public static Building_GeneAssembler? FindAssembler()
	{
		Map? map = Find.CurrentMap;
		return map?.listerBuildings.AllBuildingsColonistOfClass<Building_GeneAssembler>().FirstOrDefault();
	}

	/// <summary>
	/// 复刻原版 Building_GeneAssembler.GetGizmos 的研究 / 供电禁用条件与文案。
	/// 不再要求“有可用基因包”：新版界面内置沙盒模式，空基因库也可打开窗口自由查看全部基因并保存模板。
	/// 返回 null 表示该装配器可打开重组界面。
	/// </summary>
	public static string? GetGateFailure(Building_GeneAssembler? assembler)
	{
		if (assembler == null)
		{
			return "Asq_NoGeneAssemblerOnMap".Translate().ToString();
		}
		if (!assembler.def.IsResearchFinished)
		{
			List<ResearchProjectDef>? prerequisites = assembler.def.researchPrerequisites;
			string missing = prerequisites == null
				? string.Empty
				: prerequisites.Where(x => !x.IsFinished).Select(x => x.label).ToCommaList(useAnd: true).CapitalizeFirst();
			return "MissingRequiredResearch".Translate().ToString() + ": " + missing;
		}
		if (!assembler.PowerOn)
		{
			return "CannotUseNoPower".Translate().ToString();
		}
		return null;
	}

	/// <summary>
	/// 在当前地图的殖民者基因装配器中挑选可用的机器：优先返回空闲且满足原版门控的机器；
	/// 若只有正在装配中的合格机器，也返回它（原版 Working 时仍可打开对话框，由 Accept 的确认框处理覆盖）。
	/// 都不满足时返回 null，并通过 <paramref name="failure"/> 给出与原版相同的禁用原因。
	/// </summary>
	public static Building_GeneAssembler? FindUsableAssembler(out string? failure)
	{
		Map? map = Find.CurrentMap;
		Building_GeneAssembler? firstFailed = null;
		string? firstFailure = null;
		Building_GeneAssembler? firstUsableWorking = null;
		if (map != null)
		{
			List<Building_GeneAssembler> assemblers = map.listerBuildings.AllBuildingsColonistOfClass<Building_GeneAssembler>().ToList();
			for (int i = 0; i < assemblers.Count; i++)
			{
				Building_GeneAssembler assembler = assemblers[i];
				if (assembler == null || assembler.Destroyed || !assembler.Spawned)
				{
					continue;
				}
				string? reason = GetGateFailure(assembler);
				if (reason == null)
				{
					if (!assembler.Working)
					{
						failure = null;
						return assembler;
					}
					firstUsableWorking ??= assembler;
					continue;
				}
				if (firstFailed == null)
				{
					firstFailed = assembler;
					firstFailure = reason;
				}
			}
		}
		if (firstUsableWorking != null)
		{
			failure = null;
			return firstUsableWorking;
		}
		failure = firstFailed != null ? firstFailure : "Asq_NoGeneAssemblerOnMap".Translate().ToString();
		return null;
	}

	public static bool OpenAssemblerUI(float offset = 40f, Pawn? initialPawn = null)
	{
		Building_GeneAssembler? assembler = FindUsableAssembler(out string? failure);
		if (assembler == null)
		{
			Messages.Message(failure ?? "Asq_NoGeneAssemblerOnMap".Translate().ToString(), MessageTypeDefOf.RejectInput, false);
			return false;
		}

		// 直接打开原版对话框。本入口先按原版 GetGizmos 的三条禁用条件（研究 / 供电 / 有电可用基因包）校验；
		// 只约束本 mod 的新入口，不介入原版齿轮或其它模组的窗口打开路径。
		Dialog_CreateXenogerm dialog = new(assembler);
		// 初始预览目标随窗口状态一起保存：窗口关闭即释放，不残留到后续打开的窗口。
		if (initialPawn != null)
		{
			PreviewPawnSelection.Select(dialog, initialPawn);
		}
		Find.WindowStack.Add(dialog);
		dialog.windowRect.x += offset;
		return true;
	}
}