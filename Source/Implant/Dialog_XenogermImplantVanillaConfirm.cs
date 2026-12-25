using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 切换到“原版界面”后的植入确认框：主体沿用原版 <see cref="Dialog_MessageBox"/> 的文本确认布局，
/// 仅在顶部留出一行放标题和“新版界面”切回按钮（原版按钮位置与行为不变）。
/// </summary>
internal sealed class Dialog_XenogermImplantVanillaConfirm : Dialog_MessageBox
{
	private const float HeaderHeight = 30f;

	private const float SwitchButtonWidth = 34f;

	private readonly PendingImplantContext pending;

	public Dialog_XenogermImplantVanillaConfirm(PendingImplantContext pending, Dialog_MessageBox original)
		: base(original.text, original.buttonAText, original.buttonAAction, original.buttonBText, original.buttonBAction,
			original.title, original.buttonADestructive, original.acceptAction, original.cancelAction, original.layer)
	{
		this.pending = pending;
		forcePause = true;
		absorbInputAroundWindow = true;
		onlyOneOfTypeAllowed = false;
	}

	public override Vector2 InitialSize
	{
		get
		{
			float width = Mathf.Min(640f, UI.screenWidth - 40f);
			float height = Mathf.Min(460f, UI.screenHeight - 40f);
			return new Vector2(Mathf.Max(width, 200f), Mathf.Max(height, 200f));
		}
	}

	public override void DoWindowContents(Rect inRect)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		try
		{
			Rect header = new(inRect.xMin, inRect.yMin, inRect.width, HeaderHeight);
			Rect buttonRect = new(header.xMax - SwitchButtonWidth, header.yMin, SwitchButtonWidth, 24f);
			Rect titleRect = new(header.xMin, header.yMin, Mathf.Max(40f, buttonRect.xMin - header.xMin - 8f), HeaderHeight);

			Text.Font = GameFont.Medium;
			Text.Anchor = TextAnchor.MiddleLeft;
			Widgets.Label(titleRect, "Asq_Implant_PreviewTitle".Translate(ImplantPreviewUtil.XenogermLabel(pending.Xenogerm)).Truncate(titleRect.width));
			Text.Anchor = TextAnchor.UpperLeft;

			Text.Font = GameFont.Small;
			if (Widgets.ButtonText(buttonRect, "Asq_SwitchUIButton".Translate()))
			{
				SwitchToNewUI();
				return;
			}
			if (Mouse.IsOver(buttonRect))
			{
				TooltipHandler.TipRegion(buttonRect, "Asq_ImplantUI_SwitchToNewDesc".Translate());
			}

			// 正文与按钮整体下移 HeaderHeight：底部按钮仍落在原版位置，文字区不与其他内容重叠。
			Rect bodyRect = new(inRect.xMin, inRect.yMin + HeaderHeight, inRect.width, inRect.height - HeaderHeight);
			base.DoWindowContents(bodyRect);
		}
		finally
		{
			Text.Font = oldFont;
			Text.Anchor = oldAnchor;
			GUI.color = oldColor;
		}
	}

	private void SwitchToNewUI()
	{
		AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.useVanillaImplantUI, false);
		AsqGeneAssemblerPreviewSettings.Flush();
		Dialog_XenogermImplantPreview preview = new(pending, this);
		Close();
		Find.WindowStack.Add(preview);
	}
}