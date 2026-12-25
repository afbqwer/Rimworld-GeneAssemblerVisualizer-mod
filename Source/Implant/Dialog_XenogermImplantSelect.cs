using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 手术“植入异种胚芽”的异种胚芽选择窗口：左侧列出地图上的异种胚芽（模板选择器同款行样式），
/// 右侧显示对目标人物的植入效果预览。点击“确认植入”即视为完成预览与确认，原版随后的确认框不再弹出。
/// </summary>
internal sealed class Dialog_XenogermImplantSelect : PickerWindowBase
{
	private readonly Pawn pawn;

	private readonly List<Xenogerm> xenogerms = new();

	// 当前搜索过滤后的可见条目（左栏列表按此重建行）。
	private readonly List<Xenogerm> visibleXenogerms = new();

	private readonly Action<Xenogerm>? onSelect;

	/// <summary>基因页签对比选择模式：仅选择对比胚芽并回调，不执行植入校验、不标记确认、不提供切回原版按钮。</summary>
	private readonly bool compareMode;

	private readonly Dictionary<Xenogerm, ImplantabilityInfo> rowInfoCache = new();

	private readonly Dictionary<Xenogerm, List<GeneDef>> geneIconCache = new();

	private readonly Dictionary<Xenogerm, string> searchTextCache = new();

	// 与模板选择器共用的左侧条目列表（外框、搜索框、滚动、行布局全部统一）。
	private readonly GeneEntryListView<Xenogerm> list = new();

	private readonly GeneEntryListSkin<Xenogerm> listSkin;

	private readonly GenePreviewState previewState = new();

	private Xenogerm? selected;

	private GenePreviewContext? previewContext;

	private Xenogerm? previewContextFor;

	private bool acceptExecuted;

	private static readonly Action<Xenogerm> NoOpSelect = _ => { };

	public Dialog_XenogermImplantSelect(Pawn pawn, List<Xenogerm>? source, Xenogerm? initialSelected, Action<Xenogerm>? onSelect, bool compareMode = false)
	{
		this.pawn = pawn;
		this.onSelect = onSelect;
		this.compareMode = compareMode;
		if (source != null)
		{
			for (int i = 0; i < source.Count; i++)
			{
				Xenogerm? xg = source[i];
				if (xg != null && !xg.Destroyed && xg.GeneSet != null)
				{
					xenogerms.Add(xg);
				}
			}
		}

		listSkin = new GeneEntryListSkin<Xenogerm>
		{
			BuildRow = BuildRowPresentation,
			IsSelected = xg => xg == selected,
			OnClick = xg =>
			{
				Select(xg);
				return false;
			},
			OnSearchChanged = OnSearchChanged,
			OnClearSearch = OnSearchChanged,
			SearchPlaceholderKey = "Asq_SelectXenogerm_SearchPlaceholder"
		};

		RebuildRows();
		if (initialSelected != null && xenogerms.Contains(initialSelected))
		{
			selected = initialSelected;
		}
		if (selected == null)
		{
			selected = PickDefault();
		}
	}

	protected override void HandleDrawException(Exception ex)
	{
		Log.ErrorOnce("[AsqGeneAssemblerPreview] 异种胚芽选择窗口绘制失败：\n" + ex, 0x4A1B2C5C);
		Messages.Message("Asq_Picker_OpenFailed".Translate(), null, MessageTypeDefOf.CautionInput, historical: false);
		Close();
	}

	private void OnSearchChanged()
	{
		RebuildRows();
		// 与模板选择器一致：当前选中项被搜索过滤掉时，改选可见列表中的默认项；无匹配时保留原选中项与预览。
		if (selected == null || (visibleXenogerms.Count > 0 && !visibleXenogerms.Contains(selected)))
		{
			Xenogerm? next = PickDefault();
			if (next != null && next != selected)
			{
				SetSelection(next);
			}
		}
	}

