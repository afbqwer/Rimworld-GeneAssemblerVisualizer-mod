using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>基因数据库页的一次性可见性布局：只包含有可见基因的分组，由 state 按视图实例缓存。</summary>
internal sealed class GdcDatabaseLayout
{
	internal GdcDatabaseSnapshot? Db;

	internal bool SearchActive;

	/// <summary>本次布局中是否有任意可见基因命中当前搜索（用于“仅过滤”模式下的无结果判定）。</summary>
	internal bool AnyMatched;

	internal bool OwnedOnly;

	internal HashSet<Genepack> LibrarySet = new();

	internal HashSet<Genepack> SelectedSet = new();

	internal HashSet<Genepack> UnpoweredSet = new();

	internal readonly List<GdcVisibleGroup> Groups = new();
}

/// <summary>基因数据库页中的一个可见分组（某个分类，或“其他已收集基因”）。</summary>
internal sealed class GdcVisibleGroup
{
	internal bool IsUnlisted;

	internal string Label = string.Empty;

	internal int CollectedCount;

	internal int TotalCount;

	internal bool Complete;

	internal readonly List<GeneDef> Genes = new();

	internal readonly List<bool> Matched = new();
}

/// <summary>
/// Gene Data Center 兼容：新版装配器左侧的“基因库 / 基因数据库”页签与基因数据库页面。
/// 语义对齐 GDC 原版界面（XenogermDatabaseView）：
/// - 页签仅在装配器接入数据中心时出现（view.HasGdcDataCenter，沙盒模式下不出现）；
/// - 数据库页按 GDC 的可收集分类顺序列出全部可收集基因，已收集的可点击选中 / 取消（选中的是数据库里的数据基因包），
///   未收集的灰显并提示“尚未收集”；
/// - 支持“仅显示已收集”、与基因库共用的搜索框（含 ! / @ / # 扩展模式）、未供电数据包置灰提示、
///   与悬停基因的冲突红框高亮，以及标准基因卡 / 紧凑迷你图标两种显示模式。
/// </summary>
internal static partial class Dialog_CreateXenogermUI
{
	private const float GdcTabHeight = 26f;

	private const float GdcTabsAreaHeight = 30f;

	private const float GdcTabGap = 4f;

	private const float GdcTabMinWidth = 96f;

	/// <summary>数据库页标准基因卡行距：基因卡高 + 8px 行间距（与 GDC 原版数据库页一致）。</summary>
	private static float GdcCardRowStep => GeneAssemblerDrawUtil.GeneCardHeight + 8f;

	private static readonly Color GdcDataOutline = new(0.35f, 0.85f, 1f, 0.9f);

	private static readonly Color GdcCompleteColor = new(1f, 0.82f, 0.3f);

	private static readonly Color GdcUnpoweredOverlay = new(0.5f, 0.5f, 0.5f, 0.5f);

	private static readonly Color GdcMissingOverlay = new(0.10f, 0.10f, 0.10f, 0.45f);

	private static readonly Color GdcMissingIconFill = new(0.22f, 0.22f, 0.22f, 0.9f);

	private static void DrawLeftPanel(Dialog_CreateXenogerm dialog, Rect leftRect, AssemblerUIState state, AssemblerView view)
	{
		if (!view.HasGdcDataCenter || view.GdcDatabase == null)
		{
			DrawLibrary(dialog, leftRect, state, view);
			return;
		}
		Widgets.DrawMenuSection(leftRect);
		float tabsAreaHeight = Mathf.Clamp(GdcTabsAreaHeight, 0f, leftRect.height * 0.3f);
		Rect tabsArea = new(leftRect.xMin + 4f, leftRect.yMin + 2f, Mathf.Max(0f, leftRect.width - 8f), Mathf.Max(0f, tabsAreaHeight - 4f));
		DrawGdcTabs(dialog, tabsArea, state, view);
		Rect content = new(leftRect.xMin, leftRect.yMin + tabsAreaHeight, leftRect.width, Mathf.Max(20f, leftRect.height - tabsAreaHeight));
		if (state.DatabaseTab)
		{
			DrawGdcDatabasePage(dialog, content, state, view);
		}
		else
		{
			DrawLibrary(dialog, content, state, view);
		}
	}

