using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

internal static partial class Dialog_CreateXenogermUI
{
	private static int GeneTileColumns(float contentWidth)
	{
		return Mathf.Max(1, Mathf.FloorToInt((contentWidth + GeneAssemblerDrawUtil.TileGap) / (GeneAssemblerDrawUtil.GeneTileWidth + GeneAssemblerDrawUtil.TileGap)));
	}

	private const float CategoryHeaderHeight = 22f;

	// 分组标题底边下方：分隔线画在 +1px 处，再留 4px 到第一行瓦片（1px 线位 + 4px 间距 = 5px）。
	private const float CategoryLineGap = 5f;

	private const float LibraryTopPadding = 4f;

	private const float LibraryBottomPadding = 6f;

	private static float CompactRowStep => GeneAssemblerDrawUtil.CompactPackRowStep;

	private static float MultiPackWidth(PackInfo info)
	{
		return GeneAssemblerDrawUtil.CompactPackWidth(info.GeneCount);
	}

	private static bool IsGroupCollapsed(AssemblerUIState state, GeneCategoryDef? category, bool forceExpand)
	{
		return !forceExpand && category != null && state.IsCollapsed(category);
	}

	private static float MeasureMultiGridHeight(List<PackInfo> packs, float contentWidth)
	{
		if (packs.Count == 0)
		{
			return 0f;
		}
		float curX = 4f;
		float height = 0f;
		for (int i = 0; i < packs.Count; i++)
		{
			float width = MultiPackWidth(packs[i]);
			if (curX > 4f && curX + width > contentWidth - 4f)
			{
				curX = 4f;
				height += CompactRowStep;
			}
			curX += width + GeneAssemblerDrawUtil.TileGap;
		}
		return height + CompactRowStep;
	}

	private static float MeasureCompactLibraryHeight(AssemblerView view, AssemblerUIState state, float contentWidth, bool forceExpand)
	{
		if (view.Ungrouped)
		{
			return MeasureFlatLibraryHeight(view, contentWidth, compactLibrary: false);
		}
		int cols = GeneTileColumns(contentWidth);
		float height = LibraryTopPadding;
		for (int g = 0; g < view.SingleGroups.Count; g++)
		{
			PackCategoryGroup group = view.SingleGroups[g];
			height += CategoryHeaderHeight;
			if (!IsGroupCollapsed(state, group.Category, forceExpand))
			{
				height += CategoryLineGap;
				height += GeneAssemblerDrawUtil.RowCount(group.Packs.Count, cols) * CompactRowStep;
			}
		}
		if (view.MultiPacks.Count > 0)
		{
			height += CategoryHeaderHeight;
			if (!(!forceExpand && state.MultiCollapsed))
			{
				height += CategoryLineGap;
				height += MeasureMultiGridHeight(view.MultiPacks, contentWidth);
			}
		}
		return height + LibraryBottomPadding;
	}

	private static float MiniTileGeneSize => GeneAssemblerDrawUtil.MiniPackActiveGeneSize;

	private static float MiniTileRowStep => GeneAssemblerDrawUtil.MiniPackActiveRowStep;

	/// <summary>迷你瓦片流布局的可用宽度（内容区左右各留 4px）。</summary>
	private static float MiniContentUsableWidth(float contentWidth)
	{
		return Mathf.Max(1f, contentWidth - 8f);
	}

	private static int MiniSingleColumns(float contentWidth)
	{
		float usable = MiniContentUsableWidth(contentWidth);
		float geneSize = MiniTileGeneSize;
		float gap = GeneAssemblerDrawUtil.MiniPackGap;
		return Mathf.Max(1, Mathf.FloorToInt((usable + gap) / (geneSize + gap)));
	}

	/// <summary>紧凑显示（迷你基因图标样式）下多基因组流式排布的总高度。</summary>
	private static float MeasureMiniMultiGridHeight(List<PackInfo> packs, float contentWidth)
	{
		if (packs.Count == 0)
		{
			return 0f;
		}
		float usable = MiniContentUsableWidth(contentWidth);
		float curX = 4f;
		float height = 0f;
		for (int i = 0; i < packs.Count; i++)
		{
			int visible = Mathf.Max(1, GeneAssemblerDrawUtil.MiniPackVisibleGenes(packs[i].GeneCount, usable));
			float width = Mathf.Min(GeneAssemblerDrawUtil.MiniPackWidth(visible), usable);
			if (curX > 4f && curX + width > contentWidth - 4f)
			{
				curX = 4f;
				height += MiniTileRowStep;
			}
			curX += width + GeneAssemblerDrawUtil.MiniPackGap;
		}
		return height + MiniTileRowStep;
	}

