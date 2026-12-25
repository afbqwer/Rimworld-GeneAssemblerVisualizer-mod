using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 固定异种胚芽、选择植入目标人物的窗口：与“固定人物选异种胚芽”镜像，
/// 左侧列出符合原版选人条件的目标人物，右侧显示对该人物的植入效果预览。
/// 点击“确认植入”即视为完成预览与确认，原版确认框不再弹出。
/// </summary>
internal sealed class Dialog_XenogermImplantTargetSelect : PickerWindowBase
{
	private enum TargetFilter
	{
		All = 0,
		Implantable = 1,
		Blocked = 2
	}

	private enum PickerPurpose
	{
		ImplantTarget = 0,
		CompareTarget = 1,
		PreviewPawn = 2
	}

	private sealed class PawnEntry
	{
		public Pawn Pawn = null!;

		public int Fingerprint;

		public ImplantabilityInfo Info;

		public PawnPickerCategory Category;

		public List<GeneDef> GeneIcons = new();

		public string Subtitle = string.Empty;

		public string SearchText = string.Empty;

		public string RowTooltip = string.Empty;
	}

	private const int LogKeyDrawFailed = 0x4A1B2C7C;

	private const int LogKeyConfirmFailed = 0x4A1B2C7B;

	private readonly Xenogerm? xenogerm;

	private readonly Action? vanillaFallback;

	private readonly PickerPurpose purpose;

	private bool IsImplantTarget => purpose == PickerPurpose.ImplantTarget;

	private bool IsCompareTarget => purpose == PickerPurpose.CompareTarget;

	private bool IsSelectionOnly => purpose != PickerPurpose.ImplantTarget;

	private readonly Action<Pawn>? onCompareSelect;

	private readonly Thing? compareSource;

	private readonly List<GeneDef> compareGenes = new();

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

	private TargetFilter filter = TargetFilter.All;

	private Pawn? selected;

	private GenePreviewContext? previewContext;

	private Pawn? previewContextFor;

	private int fingerprintFrame = -1;

	private int implantableCount;

	private bool rowsDirty;

	private bool acceptExecuted;

	private bool quickSelectMode = AsqGeneAssemblerPreviewSettings.quickPawnSelect;

	public Dialog_XenogermImplantTargetSelect(Xenogerm xenogerm, Action? vanillaFallback = null)
	{
		this.xenogerm = xenogerm;
		this.vanillaFallback = vanillaFallback;
		purpose = PickerPurpose.ImplantTarget;
		listSkin = CreateListSkin();
		BuildCandidates();
		RebuildRows();
		selected = PickDefaultFromList(candidates);
	}

	/// <summary>基因页签对比模式：固定展示中的基因持有物，选择对比人物并回调。</summary>
	public Dialog_XenogermImplantTargetSelect(Thing compareSource, Action<Pawn> onSelectPawn, Pawn? initialSelected = null)
	{
		this.compareSource = compareSource;
		purpose = PickerPurpose.CompareTarget;
		onCompareSelect = onSelectPawn;
		xenogerm = compareSource as Xenogerm;
		List<GeneDef>? genes = (compareSource as GeneSetHolderBase)?.GeneSet?.GenesListForReading;
		if (genes != null)
		{
			for (int i = 0; i < genes.Count; i++)
			{
				GeneDef? gene = genes[i];
				if (gene != null)
				{
					compareGenes.Add(gene);
				}
			}
		}
		listSkin = CreateListSkin();
		BuildCandidates();
		RebuildRows();
		selected = initialSelected != null && candidates.Contains(initialSelected)
			? initialSelected
			: PickDefaultFromList(candidates);
	}

	/// <summary>装配器预览人物选择模式：从可选人物中选择预览目标并回调，右侧展示所选人物的汇总预览。</summary>
	public Dialog_XenogermImplantTargetSelect(Action<Pawn> onSelectPawn, Pawn? initialSelected = null)
	{
		purpose = PickerPurpose.PreviewPawn;
		onCompareSelect = onSelectPawn;
		previewState.Mode = PreviewViewMode.Summary;
		listSkin = CreateListSkin();
		BuildCandidates();
		RebuildRows();
		selected = initialSelected != null && candidates.Contains(initialSelected)
			? initialSelected
			: PickDefaultFromList(candidates);
	}

