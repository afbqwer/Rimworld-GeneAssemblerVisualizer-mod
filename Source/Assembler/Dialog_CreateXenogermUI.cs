using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

internal static partial class Dialog_CreateXenogermUI
{
	private const float HeaderHeight = 35f;

	private const float ToolbarHeight = 30f;

	/// <summary>工具行 / 基因库标题行内按钮的统一高度（略高于原先的 22~24，避免看起来偏矮）。</summary>
	internal const float RowButtonHeight = 26f;

	private const float FooterHeight = 38f;

	private const float BottomButtonWidth = 150f;

	private const float BottomPanelMinHeight = 76f;

	private const float PreviewGap = 8f;

	private const float PreviewMinWidth = 320f;

	private const float PreviewMinWidthRatio = 0.20f;

	private const float PreviewMaxWidthRatio = 0.65f;

	private const float LeftPanelMinWidth = 520f;

	private const int MaxNameLength = 40;

	private static readonly Regex ValidSymbolRegex = new("^[\\p{L}0-9 '\\-]*$");

	public static void Draw(Dialog_CreateXenogerm dialog, Rect rect)
	{
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		GUI.color = Color.white;

		AssemblerUIState state = AssemblerUIState.Get(dialog, rect.width);
		// 拖动由 DrawHeader 里的 HandleTitleDrag 自行实现（仅标题区域），拖动过程中的限位也在那里统一处理。
		PreviewPawnSelection.EnsureSelected(dialog, state);
		state.HoveredGene = state.HoveredGeneNext;
		state.HoveredGeneNext = null;

		DrawHeader(dialog, rect, state);
		DrawToolbar(dialog, rect, state);

		// 仅在选择 / 库 / 筛选 / 搜索结果 / 预览对象变化时重建视图；Repaint、鼠标事件等直接复用缓存。
		AssemblerView? cachedView = state.CachedView;
		if (cachedView != null && cachedView.Pawn != state.PreviewPawn)
		{
			state.MarkViewDirty();
		}
		// 研究完成 / 供电 / 工作组状态 / 处理器算力 / 蓝图胶囊库存变化时重建视图，避免底部校验提示滞留旧状态。
		// 同一帧内 OnGUI 会按 Layout / Repaint / 鼠标键盘事件多次进入，这里每帧只检查一次；世界侧原始快照按 (tick, 装配器, 显式世界变更) 缓存在 ComputeExternalStateKey 内，
		// 而装配器窗口 forcePause、暂停期间 tick 不前进，所以本窗口暂停期改库时必须调用 NotifyWorldMutated，它会同时重置 ExternalStateCheckedFrame 让本帧重算指纹。
		if (state.ExternalStateCheckedFrame != Time.frameCount)
		{
			state.ExternalStateCheckedFrame = Time.frameCount;
			int externalKey = AssemblerViewBuilder.ComputeExternalStateKey(dialog);
			if (state.ExternalStateKey != externalKey)
			{
				state.ExternalStateKey = externalKey;
				state.MarkViewDirty();
			}
		}
		AssemblerView view;
		if (cachedView == null)
		{
			view = AssemblerViewBuilder.Build(dialog, state);
			state.CachedView = view;
			state.ViewDirty = false;
		}
		// 同一帧的 OnGUI 会按 Layout / 输入事件 / Repaint 多次进入，且一次操作可能在单帧内触发多趟；
		// 视图重建只放在 Repaint 前执行，保证每帧最多重建一次，输入事件阶段沿用上一份缓存。
		else if (state.ViewDirty && (Event.current == null || Event.current.type == EventType.Repaint))
		{
			view = AssemblerViewBuilder.Build(dialog, state);
			state.CachedView = view;
			state.ViewDirty = false;
		}
		else
		{
			view = cachedView;
		}
		SandboxSession? activeSandbox = state.ActiveSandbox;
		float statsH = BiostatsTable.HeightForBiostats(activeSandbox != null ? activeSandbox.Archites : GeneAssemblerDialogAccess.GetArc(dialog));
		float bottomH = Mathf.Max(statsH, BottomPanelMinHeight);
		// 已选基因包面板：已选为 0 时按钮与面板始终隐藏，但不改写持久化的展开偏好；
	// 已选大于 0 时按保存的偏好自动展开（首个基因包被选中后即自动打开）。
	bool drawerOpen = state.SelectionDrawerOpen && view.Selection.Packs.Count > 0;
		float drawerH = 0f;
		SelectionDrawerLayout drawerLayout = default;
		if (drawerOpen)
		{
			drawerH = MeasureSelectionDrawerHeight(rect, bottomH, view.Selection.Packs, out drawerLayout);
		}
		Rect footerRect = new(rect.xMin, rect.yMax - FooterHeight, rect.width, FooterHeight);
		Rect drawerRect = default;
		float stackBottom = footerRect.yMin;
		if (drawerOpen)
		{
			drawerRect = new(rect.xMin, stackBottom - 6f - drawerH, rect.width, drawerH);
			stackBottom = drawerRect.yMin;
		}
		Rect bottomRect = new(rect.xMin, stackBottom - 6f - bottomH, rect.width, bottomH);
		float mainTop = rect.yMin + HeaderHeight + 1f + ToolbarHeight + 3f;
		float mainHeight = Mathf.Max(120f, bottomRect.yMin - 6f - mainTop);
		Rect mainRect = new(rect.xMin, mainTop, rect.width, mainHeight);

		float previewWidth = ResolvePreviewWidth(state, mainRect.width, out float previewMinWidth, out float previewMaxWidth);
		if (previewWidth > 0f)
		{
			Rect splitterRect = new(mainRect.xMax - previewWidth - PreviewGap, mainRect.yMin, PreviewGap, mainRect.height);
			Event? currentEvent = Event.current;
			bool splitterHovered = currentEvent != null && splitterRect.Contains(currentEvent.mousePosition);
			if (splitterHovered && !state.DraggingPreviewSplitter)
			{
				TooltipHandler.TipRegion(splitterRect, "Asq_Assembler_SplitterTip".Translate());
			}
			HandlePreviewSplitter(state, mainRect, splitterRect, splitterHovered, previewMinWidth, previewMaxWidth);
			if (state.DraggingPreviewSplitter)
			{
				previewWidth = ResolvePreviewWidth(state, mainRect.width, out previewMinWidth, out previewMaxWidth);
				splitterRect = new Rect(mainRect.xMax - previewWidth - PreviewGap, mainRect.yMin, PreviewGap, mainRect.height);
			}
			DrawPreviewSplitter(splitterRect, splitterHovered || state.DraggingPreviewSplitter, state.DraggingPreviewSplitter);
		}
		else
		{
			state.DraggingPreviewSplitter = false;
		}

		Rect leftRect = new(mainRect.xMin, mainRect.yMin, mainRect.width - (previewWidth > 0f ? previewWidth + PreviewGap : 0f), mainRect.height);
		DrawLeftPanel(dialog, leftRect, state, view);

		if (previewWidth > 0f)
		{
			Rect previewRect = new(mainRect.xMax - previewWidth, mainRect.yMin, previewWidth, mainRect.height);
			GenePreviewContext previewContext = GenePreviewContext.CreateAssembler(
				dialog, state.PreviewPawn, view.Selection, view.Build);
			GenePreviewPanel.Draw(previewRect, previewContext, state);
		}

		DrawBottomPanel(dialog, bottomRect, statsH, state);
		if (drawerOpen)
		{
			DrawSelectionDrawer(dialog, drawerRect, drawerLayout, state, view);
		}
		DrawFooter(dialog, footerRect, state, view);
	}

