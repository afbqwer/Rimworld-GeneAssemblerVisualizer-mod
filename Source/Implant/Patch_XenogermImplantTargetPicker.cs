using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 包装 <see cref="Xenogerm.GetGizmos"/> 返回的惰性序列：原地替换“植入异种胚芽…”命令的 action，
/// 改为打开带预览的目标人物选择窗口；找不到命令 / 设置要求原版界面 / 构造失败时回退原版动作。
/// </summary>
[HarmonyPatch(typeof(Xenogerm), nameof(Xenogerm.GetGizmos))]
internal static class Patch_Xenogerm_GetGizmos_TargetPicker
{
	private const int LogKeyConstructFailed = 0x4A1B2C7E;

	private const int LogKeyVanillaFailed = 0x4A1B2C7F;

	private static void Postfix(Xenogerm __instance, ref IEnumerable<Gizmo> __result)
	{
		if (__result == null || !ModsConfig.BiotechActive)
		{
			return;
		}
		if (AsqGeneAssemblerPreviewSettings.useVanillaImplantUI)
		{
			return;
		}
		if (!IsEligible(__instance))
		{
			return;
		}
		__result = Wrap(__instance, __result);
	}

	private static bool IsEligible(Xenogerm? xenogerm)
	{
		return xenogerm != null && !xenogerm.Destroyed && xenogerm.Spawned && xenogerm.Map == Find.CurrentMap
			&& ImplantabilityEvaluator.HasAnyGene(xenogerm);
	}

	private static IEnumerable<Gizmo> Wrap(Xenogerm xenogerm, IEnumerable<Gizmo> source)
	{
		foreach (Gizmo gizmo in source)
		{
			if (gizmo is Command_Action command && command.action != null && IsImplantTargetCommand(command))
			{
				Action vanilla = command.action;
				command.action = () => OpenPickerOrFallback(xenogerm, vanilla);
			}
			yield return gizmo;
		}
	}

	private static bool IsImplantTargetCommand(Command_Action command)
	{
		string? label = command.defaultLabel;
		if (string.IsNullOrEmpty(label))
		{
			return false;
		}
		string expected = "ImplantXenogerm".Translate() + "...";
		return label == expected || label.StartsWith(expected, StringComparison.Ordinal);
	}

	private static void OpenPickerOrFallback(Xenogerm xenogerm, Action vanilla)
	{
		if (!ModsConfig.BiotechActive || AsqGeneAssemblerPreviewSettings.useVanillaImplantUI || !IsEligible(xenogerm))
		{
			InvokeVanilla(vanilla);
			return;
		}
		try
		{
			Find.WindowStack.Add(new Dialog_XenogermImplantTargetSelect(xenogerm, vanilla));
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 植入目标选择窗口构造失败，已回退原版目标菜单：\n" + ex, LogKeyConstructFailed);
			InvokeVanilla(vanilla);
		}
	}

	private static void InvokeVanilla(Action vanilla)
	{
		try
		{
			vanilla();
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 执行原版植入目标菜单失败：\n" + ex, LogKeyVanillaFailed);
		}
	}
}