	public override void PostOpen()
	{
		base.PostOpen();
		if (!ModLister.CheckBiotech("Xenogerm implantation preview"))
		{
			Close(doCloseSound: false);
		}
	}

	public override void PostClose()
	{
		previewState.Cache.Invalidate();
		previewState.SummaryCache.Invalidate();
		previewState.Appearance.Clear();
		previewContext = null;
		previewContextFor = null;
		rowInfoCache.Clear();
		geneIconCache.Clear();
		searchTextCache.Clear();
		base.PostClose();
	}

	protected override void DrawPickerContents(Rect inRect)
	{
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		GUI.color = Color.white;

		// 帧推进：把上一帧悬停到的基因写回 HoveredGene，再清空收集器。
		previewState.HoveredGene = previewState.HoveredGeneNext;
		previewState.HoveredGeneNext = null;

		PruneInvalid();
		HandlePickerKeyboardNavigation(list, () => selected, SetSelection, () => Confirm(), selected != null);

		DrawHeader(inRect);

		Rect footer = PickerLayout.FooterRect(inRect);
		Rect content = PickerLayout.ContentRect(inRect);

		if (xenogerms.Count == 0)
		{
			GeneAssemblerDrawUtil.DrawCenteredMessage(content, "Asq_SelectXenogerm_Empty".Translate(), "Asq_SelectXenogerm_EmptyDesc".Translate());
			DrawFooter(footer);
			return;
		}
		if (selected == null)
		{
			selected = PickDefault();
		}

		PickerLayout.ComputeColumns(content, out Rect listRect, out Rect previewRect);
		list.Draw(listRect, listSkin);
		DrawPreview(previewRect);
		DrawFooter(footer);
	}

	private void DrawHeader(Rect inRect)
	{
		Text.Font = GameFont.Small;
		float right = inRect.xMax;
		Rect switchRect = default;
		if (!compareMode)
		{
			float switchWidth = 34f;
			switchRect = new Rect(inRect.xMax - switchWidth, inRect.yMin + 3f, switchWidth, 24f);
			right = switchRect.xMin - 10f;
		}

		string countLabel = "Asq_SelectXenogerm_Count".Translate(xenogerms.Count);
		float countWidth = Text.CalcSize(countLabel).x;
		Rect countRect = new(right - countWidth, inRect.yMin, countWidth, 30f);

		Text.Font = GameFont.Medium;
		float titleWidth = Mathf.Max(60f, countRect.xMin - inRect.xMin - 12f);
		string title = compareMode
			? "Asq_GenesTab_CompareXenogermWindowTitle".Translate(pawn.LabelShortCap)
			: pawn.LabelShort.NullOrEmpty()
				? "Asq_SelectXenogerm_Title".Translate()
				: "Asq_SelectXenogerm_TitleForPawn".Translate(pawn.LabelShortCap);
		Rect titleRect = new(inRect.xMin, inRect.yMin, titleWidth, 32f);
		WindowResizeUtil.HandleTitleDrag(this, titleRect);
		Widgets.Label(titleRect, title.Truncate(titleWidth));
		if (Mouse.IsOver(titleRect))
		{
			TooltipHandler.TipRegion(titleRect, ImplantPreviewUtil.BuildPawnTooltip(pawn));
		}

		Text.Font = GameFont.Small;
		Color oldColor = GUI.color;
		GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(countRect, countLabel);
		Text.Anchor = TextAnchor.UpperLeft;
		GUI.color = oldColor;

		if (!compareMode)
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
	}