	/// <summary>
	/// 按当前比例计算右侧预览面板宽度；同时给出本次可用宽度下允许的拖动范围。
	/// 左右两栏需要保留各自最小宽度，放不下时返回 0（隐藏预览，与原先窄窗口行为一致）。
	/// </summary>
	private static float ResolvePreviewWidth(AssemblerUIState state, float mainWidth, out float minWidth, out float maxWidth)
	{
		minWidth = Mathf.Max(PreviewMinWidth, mainWidth * PreviewMinWidthRatio);
		maxWidth = Mathf.Min(mainWidth * PreviewMaxWidthRatio, mainWidth - PreviewGap - LeftPanelMinWidth);
		if (!state.PreviewOpen || mainWidth <= 0f || maxWidth < minWidth)
		{
			return 0f;
		}
		float ratio = state.PreviewWidthRatio;
		if (float.IsNaN(ratio) || float.IsInfinity(ratio))
		{
			ratio = AsqGeneAssemblerPreviewSettings.DefaultAssemblerPreviewRatio;
		}
		return Mathf.Clamp(mainWidth * ratio, minWidth, maxWidth);
	}

	private static void UpdatePreviewRatioFromMouse(AssemblerUIState state, Rect mainRect, float minPreviewWidth, float maxPreviewWidth, float mouseX)
	{
		if (mainRect.width <= 0f)
		{
			return;
		}
		// 以分隔条中心对准鼠标：左右面板之间的 8px 间隙整体都是拖动热区。
		float desiredPreviewWidth = mainRect.xMax - mouseX - PreviewGap * 0.5f;
		float clamped = Mathf.Clamp(desiredPreviewWidth, minPreviewWidth, maxPreviewWidth);
		state.PreviewWidthRatio = clamped / mainRect.width;
	}

	/// <summary>
	/// 左右分隔条交互：按住拖动调整预览比例，双击恢复默认比例。
	/// 处理期间消费鼠标事件，避免触发窗口拖动或滚动区误判。
	/// </summary>
	private static void HandlePreviewSplitter(AssemblerUIState state, Rect mainRect, Rect splitterRect, bool hovered, float minPreviewWidth, float maxPreviewWidth)
	{
		Event? ev = Event.current;
		if (ev == null)
		{
			return;
		}
		if (state.DraggingPreviewSplitter)
		{
			if (ev.type == EventType.MouseDrag)
			{
				UpdatePreviewRatioFromMouse(state, mainRect, minPreviewWidth, maxPreviewWidth, ev.mousePosition.x);
				ev.Use();
				return;
			}
			if (ev.type == EventType.MouseUp)
			{
				state.DraggingPreviewSplitter = false;
				ev.Use();
				return;
			}
			// 鼠标在窗口外松开时收不到 MouseUp；回到窗口内任何事件时按按键状态结束拖拽。
			if (!Input.GetMouseButton(0))
			{
				state.DraggingPreviewSplitter = false;
			}
			return;
		}
		if (ev.type == EventType.MouseDown && ev.button == 0 && hovered)
		{
			if (ev.clickCount >= 2)
			{
				state.PreviewWidthRatio = AsqGeneAssemblerPreviewSettings.DefaultAssemblerPreviewRatio;
			}
			else
			{
				state.DraggingPreviewSplitter = true;
			}
			ev.Use();
		}
	}

	/// <summary>绘制左右分隔条的细线与居中握柄；悬停 / 拖动时加亮加粗。</summary>
	private static void DrawPreviewSplitter(Rect splitterRect, bool highlighted, bool dragging)
	{
		if (!GeneAssemblerDrawUtil.IsRepaintEvent())
		{
			return;
		}
		float centerX = splitterRect.center.x;
		// 用 Floor 对齐像素：Mathf.Round(center - 0.5) 在整数坐标上是银行家舍入，线会隔几次跳 2px。
		float lineX = Mathf.Floor(centerX - 0.5f);
		Widgets.DrawBoxSolid(new Rect(lineX, splitterRect.yMin, 1f, splitterRect.height),
			new Color(1f, 1f, 1f, highlighted ? 0.22f : 0.10f));
		float gripWidth = highlighted ? 4f : 3f;
		const float gripHeight = 36f;
		Rect gripRect = new(Mathf.Floor(centerX - gripWidth * 0.5f),
			Mathf.Floor(splitterRect.center.y - gripHeight * 0.5f), gripWidth, gripHeight);
		Color gripColor = dragging
			? GeneAssemblerDrawUtil.SelectedOutline
			: (highlighted ? new Color(1f, 1f, 1f, 0.72f) : new Color(1f, 1f, 1f, 0.32f));
		Widgets.DrawBoxSolid(gripRect, gripColor);
	}