	/// <summary>
	/// 基因库总高度按“视图实例 + 内容宽度 + 显示模式 + 折叠版本”缓存；
	/// 同一帧多次 OnGUI（Layout / Repaint / 输入事件）以及滚动时不再重复遍历整库测量。
	/// </summary>
	private static float GetOrMeasureLibraryHeight(AssemblerView view, AssemblerUIState state, float contentWidth, bool compactLibrary, bool forceExpand)
	{
		bool fullSize = state.MiniIconFullSize;
		bool ungrouped = view.Ungrouped;
		if (ReferenceEquals(state.LibraryHeightView, view)
			&& state.LibraryHeightContentWidth == contentWidth
			&& state.LibraryHeightCompact == compactLibrary
			&& state.LibraryHeightFullSize == fullSize
			&& state.LibraryHeightForceExpand == forceExpand
			&& state.LibraryHeightUngrouped == ungrouped
			&& state.LibraryHeightCollapseVersion == state.LibraryCollapseVersion)
		{
			return state.LibraryHeight;
		}
		float height = compactLibrary
			? MeasureMiniLibraryHeight(view, state, contentWidth, forceExpand)
			: MeasureCompactLibraryHeight(view, state, contentWidth, forceExpand);
		state.LibraryHeightView = view;
		state.LibraryHeightContentWidth = contentWidth;
		state.LibraryHeightCompact = compactLibrary;
		state.LibraryHeightFullSize = fullSize;
		state.LibraryHeightForceExpand = forceExpand;
		state.LibraryHeightUngrouped = ungrouped;
		state.LibraryHeightCollapseVersion = state.LibraryCollapseVersion;
		state.LibraryHeight = height;
		return height;
	}

	/// <summary>无分组模式下一个基因包瓦片的宽度（标准卡 / 迷你图标均按基因数计算，单基因组宽度与普通网格瓦片一致）。</summary>
	private static float FlatPackWidth(PackInfo info, bool compactLibrary, float usableWidth)
	{
		if (compactLibrary)
		{
			int visible = Mathf.Max(1, GeneAssemblerDrawUtil.MiniPackVisibleGenes(info.GeneCount, usableWidth));
			return Mathf.Min(GeneAssemblerDrawUtil.MiniPackWidth(visible), usableWidth);
		}
		return MultiPackWidth(info);
	}

	/// <summary>无分组模式（全部基因包平铺流式排布）下的基因库内容总高度。</summary>
	private static float MeasureFlatLibraryHeight(AssemblerView view, float contentWidth, bool compactLibrary)
	{
		List<PackInfo> packs = view.FlatPacks;
		if (packs.Count == 0)
		{
			return LibraryTopPadding + LibraryBottomPadding;
		}
		float usableWidth = MiniContentUsableWidth(contentWidth);
		float rowStep = compactLibrary ? MiniTileRowStep : CompactRowStep;
		float gap = compactLibrary ? GeneAssemblerDrawUtil.MiniPackGap : GeneAssemblerDrawUtil.TileGap;
		float curX = 4f;
		float height = 0f;
		for (int i = 0; i < packs.Count; i++)
		{
			float width = FlatPackWidth(packs[i], compactLibrary, usableWidth);
			if (curX > 4f && curX + width > contentWidth - 4f)
			{
				curX = 4f;
				height += rowStep;
			}
			curX += width + gap;
		}
		return LibraryTopPadding + height + rowStep + LibraryBottomPadding;
	}

	/// <summary>紧凑显示（迷你基因图标样式）下整个基因库内容的总高度。</summary>
	private static float MeasureMiniLibraryHeight(AssemblerView view, AssemblerUIState state, float contentWidth, bool forceExpand)
	{
		if (view.Ungrouped)
		{
			return MeasureFlatLibraryHeight(view, contentWidth, compactLibrary: true);
		}
		int cols = MiniSingleColumns(contentWidth);
		float height = LibraryTopPadding;
		for (int g = 0; g < view.SingleGroups.Count; g++)
		{
			PackCategoryGroup group = view.SingleGroups[g];
			height += CategoryHeaderHeight;
			if (!IsGroupCollapsed(state, group.Category, forceExpand))
			{
				height += CategoryLineGap;
				height += GeneAssemblerDrawUtil.RowCount(group.Packs.Count, cols) * MiniTileRowStep;
			}
		}
		if (view.MultiPacks.Count > 0)
		{
			height += CategoryHeaderHeight;
			if (!(!forceExpand && state.MultiCollapsed))
			{
				height += CategoryLineGap;
				height += MeasureMiniMultiGridHeight(view.MultiPacks, contentWidth);
			}
		}
		return height + LibraryBottomPadding;
	}

