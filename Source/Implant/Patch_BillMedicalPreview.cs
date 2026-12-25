using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 已有“植入异种胚芽”手术账单旁的只读预览按钮：条件不满足时不绘制，点击不修改账单。
/// </summary>
[HarmonyPatch(typeof(Bill), "DoConfigInterface")]
internal static class Patch_BillMedicalPreview
{
	private static void Postfix(Bill __instance, Rect rect, Color baseColor)
	{
		try
		{
			if (__instance is not Bill_Medical bill)
			{
				return;
			}
			if (bill.recipe?.Worker is not Recipe_ImplantXenogerm)
			{
				return;
			}
			Xenogerm? xenogerm = bill.xenogerm;
			if (xenogerm == null || xenogerm.Destroyed)
			{
				return;
			}
			GeneSet? set = xenogerm.GeneSet;
			if (set == null)
			{
				return;
			}
			List<GeneDef> genes = set.GenesListForReading;
			if (genes == null)
			{
				return;
			}
			bool hasGene = false;
			for (int i = 0; i < genes.Count; i++)
			{
				if (genes[i] != null)
				{
					hasGene = true;
					break;
				}
			}
			if (!hasGene)
			{
				return;
			}

			Pawn? pawn = ResolveGiver(bill);
			if (pawn == null || pawn.genes == null || !GeneAssemblerUtil.IsValidOnCurrentMap(pawn))
			{
				return;
			}

			// 原版信息卡按钮位于 (xMax-24, yMax-24)；预览按钮放在其左侧 4px。
			Rect buttonRect = new(rect.xMax - 52f, rect.yMax - 24f, 24f, 24f);
			if (Widgets.ButtonImageFitted(buttonRect, TexButton.Info, baseColor))
			{
				Find.WindowStack.Add(Dialog_XenogermImplantPreview.CreateReadOnly(pawn, xenogerm));
				if (Event.current != null)
				{
					Event.current.Use();
				}
			}
			TooltipHandler.TipRegion(buttonRect, "Asq_Implant_PreviewButton".Translate());
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 手术账单预览按钮绘制失败：\n" + ex, 0x4A1B2C53);
		}
	}

	/// <summary>防御式取账单目标人物：billGiver 为尸体时取 InnerPawn；非人物返回 null（不抛异常）。</summary>
	private static Pawn? ResolveGiver(Bill_Medical bill)
	{
		IBillGiver? giver = bill.billStack?.billGiver;
		if (giver is Pawn pawn)
		{
			return pawn;
		}
		if (giver is Corpse corpse)
		{
			return corpse.InnerPawn;
		}
		return null;
	}
}