	private static void DrawHeader(Dialog_CreateXenogerm dialog, Rect rect, AssemblerUIState state)
	{
		float buttonW = 140f;
		float buttonH = 30f;
		Text.Font = GameFont.Small;
		// 与原版按钮顺序一致：载入模板/异种型在最右，保存模板在其左侧，再往左是切换原版界面，最左是沙盒模式开关。
		string loadLabel = "Asq_SourcePicker_Open".Translate();
		float loadW = Mathf.Max(buttonW, Text.CalcSize(loadLabel).x + 24f);
		float switchW = 34f;
		Rect loadRect = new(rect.xMax - loadW, rect.yMin + 3f, loadW, buttonH);
		Rect saveRect = new(loadRect.xMin - 4f - buttonW, loadRect.y, buttonW, buttonH);
		Rect vanillaRect = new(saveRect.xMin - 4f - switchW, saveRect.y, switchW, buttonH);
		string vanillaLabel = "Asq_SwitchUIButton".Translate();
		string sandboxLabel = "Asq_Sandbox_Toggle".Translate();
		float sandboxW = Mathf.Max(110f, Text.CalcSize(sandboxLabel).x + 24f);
		Rect sandboxRect = new(vanillaRect.xMin - 4f - sandboxW, vanillaRect.y, sandboxW, buttonH);
		bool sandboxActive = state.ActiveSandbox != null;
		// 沙盒激活时在沙盒按钮左侧显示“导入”按钮；非沙盒不占位。
		Rect importRect = default;
		if (sandboxActive)
		{
			string importLabel = "Asq_Sandbox_Import".Translate();
			float importW = Mathf.Max(84f, Text.CalcSize(importLabel).x + 20f);
			importRect = new(sandboxRect.xMin - 4f - importW, sandboxRect.y, importW, buttonH);
		}

		Text.Font = GameFont.Medium;
		float titleRight = sandboxActive ? importRect.xMin : sandboxRect.xMin;
		float titleWidth = Mathf.Max(60f, titleRight - rect.xMin - 8f);
		Rect titleRect = new Rect(rect.xMin, rect.yMin, titleWidth, HeaderHeight);
		// 仅标题文字区域可拖动窗口；标题栏内的按钮区域不参与拖拽。
		WindowResizeUtil.HandleTitleDrag(dialog, titleRect);
		Widgets.Label(titleRect, "AssembleGenes".Translate().Truncate(titleWidth));
		Text.Font = GameFont.Small;

		if (Widgets.ButtonText(sandboxRect, sandboxLabel))
		{
			if (sandboxActive)
			{
				if (SandboxSession.Exit(dialog, state))
				{
					SoundDefOf.Tick_Low.PlayOneShotOnCamera();
				}
			}
			else if (SandboxSession.Enter(state))
			{
				SoundDefOf.Tick_High.PlayOneShotOnCamera();
			}
		}
		if (sandboxActive)
		{
			Color oldSandboxColor = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.SelectedOutline;
			Widgets.DrawBox(sandboxRect, 2);
			GUI.color = oldSandboxColor;
		}
		if (Mouse.IsOver(sandboxRect))
		{
			TooltipHandler.TipRegion(sandboxRect, "Asq_Sandbox_ToggleDesc".Translate());
		}
		if (sandboxActive)
		{
			if (Widgets.ButtonText(importRect, "Asq_Sandbox_Import".Translate()))
			{
				Find.WindowStack.Add(new Dialog_SandboxImport(dialog));
			}
			if (Mouse.IsOver(importRect))
			{
				TooltipHandler.TipRegion(importRect, "Asq_Sandbox_ImportDesc".Translate());
			}
		}
		if (Widgets.ButtonText(vanillaRect, vanillaLabel))
		{
			Patch_GeneAssemblerUI.SwitchToVanillaUI(dialog);
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
		}
		if (Mouse.IsOver(vanillaRect))
		{
			TooltipHandler.TipRegion(vanillaRect, "Asq_SwitchToVanillaDesc".Translate());
		}
		if (Widgets.ButtonText(loadRect, loadLabel))
		{
			Find.WindowStack.Add(new Dialog_XenogermTemplatePicker(dialog));
		}
		if (Widgets.ButtonText(saveRect, "SaveXenogermTemplate".Translate()))
		{
			Find.WindowStack.Add(new Dialog_XenogermTemplatePicker(dialog, TemplatePickerMode.Save));
		}
		if (Mouse.IsOver(saveRect))
		{
			TooltipHandler.TipRegion(saveRect, "Asq_PickerSave_OpenDesc".Translate());
		}
	}

	private static void DrawToolbar(Dialog_CreateXenogerm dialog, Rect rect, AssemblerUIState state)
	{
		Rect bar = new(rect.xMin, rect.yMin + HeaderHeight + 1f, rect.width, ToolbarHeight);
		float y = bar.yMin + (ToolbarHeight - RowButtonHeight) / 2f;
		float x = bar.xMin;
		Text.Font = GameFont.Small;

		x = DrawFilterButton(x, y, "Asq_Filter_All".Translate(), state.Filter == PackFilterMode.All, () => state.Filter = PackFilterMode.All, state);
		x = DrawFilterButton(x, y, "Asq_Filter_Single".Translate(), state.Filter == PackFilterMode.SingleGene, () => state.Filter = PackFilterMode.SingleGene, state);
		x = DrawFilterButton(x, y, "Asq_Filter_Multi".Translate(), state.Filter == PackFilterMode.MultiGene, () => state.Filter = PackFilterMode.MultiGene, state);

		x += 8f;
		string sortKey = state.Sort switch
		{
			PackSortMode.Name => "Asq_Sort_Name",
			PackSortMode.Complexity => "Asq_Sort_Complexity",
			PackSortMode.Metabolism => "Asq_Sort_Metabolism",
			PackSortMode.GeneCount => "Asq_Sort_GeneCount",
			_ => "Asq_Sort_Category"
		};
		string sortLabel = "Asq_Sort_Label".Translate(sortKey.Translate());
		float sortW = Mathf.Max(130f, Text.CalcSize(sortLabel).x + 20f);
		Rect sortRect = new(x, y, sortW, RowButtonHeight);
		if (Widgets.ButtonText(sortRect, sortLabel))
		{
			ShowSortMenu(state);
		}
		x = sortRect.xMax + 10f;

		// 预览面板显隐按钮已移到左侧基因库标题行，工具栏右侧全部留给开关。
		float togglesRight = bar.xMax;
		string hideFull = "Asq_Filter_HideRedundant".Translate();
		string hideShort = "Asq_Filter_HideRedundantShort".Translate();
		string hideTip = "Asq_Filter_HideRedundantDesc".Translate();
		string compactFull = "Asq_Toolbar_CompactLibrary".Translate();
		string compactShort = "Asq_Toolbar_CompactLibraryShort".Translate();
		string compactTip = "Asq_Toolbar_CompactLibraryDesc".Translate();
		string ungroupedFull = "Asq_Toolbar_UngroupedLibrary".Translate();
		string ungroupedShort = "Asq_Toolbar_UngroupedLibraryShort".Translate();
		string ungroupedTip = "Asq_Toolbar_UngroupedLibraryDesc".Translate();
		string bgFull = "Asq_Toolbar_MiniIconBackground".Translate();
		string bgShort = "Asq_Toolbar_MiniIconBackgroundShort".Translate();
		string bgTip = "Asq_Toolbar_MiniIconBackgroundDesc".Translate();
		string nameFull = "Asq_Toolbar_MiniIconName".Translate();
		string nameShort = "Asq_Toolbar_MiniIconNameShort".Translate();
		string nameTip = "Asq_Toolbar_MiniIconNameDesc".Translate();
		string statsFull = "Asq_Toolbar_MiniIconStats".Translate();
		string statsShort = "Asq_Toolbar_MiniIconStatsShort".Translate();
		string statsTip = "Asq_Toolbar_MiniIconStatsDesc".Translate();
		string fullSizeFull = "Asq_Toolbar_MiniIconFullSize".Translate();
		string fullSizeShort = "Asq_Toolbar_MiniIconFullSizeShort".Translate();
		string fullSizeTip = "Asq_Toolbar_MiniIconFullSizeDesc".Translate();
		string favoritesOnlyFull = "Asq_Toolbar_FavoritesOnly".Translate();
		string favoritesOnlyShort = "Asq_Toolbar_FavoritesOnlyShort".Translate();
		string favoritesOnlyTip = "Asq_Toolbar_FavoritesOnlyDesc".Translate();
		string searchOnlyFull = "Asq_Toolbar_SearchFilterOnly".Translate();
		string searchOnlyShort = "Asq_Toolbar_SearchFilterOnlyShort".Translate();
		string searchOnlyTip = "Asq_Toolbar_SearchFilterOnlyDesc".Translate();
		// 空间不足以放下全部完整标签时，统一切换为短标签，保证所有开关都可见。
		float fullNeeded = ToolbarToggleFullWidth(favoritesOnlyFull) + ToolbarToggleFullWidth(searchOnlyFull) + ToolbarToggleFullWidth(hideFull) + ToolbarToggleFullWidth(compactFull) + ToolbarToggleFullWidth(ungroupedFull)
			+ ToolbarToggleFullWidth(bgFull) + ToolbarToggleFullWidth(nameFull) + ToolbarToggleFullWidth(statsFull) + ToolbarToggleFullWidth(fullSizeFull) + 8f * 7f;
		bool compact = x + fullNeeded > togglesRight;

		x = DrawToolbarToggle(x, y, togglesRight, favoritesOnlyFull, favoritesOnlyShort, favoritesOnlyTip, state.FavoritesOnly, value =>
		{
			state.FavoritesOnly = value;
			state.MarkViewDirty();
			state.LibraryScroll = Vector2.zero;
		}, compact);
		x = DrawToolbarToggle(x, y, togglesRight, searchOnlyFull, searchOnlyShort, searchOnlyTip, state.SearchFilterOnly, value =>
		{
			state.SearchFilterOnly = value;
			state.MarkViewDirty();
			state.LibraryScroll = Vector2.zero;
		}, compact);
		x = DrawToolbarToggle(x, y, togglesRight, compactFull, compactShort, compactTip, state.CompactLibrary, value =>
		{
			state.CompactLibrary = value;
			state.LibraryScroll = Vector2.zero;
		}, compact);
		x = DrawToolbarToggle(x, y, togglesRight, ungroupedFull, ungroupedShort, ungroupedTip, state.UngroupedLibrary, value =>
		{
			state.UngroupedLibrary = value;
			state.MarkViewDirty();
			state.LibraryScroll = Vector2.zero;
		}, compact);
		x = DrawToolbarToggle(x, y, togglesRight, hideFull, hideShort, hideTip, state.HideRedundant, value =>
		{
			state.HideRedundant = value;
			state.MarkViewDirty();
			state.LibraryScroll = Vector2.zero;
		}, compact);
		x = DrawToolbarToggle(x, y, togglesRight, bgFull, bgShort, bgTip, state.MiniIconBackground,
			value => state.MiniIconBackground = value, compact);
		x = DrawToolbarToggle(x, y, togglesRight, nameFull, nameShort, nameTip, state.MiniIconName,
			value => state.MiniIconName = value, compact);
		x = DrawToolbarToggle(x, y, togglesRight, statsFull, statsShort, statsTip, state.MiniIconStats,
			value => state.MiniIconStats = value, compact);
		DrawToolbarToggle(x, y, togglesRight, fullSizeFull, fullSizeShort, fullSizeTip, state.MiniIconFullSize, value =>
		{
			state.MiniIconFullSize = value;
			if (state.CompactLibrary)
			{
				// 全尺寸图标会改变紧凑基因库的瓦片尺寸与总高度，回到顶部避免滚动位置悬空。
				state.LibraryScroll = Vector2.zero;
			}
		}, compact);
	}