	private GeneEntryListSkin<Pawn> CreateListSkin()
	{
		return new GeneEntryListSkin<Pawn>
		{
			BuildRow = BuildRowPresentation,
			IsSelected = pawn => ReferenceEquals(pawn, selected),
			OnClick = pawn =>
			{
				Select(pawn);
				if (IsSelectionOnly && quickSelectMode)
				{
					Confirm();
					return true;
				}
				return false;
			},
			OnHoverSelect = IsSelectionOnly ? pawn =>
			{
				if (quickSelectMode && !ReferenceEquals(selected, pawn))
				{
					SetSelection(pawn);
				}
			} : null,
			OnSearchChanged = OnSearchChanged,
			OnClearSearch = () =>
			{
				filter = TargetFilter.All;
				OnSearchChanged();
			},
			DrawFilters = IsImplantTarget ? DrawFilterRow : null,
			SearchPlaceholderKey = "Asq_ImplantTarget_SearchPlaceholder",
			EmptyTextKey = IsImplantTarget
				? "Asq_ImplantTarget_Empty"
				: IsCompareTarget
					? "Asq_GenesTab_ComparePawnEmpty"
					: "Asq_PawnPicker_Empty",
			HasActiveFilter = IsImplantTarget ? () => filter != TargetFilter.All : null
		};
	}

	public override void PostOpen()
	{
		base.PostOpen();
		if (!ModLister.CheckBiotech("Xenogerm implant target picker"))
		{
			Close(doCloseSound: false);
		}
	}

	protected override void HandleDrawException(Exception ex)
	{
		Log.ErrorOnce("[AsqGeneAssemblerPreview] 植入目标选择窗口绘制失败：\n" + ex, LogKeyDrawFailed);
		Messages.Message("Asq_Picker_OpenFailed".Translate(), null, MessageTypeDefOf.CautionInput, historical: false);
		Close();
	}

	public override void PostClose()
	{
		previewState.Cache.Invalidate();
		previewState.SummaryCache.Invalidate();
		previewState.Appearance.Clear();
		previewContext = null;
		previewContextFor = null;
		entries.Clear();
		portraits.Clear();
		base.PostClose();
	}

	/// <summary>植入模式使用原版 Xenogerm.GetGizmos 的候选条件；对比与预览人物模式沿用原预览目标选择条件。</summary>
	private bool IsCandidatePawn(Pawn? pawn)
	{
		if (IsSelectionOnly)
		{
			return PreviewPawnSelection.IsCandidate(pawn);
		}
		if (pawn == null || pawn.Dead || pawn.Destroyed || !pawn.Spawned)
		{
			return false;
		}
		Map? map = Find.CurrentMap;
		if (map == null || pawn.Map != map || pawn.genes == null)
		{
			return false;
		}
		if (pawn.IsQuestLodger())
		{
			return false;
		}
		return pawn.IsColonistPlayerControlled || pawn.IsPrisonerOfColony || pawn.IsSlaveOfColony
			|| (pawn.IsColonySubhuman && pawn.IsGhoul);
	}