	private static void DrawLibrary(Dialog_CreateXenogerm dialog, Rect rect, AssemblerUIState state, AssemblerView view)
	{
		Widgets.DrawMenuSection(rect);
		Text.Font = GameFont.Small;
		Rect header = new(rect.xMin + 4f, rect.yMin + 2f, rect.width - 8f, RowButtonHeight);

		SelectionSummary selection = view.Selection;
		bool isSandbox = state.ActiveSandbox != null;
		bool hasSelection = selection.Packs.Count > 0;
		bool hasPrune = hasSelection && selection.RedundantPackList.Count > 0;
		string pruneLabelFull = hasPrune ? "Asq_RemoveRedundant".Translate(selection.RedundantPackList.Count) : string.Empty;
		string pruneLabelShort = hasPrune ? "Asq_RemoveRedundantShort".Translate() : string.Empty;
		string expandLabel = "Asq_ExpandAll".Translate();
		string collapseLabel = "Asq_CollapseAll".Translate();

		// Gene Data Center 兼容：接入数据中心时左侧顶部已有“基因库 / 基因数据库”页签（页签上带基因库数量），
		// 标题行不再重复显示“基因库 (n)”，把宽度让给搜索框。
		string libraryLabel = view.HasGdcDataCenter
			? string.Empty
			: isSandbox
				? (view.ShownLibraryCount == view.TotalLibraryCount
					? "Asq_Sandbox_LibraryTitle".Translate(view.TotalLibraryCount)
					: "Asq_Sandbox_LibraryTitleCount".Translate(view.ShownLibraryCount, view.TotalLibraryCount))
				: (view.TotalLibraryCount == view.ShownLibraryCount
					? "GenepackLibrary".Translate() + " (" + view.TotalLibraryCount + ")"
					: "GenepackLibrary".Translate() + " (" + view.ShownLibraryCount + " / " + view.TotalLibraryCount + ")");

		// 左侧标题，右侧依次为展开、收起、精简、显示 / 隐藏预览（按实际文字宽度靠右排布），搜索框夹在中间占满剩余宽度。
		// 无分组模式下没有可折叠的分区，隐藏展开 / 收起按钮，把空间让给标题和搜索框。
		bool showGroupButtons = !view.Ungrouped;
		string previewLabel = state.PreviewOpen ? "Asq_HidePreview".Translate() : "Asq_ShowPreview".Translate();
		float headerGap = 4f;
		bool hasLibraryLabel = libraryLabel.Length > 0;
		float labelNaturalWidth = hasLibraryLabel ? Mathf.Ceil(Text.CalcSize(libraryLabel).x) + 1f : 0f;
		float expandWidth = showGroupButtons ? Mathf.Max(56f, Text.CalcSize(expandLabel).x + 20f) : 0f;
		float collapseWidth = showGroupButtons ? Mathf.Max(56f, Text.CalcSize(collapseLabel).x + 20f) : 0f;
		float pruneFullWidth = hasPrune ? Mathf.Max(50f, Text.CalcSize(pruneLabelFull).x + 12f) : 0f;
		float pruneShortWidth = hasPrune ? Mathf.Max(44f, Text.CalcSize(pruneLabelShort).x + 12f) : 0f;
		float previewWidth = Mathf.Max(56f, Text.CalcSize(previewLabel).x + 20f);
		float labelSearchGap = hasLibraryLabel ? 6f : 0f;
		const float searchButtonGap = 6f;
		const float searchMinWidth = 80f;
		float buttonsFullSpan = previewWidth + headerGap + (hasPrune ? pruneFullWidth + headerGap : 0f);
		float buttonsShortSpan = previewWidth + headerGap + (hasPrune ? pruneShortWidth + headerGap : 0f);
		if (showGroupButtons)
		{
			buttonsFullSpan += expandWidth + headerGap + collapseWidth + headerGap;
			buttonsShortSpan += expandWidth + headerGap + collapseWidth + headerGap;
		}

		// 优先让标题完整显示且搜索框至少保留 searchMinWidth；空间不足时先把右侧“精简”换成短文案，最后才截断标题。
		bool useShortRight = header.width - buttonsFullSpan - searchButtonGap < labelNaturalWidth + labelSearchGap + searchMinWidth;
		string pruneLabel = useShortRight ? pruneLabelShort : pruneLabelFull;
		float pruneWidth = useShortRight ? pruneShortWidth : pruneFullWidth;
		float buttonsSpan = useShortRight ? buttonsShortSpan : buttonsFullSpan;
		float buttonsLeft = header.xMax - buttonsSpan;

		float usableForLeft = Mathf.Max(0f, buttonsLeft - searchButtonGap - header.xMin);
		float labelAndSearchWidth = Mathf.Max(0f, usableForLeft - labelSearchGap);
		float labelWidth;
		float searchWidth;
		if (labelAndSearchWidth >= labelNaturalWidth + searchMinWidth)
		{
			labelWidth = labelNaturalWidth;
			searchWidth = labelAndSearchWidth - labelWidth;
		}
		else
		{
			searchWidth = Mathf.Min(searchMinWidth, labelAndSearchWidth);
			labelWidth = Mathf.Max(0f, labelAndSearchWidth - searchWidth);
		}

		Rect libraryLabelRect = new(header.xMin, header.yMin, labelWidth, RowButtonHeight);
		Rect searchRect = new(libraryLabelRect.xMax + labelSearchGap, header.yMin + (RowButtonHeight - 24f) * 0.5f, searchWidth, 24f);
		Rect previewRect = new(header.xMax - previewWidth, header.yMin, previewWidth, RowButtonHeight);
		float rightCursor = previewRect.xMin - headerGap;
		Rect pruneRect = default;
		if (hasPrune)
		{
			pruneRect = new(rightCursor - pruneWidth, header.yMin, pruneWidth, RowButtonHeight);
			rightCursor = pruneRect.xMin - headerGap;
		}
		Rect expandRect = default;
		Rect collapseRect = default;
		if (showGroupButtons)
		{
			collapseRect = new(rightCursor - collapseWidth, header.yMin, collapseWidth, RowButtonHeight);
			expandRect = new(collapseRect.xMin - headerGap - expandWidth, header.yMin, expandWidth, RowButtonHeight);
		}

		if (showGroupButtons)
		{
			if (Widgets.ButtonText(expandRect, expandLabel))
			{
				state.ExpandAll();
				SoundDefOf.TabOpen.PlayOneShotOnCamera();
			}
			if (Widgets.ButtonText(collapseRect, collapseLabel))
			{
				state.CollapseAll();
				SoundDefOf.TabClose.PlayOneShotOnCamera();
			}
		}
		if (hasPrune)
		{
			if (Widgets.ButtonText(pruneRect, pruneLabel))
			{
				AssemblerSelectionUtil.RemoveRedundantSelected(dialog, selection);
			}
			if (Mouse.IsOver(pruneRect))
			{
				string pruneTip = "Asq_RemoveRedundantDesc".Translate();
				if (useShortRight)
				{
					pruneTip = "Asq_RemoveRedundant".Translate(selection.RedundantPackList.Count) + "\n\n" + pruneTip;
				}
				TooltipHandler.TipRegion(pruneRect, pruneTip);
			}
		}
		if (Widgets.ButtonText(previewRect, previewLabel))
		{
			state.PreviewOpen = !state.PreviewOpen;
		}
		if (state.PreviewOpen)
		{
			Color oldPreviewColor = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.SelectedOutline;
			Widgets.DrawBox(previewRect, 2);
			GUI.color = oldPreviewColor;
		}
		if (hasLibraryLabel)
		{
			Text.Anchor = TextAnchor.MiddleLeft;
			Widgets.Label(libraryLabelRect, libraryLabel.Truncate(libraryLabelRect.width));
			Text.Anchor = TextAnchor.UpperLeft;
		}

		QuickSearchWidget quickSearch = GeneAssemblerDialogAccess.GetQuickSearch(dialog);
		// 搜索文本变化时：普通文本仍走原版 UpdateSearchResults 重建匹配集合；
		// ! / @ 特殊模式的匹配由新版界面按需缓存解析，跳过原版对全库的逐标签扫描。
		void OnSearchChanged()
		{
			// 沙盒使用伪基因包缓存，原版 matchingGenepacks 不再同步；始终跳过 UpdateSearchResults。
			if (state.ActiveSandbox == null && !AssemblerSearch.Parse(quickSearch.filter.Text).IsSpecial)
			{
				GeneAssemblerDialogAccess.UpdateSearchResults(dialog);
			}
			state.MarkViewDirty();
			state.LibraryScroll = Vector2.zero;
		}
		quickSearch.OnGUI(searchRect, OnSearchChanged, OnSearchChanged);
		if (Mouse.IsOver(searchRect))
		{
			string searchTip = "Asq_Search_ModesTip".Translate();
			if (view.SearchQuery.Mode == AssemblerSearchMode.Suppress && view.SearchQuery.Term.Length > 0)
			{
				if (view.SpecialSearchResult != null && view.SpecialSearchResult.TargetGenes.Count > 0)
				{
					searchTip += "\n\n" + "Asq_Search_SuppressTargets".Translate(AssemblerSearch.FormatGeneNames(view.SpecialSearchResult.TargetGenes));
				}
				else
				{
					searchTip += "\n\n" + "Asq_Search_SuppressNoTarget".Translate(view.SearchQuery.Term);
				}
			}
			TooltipHandler.TipRegion(searchRect, searchTip);
		}

		Rect scrollRect = new(rect.xMin + 4f, header.yMax + 2f, rect.width - 8f, Mathf.Max(20f, rect.yMax - header.yMax - 6f));
		if (view.FilteredPacks.Count == 0)
		{
			string message;
			if (view.TotalLibraryCount == 0)
			{
				message = isSandbox ? "Asq_Sandbox_EmptyLibrary".Translate() : "Asq_Library_Empty".Translate();
			}
			else if (view.FavoritesOnly && !view.SearchFiltering)
			{
				message = "Asq_Library_FavoritesEmpty".Translate();
			}
			else if (!view.SearchFiltering)
			{
				message = "Asq_Library_FilteredEmpty".Translate();
			}
			else if (view.SearchQuery.Mode == AssemblerSearchMode.Suppress && view.SearchQuery.Term.Length > 0 && view.SpecialSearchResult != null)
			{
				message = view.SpecialSearchResult.TargetGenes.Count == 0
					? "Asq_Library_NoSuppressTarget".Translate(view.SearchQuery.Term)
					: "Asq_Library_NoSuppressMatch".Translate(AssemblerSearch.FormatGeneNames(view.SpecialSearchResult.TargetGenes));
			}
			else
			{
				message = "Asq_Library_NoMatch".Translate();
			}
			Text.Anchor = TextAnchor.MiddleCenter;
			Color old = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
			Widgets.Label(scrollRect, message);
			GUI.color = old;
			Text.Anchor = TextAnchor.UpperLeft;
			return;
		}

		float contentWidth = Mathf.Max(120f, scrollRect.width - 16f);
		bool compactLibrary = state.CompactLibrary;
		int tileCols = compactLibrary ? MiniSingleColumns(contentWidth) : GeneTileColumns(contentWidth);
		bool forceExpand = view.SearchActive;
		float totalHeight = GetOrMeasureLibraryHeight(view, state, contentWidth, compactLibrary, forceExpand);
		float usableWidth = MiniContentUsableWidth(contentWidth);

		GUI.BeginGroup(scrollRect);
		try
		{
			Rect outRect = scrollRect.AtZero();
			Rect viewRect = new(0f, 0f, contentWidth, Mathf.Max(totalHeight, outRect.height));
			Widgets.BeginScrollView(outRect, ref state.LibraryScroll, viewRect);
			Rect containingRect = new(0f, state.LibraryScroll.y, contentWidth, outRect.height);
		if (view.Ungrouped)
		{
			DrawFlatLibrary(dialog, view, state, contentWidth, usableWidth, compactLibrary, containingRect);
		}
		else
		{
			float curY = LibraryTopPadding;
			const float gridLeft = 4f;

			for (int g = 0; g < view.SingleGroups.Count; g++)
			{
				PackCategoryGroup group = view.SingleGroups[g];
				bool collapsed = IsGroupCollapsed(state, group.Category, forceExpand);
				Rect groupHeader = new(4f, curY, contentWidth - 8f, CategoryHeaderHeight);
				string categoryLabel = (group.Category?.LabelCap.ToString() ?? "Asq_Library_Uncategorized".Translate()) + " (" + group.Packs.Count + ")";
				bool clicked = DrawCategoryHeader(groupHeader, categoryLabel, collapsed, group.Category != null && !forceExpand, alternate: g % 2 == 1);
				if (clicked && group.Category != null)
				{
					state.SetCollapsed(group.Category, !collapsed);
					(collapsed ? SoundDefOf.TabOpen : SoundDefOf.TabClose).PlayOneShotOnCamera();
				}
				curY += CategoryHeaderHeight;
				if (!collapsed)
				{
					DrawCategoryLine(4f, curY, contentWidth - 8f);
					curY += CategoryLineGap;
					for (int i = 0; i < group.Packs.Count; i++)
					{
						int col = i % tileCols;
						int row = i / tileCols;
						Rect tileRect;
						if (compactLibrary)
						{
							float geneSize = MiniTileGeneSize;
							tileRect = new(gridLeft + col * (geneSize + GeneAssemblerDrawUtil.MiniPackGap),
								curY + row * MiniTileRowStep, Mathf.Min(geneSize, usableWidth), geneSize);
						}
						else
						{
							tileRect = new(gridLeft + col * (GeneAssemblerDrawUtil.GeneTileWidth + GeneAssemblerDrawUtil.TileGap),
								curY + row * CompactRowStep, GeneAssemblerDrawUtil.GeneTileWidth, GeneAssemblerDrawUtil.GeneTileHeight);
						}
						if (tileRect.Overlaps(containingRect))
						{
							if (compactLibrary)
							{
								DrawMiniPackTile(dialog, tileRect, group.Packs[i], state, view.Selection, view.SearchActive, 1);
							}
							else
							{
								DrawPackTile(dialog, tileRect, group.Packs[i], state, view.Selection, view.SearchActive);
							}
						}
					}
					curY += GeneAssemblerDrawUtil.RowCount(group.Packs.Count, tileCols) * (compactLibrary ? MiniTileRowStep : CompactRowStep);
				}
			}

			if (view.MultiPacks.Count > 0)
			{
				// 紧接上一组行尾剩余的 4px 行距，不再叠加额外间距；上一组折叠时与其它相邻折叠标题一样为 0px。
				bool multiCollapsed = !forceExpand && state.MultiCollapsed;
				Rect multiHeader = new(4f, curY, contentWidth - 8f, CategoryHeaderHeight);
				string multiLabel = "Asq_Library_MultiSection".Translate(view.MultiPacks.Count);
				bool clicked = DrawCategoryHeader(multiHeader, multiLabel, multiCollapsed, !forceExpand, alternate: false);
				if (clicked)
				{
					state.MultiCollapsed = !multiCollapsed;
					(multiCollapsed ? SoundDefOf.TabOpen : SoundDefOf.TabClose).PlayOneShotOnCamera();
				}
				curY += CategoryHeaderHeight;
				if (!multiCollapsed)
				{
					DrawCategoryLine(4f, curY, contentWidth - 8f);
					curY += CategoryLineGap;
					if (compactLibrary)
					{
						float curX = gridLeft;
						float geneSize = MiniTileGeneSize;
						for (int i = 0; i < view.MultiPacks.Count; i++)
						{
							PackInfo info = view.MultiPacks[i];
							int visible = Mathf.Max(1, GeneAssemblerDrawUtil.MiniPackVisibleGenes(info.GeneCount, usableWidth));
							float packWidth = Mathf.Min(GeneAssemblerDrawUtil.MiniPackWidth(visible), usableWidth);
							if (curX > gridLeft && curX + packWidth > contentWidth - 4f)
							{
								curX = gridLeft;
								curY += MiniTileRowStep;
							}
							Rect tileRect = new(curX, curY, packWidth, geneSize);
							if (tileRect.Overlaps(containingRect))
							{
								DrawMiniPackTile(dialog, tileRect, info, state, view.Selection, view.SearchActive, visible);
							}
							curX += packWidth + GeneAssemblerDrawUtil.MiniPackGap;
						}
						curY += MiniTileRowStep;
					}
					else
					{
						float curX = 4f;
						for (int i = 0; i < view.MultiPacks.Count; i++)
						{
							PackInfo info = view.MultiPacks[i];
							float packWidth = MultiPackWidth(info);
							if (curX > 4f && curX + packWidth > contentWidth - 4f)
							{
								curX = 4f;
								curY += CompactRowStep;
							}
							Rect tileRect = new(curX, curY, packWidth, GeneAssemblerDrawUtil.GeneTileHeight);
							if (tileRect.Overlaps(containingRect))
							{
								DrawPackTile(dialog, tileRect, info, state, view.Selection, view.SearchActive);
							}
							curX += packWidth + GeneAssemblerDrawUtil.TileGap;
						}
						curY += CompactRowStep;
					}
				}
			}

		}
		}
		finally
		{
			Widgets.EndScrollView();
			GUI.EndGroup();
		}
	}