	private static float ToolbarToggleFullWidth(string fullLabel)
	{
		return Text.CalcSize(fullLabel).x + 30f;
	}

	/// <summary>
	/// 工具栏复选框：空间足够时显示完整标签的复选框，否则退化为短标签按钮并用描边表示开启。
	/// 返回下一个控件的起始 x；空间不足以放下任何形式时返回原 x。
	/// </summary>
	private static float DrawToolbarToggle(
		float x,
		float y,
		float maxX,
		string fullLabel,
		string shortLabel,
		string tooltip,
		bool value,
		System.Action<bool> onChanged,
		bool compact)
	{
		float fullWidth = ToolbarToggleFullWidth(fullLabel);
		if (!compact && x + fullWidth <= maxX)
		{
			Rect rect = new(x, y, fullWidth, RowButtonHeight);
			bool next = value;
			Widgets.CheckboxLabeled(rect, fullLabel, ref next);
			if (next != value)
			{
				onChanged(next);
			}
			if (Mouse.IsOver(rect))
			{
				TooltipHandler.TipRegion(rect, tooltip);
			}
			return rect.xMax + 6f;
		}

		float shortWidth = Mathf.Max(44f, Text.CalcSize(shortLabel).x + 16f);
		if (x + shortWidth > maxX)
		{
			return x;
		}
		Rect shortRect = new(x, y, shortWidth, RowButtonHeight);
		if (Widgets.ButtonText(shortRect, shortLabel))
		{
			onChanged(!value);
		}
		if (value)
		{
			Color old = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.SelectedOutline;
			Widgets.DrawBox(shortRect, 2);
			GUI.color = old;
		}
		if (Mouse.IsOver(shortRect))
		{
			TooltipHandler.TipRegion(shortRect, tooltip);
		}
		return shortRect.xMax + 4f;
	}

	private static float DrawFilterButton(float x, float y, string label, bool active, System.Action onClick, AssemblerUIState state)
	{
		float width = Mathf.Max(44f, Text.CalcSize(label).x + 16f);
		Rect rect = new(x, y, width, RowButtonHeight);
		if (Widgets.ButtonText(rect, label))
		{
			if (!active)
			{
				state.LibraryScroll = Vector2.zero;
			}
			onClick();
			state.MarkViewDirty();
		}
		if (active)
		{
			Color old = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.SelectedOutline;
			Widgets.DrawBox(rect, 2);
			GUI.color = old;
		}
		return rect.xMax + 4f;
	}

	private static void ShowSortMenu(AssemblerUIState state)
	{
		List<FloatMenuOption> options = new();
		AddSortOption(options, state, PackSortMode.Category, "Asq_Sort_Category");
		AddSortOption(options, state, PackSortMode.Name, "Asq_Sort_Name");
		AddSortOption(options, state, PackSortMode.Complexity, "Asq_Sort_Complexity");
		AddSortOption(options, state, PackSortMode.Metabolism, "Asq_Sort_Metabolism");
		AddSortOption(options, state, PackSortMode.GeneCount, "Asq_Sort_GeneCount");
		Find.WindowStack.Add(new FloatMenu(options));
	}

	private static void AddSortOption(List<FloatMenuOption> options, AssemblerUIState state, PackSortMode mode, string key)
	{
		string label = key.Translate();
		if (state.Sort == mode)
		{
			label = "✓ " + label;
		}
		options.Add(new FloatMenuOption(label, () =>
		{
			state.Sort = mode;
			state.MarkViewDirty();
			state.LibraryScroll = Vector2.zero;
		}));
	}

	private const float BiostatGap = 4f;

	private const float BiostatNumberWidth = 90f;

	private static float finalMetabolismDescWidth = -1f;

	private static readonly Dictionary<string, string> FinalMetabolismDescCache = new();

