using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// DMSSR 基因窃取窗口（Window_DMSGeneOperation，仅 Theft 操作）与基因重建窗口（Window_DMSGeneRebuildSetup）的“预览”按钮注入。
/// 由 <see cref="HarmonyInit"/> 在 DmssrCompat 探测通过后手动调用 <see cref="Install"/> 挂载；
/// 未安装 DMSSR 或成员不匹配时不挂补丁，其余 DMSSR 操作窗口（剥离 / 复制 / 诱变）不显示预览按钮，原窗口行为完全不变。
/// </summary>
internal static class Patch_DmssrGeneFarmPreview
{
	private const float ButtonHeight = 24f;

	private const float ButtonMinWidth = 76f;

	private const float ButtonMaxWidth = 140f;

	private static bool installed;

	public static void Install(Harmony harmony)
	{
		if (installed || harmony == null || !DmssrCompat.IsAvailable)
		{
			return;
		}
		installed = true;
		Type? opType = DmssrCompat.OperationWindowType;
		Type? rbType = DmssrCompat.RebuildWindowType;
		if (opType != null)
		{
			MethodInfo? target = AccessTools.Method(opType, "DoWindowContents", new[] { typeof(Rect) });
			if (target != null)
			{
				harmony.Patch(target, postfix: new HarmonyMethod(typeof(Patch_DmssrGeneFarmPreview), nameof(Postfix_OperationWindow)));
			}
			else
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 未找到 DMSSR.Window_DMSGeneOperation.DoWindowContents(Rect)，基因窃取窗口预览按钮未注入。", 0x4A1B2C7B);
			}
		}
		if (rbType != null)
		{
			MethodInfo? target = AccessTools.Method(rbType, "DoWindowContents", new[] { typeof(Rect) });
			if (target != null)
			{
				harmony.Patch(target, postfix: new HarmonyMethod(typeof(Patch_DmssrGeneFarmPreview), nameof(Postfix_RebuildWindow)));
			}
			else
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 未找到 DMSSR.Window_DMSGeneRebuildSetup.DoWindowContents(Rect)，基因重建窗口预览按钮未注入。", 0x4A1B2C7C);
			}
		}
	}

	private static void Postfix_OperationWindow(Window __instance, Rect inRect)
	{
		try
		{
			if (!DmssrCompat.IsPreviewableOperationWindow(__instance) || !DmssrCompat.IsOperationWindowInteractive(__instance))
			{
				return;
			}
			// 与 DMSSR DrawContentsInternal 的 header 对齐：val = inRect.ContractedBy(6)，header = new Rect(val.x + 12, val.y, val.width - 24, 28)。
			Rect header = new Rect(inRect.x + 18f, inRect.y + 7f, inRect.width - 36f, 28f);
			DrawPreviewButton(__instance, header);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] DMSSR 基因窃取窗口预览按钮绘制失败：\n" + ex, 0x4A1B2C7D);
		}
	}

	private static void Postfix_RebuildWindow(Window __instance, Rect inRect)
	{
		try
		{
			if (!DmssrCompat.IsRebuildWindow(__instance))
			{
				return;
			}
			// 与 DMSSR 的 header = new Rect(inRect.x, inRect.y, inRect.width - 28f, 30f) 对齐。
			Rect header = new Rect(inRect.x, inRect.y, inRect.width - 28f, 30f);
			DrawPreviewButton(__instance, header);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] DMSSR 基因重建窗口预览按钮绘制失败：\n" + ex, 0x4A1B2C7E);
		}
	}

	private static void DrawPreviewButton(Window sourceWindow, Rect header)
	{
		WindowStack? stack = Find.WindowStack;
		if (stack == null || !stack.IsOpen(sourceWindow) || !stack.GetsInput(sourceWindow))
		{
			return;
		}
		// 原窗口顶部有自身标题 / 信息按钮；动画结束且当前窗口可接收输入时才显示预览入口，避免动画期间与关闭过程中误触。
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		string label = "Asq_GeneFarm_PreviewButton".Translate();
		float width = Mathf.Clamp(Text.CalcSize(label).x + 20f, ButtonMinWidth, ButtonMaxWidth);
		Rect buttonRect = new(header.xMax - width, header.yMin + 2f, width, ButtonHeight);
		bool clicked = Widgets.ButtonText(buttonRect, label);
		Text.Font = oldFont;
		if (Mouse.IsOver(buttonRect))
		{
			TooltipHandler.TipRegion(buttonRect, "Asq_GeneFarm_PreviewButtonTip".Translate());
		}
		if (clicked)
		{
			Dialog_DmssrGeneFarmPreview.Open(sourceWindow);
		}
	}
}