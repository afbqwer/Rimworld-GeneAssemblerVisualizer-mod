using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 沙盒模式的“从角色导入”窗口：从当前地图上任意角色（pawn）的异种基因 / 系谱基因 / 二者总和
/// 导入到沙盒选择（替换或追加）。异种型与自定义异种型已统一由模板/异种型选择窗口载入沙盒。
/// 只操作沙盒会话，不触碰真实基因库与真实 selectedGenepacks。
/// </summary>
internal sealed class Dialog_SandboxImport : PickerWindowBase
{
	private enum PawnGeneMode
	{
		Xenogenes = 0,
		Endogenes = 1,
		All = 2
	}

	private enum PawnFilter
	{
		All = 0,
		Colonist = 1,
		PrisonerOrSlave = 2,
		Other = 3
	}

	private sealed class PawnEntry
	{
		public Pawn Pawn = null!;

		public int Fingerprint;

		public PawnPickerCategory Category;

		public readonly List<GeneDef> SourceGenes = new();

		public readonly List<GeneSourceEntry> AvailableEntries = new();

		public readonly List<GeneDef> AvailableGenes = new();

		public readonly HashSet<GeneDef> AvailableSet = new();

		public readonly List<string> MissingLabels = new();

		public int XenogeneCount;

		public int EndogeneCount;

		public int AllCount;

		public List<GeneDef> GeneIcons = new();

		public string Subtitle = string.Empty;

		public string SearchText = string.Empty;

		public string RowTooltip = string.Empty;
	}

	private const int LogKeyDrawFailed = 0x4A1B5501;

	private const int LogKeyImportFailed = 0x4A1B5502;

	private const int LogKeyReadGenesFailed = 0x4A1B5505;

	private readonly Dialog_CreateXenogerm owner;

	private readonly List<Pawn> candidates = new();

	private readonly List<Pawn> visiblePawns = new();

	private readonly Dictionary<Pawn, PawnEntry> entries = new();

	private readonly Dictionary<Pawn, int> fingerprintByFrame = new();

	private readonly GeneEntryListView<Pawn> list = new()
	{
		CompactRows = true
	};

	private readonly GeneEntryListSkin<Pawn> listSkin;

	private readonly PawnPortraitCache portraits = new();

	private readonly GenePreviewState previewState = new();

	private PawnGeneMode pawnMode = PawnGeneMode.All;

	private PawnFilter filter = PawnFilter.All;

	private Pawn? selected;

	private GenePreviewContext? previewContext;

	private Pawn? previewContextOwner;

	private PawnGeneMode previewContextMode = (PawnGeneMode)(-1);

	private int fingerprintFrame = -1;

	private bool rowsDirty;

	// 只读选择窗：误点窗口外不应直接关闭（与重构前行为一致）。
	protected override bool CloseOnClickedOutside => false;

	public Dialog_SandboxImport(Dialog_CreateXenogerm owner)
	{
		this.owner = owner;
		previewState.Mode = PreviewViewMode.Summary;
		listSkin = new GeneEntryListSkin<Pawn>
		{
			BuildRow = BuildRowPresentation,
			IsSelected = pawn => ReferenceEquals(pawn, selected),
			OnClick = pawn =>
			{
				Select(pawn);
				return false;
			},
			OnSearchChanged = OnSearchChanged,
			OnClearSearch = () =>
			{
				filter = PawnFilter.All;
				OnSearchChanged();
			},
			DrawFilters = DrawFilterRow,
			SearchPlaceholderKey = "Asq_SandboxImport_SearchPlaceholder",
			EmptyTextKey = "Asq_SandboxImport_NoPawns",
			HasActiveFilter = () => filter != PawnFilter.All
		};
		BuildCandidates();
		RebuildRows();
		SelectInitial();
	}

	public override void PostOpen()
	{
		base.PostOpen();
		if (!ModLister.CheckBiotech("sandbox gene import"))
		{
			Close(doCloseSound: false);
		}
	}