	/// <summary>
	/// 无分组模式的平铺绘制：全部可见基因组按 FlatPacks 顺序流式排布，单基因与多基因瓦片使用各自宽度，
	/// 行满自动换行，不绘制任何分类标题 / 分隔线 / 多基因组分区。
	/// </summary>
	private static void DrawFlatLibrary(Dialog_CreateXenogerm dialog, AssemblerView view, AssemblerUIState state, float contentWidth, float usableWidth, bool compactLibrary, Rect containingRect)
	{
		const float gridLeft = 4f;
		float rightLimit = contentWidth - 4f;
		float curX = gridLeft;
		float curY = LibraryTopPadding;
		List<PackInfo> packs = view.FlatPacks;
		if (compactLibrary)
		{
			float geneSize = MiniTileGeneSize;
			for (int i = 0; i < packs.Count; i++)
			{
				PackInfo info = packs[i];
				int visible = Mathf.Max(1, GeneAssemblerDrawUtil.MiniPackVisibleGenes(info.GeneCount, usableWidth));
				float packWidth = Mathf.Min(GeneAssemblerDrawUtil.MiniPackWidth(visible), usableWidth);
				if (curX > gridLeft && curX + packWidth > rightLimit)
				{
					curX = gridLeft;
					curY += MiniTileRowStep;
				}
				Rect tileRect = new(curX, curY, packWidth, geneSize);
				if (tileRect.Overlaps(containingRect))
				{
					DrawMiniPackTile(dialog, tileRect, info, state, view.Selection, view.SearchActive, visible);
				}
				curX += packWidth + GeneAssemblerDrawUtil.MiniPackGap;
			}
		}
		else
		{
			for (int i = 0; i < packs.Count; i++)
			{
				PackInfo info = packs[i];
				float packWidth = MultiPackWidth(info);
				if (curX > gridLeft && curX + packWidth > rightLimit)
				{
					curX = gridLeft;
					curY += CompactRowStep;
				}
				Rect tileRect = new(curX, curY, packWidth, GeneAssemblerDrawUtil.GeneTileHeight);
				if (tileRect.Overlaps(containingRect))
				{
					DrawPackTile(dialog, tileRect, info, state, view.Selection, view.SearchActive);
				}
				curX += packWidth + GeneAssemblerDrawUtil.TileGap;
			}
		}
	}

