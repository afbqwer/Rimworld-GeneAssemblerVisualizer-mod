using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// Mod 设置页：把 <see cref="AsqGeneAssemblerPreviewSettings"/> 中所有面向用户的持久化偏好集中呈现，
/// 不打开基因装配器也能修改。左右两栏分组展示，底部固定“恢复默认设置”（不影响全局模板库）。
/// </summary>
public static class AsqGeneAssemblerPreviewSettingsUI
{
	private const float ColumnGap = 24f;

	private const float FooterHeight = 38f;

	private const float RowHeight = 26f;

	private const float RowSpacing = 2f;

	private const float SectionHeaderHeight = 32f;

	private const float RowIndent = 12f;

	private const float RightPadding = 4f;

	private const float SliderRowHeight = 52f;

	private const float ResetButtonWidth = 76f;

	/// <summary>预览面板宽度比例滑块的可调范围，与装配器内拖动分隔条的实际可用范围一致。</summary>
	private const float PreviewRatioMin = 0.20f;

	private const float PreviewRatioMax = 0.65f;

	private const float PreviewRatioStep = 0.01f;

	/// <summary>滚动速度倍率滑块的步进。</summary>
	private const float ScrollSpeedMultiplierStep = 0.05f;

	/// <summary>Mod 设置页绘制入口（由 <see cref="AsqGeneAssemblerPreviewMod.DoSettingsWindowContents"/> 调用）。</summary>
	public static void Draw(Rect inRect)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		try
		{
			try
			{
				DrawCore(inRect);
			}
			catch (Exception ex)
			{
				// 设置页绘制异常只记录一次并显示降级提示，避免每帧抛错拖垮原版选项窗口；
				// 各列的 Begin/End 已在 DrawCore 内用 try/finally 配对，GUI 分组状态保持平衡。
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 模组设置页绘制失败：\n" + ex, 0x4A1B2C73);
				DrawErrorFallback(inRect);
			}
		}
		finally
		{
			Text.Font = oldFont;
			Text.Anchor = oldAnchor;
			GUI.color = oldColor;
		}
	}

	private static void DrawCore(Rect inRect)
	{
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		GUI.color = Color.white;

		Rect content = new(inRect.x, inRect.y, inRect.width, inRect.height - FooterHeight - 8f);
		float columnWidth = (content.width - ColumnGap) * 0.5f;
		Rect leftRect = new(content.x, content.y, columnWidth, content.height);
		Rect rightRect = new(content.x + columnWidth + ColumnGap, content.y, columnWidth, content.height);

		Listing_Standard left = new()
		{
			maxOneColumn = true
		};
		left.Begin(leftRect);
		try
		{
			DrawInterfaceSection(left);
			DrawLibrarySection(left);
		}
		finally
		{
			// 绘制中途抛异常也要闭合分组，否则后续帧的 GUI 分组栈会失衡。
			left.End();
		}

		Listing_Standard right = new()
		{
			maxOneColumn = true
		};
		right.Begin(rightRect);
		try
		{
			DrawMiniIconSection(right);
			DrawTemplateSection(right);
			DrawVanillaBehaviorSection(right);
			if (Prefs.DevMode)
			{
				DrawDebugSection(right);
			}
		}
		finally
		{
			right.End();
		}

		DrawFooter(new Rect(inRect.x, inRect.yMax - FooterHeight, inRect.width, FooterHeight));
	}

	private static void DrawErrorFallback(Rect inRect)
	{
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.MiddleCenter;
		GUI.color = Color.white;
		Widgets.Label(inRect, "Asq_Settings_DrawFailed".Translate());
	}

	private static void DrawInterfaceSection(Listing_Standard listing)
	{
		DrawSectionHeader(listing, "Asq_Settings_Section_Interface");
		DrawToggle(listing, "Asq_UseVanillaUI", "Asq_SwitchToVanillaDesc", ref AsqGeneAssemblerPreviewSettings.useVanillaUI);
		DrawToggle(listing, "Asq_Settings_VanillaImplantUI", "Asq_ImplantUI_SwitchToVanillaDesc", ref AsqGeneAssemblerPreviewSettings.useVanillaImplantUI);
		DrawToggle(listing, "Asq_PawnPicker_ShowPortraits", "Asq_PawnPicker_ShowPortraitsDesc", ref AsqGeneAssemblerPreviewSettings.showPawnPortraits);
		DrawToggle(listing, "Asq_PawnPicker_QuickSelect", "Asq_PawnPicker_QuickSelectDesc", ref AsqGeneAssemblerPreviewSettings.quickPawnSelect);
		DrawToggle(listing, "Asq_Appearance_QuickPreview", "Asq_Appearance_QuickPreviewTip", ref AsqGeneAssemblerPreviewSettings.appearanceQuickPreview);
		DrawToggle(listing, "Asq_Settings_SelectedPacksOpen", "Asq_Settings_SelectedPacksOpenDesc", ref AsqGeneAssemblerPreviewSettings.selectionDrawerOpen);
		DrawPreviewWidthSlider(listing);
		DrawScrollSpeedSlider(listing);
		DrawWindowSizeRow(listing);
		DrawPreviewSectionOrderRow(listing);
		DrawCollapsedSectionsRow(listing);
	}

	private static void DrawLibrarySection(Listing_Standard listing)
	{
		DrawSectionHeader(listing, "Asq_Settings_Section_Library");
		DrawToggle(listing, "Asq_Toolbar_FavoritesOnly", "Asq_Toolbar_FavoritesOnlyDesc", ref AsqGeneAssemblerPreviewSettings.favoritesOnly);
		DrawToggle(listing, "Asq_Filter_HideRedundant", "Asq_Filter_HideRedundantDesc", ref AsqGeneAssemblerPreviewSettings.hideRedundant);
		DrawToggle(listing, "Asq_Toolbar_CompactLibrary", "Asq_Toolbar_CompactLibraryDesc", ref AsqGeneAssemblerPreviewSettings.compactLibrary);
		DrawToggle(listing, "Asq_Toolbar_UngroupedLibrary", "Asq_Toolbar_UngroupedLibraryDesc", ref AsqGeneAssemblerPreviewSettings.ungroupedLibrary);
		DrawToggle(listing, "Asq_Toolbar_SearchFilterOnly", "Asq_Toolbar_SearchFilterOnlyDesc", ref AsqGeneAssemblerPreviewSettings.searchFilterOnly);
	}

	private static void DrawMiniIconSection(Listing_Standard listing)
	{
		DrawSectionHeader(listing, "Asq_Settings_Section_MiniIcons");
		DrawToggle(listing, "Asq_Toolbar_MiniIconBackground", "Asq_Toolbar_MiniIconBackgroundDesc", ref AsqGeneAssemblerPreviewSettings.miniIconBackground);
		DrawToggle(listing, "Asq_Toolbar_MiniIconName", "Asq_Toolbar_MiniIconNameDesc", ref AsqGeneAssemblerPreviewSettings.miniIconName);
		DrawToggle(listing, "Asq_Toolbar_MiniIconStats", "Asq_Toolbar_MiniIconStatsDesc", ref AsqGeneAssemblerPreviewSettings.miniIconStats);
		DrawToggle(listing, "Asq_Toolbar_MiniIconFullSize", "Asq_Toolbar_MiniIconFullSizeDesc", ref AsqGeneAssemblerPreviewSettings.miniIconFullSize);
	}

	private static void DrawTemplateSection(Listing_Standard listing)
	{
		DrawSectionHeader(listing, "Asq_Settings_Section_Templates");
		DrawToggle(listing, "Asq_Template_QuickSelect", "Asq_Template_QuickSelectDesc", ref AsqGeneAssemblerPreviewSettings.quickTemplateSelect);
		DrawToggle(listing, "Asq_Template_PawnPreview", "Asq_Template_PawnPreviewDesc", ref AsqGeneAssemblerPreviewSettings.templatePawnPreview);
		DrawToggle(listing, "Asq_Template_LooseMode", "Asq_Template_LooseModeDesc", ref AsqGeneAssemblerPreviewSettings.looseTemplateMatching);
	}

	/// <summary>会改变原版游戏行为的选项独立成组，不与界面偏好混放，也不受“恢复默认设置”影响。</summary>
	private static void DrawVanillaBehaviorSection(Listing_Standard listing)
	{
		DrawSectionHeader(listing, "Asq_Settings_Section_VanillaBehavior");
		DrawWarningNote(listing, "Asq_Settings_VanillaBehaviorNote");
		DrawToggle(listing, "Asq_Settings_FullGenepackName", "Asq_Settings_FullGenepackNameDesc", ref AsqGeneAssemblerPreviewSettings.fullGenepackName);
	}

	private static void DrawWarningNote(Listing_Standard listing, string labelKey)
	{
		float width = listing.ColumnWidth - RowIndent - RightPadding;
		string text = labelKey.Translate();
		Rect rect = listing.GetRect(Text.CalcHeight(text, width));
		rect.xMin += RowIndent;
		rect.xMax -= RightPadding;
		Color oldColor = GUI.color;
		GUI.color = new Color(1f, 0.86f, 0.55f);
		Widgets.Label(rect, text);
		GUI.color = oldColor;
		listing.Gap(RowSpacing);
	}

	private static void DrawDebugSection(Listing_Standard listing)
	{
		DrawSectionHeader(listing, "Asq_Settings_Section_Debug");
		DrawToggle(listing, "Asq_Settings_AppearanceDebug", "Asq_Settings_AppearanceDebugDesc", ref AsqGeneAssemblerPreviewSettings.appearancePreviewDebugDirectEdit);
	}

	private static void DrawSectionHeader(Listing_Standard listing, string labelKey)
	{
		listing.Gap(6f);
		Text.Font = GameFont.Medium;
		Rect rect = listing.GetRect(SectionHeaderHeight);
		Widgets.Label(rect, labelKey.Translate());
		Text.Font = GameFont.Small;
		Widgets.DrawLineHorizontal(rect.x, rect.yMax - 2f, rect.width, new Color(1f, 1f, 1f, 0.18f));
		listing.Gap(4f);
	}

	private static void DrawToggle(Listing_Standard listing, string labelKey, string descKey, ref bool field)
	{
		Rect rect = listing.GetRect(RowHeight);
		rect.xMin += RowIndent;
		rect.xMax -= RightPadding;

		bool value = field;
		Widgets.DrawHighlightIfMouseover(rect);
		TooltipHandler.TipRegion(rect, descKey.Translate());
		Widgets.CheckboxLabeled(rect, labelKey.Translate(), ref value);
		AsqGeneAssemblerPreviewSettings.Set(ref field, value);

		listing.Gap(RowSpacing);
	}

	private static void DrawPreviewWidthSlider(Listing_Standard listing)
	{
		float ratio = AsqGeneAssemblerPreviewSettings.assemblerPreviewRatio;
		if (float.IsNaN(ratio) || float.IsInfinity(ratio))
		{
			ratio = AsqGeneAssemblerPreviewSettings.DefaultAssemblerPreviewRatio;
		}
		float displayedRatio = Mathf.Clamp(ratio, PreviewRatioMin, PreviewRatioMax);

		Rect row = listing.GetRect(SliderRowHeight);
		row.xMin += RowIndent;
		row.xMax -= RightPadding;

		Rect labelRect = new(row.x, row.y, row.width, RowHeight);
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(labelRect, "Asq_Settings_PreviewWidth".Translate(displayedRatio.ToStringPercent("F0")));
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
		Widgets.DrawHighlightIfMouseover(labelRect);
		TooltipHandler.TipRegion(labelRect, "Asq_Settings_PreviewWidthDesc".Translate(
			PreviewRatioMin.ToStringPercent("F0"),
			PreviewRatioMax.ToStringPercent("F0"),
			AsqGeneAssemblerPreviewSettings.DefaultAssemblerPreviewRatio.ToStringPercent("F0")));

		Rect sliderRect = new(row.x, row.y + RowHeight, row.width, row.height - RowHeight);
		float newRatio = Widgets.HorizontalSlider(sliderRect, displayedRatio,
			PreviewRatioMin, PreviewRatioMax, roundTo: PreviewRatioStep);
		AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.assemblerPreviewRatio, newRatio);

		listing.Gap(RowSpacing);
	}

	private static void DrawScrollSpeedSlider(Listing_Standard listing)
	{
		float multiplier = AsqGeneAssemblerPreviewSettings.scrollSpeedMultiplier;
		if (float.IsNaN(multiplier) || float.IsInfinity(multiplier))
		{
			multiplier = AsqGeneAssemblerPreviewSettings.DefaultScrollSpeedMultiplier;
		}
		float min = AsqGeneAssemblerPreviewSettings.ScrollSpeedMultiplierMin;
		float max = AsqGeneAssemblerPreviewSettings.ScrollSpeedMultiplierMax;
		float displayed = Mathf.Clamp(multiplier, min, max);
		string format = "0.00";

		Rect row = listing.GetRect(SliderRowHeight);
		row.xMin += RowIndent;
		row.xMax -= RightPadding;

		Rect labelRect = new(row.x, row.y, row.width, RowHeight);
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(labelRect, "Asq_Settings_ScrollSpeed".Translate(displayed.ToString(format) + "×"));
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
		Widgets.DrawHighlightIfMouseover(labelRect);
		TooltipHandler.TipRegion(labelRect, "Asq_Settings_ScrollSpeedDesc".Translate(
			min.ToString(format), max.ToString(format), AsqGeneAssemblerPreviewSettings.DefaultScrollSpeedMultiplier.ToString(format)));

		Rect sliderRect = new(row.x, row.y + RowHeight, row.width, row.height - RowHeight);
		float newMultiplier = Widgets.HorizontalSlider(sliderRect, displayed, min, max, roundTo: ScrollSpeedMultiplierStep);
		AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.scrollSpeedMultiplier, newMultiplier);

		listing.Gap(RowSpacing);
	}

	private static void DrawWindowSizeRow(Listing_Standard listing)
	{
		Vector2 size = AsqGeneAssemblerPreviewSettings.assemblerWindowSize;
		bool custom = size.x > 0f && size.y > 0f;
		string sizeText = custom
			? "Asq_Settings_WindowSizeValue".Translate(size.x.ToString("F0"), size.y.ToString("F0"))
			: "Asq_Settings_WindowSizeDefault".Translate();

		DrawResetRow(listing,
			"Asq_Settings_WindowSize".Translate(sizeText),
			"Asq_Settings_ResetWindowSizeDesc".Translate(),
			custom,
			() => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.assemblerWindowSize, Vector2.zero));
	}

	private static void DrawPreviewSectionOrderRow(Listing_Standard listing)
	{
		bool custom = AsqGeneAssemblerPreviewSettings.previewSectionOrder != null
			&& AsqGeneAssemblerPreviewSettings.previewSectionOrder.Count > 0;
		string orderText = custom
			? "Asq_Settings_SectionOrderCustom".Translate()
			: "Asq_Settings_SectionOrderDefault".Translate();

		DrawResetRow(listing,
			"Asq_Settings_SectionOrder".Translate(orderText),
			"Asq_Settings_ResetSectionOrderDesc".Translate(),
			custom,
			() => AsqGeneAssemblerPreviewSettings.SetPreviewSectionOrder(new List<string>()));
	}

	private static void DrawCollapsedSectionsRow(Listing_Standard listing)
	{
		bool custom = AsqGeneAssemblerPreviewSettings.collapsedPreviewSections != null
			&& AsqGeneAssemblerPreviewSettings.collapsedPreviewSections.Count > 0;
		string collapsedText = custom
			? "Asq_Settings_SectionOrderCustom".Translate()
			: "Asq_Settings_SectionOrderDefault".Translate();

		DrawResetRow(listing,
			"Asq_Settings_CollapsedSections".Translate(collapsedText),
			"Asq_Settings_ResetCollapsedDesc".Translate(),
			custom,
			() => AsqGeneAssemblerPreviewSettings.SetCollapsedPreviewSections(new HashSet<PreviewSection>()));
	}

	private static void DrawResetRow(Listing_Standard listing, string label, string tooltip, bool canReset, Action onReset)
	{
		Rect row = listing.GetRect(30f);
		row.xMin += RowIndent;
		row.xMax -= RightPadding;
		Rect labelRect = new(row.x, row.y, row.width - ResetButtonWidth - 6f, row.height);
		Rect buttonRect = new(row.xMax - ResetButtonWidth, row.y, ResetButtonWidth, row.height);

		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(labelRect, label);
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
		TooltipHandler.TipRegion(labelRect, tooltip);

		if (Widgets.ButtonText(buttonRect, "Asq_Settings_Reset".Translate(), drawBackground: true, doMouseoverSound: true, active: canReset)
			&& canReset)
		{
			onReset();
		}

		listing.Gap(RowSpacing);
	}

	private static void DrawFooter(Rect rect)
	{
		Widgets.DrawLineHorizontal(rect.x, rect.y, rect.width, new Color(1f, 1f, 1f, 0.18f));

		Rect buttonRect = new(rect.xMax - 170f, rect.y + 6f, 170f, 30f);
		if (Widgets.ButtonText(buttonRect, "Asq_Settings_ResetAll".Translate()))
		{
			AsqGeneAssemblerPreviewSettings.ResetUIPreferences();
		}
		TooltipHandler.TipRegion(buttonRect, "Asq_Settings_ResetAllDesc".Translate());

		int templateCount = AsqGeneAssemblerPreviewSettings.globalTemplates?.Count ?? 0;
		GameFont oldFont = Text.Font;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Tiny;
		GUI.color = Color.gray;
		Widgets.Label(new Rect(rect.x, rect.y + 11f, rect.width - 186f, 22f), "Asq_Settings_GlobalTemplateCount".Translate(templateCount));
		Text.Font = oldFont;
		GUI.color = oldColor;
	}
}