	/// <summary>
	/// 生统区左右平分：左半区直接用原版 BiostatsTable.Draw，右半区在代谢率行位置绘制“最终代谢率”
	/// （沿用原版代谢率的标签 / 数值 / 饥饿率倍率样式，仅不含图标）。
	/// </summary>
	internal static void DrawBiostatsWithFinalMetabolism(
		Dialog_CreateXenogerm dialog,
		Rect statsRect,
		int gcx,
		int met,
		int arc,
		bool drawMax,
		bool ignoreLimits,
		int maxGcx,
		GenePreviewState state)
	{
		PreviewPawnSelection.EnsureSelected(dialog);
		Pawn? pawn = PreviewPawnSelection.GetSelected(dialog);
		GenePreviewSnapshot? snapshot = null;
		if (pawn != null)
		{
			AssemblerUIState? assemblerState = state as AssemblerUIState;
			SandboxSession? sandbox = assemblerState?.ActiveSandbox;
			// 沙盒期间真实选择为空，模拟输入改用沙盒选择基因；原版空选择下“保留目标原有异种基因”的语义不适用。
			// 直接传只读列表，避免每个 OnGUI 事件都复制一份选中基因。
			snapshot = sandbox != null
				? state.Cache.GetSnapshot(pawn, sandbox.SelectedGenes, emptySelectionClearsXenogenes: false)
				: state.Cache.GetSnapshot(pawn, dialog);
		}

		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Text.Font = GameFont.Small;
		try
		{
			Rect vanillaRect = new(statsRect.x, statsRect.y, statsRect.width * 0.5f, statsRect.height);
			BiostatsTable.Draw(vanillaRect, gcx, met, arc, drawMax, ignoreLimits, maxGcx);
			int rows = arc > 0 ? 3 : 2;
			float rowHeight = statsRect.height / rows;
			Rect finalRowRect = new(vanillaRect.xMax, statsRect.y + rowHeight, statsRect.width - vanillaRect.width, rowHeight);
			Widgets.DrawLightHighlight(finalRowRect);
			DrawFinalMetabolismCell(finalRowRect, snapshot);
		}
		finally
		{
			Text.Font = oldFont;
			Text.Anchor = oldAnchor;
		}
	}

	private static void DrawFinalMetabolismCell(Rect rowRect, GenePreviewSnapshot? snapshot)
	{
		string label = "Asq_Preview_FinalMetabolismLabel".Translate().CapitalizeFirst();
		float labelWidth = Text.CalcSize(label).x;
		bool hasSnapshot = snapshot != null;
		Widgets.DrawHighlightIfMouseover(rowRect);
		if (hasSnapshot)
		{
			Rect tipRect = new(rowRect.x, rowRect.y, Mathf.Min(rowRect.width, labelWidth + BiostatGap * 2f + BiostatNumberWidth), rowRect.height);
			string tip = snapshot!.OverwrittenTooltip ??= GenePreviewTooltip.BuildOverwrittenTooltip(snapshot.Sim);
			TooltipHandler.TipRegion(tipRect, tip);
		}
		Color oldColor = GUI.color;
		if (!hasSnapshot)
		{
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		}
		Rect labelRect = new(rowRect.x, rowRect.y, labelWidth, rowRect.height);
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(labelRect, label);
		Rect valueRect = new(labelRect.xMax + BiostatGap, rowRect.y, BiostatNumberWidth, rowRect.height);
		Text.Anchor = TextAnchor.MiddleCenter;
		Widgets.Label(valueRect, hasSnapshot ? GeneAssemblerDrawUtil.FinalMetabolismValue(snapshot!.Sim.FinalMetabolism) : "—");
		GUI.color = oldColor;
		if (hasSnapshot && snapshot!.Sim.FinalMetabolism != 0)
		{
			float descX = valueRect.xMax + BiostatGap;
			DrawBiostatDesc(new Rect(descX, rowRect.y, rowRect.xMax - descX, rowRect.height),
				GeneAssemblerDrawUtil.HungerRateLabel(snapshot.Sim.FinalMetabolism),
				ref finalMetabolismDescWidth, FinalMetabolismDescCache);
		}
		Text.Anchor = TextAnchor.UpperLeft;
	}

	private static void DrawBiostatDesc(Rect rect, string desc, ref float cachedWidth, Dictionary<string, string> cache)
	{
		if (rect.width < 1f || desc.NullOrEmpty())
		{
			return;
		}
		if (cachedWidth != rect.width)
		{
			cachedWidth = rect.width;
			cache.Clear();
		}
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(rect, desc.Truncate(rect.width, cache));
		if (Mouse.IsOver(rect))
		{
			TooltipHandler.TipRegion(rect, desc);
		}
	}

	private static void DrawBottomPanel(Dialog_CreateXenogerm dialog, Rect bottomRect, float statsH, AssemblerUIState state)
	{
		SandboxSession? sandbox = state.ActiveSandbox;
		int gcx = sandbox != null ? sandbox.Complexity : GeneAssemblerDialogAccess.GetGcx(dialog);
		int met = sandbox != null ? sandbox.Metabolism : GeneAssemblerDialogAccess.GetMet(dialog);
		int arc = sandbox != null ? sandbox.Archites : GeneAssemblerDialogAccess.GetArc(dialog);
		int maxGcx = GeneAssemblerDialogAccess.GetMaxGcx(dialog);
		bool ignoreRestrictions = GeneAssemblerDialogAccess.IsIgnoreRestrictions(dialog);

		float statsY = bottomRect.yMin + Mathf.Max(0f, (bottomRect.height - statsH) / 2f);
		float statsW = bottomRect.width * 0.68f;
		Rect statsRect = new(bottomRect.xMin, statsY, statsW, statsH);
		DrawBiostatsWithFinalMetabolism(dialog, statsRect, gcx, met, arc, drawMax: true, ignoreRestrictions, maxGcx, state);

		float x = statsRect.xMax + 14f;
		float panelW = bottomRect.xMax - x;
		if (panelW < 150f)
		{
			return;
		}
		DrawNamePanel(dialog, new Rect(x, bottomRect.yMin, panelW, bottomRect.height));
	}