	private static bool DrawCategoryHeader(Rect headerRect, string label, bool collapsed, bool canCollapse, bool alternate)
	{
		if (alternate)
		{
			Widgets.DrawLightHighlight(headerRect);
		}
		bool clicked = false;
		float textX = headerRect.xMin + 2f;
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		if (canCollapse)
		{
			if (Mouse.IsOver(headerRect))
			{
				Widgets.DrawHighlight(headerRect);
			}
			clicked = Widgets.ButtonInvisible(headerRect);
			GUI.DrawTexture(new Rect(headerRect.xMin, headerRect.yMin + 2f, 18f, 18f), collapsed ? TexButton.Reveal : TexButton.Collapse);
			textX = headerRect.xMin + 20f;
		}
		float labelWidth = Mathf.Max(20f, headerRect.xMax - textX - 4f);
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(new Rect(textX, headerRect.yMin, labelWidth, CategoryHeaderHeight), label.Truncate(labelWidth));
		Text.Anchor = TextAnchor.UpperLeft;
		Text.Font = oldFont;
		return clicked;
	}

	private static void DrawCategoryLine(float x, float y, float width)
	{
		Color old = GUI.color;
		GUI.color = new Color(1f, 1f, 1f, 0.14f);
		Widgets.DrawLineHorizontal(x, y + 1f, width);
		GUI.color = old;
	}