	protected override void HandleDrawException(Exception ex)
	{
		Log.ErrorOnce("[AsqGeneAssemblerPreview] 沙盒导入窗口绘制失败：\n" + ex, LogKeyDrawFailed);
		Messages.Message("Asq_Picker_OpenFailed".Translate(), null, MessageTypeDefOf.CautionInput, historical: false);
		Close();
	}

	public override void PostClose()
	{
		previewState.Cache.Invalidate();
		previewState.SummaryCache.Invalidate();
		previewState.Appearance.Clear();
		previewContext = null;
		previewContextOwner = null;
		entries.Clear();
		portraits.Clear();
		base.PostClose();
	}

	private void BuildCandidates()
	{
		try
		{
			Map? map = Find.CurrentMap;
			if (map == null)
			{
				return;
			}
			candidates.AddRange(map.mapPawns.AllPawnsSpawned
				.Where(p => PawnPickerSupport.IsValidPawnOnCurrentMap(p))
				.OrderBy(p => PawnPickerSupport.Classify(p, false))
				.ThenBy(p => p.LabelShortCap.ToString(), StringComparer.OrdinalIgnoreCase));
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取角色列表失败：\n" + ex, LogKeyDrawFailed + 2);
		}
	}

	private void SelectInitial()
	{
		Pawn? previewPawn = AssemblerUIState.Peek(owner)?.PreviewPawn;
		if (previewPawn != null && candidates.Contains(previewPawn))
		{
			selected = previewPawn;
			return;
		}
		selected = PickDefaultFromList(candidates);
	}

	private SandboxSession? GetSandbox()
	{
		return AssemblerUIState.Peek(owner)?.ActiveSandbox;
	}

	private int GetFingerprint(Pawn pawn)
	{
		if (fingerprintFrame != Time.frameCount)
		{
			fingerprintByFrame.Clear();
			fingerprintFrame = Time.frameCount;
		}
		if (fingerprintByFrame.TryGetValue(pawn, out int fp))
		{
			return fp;
		}
		fp = GenePreviewCache.GetPawnFingerprint(pawn);
		fingerprintByFrame[pawn] = fp;
		return fp;
	}