	private static void DrawGdcTabs(Dialog_CreateXenogerm dialog, Rect tabsArea, AssemblerUIState state, AssemblerView view)
	{
		GdcDatabaseSnapshot? db = view.GdcDatabase;
		int collected = db?.TotalCollected ?? 0;
		int total = db?.TotalCollectable ?? 0;
		string libraryLabel = "GenepackLibrary".Translate() + " (" + view.TotalLibraryCount + ")";
		string databaseLabel = "Asq_Gdc_TabDatabase".Translate() + " (" + collected + "/" + total + ")";
		float libraryNatural = Mathf.Ceil(Text.CalcSize(libraryLabel).x) + 24f;
		float databaseNatural = Mathf.Ceil(Text.CalcSize(databaseLabel).x) + 24f;
		// 宽度不足时两页签平分，保证都至少能显示出页签名；文字过长由 Truncate 截断。
		float halfWidth = Mathf.Max(GdcTabMinWidth, (tabsArea.width - GdcTabGap) * 0.5f);
		float libraryWidth = Mathf.Clamp(libraryNatural, GdcTabMinWidth, halfWidth);
		float databaseWidth = Mathf.Clamp(databaseNatural, GdcTabMinWidth, halfWidth);
		if (libraryWidth + GdcTabGap + databaseWidth > tabsArea.width)
		{
			float each = Mathf.Max(0f, (tabsArea.width - GdcTabGap) * 0.5f);
			libraryWidth = each;
			databaseWidth = each;
		}
		Rect libraryTab = new(tabsArea.xMin, tabsArea.yMin, libraryWidth, tabsArea.height);
		Rect databaseTab = new(libraryTab.xMax + GdcTabGap, tabsArea.yMin, databaseWidth, tabsArea.height);
		bool databaseActive = state.DatabaseTab;
		if (DrawGdcTab(libraryTab, libraryLabel, !databaseActive))
		{
			SwitchGdcTab(dialog, state, database: false);
		}
		if (DrawGdcTab(databaseTab, databaseLabel, databaseActive))
		{
			SwitchGdcTab(dialog, state, database: true);
		}
		if (Mouse.IsOver(libraryTab))
		{
			TooltipHandler.TipRegion(libraryTab, "Asq_Gdc_TabLibraryDesc".Translate());
		}
		else if (Mouse.IsOver(databaseTab))
		{
			TooltipHandler.TipRegion(databaseTab, "Asq_Gdc_TabDatabaseDesc".Translate());
		}
	}

	private static bool DrawGdcTab(Rect rect, string label, bool active)
	{
		Widgets.DrawOptionBackground(rect, active);
		Color oldColor = GUI.color;
		TextAnchor oldAnchor = Text.Anchor;
		if (!active)
		{
			GUI.color = new Color(1f, 1f, 1f, 0.8f);
		}
		Text.Anchor = TextAnchor.MiddleCenter;
		Widgets.Label(rect, label.Truncate(rect.width - 8f));
		Text.Anchor = oldAnchor;
		GUI.color = oldColor;
		return Widgets.ButtonInvisible(rect);
	}

	private static void SwitchGdcTab(Dialog_CreateXenogerm dialog, AssemblerUIState state, bool database)
	{
		if (state.DatabaseTab == database)
		{
			return;
		}
		state.DatabaseTab = database;
		state.LibraryScroll = Vector2.zero;
		state.MarkViewDirty();
		SoundDefOf.Tick_High.PlayOneShotOnCamera();
	}