	private static void DrawPackTile(Dialog_CreateXenogerm dialog, Rect rect, PackInfo info, AssemblerUIState state, SelectionSummary selection, bool searchActive)
	{
		bool searchMatch = searchActive && info.MatchesSearch;
		// 单基因组（或只按基因组名/分类命中、没有具体命中基因的多基因组）整体高亮；
		// 多基因组只对命中搜索词的单个基因卡画 1px 黄框 + 半透明黄底。
		bool highlightWholeTile = searchMatch && (info.IsSingleGene || info.MatchedGenes.Count == 0);
		bool highlightMatchedGenes = searchMatch && !info.IsSingleGene && info.MatchedGenes.Count > 0;

		Widgets.DrawOptionBackground(rect, info.Selected);
		if (info.ContainsFavorite)
		{
			Widgets.DrawBoxSolid(rect, GeneAssemblerDrawUtil.FavoriteFillColor);
		}
		if (highlightWholeTile)
		{
			Widgets.DrawBoxSolid(rect, GeneAssemblerDrawUtil.SearchFillColor);
		}
		if (info.Redundant)
		{
			Widgets.DrawBoxSolid(rect, new Color(0.35f, 0.26f, 0.08f, 0.22f));
		}
		GeneAssemblerDrawUtil.DrawCompactPackContent(
			rect,
			info.Genes,
			info.Complexity,
			info.Metabolism,
			info.Archites,
			new GeneAssemblerDrawUtil.PackTileContext(info, selection, state, highlightMatchedGenes));
		if (info.ContainsFavorite)
		{
			Widgets.DrawBoxSolid(rect, GeneAssemblerDrawUtil.FavoriteOverlayColor);
		}
		if (info.Unpowered)
		{
			Widgets.DrawBoxSolid(rect, new Color(0.45f, 0.45f, 0.45f, 0.40f));
		}
		if (highlightWholeTile)
		{
			GeneAssemblerDrawUtil.DrawSearchBorder(rect);
		}
		else if (info.ContainsFavorite)
		{
			GeneAssemblerDrawUtil.DrawFavoriteBorder(rect);
		}
		if (info.DuplicateCount > 1)
		{
			DrawDuplicateBadge(rect, info.DuplicateCount);
		}
		HandlePackInteraction(dialog, rect, info, state);
	}

