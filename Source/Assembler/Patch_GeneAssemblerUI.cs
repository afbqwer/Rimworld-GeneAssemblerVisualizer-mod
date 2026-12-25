using System;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

[HarmonyPatch]
public static class Patch_GeneAssemblerUI
{
	/// <summary>新版基因装配器窗口的最小宽度：保证左侧基因库（至少 520）与右侧预览（至少 320）可同时显示。</summary>
	internal const float MinWindowWidth = 900f;

	/// <summary>新版基因装配器窗口的最小高度：保证标题栏、工具栏、主区域与底部面板不被压扁。</summary>
	internal const float MinWindowHeight = 520f;

	private const float DefaultWidthFactor = 0.7f;

	private const float DefaultHeightFactor = 0.85f;

	internal static Vector2 NewWindowSize()
	{
		// 记录过上次关闭尺寸时优先沿用；无论默认还是记录值都夹在当前屏幕与最小可用尺寸之间。
		float maxWidth = Mathf.Max(200f, UI.screenWidth - 20f);
		float maxHeight = Mathf.Max(200f, UI.screenHeight - 20f);
		Vector2 saved = AsqGeneAssemblerPreviewSettings.assemblerWindowSize;
		float width = saved.x > 0f ? saved.x : UI.screenWidth * DefaultWidthFactor;
		float height = saved.y > 0f ? saved.y : UI.screenHeight * DefaultHeightFactor;
		width = Mathf.Clamp(width, Mathf.Min(MinWindowWidth, maxWidth), maxWidth);
		height = Mathf.Clamp(height, Mathf.Min(MinWindowHeight, maxHeight), maxHeight);
		return new Vector2(width, height);
	}

	private static void ApplyNewWindowBehavior(Dialog_CreateXenogerm dialog)
	{
		// 原版 draggable 会把整个窗口当作拖拽热区，容易误拖；这里始终保持 draggable=false，
		// 拖动由标题栏调用 WindowResizeUtil.HandleTitleDrag 自行实现。
		// WindowOnGUI 只在进入绘制回调之前懒创建 resizer；在绘制中途首次开启缩放时，
		// EnableResize 会先反射补齐 resizer，避免同一帧后续 DoResizeControl 空引用。
		if (dialog.draggable || !dialog.resizeable)
		{
			WindowResizeUtil.EnableResize(dialog, MinWindowWidth, MinWindowHeight);
		}
	}