	private static int GdcCardColumns(float contentWidth)
	{
		float usable = MiniContentUsableWidth(contentWidth);
		return Mathf.Max(1, Mathf.FloorToInt((usable + GeneAssemblerDrawUtil.TileGap) / (GeneAssemblerDrawUtil.GeneCardWidth + GeneAssemblerDrawUtil.TileGap)));
	}

	private static void DrawGdcDatabasePage(Dialog_CreateXenogerm dialog, Rect rect, AssemblerUIState state, AssemblerView view)
	{
		Widgets.DrawMenuSection(rect);
		GdcDatabaseSnapshot? db = view.GdcDatabase;
		if (db == null)
		{
			return;
		}
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		try
		{
			DrawGdcDatabasePageContents(dialog, rect, state, view, db);
		}
		finally
		{
			Text.Font = oldFont;
		}
	}

	private static void DrawGdcDatabasePageContents(Dialog_CreateXenogerm dialog, Rect rect, AssemblerUIState state, AssemblerView view, GdcDatabaseSnapshot db)
	{
		Rect header = new(rect.xMin + 4f, rect.yMin + 2f, rect.width - 8f, RowButtonHeight);

		string previewLabel = state.PreviewOpen ? "Asq_HidePreview".Translate() : "Asq_ShowPreview".Translate();
		float previewWidth = Mathf.Max(56f, Text.CalcSize(previewLabel).x + 20f);
		Rect previewRect = new(header.xMax - previewWidth, header.yMin, previewWidth, RowButtonHeight);
		const float headerGap = 4f;
		const float headerLabelGap = 6f;
		const float searchMinWidth = 80f;
		float rightCursor = previewRect.xMin - headerGap;

		string ownedOnlyLabel = "Asq_Gdc_OwnedOnly".Translate();
		float ownedWidth = Mathf.Max(84f, Text.CalcSize(ownedOnlyLabel).x + 30f);
		Rect ownedRect = new(rightCursor - ownedWidth, header.yMin, ownedWidth, RowButtonHeight);
		rightCursor = ownedRect.xMin - headerGap;

		int collected = db.TotalCollected;
		int total = db.TotalCollectable;
		bool complete = total > 0 && collected >= total;
		string progressText = "Asq_Gdc_Progress".Translate(collected, total);
		if (total > 0)
		{
			progressText += " (" + Mathf.Clamp01((float)collected / total).ToStringPercent() + ")";
		}

		// 左侧进度、右侧“仅显示已收集”与预览按钮，搜索框夹在中间占满剩余宽度。
		float progressNatural = Mathf.Ceil(Text.CalcSize(progressText).x) + 1f;
		float leftAvailable = Mathf.Max(0f, rightCursor - headerLabelGap - header.xMin);
		float progressWidth = Mathf.Min(progressNatural, Mathf.Max(0f, leftAvailable - headerLabelGap - searchMinWidth));
		float searchWidth = Mathf.Max(0f, leftAvailable - progressWidth - (progressWidth > 0f ? headerLabelGap : 0f));
		if (searchWidth < searchMinWidth)
		{
			// 空间极窄时优先保证搜索框可用，进度文字截断显示（悬停提示给出完整进度）。
			searchWidth = Mathf.Min(searchMinWidth, leftAvailable);
			progressWidth = Mathf.Max(0f, leftAvailable - searchWidth - headerLabelGap);
			if (progressWidth < 1f)
			{
				progressWidth = 0f;
				searchWidth = leftAvailable;
			}
		}
		Rect progressRect = new(header.xMin, header.yMin, progressWidth, RowButtonHeight);
		Rect searchRect = new(progressRect.xMax + (progressWidth > 0f ? headerLabelGap : 0f), header.yMin + (RowButtonHeight - 24f) * 0.5f, searchWidth, 24f);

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

		bool ownedOnly = state.DatabaseOwnedOnly;
		bool nextOwnedOnly = ownedOnly;
		Widgets.CheckboxLabeled(ownedRect, ownedOnlyLabel, ref nextOwnedOnly);
		if (nextOwnedOnly != ownedOnly)
		{
			state.DatabaseOwnedOnly = nextOwnedOnly;
			state.LibraryScroll = Vector2.zero;
		}
		if (Mouse.IsOver(ownedRect))
		{
			TooltipHandler.TipRegion(ownedRect, "Asq_Gdc_OwnedOnlyDesc".Translate());
		}

		if (progressWidth > 0f)
		{
			Color oldProgressColor = GUI.color;
			TextAnchor oldAnchor = Text.Anchor;
			GUI.color = complete ? GdcCompleteColor : Color.white;
			Text.Anchor = TextAnchor.MiddleLeft;
			Widgets.Label(progressRect, progressText.Truncate(progressRect.width));
			Text.Anchor = oldAnchor;
			GUI.color = oldProgressColor;
			if (Mouse.IsOver(progressRect))
			{
				string progressTip = complete ? "Asq_Gdc_ProgressComplete".Translate(collected, total) : "Asq_Gdc_ProgressDesc".Translate(collected, total);
				TooltipHandler.TipRegion(progressRect, progressTip);
			}
		}

		QuickSearchWidget quickSearch = GeneAssemblerDialogAccess.GetQuickSearch(dialog);
		Rect scrollRect = new(rect.xMin + 4f, header.yMax + 2f, rect.width - 8f, Mathf.Max(20f, rect.yMax - header.yMax - 6f));
		float contentWidth = Mathf.Max(120f, scrollRect.width - 16f);
		bool compact = state.CompactLibrary;
		int cols = compact ? MiniSingleColumns(contentWidth) : GdcCardColumns(contentWidth);
		// 先算布局再画搜索框：QuickSearchWidget.OnGUI 会读取 noResultsMatched 决定文字是否标红，避免切换页签 / 输入时慢一帧。
		GdcDatabaseLayout layout = GetOrBuildGdcLayout(dialog, state, view, contentWidth, compact);
		// “仅过滤”模式下不隐藏未命中项，因此不能用 Groups.Count 判定无结果，改为看是否有任意可见基因命中。
		quickSearch.noResultsMatched = layout.SearchActive && !layout.AnyMatched;
		// 数据库页的匹配完全按基因自身判断，不需要原版 UpdateSearchResults 去扫描基因包列表。
		void OnSearchChanged()
		{
			state.MarkViewDirty();
			state.LibraryScroll = Vector2.zero;
		}
		quickSearch.OnGUI(searchRect, OnSearchChanged, OnSearchChanged);
		if (Mouse.IsOver(searchRect))
		{
			TooltipHandler.TipRegion(searchRect, BuildGdcSearchTip(view));
		}
		if (layout.Groups.Count == 0)
		{
			TextAnchor oldEmptyAnchor = Text.Anchor;
			Color oldEmptyColor = GUI.color;
			Text.Anchor = TextAnchor.MiddleCenter;
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
			Widgets.Label(scrollRect, GetGdcEmptyMessage(view, db, state));
			GUI.color = oldEmptyColor;
			Text.Anchor = oldEmptyAnchor;
			return;
		}

		float rowStep = compact ? MiniTileRowStep : GdcCardRowStep;
		float totalHeight = MeasureGdcLayoutHeight(layout, cols, rowStep);
		GUI.BeginGroup(scrollRect);
		try
		{
			Rect outRect = scrollRect.AtZero();
			Rect viewRect = new(0f, 0f, contentWidth, Mathf.Max(totalHeight, outRect.height));
			Widgets.BeginScrollView(outRect, ref state.LibraryScroll, viewRect);
			Rect containingRect = new(0f, state.LibraryScroll.y, contentWidth, outRect.height);
			try
			{
				float curY = LibraryTopPadding;
				const float gridLeft = 4f;
				for (int g = 0; g < layout.Groups.Count; g++)
				{
					GdcVisibleGroup group = layout.Groups[g];
					DrawGdcGroupHeader(group, gridLeft, curY, contentWidth - 8f);
					curY += CategoryHeaderHeight + CategoryLineGap;
					for (int i = 0; i < group.Genes.Count; i++)
					{
						int col = i % cols;
						int row = i / cols;
						Rect tileRect;
						if (compact)
						{
							float geneSize = MiniTileGeneSize;
							tileRect = new(gridLeft + col * (geneSize + GeneAssemblerDrawUtil.MiniPackGap), curY + row * rowStep, geneSize, geneSize);
						}
						else
						{
							tileRect = new(gridLeft + col * (GeneAssemblerDrawUtil.GeneCardWidth + GeneAssemblerDrawUtil.TileGap),
								curY + row * rowStep, GeneAssemblerDrawUtil.GeneCardWidth, GeneAssemblerDrawUtil.GeneCardHeight);
						}
						if (tileRect.Overlaps(containingRect))
						{
							DrawGdcDatabaseGeneTile(dialog, tileRect, group.Genes[i], layout, compact, layout.SearchActive && group.Matched[i], state);
						}
					}
					curY += GeneAssemblerDrawUtil.RowCount(group.Genes.Count, cols) * rowStep;
				}
			}
			finally
			{
				Widgets.EndScrollView();
			}
		}
		finally
		{
			GUI.EndGroup();
		}
	}