	private static List<GeneSourceEntry> CollectSourceEntries(Pawn pawn, PawnGeneMode mode)
	{
		List<GeneSourceEntry> entries = new();
		HashSet<GeneDef> seen = new();
		try
		{
			if (pawn.genes == null)
			{
				return entries;
			}
			switch (mode)
			{
				case PawnGeneMode.Xenogenes:
					AddDefs(pawn.genes.Xenogenes, GeneOrigin.Xenogene, entries, seen);
					break;
				case PawnGeneMode.Endogenes:
					AddDefs(pawn.genes.Endogenes, GeneOrigin.Endogene, entries, seen);
					break;
				default:
					// 基因总和：系谱优先、异种补充、保留首次出现。
					AddDefs(pawn.genes.Endogenes, GeneOrigin.Endogene, entries, seen);
					AddDefs(pawn.genes.Xenogenes, GeneOrigin.Xenogene, entries, seen);
					break;
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取导入来源基因失败：\n" + ex, LogKeyReadGenesFailed);
		}
		return entries;
	}

	private static void AddDefs(List<Gene>? source, GeneOrigin origin, List<GeneSourceEntry> entries, HashSet<GeneDef> seen)
	{
		if (source == null)
		{
			return;
		}
		for (int i = 0; i < source.Count; i++)
		{
			GeneDef? def = source[i]?.def;
			if (def != null && seen.Add(def))
			{
				entries.Add(new GeneSourceEntry(def, origin));
			}
		}
	}

	private PawnEntry BuildEntry(Pawn pawn)
	{
		PawnEntry entry = new()
		{
			Pawn = pawn,
			Fingerprint = GetFingerprint(pawn),
			Category = PawnPickerSupport.Classify(pawn, false)
		};
		List<GeneSourceEntry> raw = CollectSourceEntries(pawn, pawnMode);
		entry.XenogeneCount = pawnMode == PawnGeneMode.Xenogenes ? raw.Count : CollectSourceEntries(pawn, PawnGeneMode.Xenogenes).Count;
		entry.EndogeneCount = pawnMode == PawnGeneMode.Endogenes ? raw.Count : CollectSourceEntries(pawn, PawnGeneMode.Endogenes).Count;
		entry.AllCount = pawnMode == PawnGeneMode.All ? raw.Count : CollectSourceEntries(pawn, PawnGeneMode.All).Count;
		SandboxSession? sandbox = GetSandbox();
		for (int i = 0; i < raw.Count; i++)
		{
			GeneSourceEntry src = raw[i];
			entry.SourceGenes.Add(src.Gene);
			if (sandbox != null && sandbox.ContainsGene(src.Gene))
			{
				entry.AvailableEntries.Add(src);
				entry.AvailableGenes.Add(src.Gene);
				entry.AvailableSet.Add(src.Gene);
			}
			else
			{
				entry.MissingLabels.Add(src.Gene.LabelCap.ToString());
			}
		}
		entry.GeneIcons = new List<GeneDef>(entry.SourceGenes);
		PawnPickerSupport.SortIcons(entry.GeneIcons);
		entry.Subtitle = PawnPickerSupport.BuildSubtitle(pawn);
		entry.SearchText = PawnPickerSupport.BuildSearchText(pawn, entry.SourceGenes);
		string tooltip = PawnPickerSupport.BuildRowTooltip(pawn);
		if (entry.SourceGenes.Count > 0)
		{
			tooltip += "\n\n" + "Asq_SandboxImport_RowTooltipStats".Translate(entry.AvailableGenes.Count, entry.MissingLabels.Count);
			if (entry.MissingLabels.Count > 0)
			{
				tooltip += "\n" + "Asq_SandboxImport_MissingListTip".Translate(string.Join(", ", entry.MissingLabels));
			}
		}
		entry.RowTooltip = tooltip;
		return entry;
	}

	private PawnEntry GetEntry(Pawn pawn)
	{
		if (entries.TryGetValue(pawn, out PawnEntry? entry) && entry.Fingerprint == GetFingerprint(pawn))
		{
			return entry;
		}
		entry = BuildEntry(pawn);
		entries[pawn] = entry;
		rowsDirty = true;
		if (ReferenceEquals(pawn, selected))
		{
			OnSelectedEntryChanged();
		}
		return entry;
	}

	private void OnSelectedEntryChanged()
	{
		previewContext = null;
		previewContextOwner = null;
		previewState.SummaryCache.Invalidate();
	}

	private bool PassesFilter(PawnPickerCategory category)
	{
		return filter switch
		{
			PawnFilter.Colonist => category == PawnPickerCategory.Colonist,
			PawnFilter.PrisonerOrSlave => category == PawnPickerCategory.PrisonerOrSlave,
			PawnFilter.Other => category == PawnPickerCategory.Other,
			_ => true
		};
	}

	private void RebuildRows()
	{
		list.Clear();
		visiblePawns.Clear();
		float y = GeneEntryListView<Pawn>.SelectionBorderOutset;
		bool searching = list.Search.filter.Active;
		List<PawnEntry> matched = new();
		for (int i = 0; i < candidates.Count; i++)
		{
			Pawn pawn = candidates[i];
			PawnEntry entry = GetEntry(pawn);
			if (!PassesFilter(entry.Category))
			{
				continue;
			}
			if (searching && !list.Search.filter.Matches(entry.SearchText))
			{
				continue;
			}
			matched.Add(entry);
		}
		for (int c = 0; c < 3; c++)
		{
			PawnPickerCategory category = (PawnPickerCategory)c;
			int count = 0;
			for (int i = 0; i < matched.Count; i++)
			{
				if (matched[i].Category == category)
				{
					count++;
				}
			}
			if (count == 0)
			{
				continue;
			}
			list.AddHeader(PawnPickerSupport.CategoryLabelKey(category, false).Translate(count), ref y);
			for (int i = 0; i < matched.Count; i++)
			{
				if (matched[i].Category != category)
				{
					continue;
				}
				list.AddItem(matched[i].Pawn, ref y);
				visiblePawns.Add(matched[i].Pawn);
			}
		}
		list.Finish(y);
		list.Search.noResultsMatched = searching && list.Rows.Count == 0;
		rowsDirty = false;
	}

	private void OnSearchChanged()
	{
		RebuildRows();
		list.Scroll = Vector2.zero;
		if (visiblePawns.Count > 0 && (selected == null || !visiblePawns.Contains(selected)))
		{
			SetSelection(PickDefaultFromList(visiblePawns));
		}
	}

	private void SetFilter(PawnFilter newFilter)
	{
		if (filter == newFilter)
		{
			return;
		}
		filter = newFilter;
		OnSearchChanged();
	}

	private void SwitchMode(PawnGeneMode newMode)
	{
		if (pawnMode == newMode)
		{
			return;
		}
		pawnMode = newMode;
		entries.Clear();
		RebuildRows();
		OnSelectedEntryChanged();
		previewState.PreviewScroll = Vector2.zero;
		previewState.HoveredGene = null;
		previewState.HoveredGeneNext = null;
	}

	private Pawn? PickDefaultFromList(IReadOnlyList<Pawn> pool)
	{
		if (pool.Count == 0)
		{
			return null;
		}
		Pawn? previewPawn = AssemblerUIState.Peek(owner)?.PreviewPawn;
		if (previewPawn != null)
		{
			for (int i = 0; i < pool.Count; i++)
			{
				if (ReferenceEquals(pool[i], previewPawn))
				{
					return previewPawn;
				}
			}
		}
		for (int i = 0; i < pool.Count; i++)
		{
			if (PawnPickerSupport.Classify(pool[i], false) == PawnPickerCategory.Colonist)
			{
				return pool[i];
			}
		}
		return pool[0];
	}

	private void Select(Pawn pawn)
	{
		if (ReferenceEquals(selected, pawn))
		{
			return;
		}
		SetSelection(pawn);
		SoundDefOf.Tick_High.PlayOneShotOnCamera();
	}

	private void SetSelection(Pawn? pawn)
	{
		selected = pawn;
		previewState.PreviewScroll = Vector2.zero;
		previewState.HoveredGene = null;
		previewState.HoveredGeneNext = null;
		previewState.Cache.Invalidate();
		previewState.SummaryCache.Invalidate();
		previewState.Appearance.Clear();
		previewContext = null;
		previewContextOwner = null;
	}

	private void PruneInvalid()
	{
		bool removed = false;
		for (int i = candidates.Count - 1; i >= 0; i--)
		{
			Pawn pawn = candidates[i];
			if (PawnPickerSupport.IsValidPawnOnCurrentMap(pawn))
			{
				continue;
			}
			candidates.RemoveAt(i);
			entries.Remove(pawn);
			portraits.Remove(pawn);
			removed = true;
			if (ReferenceEquals(pawn, selected))
			{
				SetSelection(null);
			}
		}
		if (removed)
		{
			RebuildRows();
		}
		if (selected == null && candidates.Count > 0)
		{
			SetSelection(PickDefaultFromList(candidates));
		}
	}

	protected override void DrawPickerContents(Rect inRect)
	{
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		GUI.color = Color.white;

		if (GetSandbox() == null)
		{
			Messages.Message("Asq_SandboxImport_NoSandbox".Translate(), MessageTypeDefOf.CautionInput, historical: false);
			Close();
			return;
		}

		previewState.HoveredGene = previewState.HoveredGeneNext;
		previewState.HoveredGeneNext = null;

		PruneInvalid();
		HandlePickerKeyboardNavigation(list, () => selected, SetSelection, () =>
		{
			if (HasImportableGenesNow())
			{
				DoImport(replace: true);
			}
		}, true);

		DrawHeader(inRect);
		Rect footer = PickerLayout.FooterRect(inRect);
		Rect content = PickerLayout.ContentRect(inRect);
		PickerLayout.ComputeColumns(content, out Rect listRect, out Rect detailRect);

		list.Draw(listRect, listSkin);
		if (rowsDirty)
		{
			RebuildRows();
		}
		DrawDetail(detailRect);
		DrawFooter(footer);
	}

	private void DrawHeader(Rect inRect)
	{
		Text.Font = GameFont.Small;
		float toggleWidth = PawnPickerSupport.ShowPortraitsToggleWidth();
		Rect toggleRect = new(inRect.xMax - toggleWidth, inRect.yMin + 4f, toggleWidth, 24f);

		string countLabel = "Asq_SandboxImport_Count".Translate(candidates.Count);
		float countWidth = Text.CalcSize(countLabel).x + 4f;
		Rect countRect = new(toggleRect.xMin - 10f - countWidth, inRect.yMin, countWidth, 30f);

		Text.Font = GameFont.Medium;
		float titleWidth = Mathf.Max(60f, countRect.xMin - inRect.xMin - 12f);
		Rect titleRect = new(inRect.xMin, inRect.yMin, titleWidth, 32f);
		WindowResizeUtil.HandleTitleDrag(this, titleRect);
		Widgets.Label(titleRect, "Asq_SandboxImport_Title".Translate().Truncate(titleWidth));

		Text.Font = GameFont.Small;
		Color oldColor = GUI.color;
		TextAnchor oldAnchor = Text.Anchor;
		GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(countRect, countLabel);
		Text.Anchor = oldAnchor;
		GUI.color = oldColor;
		PawnPickerSupport.DrawShowPortraitsToggle(toggleRect);
	}

	private void DrawFilterRow(Rect filterRow)
	{
		float gap = 4f;
		float filterWidth = Mathf.Max(40f, (filterRow.width - gap * 3f) / 4f);
		if (PickerLayout.DrawFilterButton(new Rect(filterRow.xMin, filterRow.yMin, filterWidth, PickerLayout.FilterButtonHeight),
			"Asq_SandboxImport_FilterAll".Translate(), filter == PawnFilter.All))
		{
			SetFilter(PawnFilter.All);
		}
		if (PickerLayout.DrawFilterButton(new Rect(filterRow.xMin + (filterWidth + gap), filterRow.yMin, filterWidth, PickerLayout.FilterButtonHeight),
			"Asq_SandboxImport_FilterColonist".Translate(), filter == PawnFilter.Colonist))
		{
			SetFilter(PawnFilter.Colonist);
		}
		if (PickerLayout.DrawFilterButton(new Rect(filterRow.xMin + (filterWidth + gap) * 2f, filterRow.yMin, filterWidth, PickerLayout.FilterButtonHeight),
			"Asq_SandboxImport_FilterPrisoner".Translate(), filter == PawnFilter.PrisonerOrSlave))
		{
			SetFilter(PawnFilter.PrisonerOrSlave);
		}
		if (PickerLayout.DrawFilterButton(new Rect(filterRow.xMin + (filterWidth + gap) * 3f, filterRow.yMin, filterWidth, PickerLayout.FilterButtonHeight),
			"Asq_SandboxImport_FilterOther".Translate(), filter == PawnFilter.Other))
		{
			SetFilter(PawnFilter.Other);
		}
	}

	private GeneEntryRowPresentation BuildRowPresentation(Pawn pawn)
	{
		PawnEntry entry = GetEntry(pawn);
		bool showPortrait = AsqGeneAssemblerPreviewSettings.showPawnPortraits;
		Texture icon = BaseContent.BadTex;
		bool tint = false;
		if (showPortrait)
		{
			(icon, tint) = portraits.ResolveIcon(pawn, PawnPickerSupport.RowPortraitSize);
		}
		return new GeneEntryRowPresentation
		{
			Icon = icon,
			ShowIcon = showPortrait,
			IconSize = PawnPickerSupport.RowPortraitSize,
			TintIcon = tint,
			Name = pawn.LabelShortCap?.ToString() ?? pawn.LabelCap?.ToString() ?? pawn.ThingID,
			SubText = entry.Subtitle,
			SubTextColor = GeneAssemblerDrawUtil.SubtleGray,
			SubTextExtra = "Asq_SandboxImport_AvailableRatio".Translate(entry.AvailableGenes.Count, entry.SourceGenes.Count),
			SubTextExtraColor = entry.MissingLabels.Count > 0 ? GeneAssemblerDrawUtil.WarnColor : GeneAssemblerDrawUtil.SubtleGray,
			GeneIconCount = entry.GeneIcons.Count,
			GetGeneIcon = i => entry.GeneIcons[i],
			IsGeneDimmed = i => !entry.AvailableSet.Contains(entry.GeneIcons[i]),
			ShowStats = false,
			InfoCardThing = pawn,
			RowTooltip = () => entry.RowTooltip
		};
	}

	private void DrawDetail(Rect rect)
	{
		Widgets.DrawMenuSection(rect);
		Rect inner = rect.ContractedBy(6f);
		if (selected == null || !PawnPickerSupport.IsValidPawnOnCurrentMap(selected))
		{
			TextAnchor oldEmptyAnchor = Text.Anchor;
			Color oldEmptyColor = GUI.color;
			Text.Anchor = TextAnchor.MiddleCenter;
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
			Widgets.Label(inner, "Asq_SandboxImport_SelectSource".Translate());
			GUI.color = oldEmptyColor;
			Text.Anchor = oldEmptyAnchor;
			return;
		}

		PawnEntry entry = GetEntry(selected);
		float y = inner.yMin;

		// 人物头：可选肖像 + 名称 + 种族描述。
		float textLeft = inner.xMin;
		if (AsqGeneAssemblerPreviewSettings.showPawnPortraits)
		{
			Rect portraitRect = new(inner.xMin, y, PawnPickerSupport.HeaderPortraitSize, PawnPickerSupport.HeaderPortraitSize);
			(Texture icon, bool tint) = portraits.ResolveIcon(selected, PawnPickerSupport.HeaderPortraitSize);
			Color oldIconColor = GUI.color;
			if (tint)
			{
				GUI.color = XenotypeDef.IconColor;
			}
			GUI.DrawTexture(portraitRect, icon ?? BaseContent.BadTex);
			GUI.color = oldIconColor;
			textLeft = portraitRect.xMax + 8f;
		}
		float textWidth = Mathf.Max(40f, inner.xMax - textLeft);
		Text.Font = GameFont.Medium;
		Widgets.Label(new Rect(textLeft, y, textWidth, 24f), (selected.LabelShortCap?.ToString() ?? string.Empty).Truncate(textWidth));
		Text.Font = GameFont.Small;
		Color oldColor = GUI.color;
		GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		Widgets.Label(new Rect(textLeft, y + 23f, textWidth, 20f), entry.Subtitle.Truncate(textWidth));
		GUI.color = oldColor;
		y += PawnPickerSupport.HeaderPortraitSize + 4f;

		// 三段来源模式页签（带该模式下去重后的总基因数）。
		string[] labels =
		{
			"Asq_SandboxImport_ModeCount".Translate("Asq_SandboxImport_ModeXenogenes".Translate(), entry.XenogeneCount),
			"Asq_SandboxImport_ModeCount".Translate("Asq_SandboxImport_ModeEndogenes".Translate(), entry.EndogeneCount),
			"Asq_SandboxImport_ModeCount".Translate("Asq_SandboxImport_ModeAll".Translate(), entry.AllCount)
		};
		Rect tabsRect = new(inner.xMin, y, inner.width, SegmentedControl.Height);
		int newMode = SegmentedControl.Draw(tabsRect, labels, (int)pawnMode);
		if (newMode != (int)pawnMode && newMode >= 0 && newMode <= 2)
		{
			SwitchMode((PawnGeneMode)newMode);
			return;
		}
		y += tabsRect.height + 6f;

		int total = entry.SourceGenes.Count;
		int available = entry.AvailableGenes.Count;
		int missing = entry.MissingLabels.Count;
		if (total == 0)
		{
			GeneAssemblerDrawUtil.DrawCenteredMessage(new Rect(inner.xMin, y, inner.width, Mathf.Max(20f, inner.yMax - y)),
				"Asq_SandboxImport_EmptySource".Translate(), string.Empty);
			return;
		}

		string summary = missing > 0
			? "Asq_SandboxImport_SummaryWithMissing".Translate(available, missing)
			: "Asq_SandboxImport_SummaryAvailable".Translate(available);
		Rect summaryRect = new(inner.xMin, y, inner.width, 20f);
		Color oldSummaryColor = GUI.color;
		GUI.color = missing > 0 ? GeneAssemblerDrawUtil.WarnColor : Color.white;
		Widgets.Label(summaryRect, summary.Truncate(inner.width));
		GUI.color = oldSummaryColor;
		if (missing > 0 && Mouse.IsOver(summaryRect))
		{
			TooltipHandler.TipRegion(summaryRect, "Asq_SandboxImport_MissingListTip".Translate(string.Join(", ", entry.MissingLabels)));
		}
		y += 24f;

		Rect bodyRect = new(inner.xMin, y, inner.width, Mathf.Max(20f, inner.yMax - y));
		if (available == 0)
		{
			string desc = missing > 0 ? "Asq_SandboxImport_MissingListTip".Translate(string.Join(", ", entry.MissingLabels)) : string.Empty;
			GeneAssemblerDrawUtil.DrawCenteredMessage(bodyRect, "Asq_SandboxImport_NoAvailable".Translate(), desc);
			return;
		}

		if (previewContext == null || !ReferenceEquals(previewContextOwner, selected) || previewContextMode != pawnMode)
		{
			previewContext = GenePreviewContext.CreateSandboxImportSummary(entry.AvailableEntries);
			previewContextOwner = selected;
			previewContextMode = pawnMode;
		}
		previewState.Mode = PreviewViewMode.Summary;
		GenePreviewPanel.Draw(bodyRect, previewContext, previewState, drawFrame: false, inset: 0f);
	}

	private void DrawFooter(Rect footer)
	{
		Rect closeRect = new(footer.xMin, footer.yMin + 2f, PickerLayout.CloseButtonWidth, PickerLayout.ActionButtonHeight);
		if (Widgets.ButtonText(closeRect, "Close".Translate()))
		{
			Close();
			return;
		}

		Text.Font = GameFont.Small;
		string replaceLabel = "Asq_SandboxImport_Replace".Translate();
		string appendLabel = "Asq_SandboxImport_Append".Translate();
		float appendWidth = Mathf.Max(PickerLayout.SecondaryButtonMinWidth, Text.CalcSize(appendLabel).x + 24f);
		Rect replaceRect = new(footer.xMax - PickerLayout.PrimaryButtonMinWidth, footer.yMin + 2f, PickerLayout.PrimaryButtonMinWidth, PickerLayout.ActionButtonHeight);
		Rect appendRect = new(replaceRect.xMin - 8f - appendWidth, footer.yMin + 2f, appendWidth, PickerLayout.ActionButtonHeight);

		PawnEntry? entry = null;
		if (selected != null)
		{
			entries.TryGetValue(selected, out entry);
		}
		int missing = entry?.MissingLabels.Count ?? 0;
		float summaryLeft = closeRect.xMax + 8f;
		float summaryRight = appendRect.xMin - 8f;
		Rect summaryRect = new(summaryLeft, footer.yMin + 2f, Mathf.Max(0f, summaryRight - summaryLeft), PickerLayout.ActionButtonHeight);
		if (missing > 0 && entry != null)
		{
			TextAnchor oldAnchor = Text.Anchor;
			Color oldColor = GUI.color;
			Text.Anchor = TextAnchor.MiddleLeft;
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Widgets.Label(summaryRect, "Asq_SandboxImport_FooterMissing".Translate(missing).Truncate(summaryRect.width));
			GUI.color = oldColor;
			Text.Anchor = oldAnchor;
			if (Mouse.IsOver(summaryRect))
			{
				TooltipHandler.TipRegion(summaryRect, "Asq_SandboxImport_MissingListTip".Translate(string.Join(", ", entry.MissingLabels)));
			}
		}

		bool canImport = selected != null && entry != null && entry.AvailableGenes.Count > 0;
		if (!canImport)
		{
			Widgets.ButtonText(replaceRect, replaceLabel, drawBackground: true, doMouseoverSound: false, active: false);
			Widgets.ButtonText(appendRect, appendLabel, drawBackground: true, doMouseoverSound: false, active: false);
			if (Mouse.IsOver(replaceRect) || Mouse.IsOver(appendRect))
			{
				string reason;
				if (selected == null)
				{
					reason = "Asq_SandboxImport_SelectSource".Translate();
				}
				else if (entry == null || entry.SourceGenes.Count == 0)
				{
					reason = "Asq_SandboxImport_EmptySource".Translate();
				}
				else
				{
					reason = "Asq_SandboxImport_NoAvailable".Translate();
				}
				TooltipHandler.TipRegion(Mouse.IsOver(replaceRect) ? replaceRect : appendRect, reason);
			}
			return;
		}
		if (Widgets.ButtonText(replaceRect, replaceLabel))
		{
			DoImport(replace: true);
			return;
		}
		if (Widgets.ButtonText(appendRect, appendLabel))
		{
			DoImport(replace: false);
		}
	}

	private bool HasImportableGenesNow()
	{
		SandboxSession? sandbox = GetSandbox();
		if (sandbox == null || selected == null || !PawnPickerSupport.IsValidPawnOnCurrentMap(selected))
		{
			return false;
		}
		List<GeneSourceEntry> raw = CollectSourceEntries(selected, pawnMode);
		for (int i = 0; i < raw.Count; i++)
		{
			if (sandbox.ContainsGene(raw[i].Gene))
			{
				return true;
			}
		}
		return false;
	}

	private void RefreshSelectedFresh()
	{
		entries.Clear();
		OnSelectedEntryChanged();
		RebuildRows();
	}

	private void DoImport(bool replace)
	{
		try
		{
			AssemblerUIState? state = AssemblerUIState.Peek(owner);
			SandboxSession? sandbox = state?.ActiveSandbox;
			if (state == null || sandbox == null)
			{
				Messages.Message("Asq_SandboxImport_NoSandbox".Translate(), MessageTypeDefOf.CautionInput, historical: false);
				Close();
				return;
			}
			Pawn? pawn = selected;
			if (pawn == null || !PawnPickerSupport.IsValidPawnOnCurrentMap(pawn))
			{
				PruneInvalid();
				return;
			}
			// 点击导入时按当前状态重新读取来源基因与沙盒池，不信任窗口打开时的缓存。
			List<GeneSourceEntry> raw = CollectSourceEntries(pawn, pawnMode);
			List<GeneDef> genes = new();
			List<string> missing = new();
			for (int i = 0; i < raw.Count; i++)
			{
				GeneDef gene = raw[i].Gene;
				if (sandbox.ContainsGene(gene))
				{
					genes.Add(gene);
				}
				else
				{
					missing.Add(gene.LabelCap.ToString());
				}
			}
			if (genes.Count == 0)
			{
				RefreshSelectedFresh();
				return;
			}
			int before = sandbox.SelectedPacks.Count;
			if (replace)
			{
				SandboxSession.ReplaceSelection(owner, state, genes);
			}
			else
			{
				SandboxSession.AppendSelection(owner, state, genes);
			}
			int after = sandbox.SelectedPacks.Count;
			if (missing.Count > 0)
			{
				Messages.Message("Asq_SandboxImport_Missing".Translate(string.Join(", ", missing)), MessageTypeDefOf.CautionInput, historical: false);
			}
			if (replace)
			{
				Messages.Message("Asq_SandboxImport_Replaced".Translate(after), MessageTypeDefOf.NeutralEvent, historical: false);
			}
			else
			{
				Messages.Message("Asq_SandboxImport_Appended".Translate(Mathf.Max(0, after - before)), MessageTypeDefOf.NeutralEvent, historical: false);
			}
			SoundDefOf.Tick_High.PlayOneShotOnCamera();
			Close();
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 沙盒导入基因失败：\n" + ex, LogKeyImportFailed);
		}
	}
}