	/// <summary>
	/// 紧凑显示（迷你基因图标样式）下的基因库瓦片：从左侧横排若干迷你基因图标，
	/// 外观复用预览面板的迷你基因组块（DrawMiniGeneIcon + 选中 / 冗余 / 搜索 / 未供电 / 重复角标）。
	/// visibleGenes 为本次最多绘制的基因数，超出的基因在末个图标右下角显示 +N。
	/// </summary>
	private static void DrawMiniPackTile(Dialog_CreateXenogerm dialog, Rect rect, PackInfo info, AssemblerUIState state, SelectionSummary selection, bool searchActive, int visibleGenes)
	{
		bool searchMatch = searchActive && info.MatchesSearch;
		// 单基因组（或只按基因组名/分类命中、没有具体命中基因的多基因组）整体高亮；
		// 多基因组只对命中搜索词的单个基因图标画 1px 黄框 + 半透明黄底。
		bool highlightWholeTile = searchMatch && (info.IsSingleGene || info.MatchedGenes.Count == 0);
		bool highlightMatchedGenes = searchMatch && !info.IsSingleGene && info.MatchedGenes.Count > 0;

		Widgets.DrawOptionBackground(rect, info.Selected);
		if (info.ContainsFavorite)
		{
			Widgets.DrawBoxSolid(rect, GeneAssemblerDrawUtil.FavoriteFillColor);
		}

		float geneSize = GeneAssemblerDrawUtil.MiniPackActiveGeneSize;
		float geneGap = GeneAssemblerDrawUtil.MiniPackGeneGap;
		int count = Mathf.Min(visibleGenes, info.Genes.Count);
		GeneDef? hoveredGene = null;
		int drawn = 0;
		Rect lastIconRect = default;
		for (int i = 0; i < count; i++)
		{
			float iconX = rect.xMin + i * (geneSize + geneGap);
			if (i > 0 && iconX + geneSize > rect.xMax + 1f)
			{
				break;
			}
			GeneDef gene = info.Genes[i];
			Rect iconRect = new(iconX, rect.yMin, Mathf.Min(geneSize, rect.xMax - iconX), rect.height);
			lastIconRect = iconRect;
			drawn++;
			bool overridden = info.Selected && selection.SuppressedSet.Contains(gene);
			bool conflict = state.HoveredGene != null && state.HoveredGene != gene && PreviewGeneRules.ConflictsWith(gene, state.HoveredGene);
			bool geneSearchMatch = highlightMatchedGenes && info.MatchedGenes.Contains(gene);
			if (geneSearchMatch)
			{
				Widgets.DrawBoxSolid(iconRect, GeneAssemblerDrawUtil.SearchFillColor);
			}
			GeneAssemblerDrawUtil.DrawMiniGeneIcon(iconRect, gene, overridden, conflict);
			if (geneSearchMatch)
			{
				GeneAssemblerDrawUtil.DrawSearchBorder(iconRect);
			}
			if (Mouse.IsOver(iconRect))
			{
				hoveredGene = gene;
				state.HoveredGeneNext = gene;
				Widgets.DrawLightHighlight(iconRect);
				TooltipHandler.TipRegion(iconRect, GetPackGeneTooltip(info, gene, selection));
			}
		}
		if (drawn > 0 && drawn < info.Genes.Count)
		{
			Rect moreRect = new(lastIconRect.xMax - 17f, lastIconRect.yMax - 12f, 17f, 12f);
			GameFont oldFont = Text.Font;
			TextAnchor oldAnchor = Text.Anchor;
			Color oldMoreColor = GUI.color;
			Widgets.DrawBoxSolid(moreRect, new Color(0f, 0f, 0f, 0.78f));
			Text.Font = GameFont.Tiny;
			Text.Anchor = TextAnchor.MiddleCenter;
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Widgets.Label(moreRect, "+" + (info.Genes.Count - drawn));
			GUI.color = oldMoreColor;
			Text.Anchor = oldAnchor;
			Text.Font = oldFont;
		}

		// 搜索 / 收藏 / 冗余 / 未供电的遮罩画在图标上层，半透明底色才能染到不透明的迷你图标上。
		if (info.ContainsFavorite)
		{
			Widgets.DrawBoxSolid(rect, GeneAssemblerDrawUtil.FavoriteOverlayColor);
		}
		if (highlightWholeTile)
		{
			Widgets.DrawBoxSolid(rect, GeneAssemblerDrawUtil.SearchFillColor);
		}
		if (info.Redundant)
		{
			Widgets.DrawBoxSolid(rect, new Color(0.35f, 0.26f, 0.08f, 0.22f));
		}
		if (info.Unpowered)
		{
			Widgets.DrawBoxSolid(rect, new Color(0.45f, 0.45f, 0.45f, 0.40f));
		}
		if (highlightWholeTile)
		{
			GeneAssemblerDrawUtil.DrawSearchBorder(rect);
		}
		else
		{
			Color oldColor = GUI.color;
			GUI.color = info.Selected
				? GeneAssemblerDrawUtil.SelectedOutline
				: info.ContainsFavorite
					? GeneAssemblerDrawUtil.FavoriteBorderColor
					: info.Redundant ? GeneAssemblerDrawUtil.WarnColor : GeneAssemblerDrawUtil.UnselectedOutline;
			Widgets.DrawBox(rect, 1);
			GUI.color = oldColor;
		}
		// 紧凑显示下瓦片很小，重复数量角标（xN）过于碍眼，不绘制；冗余状态仍由描边与底色提示。

		if (Event.current.type == EventType.MouseDown && Mouse.IsOver(rect) && Event.current.button == 1)
		{
			AssemblerSelectionUtil.ShowEjectMenu(dialog, info.Pack, hoveredGene);
			Event.current.Use();
			return;
		}
		if (Widgets.ButtonInvisible(rect))
		{
			HandlePackClick(dialog, info, state);
		}
	}