	private static void DrawGdcGroupHeader(GdcVisibleGroup group, float x, float y, float width)
	{
		Rect headerRect = new(x, y, width, CategoryHeaderHeight);
		string label = group.IsUnlisted
			? group.Label
			: group.Label + "  " + group.CollectedCount + " / " + group.TotalCount;
		Color oldColor = GUI.color;
		TextAnchor oldAnchor = Text.Anchor;
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.MiddleLeft;
		if (group.Complete)
		{
			GUI.color = GdcCompleteColor;
		}
		Widgets.Label(headerRect, label.Truncate(headerRect.width));
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
		GUI.color = oldColor;
		DrawCategoryLine(x, y + CategoryHeaderHeight, width);
	}

	private static float MeasureGdcLayoutHeight(GdcDatabaseLayout layout, int cols, float rowStep)
	{
		float height = LibraryTopPadding;
		for (int g = 0; g < layout.Groups.Count; g++)
		{
			height += CategoryHeaderHeight + CategoryLineGap;
			height += GeneAssemblerDrawUtil.RowCount(layout.Groups[g].Genes.Count, cols) * rowStep;
		}
		return height + LibraryBottomPadding;
	}

	/// <summary>
	/// 与视图实例、内容宽度、显示模式、筛选条件一并缓存数据库页布局，避免同一帧多次 OnGUI 或滚动时重复遍历全部基因。
	/// </summary>
	private static GdcDatabaseLayout GetOrBuildGdcLayout(Dialog_CreateXenogerm dialog, AssemblerUIState state, AssemblerView view, float contentWidth, bool compact)
	{
		bool fullSize = state.MiniIconFullSize;
		if (ReferenceEquals(state.GdcLayoutView, view)
			&& state.GdcLayoutWidth == contentWidth
			&& state.GdcLayoutCompact == compact
			&& state.GdcLayoutOwnedOnly == state.DatabaseOwnedOnly
			&& state.GdcLayoutSearchActive == view.SearchActive
			&& state.GdcLayoutSearchFiltering == view.SearchFiltering
			&& state.GdcLayoutFullSize == fullSize
			&& ReferenceEquals(state.GdcLayoutSnapshot, view.GdcDatabase)
			&& state.GdcLayout != null)
		{
			return state.GdcLayout;
		}
		GdcDatabaseLayout layout = BuildGdcLayout(dialog, state, view);
		state.GdcLayoutView = view;
		state.GdcLayoutWidth = contentWidth;
		state.GdcLayoutCompact = compact;
		state.GdcLayoutOwnedOnly = state.DatabaseOwnedOnly;
		state.GdcLayoutSearchActive = view.SearchActive;
		state.GdcLayoutSearchFiltering = view.SearchFiltering;
		state.GdcLayoutFullSize = fullSize;
		state.GdcLayoutSnapshot = view.GdcDatabase;
		state.GdcLayout = layout;
		return layout;
	}