	private static void SaveWindowSizeOnClose(Dialog_CreateXenogerm dialog)
	{
		AssemblerUIState? state = AssemblerUIState.Peek(dialog);
		bool vanilla = state?.UseVanillaUI ?? AsqGeneAssemblerPreviewSettings.useVanillaUI;
		if (vanilla)
		{
			return;
		}
		Vector2 size = dialog.windowRect.size;
		if (float.IsNaN(size.x) || float.IsNaN(size.y) || float.IsInfinity(size.x) || float.IsInfinity(size.y)
			|| size.x < 200f || size.y < 200f)
		{
			return;
		}
		AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.assemblerWindowSize,
			new Vector2(Mathf.Round(size.x), Mathf.Round(size.y)));
	}

	internal static void SwitchToVanillaUI(Dialog_CreateXenogerm dialog)
	{
		AssemblerUIState state = AssemblerUIState.Get(dialog, dialog.windowRect.width);
		state.Appearance.CloseDebugIfOwned(persistDisable: true);
		// 原版界面不展示沙盒：切回前先停用沙盒，原版界面直接使用普通模式的已选基因包。
		if (state.ActiveSandbox != null)
		{
			SandboxSession.Exit(dialog, state);
		}
		state.UseVanillaUI = true;
		state.DraggingPreviewSplitter = false;
		// 特殊搜索模式期间跳过了原版 UpdateSearchResults，切回原版界面前按当前搜索框文本重新同步一次。
		GeneAssemblerDialogAccess.UpdateSearchResults(dialog);
		WindowResizeUtil.DisableResize(dialog);
		dialog.Notify_ResolutionChanged();
	}

	internal static void SwitchToNewUI(Dialog_CreateXenogerm dialog)
	{
		AssemblerUIState state = AssemblerUIState.Get(dialog, dialog.windowRect.width);
		state.UseVanillaUI = false;
		state.DraggingPreviewSplitter = false;
		// 切回新版时视图缓存一并重建。
		state.MarkViewDirty();
		WindowResizeUtil.EnableResize(dialog, MinWindowWidth, MinWindowHeight);
		dialog.Notify_ResolutionChanged();
	}

	[HarmonyPatch(typeof(GeneCreationDialogBase), "DoWindowContents")]
	[HarmonyPrefix]
	private static bool DoWindowContentsPrefix(GeneCreationDialogBase __instance, Rect rect)
	{
		if (__instance is not Dialog_CreateXenogerm dialog)
		{
			return true;
		}
		AssemblerUIState state = AssemblerUIState.Get(dialog, dialog.windowRect.width);
		state.NewUiDrawnThisCall = false;

		if (state.UseVanillaUI)
		{
			// 回退 / 切换回原版界面时恢复原版窗口行为（不可拖动、不可缩放）。
			if (dialog.draggable || dialog.resizeable)
			{
				WindowResizeUtil.DisableResize(dialog);
			}
			return true;
		}
		if (!GeneAssemblerDialogAccess.IsAvailable)
		{
			return true;
		}
		ApplyNewWindowBehavior(dialog);

		// 记录进入前的 GUI 状态，异常退出时在 catch 中恢复；各面板的 BeginGroup/BeginScrollView
		// 由自身 try/finally 保证闭合，避免抛异常后界面状态泄漏。
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		try
		{
			Dialog_CreateXenogermUI.Draw(dialog, rect);
			state.NewUiDrawnThisCall = true;
			return false;
		}
		catch (Exception ex)
		{
			// 本次窗口回退到原版界面（不写入全局设置）；用户仍可从原版界面手动切回新版重试。
			state.Appearance.CloseDebugIfOwned(persistDisable: true);
			// 异常时也先停用沙盒，让原版界面拿到普通模式自己的已选集合。
			if (state.ActiveSandbox != null)
			{
				try
				{
					SandboxSession.Exit(dialog, state);
					GeneAssemblerDialogAccess.UpdateSearchResults(dialog);
				}
				catch (Exception exitEx)
				{
					Log.ErrorOnce("[AsqGeneAssemblerPreview] 异常回退时退出沙盒失败：\n" + exitEx, 0x4A1B2C3E);
				}
			}
			state.FallbackToVanillaUI();
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 新版基因装配器界面绘制失败，本次已回退到原版界面：\n" + ex, 0x4A1B2C3D);
			Text.Font = oldFont;
			Text.Anchor = oldAnchor;
			GUI.color = oldColor;
			return true;
		}
	}

	[HarmonyPatch(typeof(GeneCreationDialogBase), "DoWindowContents")]
	[HarmonyPostfix]
	private static void DoWindowContentsPostfix(GeneCreationDialogBase __instance, Rect rect)
	{
		if (__instance is not Dialog_CreateXenogerm dialog)
		{
			return;
		}
		AssemblerUIState? state = AssemblerUIState.Peek(dialog);
		if (state == null || state.NewUiDrawnThisCall || !state.UseVanillaUI)
		{
			return;
		}
		// 原版顶部：标题在左，搜索框/模板按钮在右；在两者之间放一个返回新版界面的按钮（始终可点）。
		float searchLeft = rect.xMax - 604f;
		const float switchWidth = 34f;
		float buttonX = Mathf.Max(rect.xMin + 190f, searchLeft - 8f - switchWidth);
		Rect buttonRect = new(buttonX, rect.yMin + 4f, switchWidth, 28f);
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		if (Widgets.ButtonText(buttonRect, "Asq_SwitchUIButton".Translate()))
		{
			SwitchToNewUI(dialog);
			SoundDefOf.Tick_High.PlayOneShotOnCamera();
		}
		if (Mouse.IsOver(buttonRect))
		{
			TooltipHandler.TipRegion(buttonRect, "Asq_SwitchToNewDesc".Translate());
		}
		Text.Font = oldFont;
		Text.Anchor = oldAnchor;
	}

	[HarmonyPatch(typeof(Window), nameof(Window.PostClose))]
	[HarmonyPostfix]
	private static void WindowPostClosePostfix(Window __instance)
	{
		// 装配器窗口关闭时再统一写入设置，避免点击每个开关都触发一次写盘。
		if (__instance is Dialog_CreateXenogerm dialog)
		{
			AssemblerUIState? state = AssemblerUIState.Peek(dialog);
			// 关闭窗口时丢弃沙盒会话与草稿（沙盒选择不写回普通模式选择）。
			state?.Sandbox?.DeactivateForClose();
			if (state != null)
			{
				state.Sandbox = null;
			}
			// 装配器窗口持有 GenePreviewState（AssemblerUIState）；关闭时释放外形对比缓存并还原可能仍开启的调试直写会话。
			state?.Appearance.Clear();
			SaveWindowSizeOnClose(dialog);
			AsqGeneAssemblerPreviewSettings.Flush();
		}
	}

	[HarmonyPatch(typeof(Dialog_CreateXenogerm), "InitialSize", MethodType.Getter)]
	[HarmonyPrefix]
	private static bool InitialSizePrefix(Dialog_CreateXenogerm __instance, ref Vector2 __result)
	{
		if (AssemblerUIState.Peek(__instance)?.UseVanillaUI ?? AsqGeneAssemblerPreviewSettings.useVanillaUI)
		{
			return true;
		}
		__result = NewWindowSize();
		return false;
	}
}