	private static string GetPackGeneTooltip(PackInfo info, GeneDef gene, SelectionSummary selection)
	{
		info.GeneTooltips ??= new Dictionary<GeneDef, string>();
		if (!info.GeneTooltips.TryGetValue(gene, out string? tip))
		{
			tip = AssemblerTooltipUtil.BuildPackGeneTooltip(info, gene, selection);
			info.GeneTooltips[gene] = tip;
		}
		return tip;
	}

	private static void DrawDuplicateBadge(Rect rect, int count)
	{
		Rect badgeRect = new(rect.xMax - 22f, rect.yMin + 1f, 20f, 13f);
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		GUI.color = Color.white;
		GUI.DrawTexture(badgeRect, TexUI.GrayTextBG);
		GUI.color = oldColor;
		Text.Font = GameFont.Tiny;
		Text.Anchor = TextAnchor.MiddleCenter;
		GUI.color = GeneAssemblerDrawUtil.WarnColor;
		Widgets.Label(badgeRect, "x" + count);
		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
	}

	private static void HandlePackInteraction(Dialog_CreateXenogerm dialog, Rect rect, PackInfo info, AssemblerUIState state)
	{
		if (Event.current.type == EventType.MouseDown && Mouse.IsOver(rect) && Event.current.button == 1)
		{
			GeneDef? hoveredGene = GeneAssemblerDrawUtil.PackGeneAt(rect, info.Genes, Event.current.mousePosition);
			AssemblerSelectionUtil.ShowEjectMenu(dialog, info.Pack, hoveredGene);
			Event.current.Use();
			return;
		}
		if (Widgets.ButtonInvisible(rect))
		{
			HandlePackClick(dialog, info, state);
		}
	}

	/// <summary>基因组瓦片左键：切换选中 / 取消选中（沙盒走伪包选择，不写原版 dialog 字段）。</summary>
	private static void HandlePackClick(Dialog_CreateXenogerm dialog, PackInfo info, AssemblerUIState state)
	{
		SandboxSession? sandbox = state.ActiveSandbox;
		if (sandbox != null)
		{
			// 沙盒选择不经过原版 dialog：不自动随机取名、不写 dialog 派生字段。
			bool wasSelected = sandbox.IsSelected(info.Pack);
			SandboxSession.ToggleSelected(dialog, state, info.Pack);
			(wasSelected ? SoundDefOf.Tick_Low : SoundDefOf.Tick_High).PlayOneShotOnCamera();
			return;
		}
		if (info.Selected)
		{
			// 折叠组显示的是一张卡，取消选中要把组内所有被选副本一起移除。
			if (info.SelectedGroupPacks is { Count: > 0 } selectedCopies)
			{
				GeneAssemblerDialogAccess.RemoveSelected(dialog, selectedCopies);
			}
			else
			{
				GeneAssemblerDialogAccess.RemoveSelected(dialog, info.Pack);
			}
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
		}
		else
		{
			GeneAssemblerDialogAccess.AddSelected(dialog, info.Pack);
			SoundDefOf.Tick_High.PlayOneShotOnCamera();
		}
	}

	private static void RunDedupe(Dialog_CreateXenogerm dialog, AssemblerUIState state)
	{
		Building_GeneAssembler? assembler = GeneAssemblerDialogAccess.GetAssembler(dialog);
		if (assembler == null)
		{
			return;
		}
		GenepackBankDedupe.Result result;
		try
		{
			result = GenepackBankDedupe.Dedupe(assembler);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 去重操作失败：\n" + ex, 0x4A1B2C49);
			result = new GenepackBankDedupe.Result();
		}
		finally
		{
			// 无论去重是否抛异常，都回到原版列表同步，避免界面状态与基因库脱节。
			GeneAssemblerDialogAccess.RefreshGenepackLists(dialog);
			state.LibraryScroll = Vector2.zero;
		}
		int changed = result.DuplicatePacksExtracted + result.RedundantMultiPacksExtracted;
		if (changed > 0)
		{
			SoundDefOf.Tick_High.PlayOneShotOnCamera();
			Messages.Message("Asq_DedupeResult".Translate(result.DuplicatePacksExtracted, result.RedundantMultiPacksExtracted), MessageTypeDefOf.NeutralEvent, false);
		}
		else
		{
			Messages.Message("Asq_DedupeNothing".Translate(), MessageTypeDefOf.NeutralEvent, false);
		}
	}
}