	private static GdcDatabaseLayout BuildGdcLayout(Dialog_CreateXenogerm dialog, AssemblerUIState state, AssemblerView view)
	{
		GdcDatabaseLayout layout = new()
		{
			Db = view.GdcDatabase,
			SearchActive = view.SearchActive,
			OwnedOnly = state.DatabaseOwnedOnly
		};
		GdcDatabaseSnapshot? db = view.GdcDatabase;
		if (db == null)
		{
			return layout;
		}
		layout.LibrarySet = view.GdcLibrarySet ?? new HashSet<Genepack>();
		layout.SelectedSet = new HashSet<Genepack>(GeneAssemblerDialogAccess.GetSelected(dialog));
		layout.UnpoweredSet = new HashSet<Genepack>(GeneAssemblerDialogAccess.GetUnpowered(dialog));

		AssemblerSearchResult? special = view.SpecialSearchResult;
		bool textMode = view.SearchActive && special == null;
		QuickSearchFilter textFilter = GeneAssemblerDialogAccess.GetQuickSearch(dialog).filter;
		bool hideUnmatched = view.SearchFiltering;

		for (int c = 0; c < db.Categories.Count; c++)
		{
			GeneCategoryDef? category = db.Categories[c];
			List<GeneDef> categoryGenes = db.CategoryGenes[c];
			bool categoryMatched = textMode && category != null && textFilter.Matches(category.label);
			GdcVisibleGroup? group = null;
			for (int i = 0; i < categoryGenes.Count; i++)
			{
				GeneDef gene = categoryGenes[i];
				bool owned = IsGdcGeneOwned(db, layout.LibrarySet, gene);
				if (layout.OwnedOnly && !owned)
				{
					continue;
				}
				bool matched = true;
				if (view.SearchActive)
				{
					if (special != null)
					{
						matched = special.MatchedGenes.Contains(gene);
					}
					else
					{
						matched = categoryMatched || textFilter.Matches(gene.label);
					}
					if (!matched && hideUnmatched)
					{
						continue;
					}
				}
				if (group == null)
				{
					int categoryCollected = db.CountCollected(categoryGenes);
					group = new GdcVisibleGroup
					{
						Label = category?.LabelCap.ToString() ?? "Asq_Library_Uncategorized".Translate(),
						TotalCount = categoryGenes.Count,
						CollectedCount = categoryCollected,
						Complete = categoryGenes.Count > 0 && categoryCollected >= categoryGenes.Count
					};
					layout.Groups.Add(group);
				}
				group.Genes.Add(gene);
				group.Matched.Add(matched);
				if (matched)
				{
					layout.AnyMatched = true;
				}
			}
		}

		// 已收集但不在可收集列表里的基因（其他模组追加、或被编辑器列表隐藏的基因）；与 GDC 一样只列出本装配器可用的那些。
		GdcVisibleGroup? unlisted = null;
		for (int i = 0; i < db.UnlistedCollected.Count; i++)
		{
			GeneDef gene = db.UnlistedCollected[i];
			if (!IsGdcGeneOwned(db, layout.LibrarySet, gene))
			{
				continue;
			}
			bool matched = true;
			if (view.SearchActive)
			{
				if (special != null)
				{
					matched = special.MatchedGenes.Contains(gene);
				}
				else
				{
					matched = textFilter.Matches(gene.label) || (gene.displayCategory != null && textFilter.Matches(gene.displayCategory.label));
				}
				if (!matched && hideUnmatched)
				{
					continue;
				}
			}
			if (unlisted == null)
			{
				unlisted = new GdcVisibleGroup
				{
					IsUnlisted = true,
					Label = "Asq_Gdc_UnlistedGenes".Translate()
				};
				layout.Groups.Add(unlisted);
			}
			unlisted.Genes.Add(gene);
			unlisted.Matched.Add(matched);
			if (matched)
			{
				layout.AnyMatched = true;
			}
		}
		return layout;
	}

