using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 反射读取原版 <see cref="Dialog_SelectXenogerm"/> 的私有字段，供替换窗口复用原版的候选列表与回调。
/// 字段缺失时返回 false，调用方原样放行原版窗口。
/// </summary>
internal static class DialogSelectXenogermAccess
{
	private static readonly List<string> Missing = new();

	private static readonly FieldInfo? PawnField = ModReflection.Field(typeof(Dialog_SelectXenogerm), "pawn", Missing);

	private static readonly FieldInfo? XenogermsField = ModReflection.Field(typeof(Dialog_SelectXenogerm), "xenogerms", Missing);

	private static readonly FieldInfo? SelectedField = ModReflection.Field(typeof(Dialog_SelectXenogerm), "selected", Missing);

	private static readonly FieldInfo? OnSelectField = ModReflection.Field(typeof(Dialog_SelectXenogerm), "onSelect", Missing);

	static DialogSelectXenogermAccess()
	{
		ModReflection.ReportMissing("异种胚芽选择窗口", Missing);
	}

	public static bool IsAvailable => Missing.Count == 0;

	public static bool TryRead(Dialog_SelectXenogerm vanilla, out Pawn? pawn, out List<Xenogerm>? xenogerms, out Xenogerm? selected, out Action<Xenogerm>? onSelect)
	{
		pawn = null;
		xenogerms = null;
		selected = null;
		onSelect = null;
		if (!IsAvailable)
		{
			return false;
		}
		try
		{
			pawn = PawnField!.GetValue(vanilla) as Pawn;
			xenogerms = XenogermsField!.GetValue(vanilla) as List<Xenogerm>;
			selected = SelectedField!.GetValue(vanilla) as Xenogerm;
			onSelect = OnSelectField!.GetValue(vanilla) as Action<Xenogerm>;
			return pawn != null && xenogerms != null;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取原版异种胚芽选择窗口字段失败，已保留原版窗口：\n" + ex, 0x4A1B2C58);
			return false;
		}
	}
}

/// <summary>
/// 在窗口入栈时把原版 <see cref="Dialog_SelectXenogerm"/> 替换为带预览的选择窗口。
/// 覆盖健康面板手术入口以及其他 Mod 直接创建的原版选择窗口；任何异常都回退原版。
/// </summary>
[HarmonyPatch(typeof(WindowStack), nameof(WindowStack.Add), new[] { typeof(Window) })]
internal static class Patch_WindowStack_Add_SelectXenogerm
{
	private static void Prefix(ref Window window)
	{
		if (AsqGeneAssemblerPreviewSettings.useVanillaImplantUI)
		{
			return;
		}
		if (window is not Dialog_SelectXenogerm vanilla)
		{
			return;
		}
		try
		{
			if (!DialogSelectXenogermAccess.TryRead(vanilla, out Pawn? pawn, out List<Xenogerm>? xenogerms, out Xenogerm? selected, out Action<Xenogerm>? onSelect))
			{
				return;
			}
			window = new Dialog_XenogermImplantSelect(pawn!, xenogerms!, selected, onSelect);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 异种胚芽选择窗口构造失败，已保留原版窗口：\n" + ex, 0x4A1B2C59);
		}
	}
}

/// <summary>
/// 原版 <see cref="Dialog_SelectXenogerm"/> 顶部加一个“新版界面”按钮，与装配器原版界面上的切回按钮一致。
/// </summary>
[HarmonyPatch(typeof(Dialog_SelectXenogerm), nameof(Dialog_SelectXenogerm.DoWindowContents))]
internal static class Patch_DialogSelectXenogerm_NewUIButton
{
	private const float ButtonWidth = 34f;

	private static void Postfix(Dialog_SelectXenogerm __instance, Rect rect)
	{
		if (!DialogSelectXenogermAccess.IsAvailable)
		{
			return;
		}
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		try
		{
			Text.Font = GameFont.Small;
			Text.Anchor = TextAnchor.UpperLeft;
			GUI.color = Color.white;
			Rect buttonRect = new(rect.xMax - ButtonWidth, rect.yMin + 2f, ButtonWidth, 28f);
			if (Widgets.ButtonText(buttonRect, "Asq_SwitchUIButton".Translate()))
			{
				SwitchToNewUI(__instance);
				SoundDefOf.Tick_High.PlayOneShotOnCamera();
			}
			if (Mouse.IsOver(buttonRect))
			{
				TooltipHandler.TipRegion(buttonRect, "Asq_ImplantUI_SwitchToNewDesc".Translate());
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 原版异种胚芽窗口“新版界面”按钮绘制失败：\n" + ex, 0x4A1B2C60);
		}
		finally
		{
			Text.Font = oldFont;
			Text.Anchor = oldAnchor;
			GUI.color = oldColor;
		}
	}

	private static void SwitchToNewUI(Dialog_SelectXenogerm vanilla)
	{
		if (!DialogSelectXenogermAccess.TryRead(vanilla, out Pawn? pawn, out List<Xenogerm>? xenogerms, out Xenogerm? selected, out Action<Xenogerm>? onSelect))
		{
			return;
		}
		AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.useVanillaImplantUI, false);
		AsqGeneAssemblerPreviewSettings.Flush();
		try
		{
			Dialog_XenogermImplantSelect replacement = new(pawn!, xenogerms!, selected, onSelect);
			vanilla.Close();
			Find.WindowStack.Add(replacement);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 切回新版异种胚芽选择窗口失败，已保留原版窗口：\n" + ex, 0x4A1B2C5F);
		}
	}
}