	private bool IsSourceValid()
	{
		if (IsCompareTarget)
		{
			return compareSource != null && !compareSource.Destroyed;
		}
		if (!IsImplantTarget)
		{
			return true;
		}
		return xenogerm != null && !xenogerm.Destroyed && xenogerm.Spawned && xenogerm.Map == Find.CurrentMap
			&& ImplantabilityEvaluator.HasAnyGene(xenogerm);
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
			List<PawnEntry> built = new();
			IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
			for (int i = 0; i < all.Count; i++)
			{
				Pawn pawn = all[i];
				if (IsCandidatePawn(pawn))
				{
					PawnEntry entry = BuildEntry(pawn);
					entries[pawn] = entry;
					built.Add(entry);
				}
			}
			built.Sort(CompareEntries);
			for (int i = 0; i < built.Count; i++)
			{
				candidates.Add(built[i].Pawn);
			}
			rowsDirty = false;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取植入目标列表失败：\n" + ex, LogKeyDrawFailed + 2);
		}
	}

	private static int CompareEntries(PawnEntry a, PawnEntry b)
	{
		int cat = ((int)a.Category).CompareTo((int)b.Category);
		if (cat != 0)
		{
			return cat;
		}
		int implant = b.Info.Implantable.CompareTo(a.Info.Implantable);
		if (implant != 0)
		{
			return implant;
		}
		return string.Compare(a.Pawn.LabelShortCap?.ToString(), b.Pawn.LabelShortCap?.ToString(), StringComparison.OrdinalIgnoreCase);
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

	private PawnEntry BuildEntry(Pawn pawn)
	{
		PawnEntry entry = new()
		{
			Pawn = pawn,
			Fingerprint = GetFingerprint(pawn),
			Category = PawnPickerSupport.Classify(pawn, IsImplantTarget),
			Info = IsImplantTarget && xenogerm != null ? ImplantabilityEvaluator.Evaluate(pawn, xenogerm) : default
		};
		entry.GeneIcons = PawnPickerSupport.BuildAllGeneIcons(pawn);
		entry.Subtitle = PawnPickerSupport.BuildSubtitle(pawn);
		entry.SearchText = PawnPickerSupport.BuildSearchText(pawn,
			IsCompareTarget ? compareGenes : IsImplantTarget ? xenogerm?.GeneSet?.GenesListForReading : null);
		entry.RowTooltip = BuildRowTooltip(pawn, entry.Info);
		return entry;
	}

	private string BuildRowTooltip(Pawn pawn, ImplantabilityInfo info)
	{
		string resultMetabolism = info.ResultMetabolism.ToStringWithSign();
		string tooltip = PawnPickerSupport.BuildRowTooltip(pawn);
		if (!IsImplantTarget)
		{
			return tooltip;
		}
		string status;
		if (info.MetTooLow)
		{
			status = "Asq_SelectXenogerm_MetTooLow".Translate() + "\n"
				+ "Asq_ImplantTarget_RowTooltipExtra".Translate(resultMetabolism, GeneTuning.BiostatRange.TrueMin);
		}
		else if (info.IdeoForbidden)
		{
			status = ImplantPickerSupport.ForbiddenLabel(info);
		}
		else if (info.ArchiteShort)
		{
			status = "Asq_SelectXenogerm_ArchiteShort".Translate(info.ArchiteRequired, info.ArchiteHave);
		}
		else if (info.Implantable)
		{
			status = "Asq_SelectXenogerm_Implantable".Translate();
		}
		else
		{
			status = "Asq_SelectXenogerm_EmptyGenes".Translate();
		}
		if (!info.MetTooLow && info.HasGenes)
		{
			status += "\n" + "Asq_ImplantTarget_ResultMetabolismTip".Translate(resultMetabolism);
		}
		return tooltip + "\n\n" + status;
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
		previewContextFor = null;
		previewState.Cache.Invalidate();
		previewState.SummaryCache.Invalidate();
	}

	private bool PassesFilter(PawnEntry entry)
	{
		if (!IsImplantTarget)
		{
			return true;
		}
		return filter switch
		{
			TargetFilter.Implantable => entry.Info.Implantable,
			TargetFilter.Blocked => !entry.Info.Implantable,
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
		int implantable = 0;
		for (int i = 0; i < candidates.Count; i++)
		{
			Pawn pawn = candidates[i];
			PawnEntry entry = GetEntry(pawn);
			if (entry.Info.Implantable)
			{
				implantable++;
			}
			if (!PassesFilter(entry))
			{
				continue;
			}
			if (searching && !list.Search.filter.Matches(entry.SearchText))
			{
				continue;
			}
			matched.Add(entry);
		}
		implantableCount = implantable;
		matched.Sort(CompareEntries);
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
			list.AddHeader(PawnPickerSupport.CategoryLabelKey(category, IsImplantTarget).Translate(count), ref y);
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

	private void SetFilter(TargetFilter newFilter)
	{
		if (filter == newFilter)
		{
			return;
		}
		filter = newFilter;
		OnSearchChanged();
	}

	private static Pawn? PickDefaultFromList(IReadOnlyList<Pawn> pool, Func<Pawn, ImplantabilityInfo> getInfo)
	{
		if (pool.Count == 0)
		{
			return null;
		}
		for (int i = 0; i < pool.Count; i++)
		{
			if (getInfo(pool[i]).Implantable)
			{
				return pool[i];
			}
		}
		return pool[0];
	}

	private Pawn? PickDefaultFromList(IReadOnlyList<Pawn> pool)
	{
		return PickDefaultFromList(pool, p => GetEntry(p).Info);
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
		previewContextFor = null;
	}

	private void PruneInvalid()
	{
		bool removed = false;
		for (int i = candidates.Count - 1; i >= 0; i--)
		{
			Pawn pawn = candidates[i];
			if (IsCandidatePawn(pawn))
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
			SetSelection(visiblePawns.Count > 0 ? PickDefaultFromList(visiblePawns) : PickDefaultFromList(candidates));
		}
	}

	protected override void DrawPickerContents(Rect inRect)
	{
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		GUI.color = Color.white;

		if (!IsSourceValid())
		{
			// 窗口打开期间胚芽被销毁 / 离开地图 / 失去有效基因：终止并关闭，不执行原版回调。
			Close();
			return;
		}

		previewState.HoveredGene = previewState.HoveredGeneNext;
		previewState.HoveredGeneNext = null;

		PruneInvalid();
		HandlePickerKeyboardNavigation(list, () => selected, SetSelection, () => Confirm(), selected != null);

		DrawHeader(inRect);
		Rect footer = PickerLayout.FooterRect(inRect);
		Rect content = PickerLayout.ContentRect(inRect);

		if (candidates.Count == 0)
		{
			string emptyTitle = IsImplantTarget
				? "Asq_ImplantTarget_Empty".Translate()
				: IsCompareTarget ? "Asq_GenesTab_ComparePawnEmpty".Translate() : "Asq_PawnPicker_Empty".Translate();
			string emptyDesc = IsImplantTarget
				? "Asq_ImplantTarget_EmptyDesc".Translate()
				: IsCompareTarget ? "Asq_GenesTab_ComparePawnEmptyDesc".Translate() : "Asq_PawnPicker_EmptyDesc".Translate();
			GeneAssemblerDrawUtil.DrawCenteredMessage(content, emptyTitle, emptyDesc);
			DrawFooter(footer);
			return;
		}
		if (selected == null)
		{
			selected = PickDefaultFromList(candidates);
		}

		PickerLayout.ComputeColumns(content, out Rect listRect, out Rect previewRect);
		if (list.Draw(listRect, listSkin))
		{
			return;
		}
		if (rowsDirty)
		{
			RebuildRows();
		}
		DrawPreview(previewRect);
		DrawFooter(footer);
	}

	private void DrawHeader(Rect inRect)
	{
		Text.Font = GameFont.Small;
		float right = inRect.xMax;
		Rect switchRect = default;
		bool hasSwitch = vanillaFallback != null;
		if (hasSwitch)
		{
			float switchWidth = 34f;
			switchRect = new Rect(inRect.xMax - switchWidth, inRect.yMin + 3f, switchWidth, 24f);
			right = switchRect.xMin - 8f;
		}
		float toggleWidth = PawnPickerSupport.ShowPortraitsToggleWidth();
		Rect toggleRect = new(right - toggleWidth, inRect.yMin + 4f, toggleWidth, 24f);
		right = toggleRect.xMin;
		Rect quickRect = default;
		if (IsSelectionOnly)
		{
			float quickWidth = PawnPickerSupport.QuickSelectToggleWidth();
			quickRect = new(right - 8f - quickWidth, inRect.yMin + 4f, quickWidth, 24f);
			right = quickRect.xMin;
		}

		string countLabel = IsImplantTarget
			? "Asq_ImplantTarget_Count".Translate(implantableCount, candidates.Count)
			: IsCompareTarget
				? "Asq_GenesTab_ComparePawnWindowCount".Translate(candidates.Count)
				: "Asq_PawnPicker_Count".Translate(candidates.Count);
		float countWidth = Text.CalcSize(countLabel).x;
		Rect countRect = new(right - 10f - countWidth, inRect.yMin, countWidth, 30f);

		Text.Font = GameFont.Medium;
		float titleWidth = Mathf.Max(60f, countRect.xMin - inRect.xMin - 12f);
		string title = IsImplantTarget
			? "Asq_ImplantTarget_Title".Translate(ImplantPreviewUtil.XenogermLabel(xenogerm!))
			: IsCompareTarget
				? "Asq_GenesTab_ComparePawnWindowTitle".Translate(compareSource?.LabelCap.ToString() ?? string.Empty)
				: "Asq_PawnPicker_Title".Translate();
		Rect titleRect = new(inRect.xMin, inRect.yMin, titleWidth, 32f);
		WindowResizeUtil.HandleTitleDrag(this, titleRect);
		Widgets.Label(titleRect, title.Truncate(titleWidth));

		Text.Font = GameFont.Small;
		Color oldColor = GUI.color;
		TextAnchor oldAnchor = Text.Anchor;
		GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(countRect, countLabel);
		Text.Anchor = oldAnchor;
		GUI.color = oldColor;

		PawnPickerSupport.DrawShowPortraitsToggle(toggleRect);
		if (IsSelectionOnly)
		{
			PawnPickerSupport.DrawQuickSelectToggle(quickRect, ref quickSelectMode);
		}

		if (hasSwitch)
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

	private void SwitchToVanillaUI()
	{
		previewState.Appearance.ExitDebug(persistDisable: true);
		AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.useVanillaImplantUI, true);
		AsqGeneAssemblerPreviewSettings.Flush();
		Action? fallback = vanillaFallback;
		Close();
		try
		{
			fallback?.Invoke();
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 切回原版目标选择菜单失败：\n" + ex, 0x4A1B2C7D);
		}
		SoundDefOf.Tick_Low.PlayOneShotOnCamera();
	}

	private void DrawFilterRow(Rect filterRow)
	{
		float filterWidth = Mathf.Max(40f, (filterRow.width - 8f) / 3f);
		if (PickerLayout.DrawFilterButton(new Rect(filterRow.xMin, filterRow.yMin, filterWidth, PickerLayout.FilterButtonHeight),
			"Asq_ImplantTarget_FilterAll".Translate(), filter == TargetFilter.All))
		{
			SetFilter(TargetFilter.All);
		}
		if (PickerLayout.DrawFilterButton(new Rect(filterRow.xMin + filterWidth + 4f, filterRow.yMin, filterWidth, PickerLayout.FilterButtonHeight),
			"Asq_ImplantTarget_FilterImplantable".Translate(), filter == TargetFilter.Implantable))
		{
			SetFilter(TargetFilter.Implantable);
		}
		if (PickerLayout.DrawFilterButton(new Rect(filterRow.xMin + (filterWidth + 4f) * 2f, filterRow.yMin, filterWidth, PickerLayout.FilterButtonHeight),
			"Asq_ImplantTarget_FilterBlocked".Translate(), filter == TargetFilter.Blocked))
		{
			SetFilter(TargetFilter.Blocked);
		}
	}

	private GeneEntryRowPresentation BuildRowPresentation(Pawn pawn)
	{
		PawnEntry entry = GetEntry(pawn);
		ImplantabilityInfo info = entry.Info;
		bool showPortrait = AsqGeneAssemblerPreviewSettings.showPawnPortraits;
		Texture icon = BaseContent.BadTex;
		bool tint = false;
		if (showPortrait)
		{
			(icon, tint) = portraits.ResolveIcon(pawn, PawnPickerSupport.RowPortraitSize);
		}
		string? statusText = null;
		Color statusColor = GeneAssemblerDrawUtil.FailColor;
		string? extraText = null;
		Color extraColor = Color.white;
		if (IsImplantTarget)
		{
			if (info.MetTooLow)
			{
				statusText = "Asq_SelectXenogerm_MetTooLow".Translate();
				statusColor = GeneAssemblerDrawUtil.WarnColor;
			}
			else if (info.IdeoForbidden)
			{
				statusText = ImplantPickerSupport.ForbiddenLabel(info);
				statusColor = GeneAssemblerDrawUtil.FailColor;
			}
			else if (info.ArchiteShort)
			{
				statusText = "Asq_SelectXenogerm_ArchiteShort".Translate(info.ArchiteRequired, info.ArchiteHave);
				statusColor = GeneAssemblerDrawUtil.FailColor;
			}
			string metabolismText = "Asq_ImplantTarget_ResultMetabolism".Translate(info.ResultMetabolism.ToStringWithSign());
			extraText = statusText == null ? metabolismText : metabolismText + " · " + statusText;
			extraColor = statusText == null ? Color.white : statusColor;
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
			SubTextExtra = extraText,
			SubTextExtraColor = extraColor,
			GeneIconCount = entry.GeneIcons.Count,
			GetGeneIcon = i => entry.GeneIcons[i],
			ShowStats = false,
			InfoCardThing = pawn,
			RowTooltip = () => entry.RowTooltip
		};
	}

	private GenePreviewContext EnsurePreviewContext(Pawn pawn)
	{
		if (previewContext == null || !ReferenceEquals(previewContextFor, pawn))
		{
			if (IsCompareTarget)
			{
				previewContext = GenePreviewContext.CreateGenesTabCompare(pawn, compareGenes, null);
			}
			else if (IsImplantTarget)
			{
				previewContext = GenePreviewContext.CreateImplant(pawn, xenogerm, GenePreviewMode.ImplantSelect);
			}
			else
			{
				GenePreviewContext summary = GenePreviewContext.CreateGenesTab(pawn, BuildPawnSources(pawn));
				summary.ShowPreviewToolbar = false;
				summary.ShowPawnHeader = false;
				previewContext = summary;
			}
			previewContextFor = pawn;
		}
		return previewContext;
	}

	private static List<GeneSourceEntry> BuildPawnSources(Pawn pawn)
	{
		List<GeneSourceEntry> sources = new();
		Pawn_GeneTracker? tracker = pawn.genes;
		if (tracker == null)
		{
			return sources;
		}
		sources.AddRange(GeneSourceEntry.FromGeneInstances(tracker.Endogenes, GeneOrigin.Endogene));
		sources.AddRange(GeneSourceEntry.FromGeneInstances(tracker.Xenogenes, GeneOrigin.Xenogene));
		return sources;
	}

	private void DrawPreview(Rect rect)
	{
		if (selected == null)
		{
			return;
		}
		GenePreviewPanel.Draw(rect, EnsurePreviewContext(selected), previewState);
	}

	private void DrawFooter(Rect footer)
	{
		Rect cancelRect = new(footer.xMin, footer.yMin + 2f, PickerLayout.CloseButtonWidth, PickerLayout.ActionButtonHeight);
		if (Widgets.ButtonText(cancelRect, "Asq_Implant_Cancel".Translate()))
		{
			Close();
		}

		Rect confirmRect = new(footer.xMax - PickerLayout.PrimaryButtonMinWidth, footer.yMin + 2f, PickerLayout.PrimaryButtonMinWidth, PickerLayout.ActionButtonHeight);
		Pawn? current = selected;
		string? blockTooltip = null;
		bool canConfirm = current != null
			&& (!IsImplantTarget || ImplantPickerSupport.CanConfirm(GetEntry(current).Info, out blockTooltip));

		if (IsImplantTarget && current != null)
		{
			ImplantPickerSupport.DrawFooterSummary(footer.yMin, cancelRect.xMax + 8f, confirmRect.xMin - 8f, current, EnsurePreviewContext(current), previewState);
		}

		// 与选胚芽窗口一致：有选中项时确认按钮始终可点，校验与拒绝提示在 Confirm 中执行；canConfirm 仅用于悬停提示；无选中项时不绘制确认按钮。
		if (current != null)
		{
			string confirmLabel = IsImplantTarget ? "Asq_Implant_Confirm".Translate() : "Asq_PawnPicker_Confirm".Translate();
			if (Widgets.ButtonText(confirmRect, confirmLabel))
			{
				Confirm();
			}
			if (IsImplantTarget && Mouse.IsOver(confirmRect) && !canConfirm && !string.IsNullOrEmpty(blockTooltip))
			{
				TooltipHandler.TipRegion(confirmRect, blockTooltip);
			}
		}
	}

	private void Confirm()
	{
		if (acceptExecuted)
		{
			return;
		}
		Pawn? pawn = selected;
		if (pawn == null)
		{
			return;
		}
		// 模态窗口期间游戏不暂停：确认前基于最新游戏状态重新校验，不信任列表快照。
		if (!IsCandidatePawn(pawn) || pawn.genes == null)
		{
			PruneInvalid();
			return;
		}
		if (IsSelectionOnly)
		{
			acceptExecuted = true;
			try
			{
				onCompareSelect?.Invoke(pawn);
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 人物选择回调执行失败：\n" + ex, LogKeyConfirmFailed);
			}
			Close();
			return;
		}
		if (!IsSourceValid())
		{
			Close();
			return;
		}
		if (xenogerm == null || !ImplantPickerSupport.ValidateOrReject(pawn, xenogerm))
		{
			return;
		}
		acceptExecuted = true;
		previewState.Appearance.ExitDebug(persistDisable: true);
		PendingImplantContext.MarkConfirmed(xenogerm, pawn);
		try
		{
			xenogerm.SetTargetPawn(pawn);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 目标选择确认植入失败：\n" + ex, LogKeyConfirmFailed);
		}
		Close();
	}
}