	private static bool IsGdcGeneOwned(GdcDatabaseSnapshot db, HashSet<Genepack> librarySet, GeneDef gene)
	{
		return db.PackByGene.TryGetValue(gene, out Genepack? pack) && librarySet.Contains(pack);
	}

	private static void DrawGdcDatabaseGeneTile(Dialog_CreateXenogerm dialog, Rect tileRect, GeneDef gene, GdcDatabaseLayout layout, bool compact, bool searchMatch, AssemblerUIState state)
	{
		GdcDatabaseSnapshot? db = layout.Db;
		if (db == null || gene == null)
		{
			return;
		}
		Genepack? found = null;
		bool owned = db.PackByGene.TryGetValue(gene, out found) && found != null && layout.LibrarySet.Contains(found);
		if (!owned || found == null)
		{
			DrawGdcMissingGeneTile(tileRect, gene, compact, searchMatch);
			return;
		}
		Genepack pack = found;
		bool selected = layout.SelectedSet.Contains(pack);
		bool unpowered = layout.UnpoweredSet.Contains(pack);
		bool conflict = state.HoveredGene != null && state.HoveredGene != gene && PreviewGeneRules.ConflictsWith(gene, state.HoveredGene);
		Func<string>? extraTooltip = unpowered ? () => "GenepackUnusableGenebankUnpowered".Translate().ToString() : null;

		if (compact)
		{
			if (searchMatch)
			{
				Widgets.DrawBoxSolid(tileRect, GeneAssemblerDrawUtil.SearchFillColor);
			}
			GeneAssemblerDrawUtil.DrawMiniGeneIcon(tileRect, gene, dimmed: false, conflictHighlight: conflict);
			if (searchMatch)
			{
				GeneAssemblerDrawUtil.DrawSearchBorder(tileRect);
			}
			if (unpowered)
			{
				Widgets.DrawBoxSolid(tileRect, GdcUnpoweredOverlay);
			}
			if (selected)
			{
				Color oldSelectedColor = GUI.color;
				GUI.color = GdcDataOutline;
				Widgets.DrawBox(tileRect, 2);
				GUI.color = oldSelectedColor;
			}
			if (Mouse.IsOver(tileRect))
			{
				state.HoveredGeneNext = gene;
				Widgets.DrawLightHighlight(tileRect);
				TooltipHandler.TipRegion(tileRect, BuildGdcGeneTooltip(gene, owned: true, unpowered));
			}
		}
		else
		{
			GeneAssemblerDrawUtil.DrawGeneCardOnly(tileRect, gene, overridden: false, conflictHighlight: conflict, searchMatch: searchMatch, extraTooltip);
			if (unpowered)
			{
				Widgets.DrawBoxSolid(tileRect, GdcUnpoweredOverlay);
			}
			if (selected)
			{
				Color oldSelectedColor = GUI.color;
				GUI.color = GdcDataOutline;
				Widgets.DrawBox(tileRect, 2);
				GUI.color = oldSelectedColor;
			}
			if (Mouse.IsOver(tileRect))
			{
				state.HoveredGeneNext = gene;
			}
		}

		if (Event.current.type == EventType.MouseDown && Mouse.IsOver(tileRect) && Event.current.button == 1)
		{
			AssemblerSelectionUtil.ShowEjectMenu(dialog, pack, gene);
			Event.current.Use();
			return;
		}
		if (Widgets.ButtonInvisible(tileRect))
		{
			ToggleGdcPackSelection(dialog, pack);
		}
	}