	private static void DrawNamePanel(Dialog_CreateXenogerm dialog, Rect rect)
	{
		float y = rect.yMin + Mathf.Max(0f, (rect.height - 72f) / 2f);
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		GUI.color = Color.white;

		string label = "XenotypeName".Translate().CapitalizeFirst() + ":";
		Widgets.Label(new Rect(rect.xMin, y, rect.width, 20f), label);

		float iconSize = 36f;
		float fieldW = Mathf.Max(80f, rect.width - iconSize - 8f);
		Rect fieldRect = new(rect.xMin, y + 21f, fieldW, 23f);
		Rect iconRect = new(fieldRect.xMax + 8f, y + 11f, iconSize, iconSize);

		string oldName = GeneAssemblerDialogAccess.GetName(dialog);
		string newName = Widgets.TextField(fieldRect, oldName, MaxNameLength, ValidSymbolRegex);
		if (newName != oldName)
		{
			GeneAssemblerDialogAccess.SetName(dialog, newName);
			if (newName.Length > oldName.Length && newName.Length > 3)
			{
				GeneAssemblerDialogAccess.SetNameLocked(dialog, true);
			}
			else if (newName.Length == 0)
			{
				GeneAssemblerDialogAccess.SetNameLocked(dialog, false);
			}
		}

		DrawIconSelector(dialog, iconRect);

		float controlsY = fieldRect.yMax + 4f;
		float lockSize = 24f;
		float gap = 4f;
		float controlsW = Mathf.Max(80f, fieldW - lockSize - gap);
		float randW = controlsW * 0.72f;
		float dotsW = controlsW - randW - gap;
		Rect randRect = new(rect.xMin, controlsY, randW, 24f);
		Rect dotsRect = new(randRect.xMax + gap, controlsY, Mathf.Max(28f, dotsW), 24f);
		Rect lockRect = new(dotsRect.xMax + gap, controlsY, lockSize, lockSize);

		bool randClicked = Widgets.ButtonText(randRect, "Randomize".Translate());
		if (randClicked)
		{
			List<GeneDef> selectedGenes = GetNameSourceGenes(dialog);
			if (selectedGenes.Count == 0)
			{
				Messages.Message("SelectAGeneToRandomizeName".Translate(), MessageTypeDefOf.RejectInput, false);
			}
			else
			{
				GUI.FocusControl(null);
				SoundDefOf.Tick_High.PlayOneShotOnCamera();
				GeneAssemblerDialogAccess.SetName(dialog, GeneUtility.GenerateXenotypeNameFromGenes(selectedGenes));
			}
		}

		bool dotsClicked = Widgets.ButtonText(dotsRect, "...");
		if (dotsClicked)
		{
			ShowNameSuggestionsMenu(dialog);
		}

		bool locked = GeneAssemblerDialogAccess.IsNameLocked(dialog);
		if (Widgets.ButtonImage(lockRect, locked ? GeneCreationDialogBase.LockedTex : GeneCreationDialogBase.UnlockedTex))
		{
			GeneAssemblerDialogAccess.SetNameLocked(dialog, !locked);
			if (!locked)
			{
				SoundDefOf.Checkbox_TurnedOn.PlayOneShotOnCamera();
			}
			else
			{
				SoundDefOf.Checkbox_TurnedOff.PlayOneShotOnCamera();
			}
		}
		if (Mouse.IsOver(lockRect))
		{
			string tip = "LockNameButtonDesc".Translate() + "\n\n" + (locked ? "LockNameOn" : "LockNameOff").Translate();
			TooltipHandler.TipRegion(lockRect, tip);
		}
	}
	private static void DrawIconSelector(Dialog_CreateXenogerm dialog, Rect rect)
	{
		XenotypeIconDef iconDef = GeneAssemblerDialogAccess.GetIconDef(dialog) ?? XenotypeIconDefOf.Basic;
		Widgets.DrawBoxSolid(rect, new Color(0.15f, 0.15f, 0.15f, 0.9f));
		if (Widgets.ButtonImage(rect, iconDef.Icon, XenotypeDef.IconColor))
		{
			Find.WindowStack.Add(new Dialog_SelectXenotypeIcon(iconDef, icon =>
			{
				GeneAssemblerDialogAccess.SetIconDef(dialog, icon);
			}));
		}
		if (Mouse.IsOver(rect))
		{
			Widgets.DrawHighlight(rect);
			TooltipHandler.TipRegion(rect,
				"SelectIconDesc".Translate() + "\n\n" + "ClickToEdit".Translate().Colorize(ColoredText.SubtleGrayColor));
		}
	}

	private static void ShowNameSuggestionsMenu(Dialog_CreateXenogerm dialog)
	{
		List<GeneDef> selectedGenes = GetNameSourceGenes(dialog);
		if (selectedGenes.Count == 0)
		{
			Messages.Message("SelectAGeneToChooseAName".Translate(), MessageTypeDefOf.RejectInput, false);
			return;
		}
		string currentName = GeneAssemblerDialogAccess.GetName(dialog);
		List<string> names = new();
		int duplicates = 0;
		while (names.Count < 20)
		{
			string generated = GeneUtility.GenerateXenotypeNameFromGenes(selectedGenes);
			if (generated.NullOrEmpty())
			{
				break;
			}
			if (names.Contains(generated) || generated == currentName)
			{
				duplicates++;
				if (duplicates >= 1000)
				{
					break;
				}
			}
			else
			{
				names.Add(generated);
			}
		}
		List<FloatMenuOption> options = new();
		for (int i = 0; i < names.Count; i++)
		{
			string name = names[i];
			options.Add(new FloatMenuOption(name, () => GeneAssemblerDialogAccess.SetName(dialog, name)));
		}
		if (options.Count > 0)
		{
			Find.WindowStack.Add(new FloatMenu(options));
		}
	}

