using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 植入异种胚芽的预览模态窗口：确认模式保留原版确认回调，只读模式不写入任何游戏状态。
/// 继承 <see cref="Dialog_MessageBox"/> 以复用原版的模态、暂停、输入拦截与 Esc/回车行为。
/// </summary>
internal sealed class Dialog_XenogermImplantPreview : Dialog_MessageBox
{
	private const float FooterBarHeight = 44f;

	private const float FooterButtonHeight = 30f;

	private const float ButtonWidth = 120f;

	private const float SwitchButtonWidth = 34f;

	private readonly GenePreviewContext context;

	private readonly GenePreviewState previewState = new();

	private readonly Xenogerm? xenogerm;

	private readonly Pawn? pawn;

	private readonly bool readOnly;

	private readonly PendingImplantContext? pendingContext;

	private bool fallbackToVanilla;

	private bool acceptExecuted;

	/// <summary>确认拦截用构造：从原版确认框复制按钮文案、动作、破坏性标记与层。</summary>
	internal Dialog_XenogermImplantPreview(PendingImplantContext pending, Dialog_MessageBox original)
		: base(original.text, original.buttonAText, original.buttonAAction, original.buttonBText, original.buttonBAction,
			original.title, original.buttonADestructive, original.acceptAction, original.cancelAction, original.layer)
	{
		pawn = pending.TargetPawn;
		xenogerm = pending.Xenogerm;
		pendingContext = pending;
		readOnly = false;
		context = GenePreviewContext.CreateImplant(pawn, xenogerm, GenePreviewMode.ImplantConfirm);
		// 拖动由 DrawCustom 调用 WindowResizeUtil.HandleTitleDrag 自行实现（仅标题区域），不使用原版整窗拖拽。
		resizeable = true;
		draggable = false;
	}

	private Dialog_XenogermImplantPreview(Pawn pawn, Xenogerm? xenogerm, GenePreviewMode mode)
		: base(TaggedString.Empty)
	{
		this.pawn = pawn;
		this.xenogerm = xenogerm;
		readOnly = mode == GenePreviewMode.ImplantReadOnly;
		context = GenePreviewContext.CreateImplant(pawn, xenogerm, mode);
		if (readOnly)
		{
			// 绘制异常回退到原版文本框时至少显示标题，避免出现空白窗口。
			text = "Asq_Implant_PreviewTitle".Translate(XenogermLabel());
		}
		forcePause = true;
		absorbInputAroundWindow = true;
		onlyOneOfTypeAllowed = false;
		closeOnAccept = true;
		closeOnCancel = true;
		acceptAction = null;
		cancelAction = null;
		// 拖动由 DrawCustom 调用 WindowResizeUtil.HandleTitleDrag 自行实现（仅标题区域），不使用原版整窗拖拽。
		resizeable = true;
		draggable = false;
	}

	/// <summary>已有手术账单的只读预览入口：不提供确认按钮，不修改账单或人物。</summary>
	internal static Dialog_XenogermImplantPreview CreateReadOnly(Pawn pawn, Xenogerm xenogerm)
	{
		return new Dialog_XenogermImplantPreview(pawn, xenogerm, GenePreviewMode.ImplantReadOnly);
	}

	/// <summary>只有目标人物有效且胚芽含至少一个基因时才拦截确认框；否则保留原版流程。</summary>
	internal static bool CanShow(PendingImplantContext pending)
	{
		if (pending == null)
		{
			return false;
		}
		Pawn? target = pending.TargetPawn;
		Xenogerm? germ = pending.Xenogerm;
		if (target == null || target.genes == null || !GeneAssemblerUtil.IsValidOnCurrentMap(target))
		{
			return false;
		}
		if (germ == null)
		{
			return false;
		}
		GeneSet? set = germ.GeneSet;
		if (set == null)
		{
			return false;
		}
		List<GeneDef> genes = set.GenesListForReading;
		if (genes != null)
		{
			for (int i = 0; i < genes.Count; i++)
			{
				if (genes[i] != null)
				{
					return true;
				}
			}
		}
		return false;
	}

	public override Vector2 InitialSize
	{
		get
		{
			// 与模板选择器同款紧凑尺寸：预览面板保持装配器右栏的自然宽度，不再横向拉伸；可拖拽、可缩放。
			float width = Mathf.Min(580f, UI.screenWidth - 40f);
			float height = Mathf.Min(660f, UI.screenHeight - 40f);
			return new Vector2(Mathf.Max(width, 200f), Mathf.Max(height, 200f));
		}
	}