	private static void DrawGdcMissingGeneTile(Rect tileRect, GeneDef gene, bool compact, bool searchMatch)
	{
		if (compact)
		{
			if (searchMatch)
			{
				Widgets.DrawBoxSolid(tileRect, GeneAssemblerDrawUtil.SearchFillColor);
			}
			// 未收集：暗灰剪影（fillOverride 盖掉正常底色，图标本身降低亮度），再叠一层深灰压暗。
			GeneAssemblerDrawUtil.DrawMiniGeneIcon(tileRect, gene, dimmed: true, conflictHighlight: false, GeneType.Xenogene,
				allowDecorations: true, fillOverride: GdcMissingIconFill, dimmedIconAlpha: 0.4f);
			Widgets.DrawBoxSolid(tileRect, GdcMissingOverlay);
			if (searchMatch)
			{
				GeneAssemblerDrawUtil.DrawSearchBorder(tileRect);
			}
			if (Mouse.IsOver(tileRect))
			{
				TooltipHandler.TipRegion(tileRect, BuildGdcGeneTooltip(gene, owned: false, unpowered: false));
			}
		}
		else
		{
			// overridden = true：原版基因卡进入置灰样式；额外叠加半透明暗色罩，与已收集卡片明显区分。
			GeneAssemblerDrawUtil.DrawGeneCardOnly(tileRect, gene, overridden: true, conflictHighlight: false, searchMatch: searchMatch,
				extraTooltip: () => "Asq_Gdc_NotCollected".Translate().ToString());
			Widgets.DrawBoxSolid(tileRect, GdcMissingOverlay);
		}
	}