	private static void DrawFooter(Dialog_CreateXenogerm dialog, Rect rect, AssemblerUIState state, AssemblerView view)
	{
		Rect closeRect = new(rect.xMin, rect.yMin, BottomButtonWidth, FooterHeight);
		Rect acceptRect = new(rect.xMax - BottomButtonWidth, rect.yMin, BottomButtonWidth, FooterHeight);
		if (Widgets.ButtonText(closeRect, "Close".Translate()))
		{
			dialog.Close();
		}

		BuildSummary build = view.Build;
		bool isSandbox = view.IsSandbox;
		bool hasSandboxSelection = isSandbox && view.Selection.Packs.Count > 0;
		// 普通模式按钮始终可点，能否开始完全交给原版 CanAccept 决定；沙盒模式改为“自动选择”，不能直接装配。
		bool canStart = build.CanStart;
		if (isSandbox)
		{
			if (Widgets.ButtonText(acceptRect, "Asq_Sandbox_AutoSelect".Translate(), drawBackground: true, doMouseoverSound: true, active: hasSandboxSelection)
				&& hasSandboxSelection
				&& SandboxSession.AutoSelectAndExit(dialog, state))
			{
				SoundDefOf.Tick_High.PlayOneShotOnCamera();
			}
		}
		else if (Widgets.ButtonText(acceptRect, "StartCombining".Translate()))
		{
			if (GeneAssemblerDialogAccess.CanAccept(dialog))
			{
				GeneAssemblerDialogAccess.Accept(dialog);
			}
		}
		if (Mouse.IsOver(acceptRect))
		{
			if (isSandbox)
			{
				TooltipHandler.TipRegion(acceptRect, hasSandboxSelection ? "Asq_Sandbox_AutoSelectDesc".Translate() : "Asq_Sandbox_AutoSelectEmpty".Translate());
			}
			else if (!canStart)
			{
				TooltipHandler.TipRegion(acceptRect, string.IsNullOrEmpty(build.AllFailuresTooltip) ? build.FirstFailure : build.AllFailuresTooltip);
			}
			else if (!string.IsNullOrEmpty(build.DurationTooltip))
			{
				TooltipHandler.TipRegion(acceptRect, build.DurationTooltip);
			}
		}

		Rect infoRect = new(rect.xMin + BottomButtonWidth + 12f, rect.yMin, rect.width - BottomButtonWidth * 2f - 24f, FooterHeight);
		if (infoRect.width <= 40f)
		{
			return;
		}

		// Xenotype Descriptions 兼容：新版整窗接管后原版底栏不绘制，它的“编辑描述”按钮也一并被绕过。
		// 在底栏右侧（开始组合按钮左侧）补回同款入口，直接调用它的简介编辑窗口写回 dialog 的简介。
		if (!isSandbox && XdCompat.IsAvailable)
		{
			GameFont oldDescFont = Text.Font;
			TextAnchor oldDescAnchor = Text.Anchor;
			bool oldDescWordWrap = Text.WordWrap;
			try
			{
				Text.Font = GameFont.Small;
				Text.Anchor = TextAnchor.MiddleCenter;
				Text.WordWrap = false;
				string editDescriptionLabel = "XGD_Edit".Translate();
				float editDescriptionWidth = Mathf.Max(88f, Text.CalcSize(editDescriptionLabel).x + 24f);
				// 至少给原有的已选基因包 / 清空 / 去重 / 状态文字留出一段空间，空间不足时不显示本按钮，避免挤掉既有控件。
				const float MinOtherControlsWidth = 80f;
				if (infoRect.width >= editDescriptionWidth + MinOtherControlsWidth)
				{
					Rect editDescriptionRect = new(infoRect.xMax - editDescriptionWidth, infoRect.yMin, editDescriptionWidth, FooterHeight);
					if (Widgets.ButtonText(editDescriptionRect, editDescriptionLabel))
					{
						string dialogName = GeneAssemblerDialogAccess.GetName(dialog);
						if (dialogName.NullOrEmpty())
						{
							dialogName = "Asq_Xd_DefaultName".Translate();
						}
						if (XdCompat.OpenDescriptionEditor(dialog, dialogName))
						{
							SoundDefOf.Tick_High.PlayOneShotOnCamera();
						}
					}
					if (Mouse.IsOver(editDescriptionRect))
					{
						TooltipHandler.TipRegion(editDescriptionRect, "Asq_Xd_EditButtonDesc".Translate());
					}
					infoRect = new(infoRect.xMin, infoRect.yMin, editDescriptionRect.xMin - 6f - infoRect.xMin, FooterHeight);
				}
			}
			finally
			{
				Text.Font = oldDescFont;
				Text.Anchor = oldDescAnchor;
				Text.WordWrap = oldDescWordWrap;
			}
		}

		SelectionSummary selection = view.Selection;
		// 常驻的“已选基因包”入口：即使预览面板关闭、或被筛选/搜索隐藏，也能展开下侧面板查看并逐个取消已选包。
		if (selection.Packs.Count > 0)
		{
			Text.Font = GameFont.Small;
			string selLabel = isSandbox
				? "Asq_Sandbox_SelectedPacksButton".Translate(selection.Packs.Count)
				: "Asq_SelectedPacksButton".Translate(selection.Packs.Count);
			// 与页脚“关闭 / 开始组合”按钮同高；宽度按完整文案计算，不再被裁切。
			float selWidth = Mathf.Min(infoRect.width, Mathf.Max(88f, Mathf.Ceil(Text.CalcSize(selLabel).x) + 24f));
			Rect selRect = new(infoRect.xMin, infoRect.yMin, selWidth, FooterHeight);
			if (Widgets.ButtonText(selRect, selLabel))
			{
				state.SelectionDrawerOpen = !state.SelectionDrawerOpen;
				(state.SelectionDrawerOpen ? SoundDefOf.Tick_High : SoundDefOf.Tick_Low).PlayOneShotOnCamera();
			}
			if (state.SelectionDrawerOpen)
			{
				Color oldSelColor = GUI.color;
				GUI.color = GeneAssemblerDrawUtil.SelectedOutline;
				Widgets.DrawBox(selRect, 2);
				GUI.color = oldSelColor;
			}
			if (Mouse.IsOver(selRect))
			{
				TooltipHandler.TipRegion(selRect, isSandbox ? "Asq_Sandbox_SelectedPacksButtonDesc".Translate() : "Asq_SelectedPacksButtonDesc".Translate());
			}
			infoRect = new(selRect.xMax + 6f, infoRect.yMin, Mathf.Max(0f, infoRect.xMax - selRect.xMax - 6f), FooterHeight);
			if (infoRect.width <= 20f)
			{
				return;
			}
			// “清空”按钮紧跟“已选”按钮右侧；需二次确认：首次点击变为“确认？”，鼠标移出按钮范围即取消，再次点击才执行。
			string clearLabel = "Asq_ClearSelection".Translate();
			float clearWidth = Mathf.Min(infoRect.width, ConfirmButtonWidth(clearLabel, 60f));
			Rect clearRect = new(infoRect.xMin, infoRect.yMin, clearWidth, FooterHeight);
			if (DrawConfirmFooterButton(clearRect, ref state.ClearSelectionConfirmArmed, clearLabel, null))
			{
				AssemblerSelectionUtil.ClearSelection(dialog);
			}
			infoRect = new(clearRect.xMax + 6f, infoRect.yMin, Mathf.Max(0f, infoRect.xMax - clearRect.xMax - 6f), FooterHeight);
			if (infoRect.width <= 20f)
			{
				return;
			}
		}
		else
		{
			state.ClearSelectionConfirmArmed = false;
		}
		// “基因组去重”与已选无关，放在已选按钮（以及存在时的清空按钮）右侧；沙盒不操作真实基因库，或基因库里没有可去重内容时不显示。
		if (!isSandbox && view.DedupeHasWork)
		{
			Text.Font = GameFont.Small;
			string dedupeLabel = "Asq_DedupeBanks".Translate();
			float dedupeWidth = Mathf.Min(infoRect.width, ConfirmButtonWidth(dedupeLabel, 84f));
			Rect dedupeRect = new(infoRect.xMin, infoRect.yMin, dedupeWidth, FooterHeight);
			if (DrawConfirmFooterButton(dedupeRect, ref state.DedupeConfirmArmed, dedupeLabel, "Asq_DedupeBanksDesc".Translate()))
			{
				RunDedupe(dialog, state);
			}
			infoRect = new(dedupeRect.xMax + 8f, infoRect.yMin, Mathf.Max(0f, infoRect.xMax - dedupeRect.xMax - 8f), FooterHeight);
			if (infoRect.width <= 20f)
			{
				return;
			}
		}
		else
		{
			state.DedupeConfirmArmed = false;
		}
		// 汇总/对比只是预览面板的展示模式，不改变装配校验结果：页脚始终显示原有警告/校验信息，不再用中性“汇总提示”替换。
		// 文案、颜色和提示依赖选择 / 构建 / 沙盒状态，均随视图缓存，避免每个 OnGUI 事件重复拼接与翻译。
		if (!view.FooterComputed)
		{
			ComputeFooterState(view, selection, build, isSandbox, canStart);
		}
		string text = view.FooterText;
		string tooltip = view.FooterTooltip;
		Color color = view.FooterColor;
		bool warningTooltipPending = view.FooterWarningTooltipPending;

		if (!string.IsNullOrEmpty(text))
		{
			// 对齐原版 DoBottomButtons 的“预计重组时间”文本组件：从窗口中线起向左对齐、悬停高亮整块区域并显示提示。
			float statusX = Mathf.Clamp(rect.center.x, infoRect.xMin, infoRect.xMax);
			Rect statusRect = new(statusX, infoRect.yMin, infoRect.xMax - statusX, infoRect.height);
			if (statusRect.width < 20f)
			{
				statusRect = infoRect;
			}
			Text.Font = GameFont.Small;
			Text.Anchor = TextAnchor.MiddleLeft;
			Color old = GUI.color;
			GUI.color = color;
			Widgets.Label(statusRect, text.Truncate(statusRect.width));
			GUI.color = old;
			Text.Anchor = TextAnchor.UpperLeft;
			if (Mouse.IsOver(statusRect))
			{
				Widgets.DrawHighlight(statusRect);
				if (warningTooltipPending)
				{
					string warningTip = view.SelectionWarningTooltip ??= AssemblerTooltipUtil.BuildSelectionWarningTooltip(dialog, selection);
					tooltip = string.IsNullOrEmpty(tooltip) ? warningTip : warningTip + "\n\n" + tooltip;
				}
				if (!string.IsNullOrEmpty(tooltip))
				{
					TooltipHandler.TipRegion(statusRect, tooltip);
				}
			}
		}
	}

