using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

[HarmonyPatch(typeof(ITab_Genes), "FillTab")]
public static class Patch_AddAssemblerButton_GenesTab
{
	private static readonly List<string> Missing = new();

	private static readonly PropertyInfo? SelThingProperty =
		ModReflection.Property(typeof(ITab), "SelThing", Missing);

	private static readonly FieldInfo? SizeField =
		ModReflection.Field(typeof(InspectTabBase), "size", Missing);

	private static readonly bool ReflectionReady = Missing.Count == 0;

	static Patch_AddAssemblerButton_GenesTab()
	{
		ModReflection.ReportMissing("基因页“打开基因装配器”按钮", Missing);
	}

	private static void Postfix(ITab_Genes __instance)
	{
		try
		{
			// 汇总预览激活时由共用面板接管页签，不再叠加“打开基因装配器”按钮。
			if (GenesTabStateTable.Get(__instance).Active)
			{
				return;
			}
			if (!ReflectionReady)
			{
				return;
			}
			if (SelThingProperty!.GetValue(__instance) is not Pawn pawn)
			{
				return;
			}
			if (!ModsConfig.BiotechActive || pawn.genes == null)
			{
				return;
			}

			Vector2 size = (Vector2)SizeField!.GetValue(__instance)!;

			GameFont oldFont = Text.Font;
			TextAnchor oldAnchor = Text.Anchor;
			try
			{
				Text.Font = GameFont.Small;
				Text.Anchor = TextAnchor.UpperLeft;

				// 原版 DrawGenesInfo 在开发者模式下把 Devtool 按钮画在标签页右上角 (size.x - 143, 5, 115, LineHeight)。
				// 本按钮与它同一行：有 Devtool 时紧挨其左侧，没有 Devtool 时直接占据右上角同一槽位（右缘对齐）。
				string label = "Asq_OpenGeneAssembler".Translate();
				float buttonWidth = Mathf.Max(115f, Text.CalcSize(label).x + 16f);
				float rightEdge = size.x - 28f;
				if (Prefs.DevMode)
				{
					rightEdge -= 115f + 6f;
				}
				Rect buttonRect = new(rightEdge - buttonWidth, 5f, buttonWidth, Text.LineHeight);
				// 本 mod 新入口的禁用态与原因提示，与 OpenAssemblerUI 预检查共用同一 GeneAssemblerUtil.GetGateFailure；
				// 仅约束本 mod 入口并与原版 GetGizmos 禁用条件保持一致，不介入原版或其它模组路径。
				GeneAssemblerUtil.FindUsableAssembler(out string? gateFailure);
				if (Widgets.ButtonText(buttonRect, label, drawBackground: true, doMouseoverSound: true, active: gateFailure == null))
				{
					// 预览目标随根窗口创建一并传入：状态挂在这次打开的 Dialog_CreateXenogerm 上，随窗口关闭释放。
					GeneAssemblerUtil.OpenAssemblerUI(95f, pawn);
				}
				if (gateFailure != null && Mouse.IsOver(buttonRect))
				{
					TooltipHandler.TipRegion(buttonRect, gateFailure);
				}
			}
			finally
			{
				Text.Font = oldFont;
				Text.Anchor = oldAnchor;
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 基因标签页按钮绘制失败：\n" + ex, 0x4A1B2C4B);
		}
	}
}