	private static void ToggleGdcPackSelection(Dialog_CreateXenogerm dialog, Genepack pack)
	{
		if (GeneAssemblerDialogAccess.GetSelected(dialog).Contains(pack))
		{
			GeneAssemblerDialogAccess.RemoveSelected(dialog, pack);
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
		}
		else
		{
			GeneAssemblerDialogAccess.AddSelected(dialog, pack);
			SoundDefOf.Tick_High.PlayOneShotOnCamera();
		}
	}

	private static string BuildGdcGeneTooltip(GeneDef gene, bool owned, bool unpowered)
	{
		StringBuilder sb = new();
		sb.Append(gene.LabelCap.Colorize(ColoredText.TipSectionTitleColor));
		sb.Append("\n\n").Append(gene.DescriptionFull);
		if (owned && unpowered)
		{
			sb.Append("\n\n").Append("GenepackUnusableGenebankUnpowered".Translate().ToString().Colorize(ColorLibrary.RedReadable));
		}
		if (!owned)
		{
			sb.Append("\n\n").Append("Asq_Gdc_NotCollected".Translate().ToString().Colorize(ColorLibrary.RedReadable));
		}
		return sb.ToString();
	}

	private static string BuildGdcSearchTip(AssemblerView view)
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
		return searchTip;
	}

	private static string GetGdcEmptyMessage(AssemblerView view, GdcDatabaseSnapshot db, AssemblerUIState state)
	{
		if (db.TotalCollectable == 0 && db.UnlistedCollected.Count == 0)
		{
			return "Asq_Gdc_EmptyCollection".Translate();
		}
		if (view.SearchFiltering)
		{
			if (view.SearchQuery.Mode == AssemblerSearchMode.Suppress && view.SearchQuery.Term.Length > 0 && view.SpecialSearchResult != null)
			{
				return view.SpecialSearchResult.TargetGenes.Count == 0
					? "Asq_Library_NoSuppressTarget".Translate(view.SearchQuery.Term)
					: "Asq_Library_NoSuppressMatch".Translate(AssemblerSearch.FormatGeneNames(view.SpecialSearchResult.TargetGenes));
			}
			return "Asq_Gdc_NoMatch".Translate();
		}
		if (state.DatabaseOwnedOnly)
		{
			return "Asq_Gdc_EmptyOwned".Translate();
		}
		return "Asq_Gdc_EmptyCollection".Translate();
	}
}