	/// <summary>计算页脚状态文案并写入视图缓存。</summary>
	private static void ComputeFooterState(AssemblerView view, SelectionSummary selection, BuildSummary build, bool isSandbox, bool canStart)
	{
		string text;
		string tooltip = string.Empty;
		Color color;
		bool warningTooltipPending = false;
		if (isSandbox)
		{
			bool sbSuppressed = selection.SuppressedGenes.Count > 0;
			bool sbRandomConflict = selection.RandomConflictSet.Count > 0;
			if (sbSuppressed || sbRandomConflict)
			{
				List<string> parts = new();
				if (sbSuppressed)
				{
					parts.Add("Asq_Footer_SuppressedCount".Translate(selection.SuppressedGenes.Count));
				}
				if (sbRandomConflict)
				{
					parts.Add("Asq_Footer_RandomConflictCount".Translate(selection.RandomConflictSet.Count));
				}
				text = string.Join(" · ", parts);
				color = sbSuppressed ? GeneAssemblerDrawUtil.FailColor : GeneAssemblerDrawUtil.WarnColor;
				warningTooltipPending = true;
			}
			else
			{
				text = "Asq_Sandbox_FooterHint".Translate();
				color = GeneAssemblerDrawUtil.SubtleGray;
				tooltip = "Asq_Sandbox_CannotAssemble".Translate();
			}
		}
		else if (!canStart)
		{
			if (selection.Packs.Count == 0 && !view.SearchActive && view.TotalLibraryCount > 0)
			{
				text = "Asq_Footer_SelectPacks".Translate();
				color = GeneAssemblerDrawUtil.SubtleGray;
			}
			else
			{
				// 失败原因直接按原版缺失研究提示的样式展示，不再加“提示 — ”前缀。
				text = build.FirstFailure;
				color = GeneAssemblerDrawUtil.FailColor;
			}
			tooltip = string.IsNullOrEmpty(build.AllFailuresTooltip) ? build.FirstFailure : build.AllFailuresTooltip;
		}
		else
		{
			bool hasSuppressed = selection.SuppressedGenes.Count > 0;
			bool hasRandomConflict = selection.RandomConflictSet.Count > 0;
			bool hasDuplicate = selection.DuplicateCopies > 0;
			bool hasRedundant = selection.RedundantPackList.Count > 0;
			bool hasWarnings = hasSuppressed || hasRandomConflict || hasDuplicate || hasRedundant;
			if (!string.IsNullOrEmpty(build.DurationText))
			{
				// 可装配时始终显示与原版一致的“预计重组时间”；冲突 / 重复等警告改由悬停提示与右栏预览展示。
				// 存在冗余基因包（去掉也不影响结果）或新增基因之间存在互相覆盖冲突时会带来无意义的额外消耗，时间改用橙色警示；
				// 随机生效冲突（RandomChosen）是有意为之的玩法（原版异种型同样使用），不计入；与目标人物原有基因的冲突也不计入。
				text = build.DurationText;
				color = (hasRedundant || hasSuppressed) ? GeneAssemblerDrawUtil.OrangeColor : Color.white;
				tooltip = build.DurationTooltip;
				warningTooltipPending = hasWarnings;
			}
			else if (hasWarnings)
			{
				List<string> parts = new();
				if (hasSuppressed)
				{
					parts.Add("Asq_Footer_SuppressedCount".Translate(selection.SuppressedGenes.Count));
				}
				if (hasRandomConflict)
				{
					parts.Add("Asq_Footer_RandomConflictCount".Translate(selection.RandomConflictSet.Count));
				}
				if (hasDuplicate)
				{
					parts.Add("Asq_Footer_DuplicateCount".Translate(selection.DuplicateCopies));
				}
				if (hasRedundant)
				{
					parts.Add("Asq_Footer_RedundantCount".Translate(selection.RedundantPackList.Count));
				}
				text = string.Join(" · ", parts);
				color = hasSuppressed ? GeneAssemblerDrawUtil.FailColor : GeneAssemblerDrawUtil.WarnColor;
				// 警告提示只在悬停时懒构建并缓存到视图；选择 / 构建变化导致视图重建后自动失效。
				warningTooltipPending = true;
			}
			else
			{
				text = string.Empty;
				tooltip = string.Empty;
				color = Color.white;
			}
		}

		view.FooterText = text;
		view.FooterTooltip = tooltip;
		view.FooterColor = color;
		view.FooterWarningTooltipPending = warningTooltipPending;
		view.FooterComputed = true;
	}

	/// <summary>
	/// 需二次确认的页脚按钮宽度：按“正常文案 / 确认？”中较宽者计算，避免进入确认态时按钮宽度跳动导致鼠标移出。
	/// </summary>
	private static float ConfirmButtonWidth(string normalLabel, float minWidth)
	{
		string confirmLabel = "Asq_ConfirmButton".Translate();
		float textWidth = Mathf.Max(Text.CalcSize(normalLabel).x, Text.CalcSize(confirmLabel).x);
		return Mathf.Max(minWidth, Mathf.Ceil(textWidth) + 24f);
	}

	/// <summary>
	/// 需二次确认的页脚按钮：首次点击只进入确认态（文案变为“确认？”），鼠标移出按钮范围立即取消确认，
	/// 确认态下再次点击返回 true 由调用方执行实际动作。
	/// </summary>
	private static bool DrawConfirmFooterButton(Rect rect, ref bool armed, string normalLabel, string? tooltip)
	{
		if (armed && !Mouse.IsOver(rect))
		{
			armed = false;
		}
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		string label = armed ? "Asq_ConfirmButton".Translate() : normalLabel;
		bool clicked = Widgets.ButtonText(rect, label);
		Text.Font = oldFont;
		if (clicked)
		{
			if (armed)
			{
				armed = false;
				return true;
			}
			armed = true;
			SoundDefOf.Tick_High.PlayOneShotOnCamera();
		}
		if (armed)
		{
			Color oldColor = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Widgets.DrawBox(rect, 2);
			GUI.color = oldColor;
		}
		if (Mouse.IsOver(rect) && !string.IsNullOrEmpty(tooltip))
		{
			TooltipHandler.TipRegion(rect, tooltip);
		}
		return false;
	}

	private static List<GeneDef> GetNameSourceGenes(Dialog_CreateXenogerm dialog)
	{
		SandboxSession? sandbox = SandboxSession.GetActive(dialog);
		if (sandbox != null)
		{
			return new List<GeneDef>(sandbox.SelectedGenes);
		}
		return GeneAssemblerDialogAccess.GetSelectedGenes(dialog);
	}
}