	public override void DoWindowContents(Rect inRect)
	{
		WindowResizeUtil.ApplyMinSize(this, 460f, 520f);
		if (fallbackToVanilla)
		{
			base.DoWindowContents(inRect);
			return;
		}

		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		try
		{
			DrawCustom(inRect);
		}
		catch (Exception ex)
		{
			fallbackToVanilla = true;
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 植入预览窗口绘制失败，已回退原版确认框：\n" + ex, 0x4A1B2C52);
			Text.Font = oldFont;
			Text.Anchor = oldAnchor;
			GUI.color = oldColor;
			// 回退后原版按钮与回调仍然可用，确认/取消语义与原版一致。
			base.DoWindowContents(inRect);
		}
	}

	private void DrawCustom(Rect inRect)
	{
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		GUI.color = Color.white;

		// 帧推进：把上一帧悬停到的基因写回 HoveredGene，再清空收集器。
		previewState.HoveredGene = previewState.HoveredGeneNext;
		previewState.HoveredGeneNext = null;

		float top = inRect.yMin;

		// 1. 紧凑标题：胚芽图标 + 标题（含名称），“原版界面”切换按钮（只读模式无原版对应窗口，不显示）。
		string germName = XenogermLabel();
		Rect switchRect = new(inRect.xMax - SwitchButtonWidth, top + 1f, SwitchButtonWidth, 24f);
		float titleMaxX = readOnly ? inRect.xMax : switchRect.xMin - 8f;
		Rect titleRect = new(inRect.xMin, top, Mathf.Max(60f, titleMaxX - inRect.xMin), 28f);
		// 标题行整体（含胚芽图标、不含右侧切换按钮）作为拖拽热区。
		WindowResizeUtil.HandleTitleDrag(this, titleRect);
		float titleX = titleRect.xMin;
		Texture2D? icon = xenogerm?.iconDef?.Icon;
		if (icon != null)
		{
			Rect iconRect = new(titleX, top + 1f, 26f, 26f);
			Color oldIconColor = GUI.color;
			GUI.color = XenotypeDef.IconColor;
			GUI.DrawTexture(iconRect, icon);
			GUI.color = oldIconColor;
			titleX += 32f;
		}
		if (titleX > titleRect.xMin)
		{
			titleRect = new Rect(titleX, titleRect.yMin, Mathf.Max(20f, titleRect.xMax - titleX), titleRect.height);
		}
		Text.Font = GameFont.Medium;
		Widgets.Label(titleRect, "Asq_Implant_PreviewTitle".Translate(germName).Truncate(titleRect.width));
		Text.Font = GameFont.Small;
		if (!readOnly)
		{
			if (Widgets.ButtonText(switchRect, "Asq_SwitchUIButton".Translate()))
			{
				SwitchToVanillaUI();
				return;
			}
			if (Mouse.IsOver(switchRect))
			{
				TooltipHandler.TipRegion(switchRect, "Asq_ImplantUI_SwitchToVanillaDesc".Translate());
			}
		}
		top += 30f;

		// 2. 目标人物行（固定目标，不可切换；植入模式下预览面板不再重复人物标题）。
		Rect targetRow = new(inRect.xMin, top, inRect.width, 22f);
		string xenotype = pawn?.genes?.XenotypeLabelCap ?? Translator.Translate("Unknown").CapitalizeFirst();
		string pawnName = pawn?.LabelShortCap.ToString() ?? Translator.Translate("Unknown");
		string afterXenotype = ImplantPreviewUtil.XenotypeAfterLabel(xenogerm);
		Widgets.Label(targetRow, "Asq_Implant_TargetLineTransition".Translate(pawnName, xenotype, afterXenotype).Truncate(targetRow.width));
		if (pawn != null && Mouse.IsOver(targetRow))
		{
			TooltipHandler.TipRegion(targetRow, ImplantPreviewUtil.BuildPawnTooltip(pawn));
		}
		top += 24f;

		// 3. 共用预览面板（主体高度，底部按钮栏固定预留）。
		Rect panelRect = new(inRect.xMin, top, inRect.width, inRect.yMax - top - FooterBarHeight);
		GenePreviewPanel.Draw(panelRect, context, previewState);

		// 4. 底部警告摘要与按钮。
		Rect footerRect = new(inRect.xMin, inRect.yMax - FooterBarHeight, inRect.width, FooterBarHeight);
		DrawFooter(footerRect);
	}