	/// <summary>切回原版界面：记住选择并用原版构造参数重新打开 Dialog_SelectXenogerm。</summary>
	private void SwitchToVanillaUI()
	{
		previewState.Appearance.ExitDebug(persistDisable: true);
		AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.useVanillaImplantUI, true);
		AsqGeneAssemblerPreviewSettings.Flush();
		Map? map = pawn.Map;
		if (map == null)
		{
			Close();
			return;
		}
		Dialog_SelectXenogerm vanilla = new(pawn, map, selected!, onSelect ?? NoOpSelect);
		Close();
		Find.WindowStack.Add(vanilla);
		SoundDefOf.Tick_Low.PlayOneShotOnCamera();
	}

	/// <summary>按当前搜索文本重建左栏可见行（与模板选择器共用列表控件）。</summary>
	private void RebuildRows()
	{
		list.Clear();
		visibleXenogerms.Clear();
		float y = GeneEntryListView<Xenogerm>.SelectionBorderOutset;
		bool searching = list.Search.filter.Active;
		for (int i = 0; i < xenogerms.Count; i++)
		{
			Xenogerm xenogerm = xenogerms[i];
			if (searching && !list.Search.filter.Matches(GetSearchText(xenogerm)))
			{
				continue;
			}
			visibleXenogerms.Add(xenogerm);
			list.AddItem(xenogerm, ref y);
		}
		list.Finish(y);
		list.Search.noResultsMatched = searching && list.Rows.Count == 0;
	}

	/// <summary>搜索匹配文本：胚芽名与全部基因 defName / 基因名；按条目缓存。</summary>
	private string GetSearchText(Xenogerm xenogerm)
	{
		if (searchTextCache.TryGetValue(xenogerm, out string? cached))
		{
			return cached;
		}
		StringBuilder sb = new StringBuilder(128);
		sb.Append(ImplantPreviewUtil.XenogermLabel(xenogerm)).Append('\n');
		List<GeneDef>? genes = xenogerm.GeneSet?.GenesListForReading;
		if (genes != null)
		{
			for (int i = 0; i < genes.Count; i++)
			{
				GeneDef? gene = genes[i];
				if (gene != null)
				{
					sb.Append(gene.defName).Append('\n');
					sb.Append(gene.label).Append('\n');
				}
			}
		}
		string text = sb.ToString();
		searchTextCache[xenogerm] = text;
		return text;
	}

	/// <summary>为共用列表构造单个异种胚芽条目的行展示数据。</summary>
	private GeneEntryRowPresentation BuildRowPresentation(Xenogerm xenogerm)
	{
		ImplantabilityInfo info = GetRowInfo(xenogerm);
		string sub = "Asq_SelectXenogerm_GeneCount".Translate(info.GeneCount);
		Color subColor;
		if (info.MetTooLow)
		{
			sub += " · " + "Asq_SelectXenogerm_MetTooLow".Translate();
			subColor = GeneAssemblerDrawUtil.WarnColor;
		}
		else if (info.IdeoForbidden)
		{
			sub += " · " + ImplantPickerSupport.ForbiddenLabel(info);
			subColor = GeneAssemblerDrawUtil.FailColor;
		}
		else if (info.ArchiteShort)
		{
			// VCT 超凡植入体等级不足：与 VCT 对原版列表的处理一致，置灰并写明需求与当前等级。
			sub += " · " + "Asq_SelectXenogerm_ArchiteShort".Translate(info.ArchiteRequired, info.ArchiteHave);
			subColor = GeneAssemblerDrawUtil.FailColor;
		}
		else if (info.Implantable)
		{
			sub += " · " + "Asq_SelectXenogerm_Implantable".Translate();
			subColor = GeneAssemblerDrawUtil.OkColor;
		}
		else
		{
			subColor = GeneAssemblerDrawUtil.SubtleGray;
		}

		List<GeneDef> icons = GetRowGeneIcons(xenogerm);
		XenotypeIconDef iconDef = xenogerm.iconDef ?? XenotypeIconDefOf.Basic;
		return new GeneEntryRowPresentation
		{
			Icon = iconDef.Icon,
			Name = ImplantPreviewUtil.XenogermLabel(xenogerm),
			SubText = sub,
			SubTextColor = subColor,
			GeneIconCount = icons.Count,
			GetGeneIcon = i => icons[i],
			Complexity = info.Complexity,
			Metabolism = info.Metabolism,
			Archites = info.Archites,
			// 对齐原版 Dialog_SelectXenogerm.DrawXenogerm：每行提供信息卡按钮。
			InfoCardThing = xenogerm,
			// 对齐原版：整行悬停显示“胚芽名 + 全部基因清单”（信息卡按钮区域内不覆盖）。
			RowTooltip = () =>
			{
				List<GeneDef>? genes = xenogerm.GeneSet?.GenesListForReading;
				string list = genes == null
					? string.Empty
					: genes.Where(x => x != null).Select(x => x.LabelCap.ToString()).ToLineList("  - ");
				return xenogerm.LabelCap + "\n\n" + "Genes".Translate().CapitalizeFirst() + ":\n" + list;
			}
		};
	}

	private void DrawPreview(Rect rect)
	{
		if (selected == null)
		{
			return;
		}
		if (previewContext == null || previewContextFor != selected)
		{
			previewContext = GenePreviewContext.CreateImplant(pawn, selected, GenePreviewMode.ImplantSelect);
			previewContextFor = selected;
		}
		GenePreviewPanel.Draw(rect, previewContext, previewState);
	}

	private void DrawFooter(Rect footer)
	{
		Rect cancelRect = new(footer.xMin, footer.yMin + 2f, PickerLayout.CloseButtonWidth, PickerLayout.ActionButtonHeight);
		if (Widgets.ButtonText(cancelRect, "Asq_Implant_Cancel".Translate()))
		{
			Close();
		}

		Rect confirmRect = new(footer.xMax - PickerLayout.PrimaryButtonMinWidth, footer.yMin + 2f, PickerLayout.PrimaryButtonMinWidth, PickerLayout.ActionButtonHeight);
		Xenogerm? current = selected;
		string? blockTooltip = null;
		bool canConfirm = xenogerms.Count > 0 && current != null
			&& (compareMode || ImplantPickerSupport.CanConfirm(GetRowInfo(current), out blockTooltip));

		if (!compareMode && current != null)
		{
			ImplantPickerSupport.DrawFooterSummary(footer.yMin, cancelRect.xMax + 8f, confirmRect.xMin - 8f, pawn, EnsurePreviewContext(current), previewState);
		}

		// 与原版 Dialog_SelectXenogerm 一致：有选中项时确认按钮始终可点，校验与拒绝提示在 Confirm 中按原版 Accept 逻辑执行；canConfirm 仅用于悬停提示；无选中项时只保留取消/关闭按钮。
		if (current != null)
		{
			string confirmLabel = compareMode ? "Asq_GenesTab_CompareSelectConfirm".Translate() : "Asq_Implant_Confirm".Translate();
			if (Widgets.ButtonText(confirmRect, confirmLabel))
			{
				Confirm();
			}
			if (!compareMode && Mouse.IsOver(confirmRect) && !canConfirm && !string.IsNullOrEmpty(blockTooltip))
			{
				TooltipHandler.TipRegion(confirmRect, blockTooltip);
			}
		}
	}

	private GenePreviewContext EnsurePreviewContext(Xenogerm xenogerm)
	{
		if (previewContext == null || previewContextFor != xenogerm)
		{
			previewContext = GenePreviewContext.CreateImplant(pawn, xenogerm, GenePreviewMode.ImplantSelect);
			previewContextFor = xenogerm;
		}
		return previewContext;
	}

	private void Select(Xenogerm xenogerm)
	{
		if (selected == xenogerm)
		{
			return;
		}
		SetSelection(xenogerm);
		SoundDefOf.Tick_High.PlayOneShotOnCamera();
	}

	private void SetSelection(Xenogerm xenogerm)
	{
		selected = xenogerm;
		previewState.PreviewScroll = Vector2.zero;
		previewState.HoveredGene = null;
		previewState.HoveredGeneNext = null;
		previewState.Cache.Invalidate();
		previewState.SummaryCache.Invalidate();
		previewState.Appearance.Clear();
	}

	private Xenogerm? PickDefault()
	{
		List<Xenogerm> candidates = visibleXenogerms.Count > 0 ? visibleXenogerms : xenogerms;
		for (int i = 0; i < candidates.Count; i++)
		{
			if (GetRowInfo(candidates[i]).Implantable)
			{
				return candidates[i];
			}
		}
		return candidates.Count > 0 ? candidates[0] : null;
	}

	private void PruneInvalid()
	{
		bool removed = false;
		for (int i = xenogerms.Count - 1; i >= 0; i--)
		{
			Xenogerm? xg = xenogerms[i];
			if (xg == null || xg.Destroyed || xg.GeneSet == null)
			{
				xenogerms.RemoveAt(i);
				removed = true;
				if (xg != null)
				{
					rowInfoCache.Remove(xg);
					geneIconCache.Remove(xg);
					searchTextCache.Remove(xg);
				}
			}
		}
		if (selected != null && (!xenogerms.Contains(selected) || selected.Destroyed))
		{
			selected = null;
			previewContext = null;
			previewContextFor = null;
		}
		if (removed)
		{
			RebuildRows();
		}
		if (selected == null && xenogerms.Count > 0)
		{
			selected = PickDefault();
		}
	}

	private ImplantabilityInfo GetRowInfo(Xenogerm xenogerm)
	{
		if (rowInfoCache.TryGetValue(xenogerm, out ImplantabilityInfo cached))
		{
			return cached;
		}
		ImplantabilityInfo info = ImplantabilityEvaluator.Evaluate(pawn, xenogerm);
		rowInfoCache[xenogerm] = info;
		return info;
	}

	private List<GeneDef> GetRowGeneIcons(Xenogerm xenogerm)
	{
		if (geneIconCache.TryGetValue(xenogerm, out List<GeneDef>? cached))
		{
			return cached;
		}

		List<GeneDef> icons = new();
		HashSet<GeneDef> seen = new();
		List<GeneDef>? genes = xenogerm.GeneSet?.GenesListForReading;
		if (genes != null)
		{
			for (int i = 0; i < genes.Count; i++)
			{
				GeneDef? gene = genes[i];
				if (gene != null && seen.Add(gene))
				{
					icons.Add(gene);
				}
			}
		}

		icons.Sort(GeneRowIconOrder.Compare);
		GeneRowIconOrder.CapPriorityArchites(icons, x => x);

		geneIconCache[xenogerm] = icons;
		return icons;
	}

	private void Confirm()
	{
		if (acceptExecuted)
		{
			return;
		}
		Xenogerm? xenogerm = selected;
		if (xenogerm == null)
		{
			return;
		}
		if (compareMode)
		{
			acceptExecuted = true;
			try
			{
				onSelect?.Invoke(xenogerm);
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 对比异种胚芽选择回调执行失败：\n" + ex, 0x4A1B2C5E);
			}
			Close();
			return;
		}

		// 与原版 Dialog_SelectXenogerm.Accept 相同的校验与提示文案，防止窗口打开期间人物状态变化。
		if (!ImplantPickerSupport.ValidateOrReject(pawn, xenogerm))
		{
			return;
		}

		acceptExecuted = true;
		// 调试直写会改写真实 Pawn 基因：先退出并恢复原始状态，再执行原版选择回调，避免回调写入被关闭时的恢复覆盖。
		previewState.Appearance.ExitDebug(persistDisable: true);
		Action<Xenogerm>? callback = onSelect;
		if (callback == null)
		{
			Close();
			return;
		}

		// 本窗口已承担预览与确认：标记后调用原版回调（SetTargetPawn），原版确认框会被自动执行而不再显示。
		PendingImplantContext.MarkConfirmed(xenogerm, pawn);
		try
		{
			callback(xenogerm);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 异种胚芽选择回调执行失败：\n" + ex, 0x4A1B2C5E);
		}
		Close();
	}
}