	private void DrawFooter(Rect footerRect)
	{
		int buttonCount = readOnly ? 1 : 2;
		float buttonsWidth = ButtonWidth * buttonCount;
		Rect buttonsArea = new(footerRect.xMax - buttonsWidth - 8f, footerRect.yMin + 7f, buttonsWidth, FooterButtonHeight);
		float summaryLeft = footerRect.xMin;
		float summaryRight = buttonsArea.xMin - 8f;

		// 汇总/对比不改变植入结果：页脚始终保留原有最终代谢率与植入警告摘要，不绘制中性“汇总提示”。
		// 宽度足够时显示饥饿率倍率，否则只显示数值，完整过程仍在悬停提示中。
		(string summary, string? tooltip) = ImplantPreviewUtil.BuildWarningSummary(context, pawn, previewState.Cache);
		float maxFinalWidth = Mathf.Max(0f, summaryRight - summaryLeft - 64f);
		float fullWidth = ImplantPreviewUtil.MeasureFinalMetabolismLabel(context, pawn, previewState.Cache, out GenePreviewSnapshot? snapshot, includeHunger: true);
		bool includeHunger = fullWidth <= maxFinalWidth;
		float finalWidth = includeHunger ? fullWidth : ImplantPreviewUtil.MeasureFinalMetabolismLabel(snapshot);
		if (finalWidth > 0f && finalWidth <= maxFinalWidth)
		{
			Rect finalRect = new Rect(summaryRight - finalWidth, footerRect.yMin + 7f, finalWidth, FooterButtonHeight);
			ImplantPreviewUtil.DrawFinalMetabolismLabel(finalRect, snapshot, TextAnchor.MiddleRight, includeHunger);
			summaryRight = finalRect.xMin - 8f;
		}
		Rect summaryRect = new(summaryLeft, footerRect.yMin + 7f, Mathf.Max(0f, summaryRight - summaryLeft), FooterButtonHeight);

		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(summaryRect, summary.Truncate(summaryRect.width));
		if (Mouse.IsOver(summaryRect) && tooltip != null)
		{
			TooltipHandler.TipRegion(summaryRect, tooltip);
		}
		Text.Anchor = TextAnchor.UpperLeft;

		if (readOnly)
		{
			Rect closeRect = new(footerRect.xMax - ButtonWidth, footerRect.yMin + 7f, ButtonWidth, FooterButtonHeight);
			if (Widgets.ButtonText(closeRect, "Asq_Implant_Close".Translate()))
			{
				Close();
			}
			return;
		}

		Rect cancelRect = new(footerRect.xMax - ButtonWidth * 2f - 6f, footerRect.yMin + 7f, ButtonWidth, FooterButtonHeight);
		Rect confirmRect = new(footerRect.xMax - ButtonWidth, footerRect.yMin + 7f, ButtonWidth, FooterButtonHeight);
		if (Widgets.ButtonText(cancelRect, "Asq_Implant_Cancel".Translate()))
		{
			// 取消只关闭窗口，不执行原版确认回调，不产生任何账单变更。
			Close();
		}

		Color oldColor = GUI.color;
		GUI.color = new Color(1f, 0.3f, 0.35f);
		bool clicked = Widgets.ButtonText(confirmRect, "Asq_Implant_Confirm".Translate());
		GUI.color = oldColor;
		if (clicked)
		{
			DoAccept();
		}
	}

	private void DoAccept()
	{
		if (acceptExecuted)
		{
			return;
		}
		acceptExecuted = true;
		// 调试直写会改写真实 Pawn 基因：先退出并恢复原始状态，再执行原版植入回调，避免回调写入被关闭时的恢复覆盖。
		previewState.Appearance.ExitDebug(persistDisable: true);
		// 原样执行原版确认回调（删旧账单、建新账单、发信等）。
		// 回调异常只记录一次并关闭窗口，且 acceptExecuted 保证不会重复触发建房/发信等操作。
		try
		{
			(buttonAAction ?? acceptAction)?.Invoke();
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 植入确认回调执行失败：\n" + ex, 0x4A1B2C54);
		}
		finally
		{
			Close();
		}
	}

	public override void OnCancelKeyPressed()
	{
		// 取消/Esc 只关闭窗口，不调用确认回调。
		Close();
		if (Event.current != null)
		{
			Event.current.Use();
		}
	}

	public override void OnAcceptKeyPressed()
	{
		if (readOnly)
		{
			Close();
		}
		else
		{
			DoAccept();
		}
		if (Event.current != null)
		{
			Event.current.Use();
		}
	}

	public override void PostClose()
	{
		// 确认回调可能已修改真实人物基因，关闭时清掉缓存避免残留旧模拟结果。
		previewState.Cache.Invalidate();
		previewState.Appearance.Clear();
		base.PostClose();
	}

	private void SwitchToVanillaUI()
	{
		if (pendingContext == null)
		{
			return;
		}
		previewState.Appearance.ExitDebug(persistDisable: true);
		AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.useVanillaImplantUI, true);
		AsqGeneAssemblerPreviewSettings.Flush();
		Dialog_XenogermImplantVanillaConfirm vanilla = new(pendingContext, this);
		Close();
		Find.WindowStack.Add(vanilla);
	}

	private string XenogermLabel()
	{
		return ImplantPreviewUtil.XenogermLabel(xenogerm);
	}
}
