using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>模板选择器的工作模式：载入选择来源，或用当前选择保存 / 更新模板。</summary>
internal enum TemplatePickerMode
{
	Load,
	Save
}

/// <summary>
/// 带预览的模板/异种型选择器：左侧按五个分区列出本存档模板、全局模板、自定义异种型与异种型定义，
/// 右侧以装配器同款紧凑基因组块（模板）或扁平基因图标流（异种型）显示内容与当前基因库/沙盒的可用性。
/// 保存模式下可切换本存档 / 全局作用域，左侧只列出当前作用域的可更新模板与“保存为新模板”入口，
/// 右侧预览当前选择将要保存的内容及与所选模板的差异。
/// </summary>
internal sealed class Dialog_XenogermTemplatePicker : PickerWindowBase
{
	private const string SaveNameFieldControlName = "AsqTemplatePickerSaveNameField";

	private const int MaxSaveNameLength = 60;

	private const float SaveNewCardHeight = 46f;

	private readonly Dialog_CreateXenogerm owner;

	private readonly TemplatePickerMode mode;

	private readonly List<XenogermTemplateEntry> entries = new();

	// 保存模式：当前选择（真实基因包或沙盒伪包）的快照、待保存基因组草稿与预览条目。
	private readonly List<Genepack> pendingPacks = new();

	private readonly List<GeneSet> draftGeneSets = new();

	private XenogermTemplateEntry? pendingEntry;

	private TemplateMatch? pendingMatch;

	private string saveName = string.Empty;

	private bool saveNameFocusedOnce;

	private SaveDiffInfo? saveDiff;

	private XenogermTemplateEntry? saveDiffTarget;

	private XenogermTemplateEntry? selected;

	// 原版搜索控件（放大镜图标、清除按钮、无结果时红字提示）与筛选/搜索后的可见行统一由共用列表控件持有，
	// 行 Y 为滚动内容坐标。
	private readonly GeneEntryListView<XenogermTemplateEntry> list = new();

	private SourceFilter filter = SourceFilter.All;

	// 搜索匹配文本缓存（名称 + 来源标签 + 全部基因名/defName），条目重建时清空。
	private readonly Dictionary<XenogermTemplateEntry, string> searchTextCache = new();

	// Xenotype Descriptions 兼容：条目展示用简介缓存（自定义简介或按基因回退的自动简介），条目重建时清空。
	private readonly Dictionary<XenogermTemplateEntry, string> entryDescriptionCache = new();

	private bool looseMode;

	private bool quickSelectMode;

	// 保存模式的目标作用域：false = 本存档模板，true = 全局模板库。
	private bool saveGlobal;

	// 角色预览模式：右侧预览区改为显示选中模板对当前预览角色的植入效果。
	private bool pawnPreviewMode;

	// 本窗口独立的预览面板状态与快照缓存；不使用全局静态缓存，关闭窗口时随实例一起释放。
	private readonly GenePreviewState previewState = new();

	private GenePreviewContext? templatePreviewContext;

	private XenogermTemplateEntry? templatePreviewContextEntry;

	private Pawn? templatePreviewContextPawn;

	private bool templatePreviewContextLoose;

	private Vector2 previewScroll;

	private readonly Dictionary<XenogermTemplateEntry, TemplateMatch> matchCache = new();

	// 基因库快照中每个基因包的去重基因集合；仅在基因库刷新时失效，切换严格/宽松模式时复用。
	private List<CachedPackGenes>? libraryPackGenesCache;

	// 三属性合计按模板缓存；删除、应用模板、开关切换或库变化时整体失效。
	private readonly Dictionary<XenogermTemplateEntry, (int Complexity, int Metabolism, int Archites)> totalsCache = new();

	// 角色预览模式下，仅为实际绘制到的可见条目按需模拟并缓存轻量三属性；不保存完整模拟快照。
	private readonly Dictionary<XenogermTemplateEntry, (int Complexity, int Metabolism, int Archites)> simulatedTotalsCache = new();

	private Pawn? simulatedTotalsPawn;

	private int simulatedTotalsPawnFingerprint;

	private bool simulatedTotalsLoose;

	/// <summary>角色基因指纹的同帧缓存：模板列表每行都会查询，但同一帧只需扫描一次 Pawn。</summary>
	private Pawn? simulatedFingerprintPawn;

	private int simulatedFingerprintFrame = -1;

	private int simulatedFingerprintValue;

	// 列表行内基因小图标的绘制顺序（跨基因组去重，保留出现顺序）；仅在条目重建时失效。
	private readonly Dictionary<XenogermTemplateEntry, List<TemplateGeneIcon>> geneIconCache = new();

	// 选中框外扩：与共用列表保持同一套数值。
	private const float SelectionBorderOutset = GeneEntryListView<XenogermTemplateEntry>.SelectionBorderOutset;

	private readonly struct TemplateGeneIcon
	{
		public readonly GeneDef Gene;

		// 该基因来自 entry.Packs 中的第几个基因组，用于严格模式下判断对应基因包是否可用。
		public readonly int PackIndex;

		public TemplateGeneIcon(GeneDef gene, int packIndex)
		{
			Gene = gene;
			PackIndex = packIndex;
		}
	}

	// 以下尺寸直接复用共用列表的同一套常量，保证保存预览等处的三属性组件与列表行一致。
	private const float BiostatPadding = GeneEntryListView<XenogermTemplateEntry>.BiostatPadding;

	private const float BiostatWidth = GeneEntryListView<XenogermTemplateEntry>.BiostatWidth;

	// 页脚超凡胶囊组件与最终代谢率组件同款：图标 + 数值，无文字标题。
	private const float ArchiteStockIconSize = 18f;

	private const float ArchiteStockIconGap = 4f;

	private const float ScrollBarWidth = GeneEntryListView<XenogermTemplateEntry>.ScrollBarWidth;

	private const float PackFlowPadding = 4f;

	// 左侧列表顶部的筛选按钮行高；搜索框高度直接使用原版 QuickSearchWidget.WidgetHeight。
	private const float FilterButtonHeight = PickerLayout.FilterButtonHeight;

	private enum SourceFilter
	{
		All,
		Template,
		Xenotype
	}

	private enum PreviewAction
	{
		None,
		Export,
		SaveToLocal,
		ConvertToXenotype,
		SaveAsTemplate,
		SaveToFile
	}

	/// <summary>保存模式下当前选择与所选已有模板的差异摘要。</summary>
	private sealed class SaveDiffInfo
	{
		public bool Identical;

		/// <summary>基因组 / 基因结构相同（不比较 Xenotype Descriptions 简介）。</summary>
		public bool StructureSame;

		/// <summary>Xenotype Descriptions 兼容：自定义简介不同（仅兼容可用且确有简介差异时为 true）。</summary>
		public bool DescriptionChanged;

		public bool SameGeneSet;

		public int OldPacks;

		public int NewPacks;

		public int OldGenes;

		public int NewGenes;

		public readonly List<GeneDef> AddedGenes = new();

		public readonly List<string> AddedNames = new();

		public readonly List<GeneDef> RemovedGenes = new();

		public readonly List<string> RemovedNames = new();
	}

	private bool SaveMode => mode == TemplatePickerMode.Save;

	public Dialog_XenogermTemplatePicker(Dialog_CreateXenogerm owner)
		: this(owner, TemplatePickerMode.Load)
	{
	}

	public Dialog_XenogermTemplatePicker(Dialog_CreateXenogerm owner, TemplatePickerMode mode)
	{
		this.owner = owner;
		this.mode = mode;
		looseMode = AsqGeneAssemblerPreviewSettings.looseTemplateMatching;
		quickSelectMode = AsqGeneAssemblerPreviewSettings.quickTemplateSelect;
		pawnPreviewMode = AsqGeneAssemblerPreviewSettings.templatePawnPreview;
		if (SaveMode)
		{
			InitializeSaveDraft();
		}
		RebuildEntries();
		if (SaveMode)
		{
			SelectInitialSaveTarget();
		}
	}

	protected override void DrawPickerContents(Rect inRect)
	{
		DrawContents(inRect);
	}

	protected override void HandleDrawException(Exception ex)
	{
		Log.ErrorOnce("[AsqGeneAssemblerPreview] 模板选择器绘制失败：\n" + ex, 0x4A1B2C45);
		Messages.Message("Asq_Template_OpenFailed".Translate(), null, MessageTypeDefOf.CautionInput, historical: false);
		Close();
	}

	public override void PostClose()
	{
		base.PostClose();
		// 关闭窗口时释放外形对比缓存，并还原仍由本窗口持有的调试直写会话。
		previewState.Appearance.Clear();
		// 宽松匹配等设置改动在关闭窗口时统一落盘，避免每点一次写一次文件。
		AsqGeneAssemblerPreviewSettings.Flush();
	}

	/// <summary>
	/// 保存模式草稿：快照当前选择（沙盒选择或真实已选基因包），按实际保存口径构造基因组副本与预览条目。
	/// 草稿只保存一次，窗口打开期间下层装配器被模态窗口挡住，选择不会变化。
	/// </summary>
	private void InitializeSaveDraft()
	{
		saveName = GeneAssemblerDialogAccess.GetName(owner) ?? string.Empty;
		pendingPacks.Clear();
		draftGeneSets.Clear();
		pendingEntry = null;
		pendingMatch = null;
		try
		{
			SandboxSession? sandbox = SandboxSession.GetActive(owner);
			if (sandbox != null)
			{
				pendingPacks.AddRange(sandbox.SelectedPacks);
				draftGeneSets.AddRange(SandboxSession.BuildTemplateGeneSets(sandbox));
			}
			else
			{
				List<Genepack> selected = GeneAssemblerDialogAccess.GetSelected(owner);
				for (int i = 0; i < selected.Count; i++)
				{
					Genepack? pack = selected[i];
					GeneSet? geneSet = pack?.GeneSet;
					if (pack == null || geneSet == null || geneSet.Empty)
					{
						continue;
					}
					// GeneSet.Copy() 会经 DirtyCache 清空 name；必须在 Copy 前取标签并在副本上恢复，
					// 否则预览/保存/差异比较会各自触发 GenerateName 随机命名。
					string label = geneSet.Label ?? string.Empty;
					GeneSet copy = geneSet.Copy();
					copy.SetNameDirect(label);
					pendingPacks.Add(pack);
					draftGeneSets.Add(copy);
				}
			}
			if (draftGeneSets.Count > 0)
			{
				CustomXenogerm preview = BuildTemplateFromDraft(saveName, XenotypeIconDefOf.Basic);
				pendingEntry = TemplateLibrary.CreateLocalEntry(preview);
				pendingMatch = TemplateMatching.MatchStrict(pendingEntry, new List<Genepack>(pendingPacks));
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 初始化模板保存草稿失败：\n" + ex, 0x4A1B6A01);
			pendingPacks.Clear();
			draftGeneSets.Clear();
			pendingEntry = null;
			pendingMatch = null;
		}
	}

	private CustomXenogerm BuildTemplateFromDraft(string name, XenotypeIconDef iconDef)
	{
		CustomXenogerm template = new CustomXenogerm
		{
			name = name ?? string.Empty,
			iconDef = iconDef ?? XenotypeIconDefOf.Basic
		};
		for (int i = 0; i < draftGeneSets.Count; i++)
		{
			// Copy() 会清空 name；先读取稳定标签并在副本上恢复，保证草稿 → 预览 → 保存全链路一致。
			string label = draftGeneSets[i].Label ?? string.Empty;
			GeneSet copy = draftGeneSets[i].Copy();
			copy.SetNameDirect(label);
			template.genesets.Add(copy);
		}
		// Xenotype Descriptions 兼容：保存模板时把装配器对话框当前的自定义简介一并写到新模板对象上；
		// 加载模板时已把模板简介同步到对话框，因此“更新模板”也不会丢失原简介或写回旧简介。
		XdCompat.SetDescription(template, XdCompat.GetDescription(owner));
		return template;
	}

	/// <summary>默认更新目标：若装配器当前名称与当前保存作用域内某个模板同名，直接选中它，便于打开即对比更新。</summary>
	private void SelectInitialSaveTarget()
	{
		string trimmed = (saveName ?? string.Empty).Trim();
		XenogermTemplateEntry? existing = trimmed.Length > 0 ? FindScopeTemplateByName(trimmed) : null;
		if (existing != null)
		{
			selected = existing;
			OnSelectedTemplateChanged();
		}
		else
		{
			selected = null;
		}
	}

	private XenogermTemplateEntry? FindScopeTemplateByName(string name)
	{
		for (int i = 0; i < entries.Count; i++)
		{
			XenogermTemplateEntry entry = entries[i];
			bool kindMatches = saveGlobal ? entry.Kind == GeneSourceKind.GlobalTemplate : entry.Kind == GeneSourceKind.LocalTemplate;
			if (!kindMatches)
			{
				continue;
			}
			bool nameMatches = saveGlobal
				? string.Equals((entry.Name ?? string.Empty).Trim(), name, StringComparison.OrdinalIgnoreCase)
				: string.Equals((entry.Name ?? string.Empty).Trim(), name.Trim(), StringComparison.Ordinal);
			if (nameMatches)
			{
				return entry;
			}
		}
		return null;
	}

	private void SetSaveScope(bool global)
	{
		if (saveGlobal == global)
		{
			return;
		}
		saveGlobal = global;
		selected = null;
		RebuildEntries();
		SelectInitialSaveTarget();
		OnSelectedTemplateChanged();
		list.Scroll = Vector2.zero;
	}

	private bool HasScopeTemplateNamed(string name)
	{
		return saveGlobal ? TemplateStore.FindGlobalByName(name) != null : TemplateStore.FindLocalByName(name) != null;
	}

	private void RebuildEntries(string? selectStableKey = null)
	{
		string? keepKey = selectStableKey ?? selected?.Source.StableKey;
		entries.Clear();
		List<XenogermTemplateEntry> all = GeneSourceCatalog.BuildAllEntries();
		GeneSourceKind saveKind = saveGlobal ? GeneSourceKind.GlobalTemplate : GeneSourceKind.LocalTemplate;
		for (int i = 0; i < all.Count; i++)
		{
			// 保存模式只列出当前作用域内可被覆盖的模板。
			if (SaveMode && all[i].Kind != saveKind)
			{
				continue;
			}
			entries.Add(all[i]);
		}
		searchTextCache.Clear();
		entryDescriptionCache.Clear();
		InvalidateCaches();
		RebuildRows(keepKey);
	}

	/// <summary>
	/// 按当前筛选与搜索重新生成可见行。
	/// 载入模式：优先保持 preferStableKey 对应条目（找不到时保留当前选中项，否则取第一个可见条目）。
	/// 保存模式：只生成本存档模板分区；selected 为 null 表示“保存为新模板”，除非显式指定 preferStableKey 否则不会自动改选。
	/// </summary>
	private void RebuildRows(string? preferStableKey = null)
	{
		bool searching = list.Search.filter.Active;
		list.Clear();
		float y = SelectionBorderOutset;
		if (SaveMode)
		{
			AddSection(saveGlobal ? GeneSourceKind.GlobalTemplate : GeneSourceKind.LocalTemplate,
				saveGlobal ? "Asq_PickerSave_UpdateGlobalSection" : "Asq_PickerSave_UpdateSection", searching, ref y);
		}
		else
		{
			AddSection(GeneSourceKind.LocalTemplate, "Asq_Source_SectionLocalTemplates", searching, ref y);
			AddSection(GeneSourceKind.GlobalTemplate, "Asq_Source_SectionGlobalTemplates", searching, ref y);
			AddSection(GeneSourceKind.SaveCustomXenotype, "Asq_Source_SectionSaveCustomXenotypes", searching, ref y);
			AddSection(GeneSourceKind.CustomXenotype, "Asq_Source_SectionCustomXenotypes", searching, ref y);
			AddSection(GeneSourceKind.XenotypeDef, "Asq_Source_SectionDefXenotypes", searching, ref y);
		}
		list.Finish(y);
		// 原版 QuickSearchWidget 在“有搜索内容且无任何匹配”时把输入文字标红。
		list.Search.noResultsMatched = searching && list.Rows.Count == 0;

		XenogermTemplateEntry? old = selected;
		if (SaveMode)
		{
			XenogermTemplateEntry? found = null;
			if (!preferStableKey.NullOrEmpty())
			{
				for (int i = 0; i < entries.Count; i++)
				{
					if (entries[i].Source.StableKey == preferStableKey)
					{
						found = entries[i];
						break;
					}
				}
			}
			else if (selected != null && entries.Contains(selected))
			{
				// 搜索只影响列表显示，不把已选的更新目标重置为“新建模板”。
				found = selected;
			}
			selected = found;
			if (!ReferenceEquals(old, selected))
			{
				OnSelectedTemplateChanged();
			}
			return;
		}

		string? wantKey = preferStableKey ?? selected?.Source.StableKey;
		XenogermTemplateEntry? loadFound = null;
		if (!wantKey.NullOrEmpty())
		{
			for (int i = 0; i < list.Rows.Count; i++)
			{
				XenogermTemplateEntry? candidate = list.Rows[i].Item;
				if (candidate != null && candidate.Source.StableKey == wantKey)
				{
					loadFound = candidate;
					break;
				}
			}
		}
		if (loadFound == null)
		{
			for (int i = 0; i < list.Rows.Count; i++)
			{
				if (list.Rows[i].Item != null)
				{
					loadFound = list.Rows[i].Item;
					break;
				}
			}
		}
		selected = loadFound;
		if (!ReferenceEquals(old, selected))
		{
			OnSelectedTemplateChanged();
		}
	}

	private bool IsKindVisible(GeneSourceKind kind)
	{
		if (SaveMode)
		{
			return kind == (saveGlobal ? GeneSourceKind.GlobalTemplate : GeneSourceKind.LocalTemplate);
		}
		return filter switch
		{
			SourceFilter.Template => kind == GeneSourceKind.LocalTemplate || kind == GeneSourceKind.GlobalTemplate,
			SourceFilter.Xenotype => kind == GeneSourceKind.SaveCustomXenotype || kind == GeneSourceKind.CustomXenotype || kind == GeneSourceKind.XenotypeDef,
			_ => true
		};
	}

	private void AddSection(GeneSourceKind kind, string headerKey, bool searching, ref float y)
	{
		if (!IsKindVisible(kind))
		{
			return;
		}
		List<XenogermTemplateEntry> matched = new List<XenogermTemplateEntry>();
		for (int i = 0; i < entries.Count; i++)
		{
			XenogermTemplateEntry entry = entries[i];
			if (entry.Kind != kind)
			{
				continue;
			}
			if (searching && !list.Search.filter.Matches(GetSearchText(entry)))
			{
				continue;
			}
			matched.Add(entry);
		}
		if (matched.Count == 0)
		{
			return;
		}
		list.AddHeader(headerKey.Translate(matched.Count).ToString(), ref y);
		for (int i = 0; i < matched.Count; i++)
		{
			list.AddItem(matched[i], ref y);
		}
	}

	/// <summary>搜索匹配文本：条目名称、本地化来源标签、全部基因 defName 与基因名；按条目缓存。</summary>
	private string GetSearchText(XenogermTemplateEntry entry)
	{
		if (searchTextCache.TryGetValue(entry, out string? cached))
		{
			return cached;
		}
		StringBuilder sb = new StringBuilder(256);
		sb.Append(entry.Name).Append('\n');
		sb.Append(GeneSourceCatalog.GetKindLabel(entry.Source)).Append('\n');
		switch (entry.Kind)
		{
			case GeneSourceKind.CustomXenotype:
			case GeneSourceKind.SaveCustomXenotype:
				sb.Append("Asq_Source_EntryCustomTag".Translate()).Append('\n');
				break;
			case GeneSourceKind.XenotypeDef:
				sb.Append(GeneSourceCatalog.GetEntryTag(entry.Source)).Append('\n');
				sb.Append("Asq_Source_EntryVanillaTag".Translate()).Append('\n');
				break;
			case GeneSourceKind.GlobalTemplate:
				sb.Append("Asq_Template_GlobalTag".Translate()).Append('\n');
				break;
		}
		for (int p = 0; p < entry.Packs.Count; p++)
		{
			TemplatePackView pack = entry.Packs[p];
			for (int i = 0; i < pack.RawGenes.Count; i++)
			{
				string defName = pack.RawGenes[i];
				if (!defName.NullOrEmpty())
				{
					sb.Append(defName).Append('\n');
				}
			}
			GeneSet? geneset = pack.Resolved;
			if (geneset == null)
			{
				continue;
			}
			List<GeneDef> genes = geneset.GenesListForReading;
			for (int i = 0; i < genes.Count; i++)
			{
				GeneDef? gene = genes[i];
				if (gene != null)
				{
					sb.Append(gene.defName).Append('\n').Append(gene.label).Append('\n');
				}
			}
		}
		for (int i = 0; i < entry.MissingDefNames.Count; i++)
		{
			string defName = entry.MissingDefNames[i];
			if (!defName.NullOrEmpty())
			{
				sb.Append(defName).Append('\n');
			}
		}
		string text = sb.ToString();
		searchTextCache[entry] = text;
		return text;
	}

	private void DrawContents(Rect inRect)
	{
		Rect footer = PickerLayout.FooterRect(inRect);
		Rect content = PickerLayout.ContentRect(inRect);

		HandleKeyboardNavigation();

		DrawHeader(inRect);

		Building_GeneAssembler? assembler = GeneAssemblerDialogAccess.GetAssembler(owner);
		int architeStock = AssemblerViewBuilder.CountColonyArchites(assembler);

		if (!SaveMode && entries.Count == 0)
		{
			DrawCenteredSubtle(content, "Asq_Source_Empty".Translate());
			DrawFooter(footer, null, null, architeStock);
			return;
		}

		PickerLayout.ComputeColumns(content, out Rect listRect, out Rect previewRect);
		bool loadRequested = DrawSourceList(listRect, architeStock);
		if (SaveMode)
		{
			DrawSavePreview(previewRect);
			DrawSaveFooter(footer);
			return;
		}
		if (loadRequested && selected != null)
		{
			ExecutePrimaryAction(selected);
			return;
		}
		if (selected == null)
		{
			Widgets.DrawMenuSection(previewRect);
			DrawCenteredSubtle(previewRect, "Asq_Source_SelectHint".Translate());
			DrawFooter(footer, null, null, architeStock);
			return;
		}
		TemplateMatch match = GetMatch(selected);
		PreviewAction action = DrawTemplatePreview(previewRect, selected, match);
		switch (action)
		{
			case PreviewAction.Export:
				ExportSelected();
				if (selected != null)
				{
					match = GetMatch(selected);
				}
				SoundDefOf.Tick_High.PlayOneShotOnCamera();
				break;
			case PreviewAction.SaveToLocal:
				SaveSelectedGlobalToLocal();
				if (selected != null)
				{
					match = GetMatch(selected);
				}
				SoundDefOf.Tick_High.PlayOneShotOnCamera();
				break;
			case PreviewAction.ConvertToXenotype:
				OpenConvertToXenotypeDialog();
				SoundDefOf.Tick_High.PlayOneShotOnCamera();
				break;
			case PreviewAction.SaveAsTemplate:
				OpenSaveAsTemplateDialog();
				SoundDefOf.Tick_High.PlayOneShotOnCamera();
				break;
			case PreviewAction.SaveToFile:
				OpenSaveToFileDialog();
				SoundDefOf.Tick_High.PlayOneShotOnCamera();
				break;
		}
		DrawFooter(footer, selected, match, architeStock);
	}

	private static void DrawCenteredSubtle(Rect rect, string text)
	{
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		Text.Anchor = TextAnchor.MiddleCenter;
		GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		Widgets.Label(rect, text);
		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
	}

	private void HandleKeyboardNavigation()
	{
		// 加载模式与其余三个选择器共用基类键盘导航（搜索框聚焦保护、跳过分区标题、滚入可视区、回车主操作）。
		if (!SaveMode)
		{
			HandlePickerKeyboardNavigation(list, () => selected, entry =>
			{
				if (!ReferenceEquals(entry, selected))
				{
					selected = entry;
					OnSelectedTemplateChanged();
				}
			}, () =>
			{
				if (selected != null)
				{
					ExecutePrimaryAction(selected);
				}
			}, selected != null);
			return;
		}

		Event? ev = Event.current;
		if (ev == null || ev.type != EventType.KeyDown)
		{
			return;
		}
		// 搜索框聚焦时把 Enter / ↑ / ↓ 留给输入框，避免误载入或抢走光标移动。
		if (list.Search.CurrentlyFocused())
		{
			return;
		}
		// 保存模式下正在编辑模板名称时，方向键留给输入框移动光标；Enter 仍可确认保存。
		bool saveNameFocused = selected == null && GUI.GetNameOfFocusedControl() == SaveNameFieldControlName;
		if (saveNameFocused && (ev.keyCode == KeyCode.DownArrow || ev.keyCode == KeyCode.UpArrow))
		{
			return;
		}
		if (ev.keyCode == KeyCode.DownArrow)
		{
			ev.Use();
			MoveSaveSelection(1);
		}
		else if (ev.keyCode == KeyCode.UpArrow)
		{
			ev.Use();
			MoveSaveSelection(-1);
		}
		else if (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter)
		{
			ev.Use();
			ConfirmSaveTemplate();
		}
	}

	/// <summary>保存模式：↑/↓ 在“保存为新模板”与可见模板条目之间移动目标，并把条目滚入可视区。</summary>
	private void MoveSaveSelection(int delta)
	{
		List<GeneEntryListRow<XenogermTemplateEntry>> entryRows = new List<GeneEntryListRow<XenogermTemplateEntry>>();
		for (int i = 0; i < list.Rows.Count; i++)
		{
			if (list.Rows[i].Item != null)
			{
				entryRows.Add(list.Rows[i]);
			}
		}
		int currentIndex;
		if (selected == null)
		{
			currentIndex = 0;
		}
		else
		{
			currentIndex = -1;
			for (int i = 0; i < entryRows.Count; i++)
			{
				if (entryRows[i].Item == selected)
				{
					currentIndex = i + 1;
					break;
				}
			}
			if (currentIndex < 0)
			{
				currentIndex = 0;
			}
		}
		int nextIndex = Mathf.Clamp(currentIndex + delta, 0, entryRows.Count);
		if (nextIndex == 0)
		{
			if (selected != null)
			{
				selected = null;
				OnSelectedTemplateChanged();
				SoundDefOf.Tick_Low.PlayOneShotOnCamera();
			}
			return;
		}
		GeneEntryListRow<XenogermTemplateEntry> row = entryRows[nextIndex - 1];
		if (row.Item != selected)
		{
			selected = row.Item;
			OnSelectedTemplateChanged();
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
		}
		list.EnsureRowVisible(row);
	}

	private void ExecutePrimaryAction(XenogermTemplateEntry entry)
	{
		if (entry == null)
		{
			return;
		}
		if (AssemblerUIState.Peek(owner)?.ActiveSandbox != null)
		{
			LoadIntoSandbox(entry, replace: true);
			return;
		}
		LoadEntry(entry, GetMatch(entry));
	}

	private void DrawHeader(Rect inRect)
	{
		Text.Font = GameFont.Small;
		if (SaveMode)
		{
			Text.Font = GameFont.Medium;
			float saveTitleWidth = Mathf.Max(60f, inRect.width - 8f);
			Rect saveTitleRect = new Rect(inRect.xMin, inRect.yMin, saveTitleWidth, 32f);
			WindowResizeUtil.HandleTitleDrag(this, saveTitleRect);
			Widgets.Label(saveTitleRect, "Asq_PickerSave_Title".Translate().Truncate(saveTitleWidth));
			Text.Font = GameFont.Small;
			return;
		}
		string looseLabel = "Asq_Template_LooseMode".Translate();
		float looseWidth = Mathf.Max(90f, Text.CalcSize(looseLabel).x + 30f);
		Rect looseRect = new Rect(inRect.xMax - looseWidth, inRect.yMin + 1f, looseWidth, 28f);

		string quickLabel = "Asq_Template_QuickSelect".Translate();
		float quickWidth = Mathf.Max(90f, Text.CalcSize(quickLabel).x + 30f);
		Rect quickRect = new Rect(looseRect.xMin - 8f - quickWidth, inRect.yMin + 1f, quickWidth, 28f);

		string pawnPreviewLabel = "Asq_Template_PawnPreview".Translate();
		float pawnPreviewWidth = Mathf.Max(90f, Text.CalcSize(pawnPreviewLabel).x + 30f);
		Rect pawnPreviewRect = new Rect(quickRect.xMin - 8f - pawnPreviewWidth, inRect.yMin + 1f, pawnPreviewWidth, 28f);
		float right = pawnPreviewRect.xMin - 8f;

		Text.Font = GameFont.Medium;
		float titleWidth = Mathf.Max(60f, right - inRect.xMin - 8f);
		Rect titleRect = new Rect(inRect.xMin, inRect.yMin, titleWidth, 32f);
		WindowResizeUtil.HandleTitleDrag(this, titleRect);
		Widgets.Label(titleRect, "Asq_SourcePicker_Title".Translate().Truncate(titleWidth));
		Text.Font = GameFont.Small;

		bool quick = quickSelectMode;
		Widgets.CheckboxLabeled(quickRect, quickLabel, ref quick);
		if (quick != quickSelectMode)
		{
			SetQuickSelectMode(quick);
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
		}
		if (Mouse.IsOver(quickRect))
		{
			TooltipHandler.TipRegion(quickRect, "Asq_Template_QuickSelectDesc".Translate());
		}

		bool loose = looseMode;
		Widgets.CheckboxLabeled(looseRect, looseLabel, ref loose);
		if (loose != looseMode)
		{
			SetLooseMode(loose);
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
		}
		if (Mouse.IsOver(looseRect))
		{
			TooltipHandler.TipRegion(looseRect, "Asq_Template_LooseModeDesc".Translate() + "\n\n" + "Asq_Source_LooseModeFlatNote".Translate());
		}

		bool pawnPreview = pawnPreviewMode;
		Widgets.CheckboxLabeled(pawnPreviewRect, pawnPreviewLabel, ref pawnPreview);
		if (pawnPreview != pawnPreviewMode)
		{
			SetPawnPreviewMode(pawnPreview);
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
		}
		if (Mouse.IsOver(pawnPreviewRect))
		{
			TooltipHandler.TipRegion(pawnPreviewRect, "Asq_Template_PawnPreviewDesc".Translate());
		}
	}

	private void SetLooseMode(bool value)
	{
		looseMode = value;
		AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.looseTemplateMatching, value);
		// 扁平来源按基因集合覆盖口径匹配，不受宽松开关影响：当前选中扁平条目时不重置角色预览上下文，避免无谓重建。
		InvalidateCaches(resetPreview: selected == null || !selected.IsFlat);
		previewScroll = Vector2.zero;
	}

	private void SetQuickSelectMode(bool value)
	{
		quickSelectMode = value;
		AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.quickTemplateSelect, value);
	}

	private void SetPawnPreviewMode(bool value)
	{
		pawnPreviewMode = value;
		AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.templatePawnPreview, value);
		ResetPawnPreviewView();
	}

	/// <summary>选中的模板项变化时：重置右侧模板内容滚动，并重置角色预览区的滚动/悬停/上下文。</summary>
	private void OnSelectedTemplateChanged()
	{
		previewScroll = Vector2.zero;
		saveDiff = null;
		saveDiffTarget = null;
		ResetPawnPreviewView();
	}

	private void ResetPawnPreviewView()
	{
		previewState.PreviewScroll = Vector2.zero;
		previewState.HoveredGene = null;
		previewState.HoveredGeneNext = null;
		previewState.Cache.Invalidate();
		previewState.Appearance.Clear();
		templatePreviewContext = null;
		templatePreviewContextEntry = null;
		templatePreviewContextPawn = null;
	}

	private void ExportSelected()
	{
		if (selected == null || !selected.Source.CanExportToGlobal || selected.LocalTemplate == null)
		{
			return;
		}

		CustomXenogerm localTemplate = selected.LocalTemplate;
		string exportName = (selected.Name ?? string.Empty).Trim();
		if (exportName.Length == 0)
		{
			Messages.Message("Asq_PickerSave_NameEmpty".Translate(), MessageTypeDefOf.RejectInput, historical: false);
			return;
		}

		ExportedTemplate? existing = TemplateStore.FindGlobalByName(exportName);
		if (existing != null)
		{
			XenogermTemplateEntry existingEntry = TemplateLibrary.CreateGlobalEntry(existing)!;
			if (TemplateLibrary.SameStructureAndIcon(selected, existingEntry))
			{
				RebuildEntries(GeneSourceKeys.GlobalTemplate(existing));
				list.Scroll = Vector2.zero;
				previewScroll = Vector2.zero;
				Messages.Message(
					"Asq_Template_ExportIdentical".Translate(exportName.Named("NAME")),
					MessageTypeDefOf.PositiveEvent,
					historical: false);
				return;
			}
			Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
				"Asq_Template_ConfirmOverwriteGlobal".Translate(exportName.Named("NAME")),
				() => DoExportLocalToGlobal(localTemplate, existing),
				destructive: true));
			return;
		}
		DoExportLocalToGlobal(localTemplate, null);
	}

	private void DoExportLocalToGlobal(CustomXenogerm localTemplate, ExportedTemplate? overwrite)
	{
		if (!TemplateStore.ExportLocalToGlobal(localTemplate, overwrite, out ExportedTemplate? saved, out bool created, out string error) || saved == null)
		{
			Messages.Message(
				error.NullOrEmpty() ? "Asq_Template_ExportFailed".Translate() : error,
				MessageTypeDefOf.CautionInput,
				historical: false);
			return;
		}

		string exportedName = (localTemplate.name ?? string.Empty).Trim();
		string key = GeneSourceKeys.GlobalTemplate(saved);
		RebuildEntries(key);
		list.Scroll = Vector2.zero;
		previewScroll = Vector2.zero;
		Messages.Message(
			(created ? "Asq_Template_Exported" : "Asq_Template_ExportUpdated").Translate(exportedName.Named("NAME")),
			MessageTypeDefOf.PositiveEvent,
			historical: false);
	}

	/// <summary>
	/// 全局模板 → 本存档模板：显式复制动作，保持选择器打开并切换到新本地条目。
	/// 先按当前环境解析 RawGenes 并提示会丢弃的缺失基因，再处理本地同名冲突。
	/// </summary>
	private void SaveSelectedGlobalToLocal()
	{
		if (selected == null || !selected.IsGlobal || selected.GlobalTemplate == null || selected.Packs.Count == 0)
		{
			return;
		}

		CustomXenogerm candidate = TemplateLibrary.BuildLocalTemplate(selected, out TemplateImportReport report);
		string name = (candidate.name ?? string.Empty).Trim();
		candidate.name = name;
		if (name.Length == 0)
		{
			Messages.Message("Asq_PickerSave_NameEmpty".Translate(), MessageTypeDefOf.RejectInput, historical: false);
			return;
		}
		if (candidate.genesets.Count == 0)
		{
			Messages.Message("Asq_Template_ImportNoGenes".Translate(), MessageTypeDefOf.RejectInput, historical: false);
			return;
		}

		CustomXenogerm? existingLocal = TemplateStore.FindLocalByName(name);
		bool canCompareIdentical = !report.HasLoss;
		if (canCompareIdentical)
		{
			for (int i = 0; i < selected.Packs.Count; i++)
			{
				if (selected.Packs[i].Label.NullOrEmpty())
				{
					canCompareIdentical = false;
					break;
				}
			}
		}
		if (existingLocal != null && canCompareIdentical)
		{
			XenogermTemplateEntry importedView = TemplateLibrary.CreateLocalEntry(candidate);
			XenogermTemplateEntry existingView = TemplateLibrary.CreateLocalEntry(existingLocal);
			if (TemplateLibrary.SameStructureAndIcon(importedView, existingView))
			{
				SelectEntryAfterTemplateWrite(GeneSourceKeys.LocalTemplate(name));
				Messages.Message(
					"Asq_Template_ImportAlreadyExists".Translate(name.Named("NAME")),
					MessageTypeDefOf.NeutralEvent,
					historical: false);
				return;
			}
		}

		void ContinueAfterMissing()
		{
			if (existingLocal != null)
			{
				Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
					"Asq_Template_ConfirmReplaceLocal".Translate(name.Named("NAME")),
					() => DoImportGlobalToLocal(candidate),
					destructive: true));
				return;
			}
			DoImportGlobalToLocal(candidate);
		}

		if (report.HasLoss)
		{
			List<string> names = new List<string>();
			for (int i = 0; i < report.DroppedDefNames.Count; i++)
			{
				names.Add(TemplateLibrary.FormatGeneName(report.DroppedDefNames[i]));
			}
			names.Sort(StringComparer.OrdinalIgnoreCase);
			Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
				"Asq_Template_ImportMissingGenes".Translate(string.Join(", ", names)),
				ContinueAfterMissing,
				destructive: true));
			return;
		}
		ContinueAfterMissing();
	}

	private void DoImportGlobalToLocal(CustomXenogerm candidate)
	{
		string name = candidate.name ?? string.Empty;
		bool replaced = TemplateStore.FindLocalByName(name) != null;
		if (!TemplateStore.AddOrReplaceLocal(candidate, out string error))
		{
			Messages.Message(
				error.NullOrEmpty() ? "Asq_Source_SaveTemplateFailed".Translate() : error,
				MessageTypeDefOf.RejectInput,
				historical: false);
			return;
		}
		string messageKey = replaced ? "Asq_Template_ImportedReplaced" : "Asq_Template_Imported";
		Messages.Message(messageKey.Translate(name.Named("NAME")), MessageTypeDefOf.PositiveEvent, historical: false);
		SelectEntryAfterTemplateWrite(GeneSourceKeys.LocalTemplate(name));
	}

	private void SelectEntryAfterTemplateWrite(string stableKey)
	{
		if (filter == SourceFilter.Xenotype)
		{
			filter = SourceFilter.Template;
		}
		if (list.Search.filter.Active)
		{
			list.Search.Reset();
		}
		RebuildEntries(stableKey);
		list.Scroll = Vector2.zero;
		previewScroll = Vector2.zero;
	}

	private void OpenConvertToXenotypeDialog()
	{
		if (selected == null || !selected.Source.CanConvertToXenotype || selected.Packs.Count == 0)
		{
			return;
		}
		Find.WindowStack.Add(new Dialog_ConvertTemplateToXenotype(selected, OnConvertedToXenotype));
	}

	private void OnConvertedToXenotype(string? stableKey)
	{
		if (filter == SourceFilter.Template)
		{
			filter = SourceFilter.Xenotype;
		}
		list.Search.Reset();
		RebuildEntries(stableKey);
		list.Scroll = Vector2.zero;
	}

	private void OpenSaveAsTemplateDialog()
	{
		if (selected == null || !selected.Source.CanSaveAsTemplate || selected.CustomXenotype == null)
		{
			return;
		}
		Find.WindowStack.Add(new Dialog_SaveXenotypeAsTemplate(selected.CustomXenotype, OnSavedAsTemplate));
	}

	/// <summary>本存档自定义异种型 / 异种型定义 → 自定义异种型文件（.xtp）；只写磁盘文件，不改存档列表。</summary>
	private void OpenSaveToFileDialog()
	{
		if (selected == null)
		{
			return;
		}
		TemplateToXenotypePlan? plan = null;
		bool initialInheritable = false;
		if (selected.Kind == GeneSourceKind.SaveCustomXenotype && selected.CustomXenotype != null)
		{
			CustomXenotype custom = selected.CustomXenotype;
			plan = XenogermXenotypeConversion.BuildFlatXenotypePlan(custom.genes, custom.name, custom.IconDef, description: XdCompat.GetStoredDescription(selected.Source));
			initialInheritable = custom.inheritable;
		}
		else if (selected.Kind == GeneSourceKind.XenotypeDef && selected.XenotypeDef != null)
		{
			XenotypeDef def = selected.XenotypeDef;
			plan = XenogermXenotypeConversion.BuildFlatXenotypePlan(def.genes, def.label.NullOrEmpty() ? def.defName : def.label, null, XenotypeDefMissingGenes.GetMissing(def.genes));
			initialInheritable = def.inheritable;
		}
		if (plan == null)
		{
			return;
		}
		Find.WindowStack.Add(new Dialog_ConvertTemplateToXenotype(
			plan,
			"Asq_Source_SaveToFileTitle",
			"Asq_Source_ConvertSubtitle".Translate(selected.Name),
			initialInheritable,
			OnConvertedToXenotype));
	}

	private void OnSavedAsTemplate(string? stableKey)
	{
		if (filter == SourceFilter.Xenotype)
		{
			filter = SourceFilter.Template;
		}
		list.Search.Reset();
		RebuildEntries(stableKey);
		list.Scroll = Vector2.zero;
	}

	private void OpenRenameDialog(XenogermTemplateEntry entry)
	{
		if (entry.Source is CustomXenotypeSource customSource)
		{
			if (customSource.IsFromSaveDatabase)
			{
				Messages.Message("Asq_Source_XenotypeSaveOnlyReadOnly".Translate(), MessageTypeDefOf.RejectInput, historical: false);
				return;
			}
			// 与原版异种型编辑器（GeneCreationDialogBase 的 ValidSymbolRegex，最长 40）保持一致的名称字符限制。
			Find.WindowStack.Add(new Dialog_RenameXenogermTemplate(
				customSource.Name,
				newName => TryRenameCustomXenotype(entry, newName),
				maxNameLength: XenogermXenotypeConversion.MaxNameLength));
			return;
		}
		string? currentName = entry.IsGlobal
			? entry.GlobalTemplate?.name
			: entry.LocalTemplate?.name;
		if (currentName == null)
		{
			return;
		}
		Find.WindowStack.Add(new Dialog_RenameXenogermTemplate(currentName, newName => TryRenameTemplate(entry, newName)));
	}

	private bool TryRenameCustomXenotype(XenogermTemplateEntry entry, string newName)
	{
		if (entry.Source is not CustomXenotypeSource customSource)
		{
			return false;
		}
		if (!XenogermXenotypeConversion.TryRenameCustomXenotype(customSource.Custom, customSource.IsFromSaveDatabase, newName, out string? newStableKey, out string error))
		{
			if (!error.NullOrEmpty())
			{
				Messages.Message(error, MessageTypeDefOf.RejectInput, historical: false);
			}
			return false;
		}
		RebuildEntries(newStableKey);
		previewScroll = Vector2.zero;
		return true;
	}

	private bool TryRenameTemplate(XenogermTemplateEntry entry, string newName)
	{
		if (entry.IsGlobal)
		{
			ExportedTemplate? exported = entry.GlobalTemplate;
			if (exported == null)
			{
				return false;
			}
			if (!TemplateStore.RenameGlobal(exported, newName, out string globalError))
			{
				if (!globalError.NullOrEmpty())
				{
					Messages.Message(globalError, MessageTypeDefOf.RejectInput, historical: false);
				}
				return false;
			}
			// 名称参与搜索文本，就地改名后必须让该条目的搜索缓存失效，否则仍按旧名匹配。
			searchTextCache.Remove(entry);
			return true;
		}

		CustomXenogerm? local = entry.LocalTemplate;
		if (local == null)
		{
			return false;
		}
		if (!TemplateStore.RenameLocal(local, newName, out string error))
		{
			if (!error.NullOrEmpty())
			{
				Messages.Message(error, MessageTypeDefOf.RejectInput, historical: false);
			}
			return false;
		}
		searchTextCache.Remove(entry);
		return true;
	}

	private void GetTemplateTotals(XenogermTemplateEntry entry, out int complexity, out int metabolism, out int archites)
	{
		(int Complexity, int Metabolism, int Archites) totals = GetTemplateTotalsCached(entry);
		complexity = totals.Complexity;
		metabolism = totals.Metabolism;
		archites = totals.Archites;
	}

	private (int Complexity, int Metabolism, int Archites) GetTemplateTotalsCached(XenogermTemplateEntry entry)
	{
		if (pawnPreviewMode && TryGetSimulatedTotalsCached(entry, out var simulated))
		{
			return simulated;
		}
		if (totalsCache.TryGetValue(entry, out var cached))
		{
			return cached;
		}
		PreviewGeneRules.GetGeneListBiostats(CollectResolvedGenes(entry), out int complexity, out int metabolism, out int archites);
		totalsCache[entry] = (complexity, metabolism, archites);
		return totalsCache[entry];
	}

	/// <summary>条目各基因组里当前环境能解析出的基因并集（跨基因组去重）；模板与扁平来源统一用它算三属性。</summary>
	private static List<GeneDef> CollectResolvedGenes(XenogermTemplateEntry entry)
	{
		List<GeneDef> genes = new List<GeneDef>();
		HashSet<GeneDef> seen = new HashSet<GeneDef>();
		for (int p = 0; p < entry.Packs.Count; p++)
		{
			GeneSet? geneset = entry.Packs[p].Resolved;
			if (geneset == null)
			{
				continue;
			}
			List<GeneDef> list = geneset.GenesListForReading;
			for (int i = 0; i < list.Count; i++)
			{
				GeneDef? gene = list[i];
				if (gene != null && seen.Add(gene))
				{
					genes.Add(gene);
				}
			}
		}
		return genes;
	}

	/// <summary>
	/// 角色预览模式：按“把模板实际可载入的基因包植入当前预览角色”的模拟结果取三属性。
	/// 只会在列表实际绘制到该条目（或底部/预览需要选中条目）时按需调用，并按条目缓存轻量结果，
	/// 避免为全部模板同时构造完整模拟快照。
	/// </summary>
	private int GetSimulatedPawnFingerprintCached(Pawn pawn)
	{
		if (ReferenceEquals(simulatedFingerprintPawn, pawn) && simulatedFingerprintFrame == Time.frameCount)
		{
			return simulatedFingerprintValue;
		}
		int fingerprint = GenePreviewCache.GetPawnFingerprint(pawn);
		simulatedFingerprintPawn = pawn;
		simulatedFingerprintFrame = Time.frameCount;
		simulatedFingerprintValue = fingerprint;
		return fingerprint;
	}

	private bool TryGetSimulatedTotalsCached(XenogermTemplateEntry entry, out (int Complexity, int Metabolism, int Archites) totals)
	{
		totals = default;
		PreviewPawnSelection.EnsureSelected(owner);
		Pawn? pawn = PreviewPawnSelection.GetSelected(owner);
		if (pawn == null || !GeneAssemblerUtil.IsValidOnCurrentMap(pawn))
		{
			return false;
		}

		int fingerprint = GetSimulatedPawnFingerprintCached(pawn);
		if (simulatedTotalsPawn != pawn || simulatedTotalsPawnFingerprint != fingerprint || simulatedTotalsLoose != looseMode)
		{
			simulatedTotalsCache.Clear();
			simulatedTotalsPawn = pawn;
			simulatedTotalsPawnFingerprint = fingerprint;
			simulatedTotalsLoose = looseMode;
		}
		if (simulatedTotalsCache.TryGetValue(entry, out totals))
		{
			return true;
		}

		TemplateMatch match = GetMatch(entry);
		List<GeneDef> genes = CollectTemplatePreviewGenes(match);
		if (genes.Count == 0)
		{
			// 当前基因库凑不出任何可载入基因时模拟相当于空操作，回退到模板自身三属性。
			return false;
		}

		GeneSimulationResult sim = MetabolicCalculator.Simulate(pawn, genes, emptySelectionClearsXenogenes: false);
		// 口径与主预览摘要 / 汇总面板一致：排除被抑制的 AG / BS 基因后再累加复杂度 / 胶囊。
		PreviewGeneRules.GetGeneListBiostats(sim.ActiveXenogermGenes(), out int complexity, out _, out int archites);
		totals = (complexity, sim.FinalMetabolism, archites);
		simulatedTotalsCache[entry] = totals;
		return true;
	}

	private bool DrawSourceList(Rect rect, int architeStock)
	{
		bool loadRequested = false;
		GeneEntryListSkin<XenogermTemplateEntry> skin = new GeneEntryListSkin<XenogermTemplateEntry>
		{
			BuildRow = entry => BuildEntryRowPresentation(entry, architeStock),
			IsSelected = entry => entry == selected,
			OnClick = entry =>
			{
				selected = entry;
				OnSelectedTemplateChanged();
				SoundDefOf.Tick_High.PlayOneShotOnCamera();
				if (!SaveMode && quickSelectMode)
				{
					loadRequested = true;
					return true;
				}
				return false;
			},
			OnHoverSelect = entry =>
			{
				if (!SaveMode && quickSelectMode && entry != selected)
				{
					selected = entry;
					OnSelectedTemplateChanged();
				}
			},
			OnSearchChanged = OnSearchChanged,
			OnClearSearch = () =>
			{
				filter = SourceFilter.All;
				RebuildRows(null);
			},
			DrawFilters = SaveMode ? DrawSaveScopeRow : DrawSourceFilterRow,
			DrawBelowSearch = SaveMode ? DrawSaveNewTargetRow : null,
			EmptyTextKey = SaveMode ? (saveGlobal ? "Asq_PickerSave_NoExistingGlobal" : "Asq_PickerSave_NoExisting") : null
		};
		bool stop = list.Draw(rect, skin);
		return stop && loadRequested;
	}

	/// <summary>保存模式的两段作用域切换：同时控制“保存为新模板”目标与可更新的模板列表。</summary>
	private void DrawSaveScopeRow(Rect filterRow)
	{
		float filterWidth = Mathf.Max(40f, (filterRow.width - 4f) / 2f);
		if (DrawSourceFilterButton(new Rect(filterRow.xMin, filterRow.yMin, filterWidth, FilterButtonHeight), "Asq_PickerSave_ScopeLocal".Translate(), !saveGlobal))
		{
			SetSaveScope(false);
		}
		if (DrawSourceFilterButton(new Rect(filterRow.xMin + filterWidth + 4f, filterRow.yMin, filterWidth, FilterButtonHeight), "Asq_PickerSave_ScopeGlobal".Translate(), saveGlobal))
		{
			SetSaveScope(true);
		}
	}

	/// <summary>三段来源筛选：与主界面工具栏筛选按钮同样的 ButtonText + 选中描边样式。</summary>
	private void DrawSourceFilterRow(Rect filterRow)
	{
		float filterWidth = Mathf.Max(40f, (filterRow.width - 8f) / 3f);
		if (DrawSourceFilterButton(new Rect(filterRow.xMin, filterRow.yMin, filterWidth, FilterButtonHeight), "Asq_Source_FilterAll".Translate(), filter == SourceFilter.All))
		{
			SetFilter(SourceFilter.All);
		}
		if (DrawSourceFilterButton(new Rect(filterRow.xMin + filterWidth + 4f, filterRow.yMin, filterWidth, FilterButtonHeight), "Asq_Source_FilterTemplate".Translate(), filter == SourceFilter.Template))
		{
			SetFilter(SourceFilter.Template);
		}
		if (DrawSourceFilterButton(new Rect(filterRow.xMin + (filterWidth + 4f) * 2f, filterRow.yMin, filterWidth, FilterButtonHeight), "Asq_Source_FilterXenotype".Translate(), filter == SourceFilter.Xenotype))
		{
			SetFilter(SourceFilter.Xenotype);
		}
	}

	/// <summary>保存模式：搜索框下方固定“保存为新模板”入口，返回占用高度。</summary>
	private float DrawSaveNewTargetRow(Rect area)
	{
		DrawSaveNewTargetCard(new Rect(area.xMin, area.yMin, area.width, SaveNewCardHeight));
		return SaveNewCardHeight;
	}

	/// <summary>保存模式的“保存为新模板”入口卡片：选中（selected == null）时高亮。</summary>
	private void DrawSaveNewTargetCard(Rect rect)
	{
		bool isSelected = selected == null;
		Widgets.DrawOptionBackground(rect, isSelected);
		XenotypeIconDef iconDef = GeneAssemblerDialogAccess.GetIconDef(owner) ?? XenotypeIconDefOf.Basic;
		Rect iconRect = new Rect(rect.xMin + 5f, rect.yMin + (rect.height - 28f) / 2f, 28f, 28f);
		Color oldColor = GUI.color;
		GUI.color = XenotypeDef.IconColor;
		GUI.DrawTexture(iconRect, iconDef.Icon ?? BaseContent.BadTex);
		GUI.color = oldColor;

		float textLeft = iconRect.xMax + 6f;
		float textWidth = Mathf.Max(20f, rect.xMax - 6f - textLeft);
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		Widgets.Label(new Rect(textLeft, rect.yMin + 4f, textWidth, 20f), "Asq_PickerSave_NewTarget".Translate().Truncate(textWidth));
		Text.Font = GameFont.Tiny;
		Widgets.Label(new Rect(textLeft, rect.yMin + 23f, textWidth, 16f), "Asq_PickerSave_NewTargetSub".Translate(draftGeneSets.Count).Truncate(textWidth));
		Text.Font = GameFont.Small;

		if (Mouse.IsOver(rect))
		{
			TooltipHandler.TipRegion(rect, "Asq_PickerSave_NewTargetDesc".Translate());
		}
		if (Widgets.ButtonInvisible(rect) && selected != null)
		{
			selected = null;
			OnSelectedTemplateChanged();
			SoundDefOf.Tick_High.PlayOneShotOnCamera();
		}
	}

	private void OnSearchChanged()
	{
		RebuildRows(null);
		list.Scroll = Vector2.zero;
	}

	private void SetFilter(SourceFilter newFilter)
	{
		if (filter == newFilter)
		{
			return;
		}
		filter = newFilter;
		RebuildRows(null);
		list.Scroll = Vector2.zero;
	}

	private static bool DrawSourceFilterButton(Rect rect, string label, bool active)
	{
		return PickerLayout.DrawFilterButton(rect, label, active);
	}

	private static string GetXenotypeDefTooltip(XenotypeDef def)
	{
		string text = def.LabelCap.Colorize(ColoredText.TipSectionTitleColor);
		string desc = def.descriptionShort.NullOrEmpty() ? def.description : def.descriptionShort;
		if (!desc.NullOrEmpty())
		{
			text += "\n\n" + desc;
		}
		return text;
	}

	/// <summary>为共用列表构造单个模板来源条目的行展示数据。</summary>
	private GeneEntryRowPresentation BuildEntryRowPresentation(XenogermTemplateEntry entry, int architeStock)
	{
		(int Complexity, int Metabolism, int Archites) totals = GetTemplateTotalsCached(entry);
		TemplateMatch match = GetMatch(entry);
		int missingCount;
		string sub;
		if (entry.IsFlat)
		{
			TemplateCoverage? coverage = match.Coverage;
			int required = (coverage?.Required.Count ?? entry.RequiredGenes.Count) + entry.MissingDefNames.Count;
			int covered = coverage?.Covered.Count ?? 0;
			missingCount = Mathf.Max(0, required - covered);
			sub = "Asq_Source_EntryGeneCount".Translate(required, GeneSourceCatalog.GetEntryTag(entry.Source)).ToString();
		}
		else if (match.Loose)
		{
			TemplateCoverage? coverage = match.Coverage;
			int required = coverage?.Required.Count ?? 0;
			int covered = coverage?.Covered.Count ?? 0;
			missingCount = Mathf.Max(0, required - covered);
			sub = "Asq_Template_LooseSummary".Translate(covered, required);
		}
		else
		{
			int available = 0;
			for (int j = 0; j < match.StrictPacks.Count; j++)
			{
				if (match.StrictPacks[j] != null)
				{
					available++;
				}
			}
			int total = entry.Packs.Count;
			missingCount = Mathf.Max(0, total - available);
			sub = "Asq_Template_EntrySummary".Translate(total, available);
		}
		if (entry.IsGlobal)
		{
			sub += " · " + "Asq_Template_GlobalTag".Translate();
		}
		if (missingCount > 0)
		{
			sub += " · " + "Asq_Template_EntryMissing".Translate(missingCount);
		}

		bool showDelete = entry.Source.CanDelete && !SaveMode;
		bool showRename = entry.Source.CanRename && !SaveMode;
		List<TemplateGeneIcon> icons = GetTemplateGeneIcons(entry);
		GeneEntryRowPresentation p = new GeneEntryRowPresentation
		{
			Icon = entry.Icon ?? BaseContent.BadTex,
			Name = entry.Name.NullOrEmpty() ? "?" : entry.Name,
			SubText = sub,
			SubTextColor = missingCount > 0 ? GeneAssemblerDrawUtil.WarnColor : GeneAssemblerDrawUtil.SubtleGray,
			GeneIconCount = icons.Count,
			GetGeneIcon = i => icons[i].Gene,
			IsGeneDimmed = i => !IsGeneAvailable(match, icons[i].PackIndex, icons[i].Gene, out _),
			GetGeneTooltip = i =>
			{
				TemplateGeneIcon item = icons[i];
				bool available = IsGeneAvailable(match, item.PackIndex, item.Gene, out Genepack? provider);
				return AssemblerTooltipUtil.BuildTemplateGeneTooltip(item.Gene, available, provider?.Label);
			},
			Complexity = totals.Complexity,
			Metabolism = totals.Metabolism,
			Archites = totals.Archites,
			// 殖民地超凡胶囊不足以支撑该条目时，在超凡属性行底部加一层半透明橙色高光提醒。
			// VCT 超凡植入体开启后装配器不再消耗超凡胶囊，不显示库存不足提醒。
			HighlightArchitesInsufficient = !VctArchiteCompat.IsEnabled && totals.Archites > 0 && architeStock < totals.Archites,
			DeleteTooltipKey = entry.Source is CustomXenotypeSource ? "DeleteThisXenotype" : "DeleteThisXenogerm"
		};
		if (showDelete)
		{
			p.DeleteAction = () => ConfirmDeleteTemplate(entry);
		}
		if (showRename)
		{
			p.RenameAction = () =>
			{
				selected = entry;
				OnSelectedTemplateChanged();
				OpenRenameDialog(entry);
				SoundDefOf.Tick_High.PlayOneShotOnCamera();
			};
		}
		if (entry.Kind == GeneSourceKind.XenotypeDef && entry.XenotypeDef != null)
		{
			string defTip = GetXenotypeDefTooltip(entry.XenotypeDef);
			p.IconTooltip = defTip;
			p.NameTooltip = defTip;
		}
		else if (entry.Source is CustomXenotypeSource customSource)
		{
			// 图标与名字都显示来源（本存档只读列表 / 磁盘 .xtp 文件），让玩家明白为何有些条目没有改名/删除图标。
			string tip = customSource.OriginTooltipKey.Translate();
			p.IconTooltip = tip;
			p.NameTooltip = tip;
		}
		return p;
	}

	/// <summary>
	/// 列表行内的基因小图标顺序：跨基因组去重后按展示优先级排序。
	/// 超凡基因（biostatArc &gt; 0）优先且最多占前 4 位；其余按超凡胶囊数、复杂度从高到低排序。
	/// </summary>
	private List<TemplateGeneIcon> GetTemplateGeneIcons(XenogermTemplateEntry entry)
	{
		if (geneIconCache.TryGetValue(entry, out List<TemplateGeneIcon>? cached))
		{
			return cached;
		}
		List<TemplateGeneIcon> icons = new List<TemplateGeneIcon>();
		HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
		for (int p = 0; p < entry.Packs.Count; p++)
		{
			GeneSet? geneset = entry.Packs[p].Resolved;
			if (geneset == null)
			{
				continue;
			}
			List<GeneDef> genes = geneset.GenesListForReading;
			for (int i = 0; i < genes.Count; i++)
			{
				GeneDef? gene = genes[i];
				if (gene != null && seen.Add(gene.defName))
				{
					icons.Add(new TemplateGeneIcon(gene, p));
				}
			}
		}

		icons.Sort((a, b) => GeneRowIconOrder.Compare(a.Gene, b.Gene));
		// 只让前 4 个超凡基因占据优先位置，多出的超凡基因排到非超凡基因之后，避免挤掉普通基因。
		GeneRowIconOrder.CapPriorityArchites(icons, item => item.Gene);

		geneIconCache[entry] = icons;
		return icons;
	}

	private static bool IsGeneAvailable(TemplateMatch match, int packIndex, GeneDef gene, out Genepack? provider)
	{
		if (!match.Loose)
		{
			provider = packIndex >= 0 && packIndex < match.StrictPacks.Count ? match.StrictPacks[packIndex] : null;
			return provider != null;
		}
		TemplateCoverage? coverage = match.Coverage;
		if (coverage != null && coverage.Covered.Contains(gene.defName))
		{
			coverage.Provider.TryGetValue(gene.defName, out provider);
			return true;
		}
		provider = null;
		return false;
	}

	private PreviewAction DrawTemplatePreview(Rect rect, XenogermTemplateEntry entry, TemplateMatch match)
	{
		PreviewAction action = PreviewAction.None;
		Widgets.DrawMenuSection(rect);
		Rect inner = rect.ContractedBy(6f);
		float y = inner.yMin;

		Rect iconRect = new Rect(inner.xMin, y, 44f, 44f);
		Color oldColor = GUI.color;
		GUI.color = XenotypeDef.IconColor;
		GUI.DrawTexture(iconRect, entry.Icon ?? BaseContent.BadTex);
		GUI.color = oldColor;

		Text.Font = GameFont.Small;
		float headerRight = inner.xMax;

		// 右栏操作按钮：导出（本存档模板）/ 保存到本存档（全局模板）在最右，
		// 其后依次向左排“转为异种型…”（模板）与“存为模板 / 保存到文件”（异种型）。
		Rect exportRect = default;
		if (entry.Source.CanExportToGlobal && entry.Packs.Count > 0)
		{
			string exportLabel = "Asq_Template_Export".Translate();
			float exportWidth = Mathf.Max(86f, Text.CalcSize(exportLabel).x + 20f);
			exportRect = new Rect(headerRight - exportWidth, y + 9f, exportWidth, 26f);
			headerRight = exportRect.xMin - 6f;
		}
		// 全局模板 → 本存档模板：显式复制动作（载入本身不写库）。
		Rect saveToLocalRect = default;
		if (entry.IsGlobal && entry.Packs.Count > 0)
		{
			string saveLocalLabel = "Asq_Source_SaveToLocal".Translate();
			float saveLocalWidth = Mathf.Max(86f, Text.CalcSize(saveLocalLabel).x + 20f);
			saveToLocalRect = new Rect(headerRight - saveLocalWidth, y + 9f, saveLocalWidth, 26f);
			headerRight = saveToLocalRect.xMin - 6f;
		}
		Rect convertRect = default;
		if (entry.Source.CanConvertToXenotype && entry.Packs.Count > 0)
		{
			string convertLabel = "Asq_Source_ConvertToXenotype".Translate();
			float convertWidth = Mathf.Max(86f, Text.CalcSize(convertLabel).x + 20f);
			convertRect = new Rect(headerRight - convertWidth, y + 9f, convertWidth, 26f);
			headerRight = convertRect.xMin - 6f;
		}
		Rect saveTemplateRect = default;
		if (entry.Source.CanSaveAsTemplate && entry.Packs.Count > 0)
		{
			string saveLabel = "Asq_Source_SaveAsTemplate".Translate();
			float saveWidth = Mathf.Max(86f, Text.CalcSize(saveLabel).x + 20f);
			saveTemplateRect = new Rect(headerRight - saveWidth, y + 9f, saveWidth, 26f);
			headerRight = saveTemplateRect.xMin - 6f;
		}
		// 本存档自定义异种型 / 异种型定义：保存到文件（.xtp）。
		Rect saveFileRect = default;
		if ((entry.Kind == GeneSourceKind.SaveCustomXenotype || entry.Kind == GeneSourceKind.XenotypeDef) && entry.Packs.Count > 0)
		{
			string saveFileLabel = "Asq_Source_SaveToFile".Translate();
			float saveFileWidth = Mathf.Max(86f, Text.CalcSize(saveFileLabel).x + 20f);
			saveFileRect = new Rect(headerRight - saveFileWidth, y + 9f, saveFileWidth, 26f);
			headerRight = saveFileRect.xMin - 6f;
		}

		float textWidth = Mathf.Max(80f, headerRight - (iconRect.xMax + 8f));
		Text.Font = GameFont.Medium;
		string entryName = entry.Name.NullOrEmpty() ? "?" : entry.Name;
		Rect nameRect = new Rect(iconRect.xMax + 8f, y - 2f, textWidth, 26f);
		Widgets.Label(nameRect, entryName.Truncate(textWidth));
		Text.Font = GameFont.Small;

		string status;
		bool ok;
		string? statusTip = null;
		if (entry.IsFlat)
		{
			TemplateCoverage? coverage = match.Coverage;
			int resolvedRequired = coverage?.Required.Count ?? entry.RequiredGenes.Count;
			int covered = coverage?.Covered.Count ?? 0;
			int missingDefCount = entry.MissingDefNames.Count;
			int required = resolvedRequired + missingDefCount;
			int missing = Mathf.Max(0, required - covered);
			ok = required > 0 && missing == 0;
			status = resolvedRequired == 0 && missingDefCount > 0
				? "Asq_Source_StatusAllDefsMissing".Translate(missingDefCount)
				: ok
					? "Asq_Source_StatusAllAvailable".Translate(required)
					: "Asq_Source_StatusPartial".Translate(covered, required, missing);
			if (missing > 0 && coverage != null)
			{
				List<string> missingNames = new List<string>();
				foreach (string defName in coverage.Required)
				{
					if (!coverage.Covered.Contains(defName))
					{
						missingNames.Add(TemplateLibrary.FormatGeneName(defName));
					}
				}
				missingNames.Sort(StringComparer.OrdinalIgnoreCase);
				statusTip = "Asq_Source_MissingGenesTip".Translate(string.Join(", ", missingNames));
			}
		}
		else if (match.Loose)
		{
			TemplateCoverage? coverage = match.Coverage;
			int required = coverage?.Required.Count ?? 0;
			int covered = coverage?.Covered.Count ?? 0;
			int missing = Mathf.Max(0, required - covered);
			ok = required > 0 && missing == 0;
			status = ok
				? "Asq_Template_LooseAllAvailable".Translate(required)
				: "Asq_Template_LoosePartialAvailable".Translate(covered, required, missing);
		}
		else
		{
			int available = 0;
			for (int i = 0; i < match.StrictPacks.Count; i++)
			{
				if (match.StrictPacks[i] != null)
				{
					available++;
				}
			}
			int total = entry.Packs.Count;
			ok = total > 0 && available >= total;
			status = ok
				? "Asq_Template_AllAvailable".Translate(total)
				: "Asq_Template_PartialAvailable".Translate(available, total);
		}

		Color old = GUI.color;
		GUI.color = ok ? GeneAssemblerDrawUtil.OkColor : GeneAssemblerDrawUtil.WarnColor;
		Rect statusRect = new Rect(iconRect.xMax + 8f, y + 22f, textWidth, 20f);
		Widgets.Label(statusRect, status.Truncate(textWidth));
		GUI.color = old;
		if (Mouse.IsOver(statusRect))
		{
			if (entry.MissingDefNames.Count > 0)
			{
				string names = string.Join(", ", entry.MissingDefNames.Select(TemplateLibrary.FormatGeneName));
				TooltipHandler.TipRegion(statusRect, "Asq_Template_ExportMissingTip".Translate(names));
			}
			else if (!statusTip.NullOrEmpty())
			{
				TooltipHandler.TipRegion(statusRect, statusTip);
			}
		}

		// 异种型定义/自定义异种型：图标与名称悬停显示说明或来源痕迹（仅文件/仅存档/两者皆有）。
		if (entry.Kind == GeneSourceKind.XenotypeDef && entry.XenotypeDef != null)
		{
			string defTip = GetXenotypeDefTooltip(entry.XenotypeDef);
			if (Mouse.IsOver(iconRect))
			{
				TooltipHandler.TipRegion(iconRect, defTip);
			}
			if (Mouse.IsOver(nameRect))
			{
				TooltipHandler.TipRegion(nameRect, defTip);
			}
		}
		else if (entry.Source is CustomXenotypeSource customSource)
		{
			if (Mouse.IsOver(iconRect))
			{
				TooltipHandler.TipRegion(iconRect, customSource.OriginTooltipKey.Translate());
			}
			else if (Mouse.IsOver(nameRect))
			{
				TooltipHandler.TipRegion(nameRect, customSource.OriginTooltipKey.Translate());
			}
		}

		if (exportRect != default)
		{
			if (Widgets.ButtonText(exportRect, "Asq_Template_Export".Translate()))
			{
				action = PreviewAction.Export;
			}
			if (Mouse.IsOver(exportRect))
			{
				TooltipHandler.TipRegion(exportRect, "Asq_Template_ExportTooltip".Translate());
			}
		}
		if (saveToLocalRect != default)
		{
			if (Widgets.ButtonText(saveToLocalRect, "Asq_Source_SaveToLocal".Translate()))
			{
				action = PreviewAction.SaveToLocal;
			}
			if (Mouse.IsOver(saveToLocalRect))
			{
				TooltipHandler.TipRegion(saveToLocalRect, "Asq_Source_SaveToLocalTooltip".Translate());
			}
		}
		if (convertRect != default)
		{
			if (Widgets.ButtonText(convertRect, "Asq_Source_ConvertToXenotype".Translate()))
			{
				action = PreviewAction.ConvertToXenotype;
			}
			if (Mouse.IsOver(convertRect))
			{
				TooltipHandler.TipRegion(convertRect, "Asq_Source_ConvertToXenotypeTooltip".Translate());
			}
		}
		if (saveTemplateRect != default)
		{
			if (Widgets.ButtonText(saveTemplateRect, "Asq_Source_SaveAsTemplate".Translate()))
			{
				action = PreviewAction.SaveAsTemplate;
			}
			if (Mouse.IsOver(saveTemplateRect))
			{
				TooltipHandler.TipRegion(saveTemplateRect, "Asq_Source_SaveAsTemplateTooltip".Translate());
			}
		}
		if (saveFileRect != default)
		{
			if (Widgets.ButtonText(saveFileRect, "Asq_Source_SaveToFile".Translate()))
			{
				action = PreviewAction.SaveToFile;
			}
			if (Mouse.IsOver(saveFileRect))
			{
				TooltipHandler.TipRegion(saveFileRect, "Asq_Source_SaveToFileTooltip".Translate());
			}
		}
		y += 50f;

		// 存在当前环境解析不到的基因定义时，在右侧面板顶部直接提示，避免只看图标/悬停提示才能发现丢失。
		y += DrawMissingDefsNotice(inner.xMin, y, inner.width, entry);
		// Xenotype Descriptions 兼容：预览显示模板的自定义简介（没有时回退自动简介），过长时悬停看全文。
		y += DescriptionBox.Draw(inner.xMin, y, inner.width, GetEntryDisplayDescription(entry));

		if (pawnPreviewMode)
		{
			Rect pawnPreviewRect = new Rect(inner.xMin, y, inner.width, Mathf.Max(40f, inner.yMax - y));
			DrawTemplatePawnPreview(pawnPreviewRect, entry, match);
			return action;
		}

		if (entry.IsFlat)
		{
			Rect flatRect = new Rect(inner.xMin, y, inner.width, Mathf.Max(40f, inner.yMax - y));
			if (entry.Packs.Count == 0 && entry.MissingDefNames.Count > 0)
			{
				GeneAssemblerDrawUtil.DrawCenteredMessage(flatRect, "Asq_Source_AllDefsMissingTitle".Translate(), "Asq_Source_AllDefsMissingDesc".Translate());
				return action;
			}
			DrawFlatGeneFlow(flatRect, entry, match);
			return action;
		}

		Rect scrollRect = new Rect(inner.xMin, y, inner.width, Mathf.Max(40f, inner.yMax - y));
		DrawTemplatePackFlow(scrollRect, entry, match);
		return action;
	}

	/// <summary>右侧面板顶部的缺失基因定义提示条；无缺失时返回 0，否则返回占用高度（含底部间距）。</summary>
	private static float DrawMissingDefsNotice(float x, float y, float width, XenogermTemplateEntry entry)
	{
		int missingCount = entry.MissingDefNames.Count;
		if (missingCount == 0)
		{
			return 0f;
		}

		const float Padding = 5f;
		const float Height = 24f;
		float textWidth = Mathf.Max(20f, width - Padding * 2f);
		string text = "Asq_Template_MissingDefsNotice".Translate(missingCount);
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		bool oldWordWrap = Text.WordWrap;
		Rect banner = new Rect(x, y, width, Height);
		try
		{
			Widgets.DrawBoxSolid(banner, new Color(0.40f, 0.10f, 0.10f, 0.30f));
			GUI.color = GeneAssemblerDrawUtil.FailColor;
			Widgets.DrawBox(banner, 1);
			Text.Font = GameFont.Small;
			Text.Anchor = TextAnchor.MiddleLeft;
			Text.WordWrap = false;
			Widgets.Label(new Rect(banner.x + Padding, banner.y, textWidth, banner.height), text.Truncate(textWidth));
		}
		finally
		{
			GUI.color = oldColor;
			Text.WordWrap = oldWordWrap;
			Text.Anchor = oldAnchor;
			Text.Font = oldFont;
		}
		return Height + 4f;
	}

	/// <summary>按迷你基因组块方块流绘制模板基因组（支持纵向滚动）；载入预览与保存预览共用。</summary>
	private void DrawTemplatePackFlow(Rect scrollRect, XenogermTemplateEntry entry, TemplateMatch match)
	{
		float contentWidth = scrollRect.width;
		float totalHeight = MeasureTemplateFlow(entry, contentWidth);
		if (totalHeight > scrollRect.height)
		{
			// 需要纵向滚动条时预留其宽度，避免内容被滚动条遮住或出现横向滚动条。
			contentWidth = Mathf.Max(120f, scrollRect.width - ScrollBarWidth);
			totalHeight = MeasureTemplateFlow(entry, contentWidth);
		}

		GUI.BeginGroup(scrollRect);
		try
		{
			Rect outRect = scrollRect.AtZero();
			Rect viewRect = new Rect(0f, 0f, contentWidth, totalHeight);
			ModScrollView.Begin(outRect, ref previewScroll, viewRect);
			Rect containingRect = new Rect(0f, previewScroll.y, contentWidth, outRect.height);

			float usableWidth = Mathf.Max(20f, contentWidth - PackFlowPadding * 2f);
			float flowX = PackFlowPadding;
			float flowY = PackFlowPadding;
			for (int i = 0; i < entry.Packs.Count; i++)
			{
				TemplatePackView pack = entry.Packs[i];
				int slotCount = GetPackSlotCount(pack);
				int visible = GeneAssemblerDrawUtil.MiniPackVisibleGenes(slotCount, usableWidth);
				if (visible <= 0)
				{
					continue;
				}
				Rect tileRect = GeneAssemblerDrawUtil.PlaceMiniTile(
					GeneAssemblerDrawUtil.MiniPackWidth(visible), PackFlowPadding, usableWidth, ref flowX, ref flowY);
				if (tileRect.Overlaps(containingRect))
				{
					int tileState = GetTileState(entry, i, match);
					DrawTemplatePackTile(tileRect, i, pack, tileState, visible, match);
				}
			}
		}
		finally
		{
			ModScrollView.End();
			GUI.EndGroup();
		}
	}

	/// <summary>扁平来源（异种型）的迷你基因图标换行流总高度；不画基因包边框与分块。</summary>
	private static float MeasureFlatGeneFlow(XenogermTemplateEntry entry, float contentWidth)
	{
		float usableWidth = Mathf.Max(20f, contentWidth - PackFlowPadding * 2f);
		float size = GeneAssemblerDrawUtil.MiniPackActiveGeneSize;
		float step = size + GeneAssemblerDrawUtil.MiniPackGeneGap;
		float x = 0f;
		float y = 0f;
		bool any = false;
		for (int p = 0; p < entry.Packs.Count; p++)
		{
			GeneSet? geneset = entry.Packs[p].Resolved;
			if (geneset == null)
			{
				continue;
			}
			List<GeneDef> genes = geneset.GenesListForReading;
			for (int i = 0; i < genes.Count; i++)
			{
				if (genes[i] == null)
				{
					continue;
				}
				if (any && x + size > usableWidth + 0.01f)
				{
					x = 0f;
					y += step;
				}
				x += step;
				any = true;
			}
		}
		return PackFlowPadding * 2f + (any ? y + size : 0f);
	}

	/// <summary>扁平来源预览：同一套迷你基因块按基因顺序换行排列，不可用（当前基因库未覆盖）的基因灰暗显示。</summary>
	private void DrawFlatGeneFlow(Rect scrollRect, XenogermTemplateEntry entry, TemplateMatch match)
	{
		float contentWidth = scrollRect.width;
		float totalHeight = MeasureFlatGeneFlow(entry, contentWidth);
		if (totalHeight > scrollRect.height)
		{
			contentWidth = Mathf.Max(120f, scrollRect.width - ScrollBarWidth);
			totalHeight = MeasureFlatGeneFlow(entry, contentWidth);
		}

		GUI.BeginGroup(scrollRect);
		try
		{
			Rect outRect = scrollRect.AtZero();
			Rect viewRect = new Rect(0f, 0f, contentWidth, totalHeight);
			ModScrollView.Begin(outRect, ref previewScroll, viewRect);
			Rect containingRect = new Rect(0f, previewScroll.y, contentWidth, outRect.height);

			float usableWidth = Mathf.Max(20f, contentWidth - PackFlowPadding * 2f);
			float size = GeneAssemblerDrawUtil.MiniPackActiveGeneSize;
			float step = size + GeneAssemblerDrawUtil.MiniPackGeneGap;
			float flowX = 0f;
			float flowY = PackFlowPadding;
			bool any = false;
			for (int p = 0; p < entry.Packs.Count; p++)
			{
				GeneSet? geneset = entry.Packs[p].Resolved;
				if (geneset == null)
				{
					continue;
				}
				List<GeneDef> genes = geneset.GenesListForReading;
				for (int i = 0; i < genes.Count; i++)
				{
					GeneDef? gene = genes[i];
					if (gene == null)
					{
						continue;
					}
					if (any && flowX + size > usableWidth + 0.01f)
					{
						flowX = 0f;
						flowY += step;
					}
					Rect iconRect = new Rect(PackFlowPadding + flowX, flowY, size, size);
					flowX += step;
					any = true;
					if (!iconRect.Overlaps(containingRect))
					{
						continue;
					}
					bool covered = match.Coverage != null && match.Coverage.Covered.Contains(gene.defName);
					Genepack? provider = null;
					if (covered)
					{
						match.Coverage!.Provider.TryGetValue(gene.defName, out provider);
					}
					GeneAssemblerDrawUtil.DrawMiniGeneIcon(iconRect, gene, dimmed: !covered, conflictHighlight: false);
					if (Mouse.IsOver(iconRect))
					{
						Widgets.DrawLightHighlight(iconRect);
						TooltipHandler.TipRegion(iconRect, AssemblerTooltipUtil.BuildTemplateGeneTooltip(gene, covered, provider?.Label));
					}
				}
			}
		}
		finally
		{
			ModScrollView.End();
			GUI.EndGroup();
		}
	}

	private void DrawTemplatePawnPreview(Rect rect, XenogermTemplateEntry entry, TemplateMatch match)
	{
		GenePreviewContext context = GetTemplatePreviewContext(entry, match);
		if (context.Selection.AllGenes.Count == 0)
		{
			previewState.HoveredGene = null;
			previewState.HoveredGeneNext = null;
			Widgets.DrawMenuSection(rect);
			GeneAssemblerDrawUtil.DrawCenteredMessage(rect, "Asq_Template_PreviewUnavailable".Translate(), "Asq_Template_PreviewUnavailableDesc".Translate());
			return;
		}

		// 与本帧绘制顺序一致：使用上一帧的悬停基因做冲突高亮，再把本帧结果留到下一次绘制。
		previewState.HoveredGene = previewState.HoveredGeneNext;
		previewState.HoveredGeneNext = null;
		GenePreviewPanel.Draw(rect, context, previewState);
	}

	/// <summary>
	/// 角色预览模式的上下文：取当前点击“载入”会被选中的有效基因包（严格/宽松匹配结果），
	/// 按植入语义模拟到装配器当前选中的预览角色上。同一条目 + 同一目标 + 同一匹配模式时复用。
	/// </summary>
	private GenePreviewContext GetTemplatePreviewContext(XenogermTemplateEntry entry, TemplateMatch match)
	{
		PreviewPawnSelection.EnsureSelected(owner);
		Pawn? pawn = PreviewPawnSelection.GetSelected(owner);
		// 扁平来源始终按基因集合覆盖口径匹配，宽松开关对其无意义：缓存条件按来源区分，避免切换开关时无谓重建。
		bool effectiveLoose = entry.IsFlat ? false : looseMode;
		if (templatePreviewContext != null
			&& templatePreviewContextEntry == entry
			&& templatePreviewContextPawn == pawn
			&& templatePreviewContextLoose == effectiveLoose)
		{
			return templatePreviewContext;
		}

		List<GeneDef> genes = CollectTemplatePreviewGenes(match);
		templatePreviewContext = GenePreviewContext.CreateTemplate(pawn, genes);
		templatePreviewContextEntry = entry;
		templatePreviewContextPawn = pawn;
		templatePreviewContextLoose = effectiveLoose;
		return templatePreviewContext;
	}

	/// <summary>取点击“载入”时实际会选中的有效基因包内的全部基因，供角色预览与列表行模拟共用。</summary>
	private static List<GeneDef> CollectTemplatePreviewGenes(TemplateMatch match)
	{
		List<GeneDef> genes = new List<GeneDef>();
		List<Genepack> validPacks = match.GetValidPacks();
		for (int i = 0; i < validPacks.Count; i++)
		{
			GeneSet? geneSet = validPacks[i]?.GeneSet;
			List<GeneDef>? packGenes = geneSet?.GenesListForReading;
			if (packGenes == null)
			{
				continue;
			}
			for (int j = 0; j < packGenes.Count; j++)
			{
				GeneDef? gene = packGenes[j];
				if (gene != null)
				{
					genes.Add(gene);
				}
			}
		}
		return genes;
	}

	private static int GetTileState(XenogermTemplateEntry entry, int index, TemplateMatch match)
	{
		if (!match.Loose)
		{
			return index < match.StrictPacks.Count && match.StrictPacks[index] != null ? 2 : 0;
		}

		TemplatePackView pack = entry.Packs[index];
		GeneSet? geneset = pack.Resolved;
		TemplateCoverage? coverage = match.Coverage;
		if (geneset == null || coverage == null)
		{
			return 0;
		}
		List<GeneDef> genes = geneset.GenesListForReading;
		int covered = 0;
		for (int i = 0; i < genes.Count; i++)
		{
			GeneDef? gene = genes[i];
			if (gene != null && coverage.Covered.Contains(gene.defName))
			{
				covered++;
			}
		}
		if (covered == 0)
		{
			return 0;
		}
		if (covered < genes.Count || pack.HasMissingGenes)
		{
			return 1;
		}
		return 2;
	}

	private static float MeasureTemplateFlow(XenogermTemplateEntry entry, float contentWidth)
	{
		float usableWidth = Mathf.Max(20f, contentWidth - PackFlowPadding * 2f);
		float x = 0f;
		float y = 0f;
		bool any = false;
		for (int i = 0; i < entry.Packs.Count; i++)
		{
			TemplatePackView pack = entry.Packs[i];
			int slotCount = GetPackSlotCount(pack);
			int visible = GeneAssemblerDrawUtil.MiniPackVisibleGenes(slotCount, usableWidth);
			if (visible <= 0)
			{
				continue;
			}
			GeneAssemblerDrawUtil.PlaceMiniTile(GeneAssemblerDrawUtil.MiniPackWidth(visible), 0f, usableWidth, ref x, ref y);
			any = true;
		}
		return PackFlowPadding * 2f + (any ? y + GeneAssemblerDrawUtil.MiniPackActiveHeight : 0f);
	}

	/// <summary>基因组在预览流中的槽位数：按原始 defName 计，包含当前环境解析不到、需绘制占位图标的基因。</summary>
	private static int GetPackSlotCount(TemplatePackView pack)
	{
		if (pack.RawGenes.Count > 0)
		{
			return pack.RawGenes.Count;
		}
		return pack.Resolved?.GenesListForReading.Count ?? 0;
	}

	/// <summary>取基因组第 slotIndex 个槽位：已解析返回 GeneDef，解析不到时 gene 为 null 并保留原始 defName。</summary>
	private static bool TryGetPackSlot(TemplatePackView pack, int slotIndex, out GeneDef? gene, out string defName)
	{
		gene = null;
		defName = string.Empty;
		if (slotIndex < 0)
		{
			return false;
		}
		if (slotIndex < pack.RawGenes.Count)
		{
			defName = pack.RawGenes[slotIndex];
			gene = TemplateLibrary.ResolvePackGene(pack, defName);
			return true;
		}
		List<GeneDef>? resolved = pack.Resolved?.GenesListForReading;
		int resolvedIndex = slotIndex - pack.RawGenes.Count;
		if (resolved != null && resolvedIndex >= 0 && resolvedIndex < resolved.Count && resolved[resolvedIndex] != null)
		{
			gene = resolved[resolvedIndex];
			defName = gene.defName;
			return true;
		}
		return false;
	}

	private static void DrawTemplatePackTile(Rect rect, int index, TemplatePackView pack, int tileState, int visibleGenes, TemplateMatch match)
	{
		// 与预览面板的迷你基因组块同款外观；缺失/部分覆盖的基因组使用红/橙底纹与描边，未覆盖的基因图标灰暗显示。
		Widgets.DrawOptionBackground(rect, selected: false);
		Color oldStyle = GUI.color;
		GUI.color = tileState == 2
			? new Color(0.95f, 0.80f, 0.38f, 0.12f)
			: tileState == 1
				? new Color(0.96f, 0.56f, 0.2f, 0.16f)
				: new Color(0.40f, 0.10f, 0.10f, 0.30f);
		GUI.DrawTexture(rect, BaseContent.WhiteTex);
		GUI.color = tileState == 2
			? GeneAssemblerDrawUtil.SelectedOutline
			: tileState == 1
				? GeneAssemblerDrawUtil.OrangeColor
				: GeneAssemblerDrawUtil.FailColor;
		Widgets.DrawBox(rect, 1);
		GUI.color = oldStyle;

		int totalSlots = GetPackSlotCount(pack);
		int count = Mathf.Min(totalSlots, visibleGenes);
		float geneSize = GeneAssemblerDrawUtil.MiniPackActiveGeneSize;
		float iconY = rect.yMin + (rect.height - geneSize) / 2f;
		float iconX = rect.xMin;
		bool hoveredSlot = false;
		Rect lastIconRect = default;
		for (int i = 0; i < count; i++)
		{
			Rect iconRect = new Rect(iconX, iconY, geneSize, geneSize);
			lastIconRect = iconRect;
			if (!TryGetPackSlot(pack, i, out GeneDef? gene, out string defName))
			{
				iconX += geneSize + GeneAssemblerDrawUtil.MiniPackGeneGap;
				continue;
			}

			if (gene == null)
			{
				// 当前环境解析不到的基因：绘制占位图标，悬停显示原始 defName，避免整包缺失时无处可查。
				GeneAssemblerDrawUtil.DrawMiniMissingGeneIcon(iconRect, defName);
				if (Mouse.IsOver(iconRect))
				{
					hoveredSlot = true;
					Widgets.DrawLightHighlight(iconRect);
					TooltipHandler.TipRegion(iconRect, AssemblerTooltipUtil.BuildMissingGeneDefTooltip(defName));
				}
				iconX += geneSize + GeneAssemblerDrawUtil.MiniPackGeneGap;
				continue;
			}

			bool covered;
			Genepack? provider = null;
			if (match.Loose)
			{
				covered = match.Coverage != null && match.Coverage.Covered.Contains(gene.defName);
				if (covered)
				{
					match.Coverage!.Provider.TryGetValue(gene.defName, out provider);
				}
			}
			else
			{
				covered = tileState == 2;
				if (index < match.StrictPacks.Count)
				{
					provider = match.StrictPacks[index];
				}
			}

			GeneAssemblerDrawUtil.DrawMiniGeneIcon(iconRect, gene, dimmed: !covered, conflictHighlight: false);
			if (Mouse.IsOver(iconRect))
			{
				hoveredSlot = true;
				Widgets.DrawLightHighlight(iconRect);
				TooltipHandler.TipRegion(iconRect, AssemblerTooltipUtil.BuildTemplateGeneTooltip(gene, covered, provider?.Label));
			}
			iconX += geneSize + GeneAssemblerDrawUtil.MiniPackGeneGap;
		}

		if (count > 0 && count < totalSlots)
		{
			Rect moreRect = new Rect(lastIconRect.xMax - 17f, lastIconRect.yMax - 12f, 17f, 12f);
			Widgets.DrawBoxSolid(moreRect, new Color(0f, 0f, 0f, 0.78f));
			GameFont oldFont = Text.Font;
			TextAnchor oldAnchor = Text.Anchor;
			Color oldColor = GUI.color;
			Text.Font = GameFont.Tiny;
			Text.Anchor = TextAnchor.MiddleCenter;
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Widgets.Label(moreRect, "+" + (totalSlots - count));
			GUI.color = oldColor;
			Text.Anchor = oldAnchor;
			Text.Font = oldFont;
		}

		if (!hoveredSlot && Mouse.IsOver(rect))
		{
			TooltipHandler.TipRegion(rect, AssemblerTooltipUtil.BuildTemplatePackTooltip(index, pack, available: tileState == 2, partial: tileState == 1));
		}
	}

	private TemplateMatch GetMatch(XenogermTemplateEntry entry)
	{
		if (matchCache.TryGetValue(entry, out TemplateMatch? cached))
		{
			return cached;
		}

		TemplateMatch match;
		SandboxSession? sandbox = SandboxSession.GetActive(owner);
		if (sandbox != null)
		{
			try
			{
				// 沙盒模式：可用性相对 GenesInOrder 判定，来源为伪单基因基因包。
				match = TemplateMatching.MatchSandbox(entry, sandbox);
			}
			catch (Exception ex)
			{
				// 沙盒匹配异常时回退到现有匹配逻辑，避免选择器整体不可用。
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 沙盒来源匹配失败，回退常规匹配：\n" + ex, 0x4A1B5401);
				match = null!;
			}
			if (match != null)
			{
				matchCache[entry] = match;
				return match;
			}
			List<Genepack> fallbackLibrary = GeneAssemblerDialogAccess.GetLibrary(owner);
			libraryPackGenesCache ??= TemplateMatching.BuildPackGeneSets(fallbackLibrary);
			// 降级结果不写入 matchCache：避免整个选择器存活期间一直沿用与沙盒口径不一致的真实库匹配。
			return entry.IsFlat
				? TemplateMatching.MatchFlat(entry, libraryPackGenesCache)
				: TemplateMatching.MatchLoose(entry, libraryPackGenesCache);
		}
		List<Genepack> library = GeneAssemblerDialogAccess.GetLibrary(owner);
		if (entry.IsFlat)
		{
			// 异种型没有基因组分组：只按基因集合覆盖口径匹配（与宽松模式共用算法与缓存）。
			libraryPackGenesCache ??= TemplateMatching.BuildPackGeneSets(library);
			match = TemplateMatching.MatchFlat(entry, libraryPackGenesCache);
		}
		else if (looseMode)
		{
			libraryPackGenesCache ??= TemplateMatching.BuildPackGeneSets(library);
			match = TemplateMatching.MatchLoose(entry, libraryPackGenesCache);
		}
		else
		{
			match = TemplateMatching.MatchStrict(entry, library);
		}
		matchCache[entry] = match;
		return match;
	}

	/// <summary>Xenotype Descriptions 兼容：条目展示用简介（按条目缓存，条目重建 / 缓存失效时清空）。</summary>
	private string GetEntryDisplayDescription(XenogermTemplateEntry? entry)
	{
		if (entry == null || !XdCompat.IsAvailable)
		{
			return string.Empty;
		}
		if (entryDescriptionCache.TryGetValue(entry, out string? cached))
		{
			return cached ?? string.Empty;
		}
		string description = XdCompat.GetEntryDisplayDescription(entry);
		entryDescriptionCache[entry] = description;
		return description;
	}

	/// <summary>条目/匹配变化后清缓存；基因库刷新时传入 libraryChanged 同时丢弃基因包集合快照；resetPreview=false 时保留角色预览上下文。</summary>
	public void InvalidateCaches(bool libraryChanged = false, bool resetPreview = true)
	{
		matchCache.Clear();
		totalsCache.Clear();
		entryDescriptionCache.Clear();
		simulatedTotalsCache.Clear();
		simulatedTotalsPawn = null;
		simulatedTotalsPawnFingerprint = 0;
		simulatedFingerprintPawn = null;
		simulatedFingerprintFrame = -1;
		simulatedFingerprintValue = 0;
		geneIconCache.Clear();
		if (libraryChanged)
		{
			libraryPackGenesCache = null;
		}
		// 匹配结果/可用基因包列表可能变化，模板角色预览的上下文与快照一并重建。
		if (resetPreview)
		{
			ResetPawnPreviewView();
		}
	}

	private void GetPendingTotals(out int complexity, out int metabolism, out int archites)
	{
		if (pendingEntry == null || pendingEntry.Packs.Count == 0)
		{
			complexity = 0;
			metabolism = 0;
			archites = 0;
			return;
		}
		PreviewGeneRules.GetGeneListBiostats(CollectResolvedGenes(pendingEntry), out complexity, out metabolism, out archites);
	}

	/// <summary>保存模式右侧：预览当前选择将要保存的模板内容（名称 / 图标 / 三属性 / 与所选模板的差异 / 基因组方块流）。</summary>
	private void DrawSavePreview(Rect rect)
	{
		Widgets.DrawMenuSection(rect);
		Rect inner = rect.ContractedBy(6f);
		float y = inner.yMin;
		XenogermTemplateEntry? target = selected;
		XenotypeIconDef dialogIcon = GeneAssemblerDialogAccess.GetIconDef(owner) ?? XenotypeIconDefOf.Basic;
		XenotypeIconDef iconDef = target != null ? (target.IconDef ?? XenotypeIconDefOf.Basic) : dialogIcon;
		Color oldColor = GUI.color;

		Rect iconRect = new Rect(inner.xMin, y, 44f, 44f);
		GUI.color = XenotypeDef.IconColor;
		GUI.DrawTexture(iconRect, iconDef.Icon ?? BaseContent.BadTex);
		GUI.color = oldColor;

		float headerRight = inner.xMax;
		// 三属性统计只属于“保存为新模板”的标题区；选择已有模板时标题区高度（50px）不足以容纳三行统计，
		// 继续绘制会与下方差异面板重叠。
		if (target == null && pendingEntry != null && pendingEntry.Packs.Count > 0)
		{
			GetPendingTotals(out int complexity, out int metabolism, out int archites);
			GeneAssemblerDrawUtil.DrawBiostatsWide(complexity, metabolism, archites, headerRight - BiostatWidth, y - BiostatPadding, BiostatPadding, BiostatWidth);
			headerRight -= BiostatWidth + 8f;
		}

		float textLeft = iconRect.xMax + 8f;
		float textWidth = Mathf.Max(80f, headerRight - textLeft);
		int packCount = pendingEntry?.Packs.Count ?? 0;
		int geneCount = pendingEntry?.RequiredGenes.Count ?? 0;

		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		if (target == null)
		{
			Text.Font = GameFont.Tiny;
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
			Widgets.Label(new Rect(textLeft, y, textWidth, 16f), "Asq_PickerSave_NameLabel".Translate().Truncate(textWidth));
			GUI.color = oldColor;
			Text.Font = GameFont.Small;
			Rect nameRect = new Rect(textLeft, y + 16f, Mathf.Min(textWidth, 360f), 26f);
			GUI.SetNextControlName(SaveNameFieldControlName);
			saveName = Widgets.TextField(nameRect, saveName ?? string.Empty, MaxSaveNameLength, CharacterCardUtility.ValidNameRegex);
			if (!saveNameFocusedOnce)
			{
				GUI.FocusControl(SaveNameFieldControlName);
				saveNameFocusedOnce = true;
			}
			Text.Font = GameFont.Tiny;
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
			string sub = pendingEntry != null && pendingEntry.Packs.Count > 0
				? "Asq_PickerSave_NewSummary".Translate(packCount, geneCount)
				: "Asq_PickerSave_NoGenes".Translate();
			Widgets.Label(new Rect(textLeft, y + 44f, textWidth, 16f), sub.Truncate(textWidth));
			GUI.color = oldColor;
			Text.Font = GameFont.Small;
			y += 66f;
		}
		else
		{
			Text.Font = GameFont.Medium;
			string targetName = target.Name.NullOrEmpty() ? "?" : target.Name;
			Widgets.Label(new Rect(textLeft, y - 2f, textWidth, 26f), targetName.Truncate(textWidth));
			Text.Font = GameFont.Small;
			GUI.color = GeneAssemblerDrawUtil.SelectedOutline;
			string status = "Asq_PickerSave_UpdateSummary".Translate(packCount, geneCount);
			Rect statusRect = new Rect(textLeft, y + 22f, textWidth, 20f);
			Widgets.Label(statusRect, status.Truncate(textWidth));
			GUI.color = oldColor;
			if (Mouse.IsOver(statusRect))
			{
				TooltipHandler.TipRegion(statusRect, "Asq_PickerSave_UpdateSummaryTip".Translate());
			}
			y += 50f;
		}

		if (pendingEntry == null || pendingMatch == null || pendingEntry.Packs.Count == 0)
		{
			Rect emptyRect = new Rect(inner.xMin, y, inner.width, Mathf.Max(40f, inner.yMax - y));
			DrawCenteredSubtle(emptyRect, "Asq_PickerSave_NoGenes".Translate());
			return;
		}

		// Xenotype Descriptions 兼容：保存预览显示将要随模板保存的简介（当前对话框上的自定义简介或自动简介）。
		y += DescriptionBox.Draw(inner.xMin, y, inner.width, GetEntryDisplayDescription(pendingEntry));

		if (target != null)
		{
			float diffHeight = DrawSaveDiffPanel(new Rect(inner.xMin, y, inner.width, inner.yMax - y), target);
			y += diffHeight + 4f;
		}

		Rect flowRect = new Rect(inner.xMin, y, inner.width, Mathf.Max(40f, inner.yMax - y));
		DrawTemplatePackFlow(flowRect, pendingEntry, pendingMatch);
	}

	/// <summary>当前选择与所选已有模板的差异；按目标条目缓存，切换目标时清空。</summary>
	private SaveDiffInfo GetSaveDiff(XenogermTemplateEntry target)
	{
		if (saveDiff != null && saveDiffTarget == target)
		{
			return saveDiff;
		}
		SaveDiffInfo diff = new SaveDiffInfo();
		saveDiffTarget = target;
		saveDiff = diff;
		if (pendingEntry == null || target.Packs.Count == 0)
		{
			return diff;
		}
		diff.OldPacks = target.Packs.Count;
		diff.NewPacks = pendingEntry.Packs.Count;
		diff.OldGenes = target.RequiredGenes.Count;
		diff.NewGenes = pendingEntry.RequiredGenes.Count;
		diff.StructureSame = TemplateLibrary.SameStructure(pendingEntry, target);
		diff.DescriptionChanged = !TemplateLibrary.SameStoredDescription(pendingEntry, target);
		diff.Identical = diff.StructureSame && !diff.DescriptionChanged;
		diff.SameGeneSet = new HashSet<string>(target.RequiredGenes, StringComparer.Ordinal).SetEquals(pendingEntry.RequiredGenes);

		// 新增：按当前选择中的基因组 / 基因顺序列出。
		HashSet<string> addedSeen = new HashSet<string>(StringComparer.Ordinal);
		for (int p = 0; p < pendingEntry.Packs.Count; p++)
		{
			GeneSet? geneset = pendingEntry.Packs[p].Resolved;
			if (geneset == null)
			{
				continue;
			}
			List<GeneDef> genes = geneset.GenesListForReading;
			for (int i = 0; i < genes.Count; i++)
			{
				GeneDef? gene = genes[i];
				if (gene != null && !target.RequiredGenes.Contains(gene.defName) && addedSeen.Add(gene.defName))
				{
					diff.AddedGenes.Add(gene);
					diff.AddedNames.Add(gene.LabelCap.ToString());
				}
			}
		}

		// 移除：按所选模板中的基因组 / 基因顺序列出（含当前环境缺失的 defName）。
		HashSet<string> removedSeen = new HashSet<string>(StringComparer.Ordinal);
		for (int p = 0; p < target.Packs.Count; p++)
		{
			List<string> rawGenes = target.Packs[p].RawGenes;
			for (int i = 0; i < rawGenes.Count; i++)
			{
				string defName = rawGenes[i];
				if (defName.NullOrEmpty() || pendingEntry.RequiredGenes.Contains(defName) || !removedSeen.Add(defName))
				{
					continue;
				}
				GeneDef? gene = DefDatabase<GeneDef>.GetNamedSilentFail(defName);
				if (gene != null)
				{
					diff.RemovedGenes.Add(gene);
				}
				diff.RemovedNames.Add(TemplateLibrary.FormatGeneName(defName));
			}
		}
		return diff;
	}

	/// <summary>绘制差异面板并返回其占用高度；内容相同 / 仅分组变化时不绘制基因图标行。</summary>
	private float DrawSaveDiffPanel(Rect area, XenogermTemplateEntry target)
	{
		SaveDiffInfo diff = GetSaveDiff(target);
		const float Pad = 6f;
		const float LineHeight = 18f;
		const float IconSize = 24f;
		const float IconRowHeight = 26f;
		bool showGeneRows = !diff.Identical && !diff.SameGeneSet;
		bool showAdded = showGeneRows && diff.AddedNames.Count > 0;
		bool showRemoved = showGeneRows && diff.RemovedNames.Count > 0;
		float panelHeight = Pad * 2f + LineHeight + LineHeight;
		if (showAdded)
		{
			panelHeight += LineHeight + IconRowHeight;
		}
		if (showRemoved)
		{
			panelHeight += LineHeight + IconRowHeight;
		}
		panelHeight = Mathf.Max(0f, Mathf.Min(panelHeight, area.height));
		Rect panel = new Rect(area.xMin, area.yMin, area.width, panelHeight);
		Widgets.DrawBoxSolid(panel, new Color(1f, 1f, 1f, 0.04f));
		Widgets.DrawBox(panel, 1);

		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		float x = panel.xMin + Pad;
		float y = panel.yMin + Pad;
		float width = Mathf.Max(20f, panel.width - Pad * 2f);

		Widgets.Label(new Rect(x, y, width, LineHeight), "Asq_PickerSave_DiffTitle".Translate((target.Name.NullOrEmpty() ? "?" : target.Name).Named("NAME")).Truncate(width));
		y += LineHeight;

		if (diff.Identical)
		{
			GUI.color = GeneAssemblerDrawUtil.OkColor;
			Widgets.Label(new Rect(x, y, width, LineHeight), "Asq_PickerSave_DiffSame".Translate().Truncate(width));
			GUI.color = oldColor;
		}
		else if (diff.StructureSame && diff.DescriptionChanged)
		{
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Widgets.Label(new Rect(x, y, width, LineHeight), "Asq_PickerSave_DiffDescriptionOnly".Translate().Truncate(width));
			GUI.color = oldColor;
		}
		else if (diff.SameGeneSet)
		{
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Widgets.Label(new Rect(x, y, width, LineHeight), "Asq_PickerSave_DiffGrouping".Translate().Truncate(width));
			GUI.color = oldColor;
		}
		else
		{
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
			Widgets.Label(new Rect(x, y, width, LineHeight), "Asq_PickerSave_DiffCounts".Translate(diff.OldPacks, diff.NewPacks, diff.OldGenes, diff.NewGenes).Truncate(width));
			GUI.color = oldColor;
		}
		y += LineHeight;

		if (showAdded)
		{
			y = DrawSaveDiffGeneRow(x, y, width, diff.AddedGenes, diff.AddedNames, GeneAssemblerDrawUtil.OkColor, IconSize, IconRowHeight, LineHeight,
				"Asq_PickerSave_DiffAdded", "Asq_PickerSave_DiffAddedTip");
		}
		if (showRemoved)
		{
			y = DrawSaveDiffGeneRow(x, y, width, diff.RemovedGenes, diff.RemovedNames, GeneAssemblerDrawUtil.WarnColor, IconSize, IconRowHeight, LineHeight,
				"Asq_PickerSave_DiffRemoved", "Asq_PickerSave_DiffRemovedTip");
		}

		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
		return panelHeight;
	}

	/// <summary>差异面板的一行：彩色标题 + 迷你基因图标行（放不下时用 +N 徽标，悬停显示完整基因名）。</summary>
	private static float DrawSaveDiffGeneRow(float x, float y, float width, List<GeneDef> genes, List<string> names, Color rowColor, float iconSize, float iconRowHeight, float lineHeight,
		string labelKey, string tipKey)
	{
		Color oldColor = GUI.color;
		TextAnchor oldAnchor = Text.Anchor;
		GameFont oldFont = Text.Font;
		Text.Anchor = TextAnchor.UpperLeft;
		Text.Font = GameFont.Small;
		GUI.color = rowColor;
		Widgets.Label(new Rect(x, y, width, lineHeight), labelKey.Translate(names.Count).Truncate(width));
		y += lineHeight;

		Rect rowRect = new Rect(x, y, width, iconRowHeight);
		if (genes.Count == 0)
		{
			// 缺少 GeneDef 定义（仅存 defName）的基因无法画图标，退化为灰字名称行。
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
			Text.Font = GameFont.Tiny;
			Widgets.Label(new Rect(x, y, width, iconRowHeight), string.Join(", ", names).Truncate(width));
		}
		else
		{
			GUI.color = Color.white;
			Text.Font = GameFont.Tiny;
			float step = iconSize + 2f;
			GeneAssemblerDrawUtil.ComputeRowGeneIconLayout(genes.Count, width, iconSize, step,
				out int shown, out int hidden, out string? badgeLabel, out float badgeWidth);
			for (int i = 0; i < shown; i++)
			{
				Rect iconRect = new Rect(x + i * step, y, iconSize, iconSize);
				GeneAssemblerDrawUtil.DrawMiniGeneIcon(iconRect, genes[i], dimmed: false, conflictHighlight: false, allowDecorations: false);
			}
			if (badgeLabel != null && hidden > 0)
			{
				float badgeX = x + (shown - 1) * step + iconSize + 2f;
				Rect badgeRect = new Rect(badgeX, y, Mathf.Min(badgeWidth + 2f, Mathf.Max(0f, x + width - badgeX)), iconSize);
				Text.Anchor = TextAnchor.MiddleLeft;
				GUI.color = rowColor;
				Widgets.Label(badgeRect, badgeLabel);
				Text.Anchor = TextAnchor.UpperLeft;
			}
		}
		if (Mouse.IsOver(rowRect))
		{
			TooltipHandler.TipRegion(rowRect, tipKey.Translate(string.Join(", ", names)));
		}
		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
		return y + iconRowHeight;
	}

	private void DrawSaveFooter(Rect footer)
	{
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		float buttonY = footer.yMin + 2f;
		if (Widgets.ButtonText(new Rect(footer.xMin, buttonY, PickerLayout.CloseButtonWidth, PickerLayout.ActionButtonHeight), "Cancel".Translate()))
		{
			Close();
			return;
		}

		string? message = null;
		Color messageColor = GeneAssemblerDrawUtil.WarnColor;
		bool hasDraft = pendingEntry != null && pendingMatch != null && pendingEntry.Packs.Count > 0;
		// 内容与所选模板完全一致时更新是空操作：不弹确认也不执行写入（避免本地模板被移除重排 / 白写设置）。
		bool identicalUpdate = hasDraft && selected != null && GetSaveDiff(selected).Identical;
		if (!hasDraft)
		{
			message = "Asq_PickerSave_NoGenes".Translate();
			messageColor = GeneAssemblerDrawUtil.FailColor;
		}
		else if (selected == null)
		{
			string trimmed = (saveName ?? string.Empty).Trim();
			if (trimmed.Length == 0)
			{
				message = "Asq_PickerSave_NameEmpty".Translate();
				messageColor = GeneAssemblerDrawUtil.FailColor;
			}
			else if (HasScopeTemplateNamed(trimmed))
			{
				message = "Asq_PickerSave_WillOverwrite".Translate(trimmed.Named("NAME"));
				messageColor = GeneAssemblerDrawUtil.WarnColor;
			}
		}
		else
		{
			SaveDiffInfo diff = GetSaveDiff(selected);
			if (diff.Identical)
			{
				message = "Asq_PickerSave_DiffSame".Translate();
				messageColor = GeneAssemblerDrawUtil.OkColor;
			}
			else if (diff.StructureSame && diff.DescriptionChanged)
			{
				message = "Asq_PickerSave_DiffDescriptionOnly".Translate();
				messageColor = GeneAssemblerDrawUtil.WarnColor;
			}
			else if (diff.SameGeneSet)
			{
				message = "Asq_PickerSave_DiffGrouping".Translate();
				messageColor = GeneAssemblerDrawUtil.WarnColor;
			}
		}

		string buttonLabel = selected == null ? "Asq_PickerSave_SaveNewButton".Translate() : "Asq_PickerSave_UpdateButton".Translate();
		float buttonWidth = Mathf.Max(PickerLayout.PrimaryButtonMinWidth, Text.CalcSize(buttonLabel).x + 30f);
		Rect saveRect = new Rect(footer.xMax - buttonWidth, buttonY, buttonWidth, PickerLayout.ActionButtonHeight);
		if (message != null)
		{
			float msgX = footer.xMin + PickerLayout.CloseButtonWidth + 8f;
			float msgWidth = Mathf.Max(0f, saveRect.xMin - 8f - msgX);
			Rect msgRect = new Rect(msgX, buttonY, msgWidth, PickerLayout.ActionButtonHeight);
			if (msgWidth >= 20f)
			{
				Color old = GUI.color;
				GUI.color = messageColor;
				Text.Anchor = TextAnchor.MiddleRight;
				Widgets.Label(msgRect, message.Truncate(msgWidth));
				GUI.color = old;
				Text.Anchor = TextAnchor.UpperLeft;
				if (Mouse.IsOver(msgRect))
				{
					TooltipHandler.TipRegion(msgRect, message);
				}
			}
		}

		bool prevEnabled = GUI.enabled;
		if (identicalUpdate)
		{
			GUI.enabled = false;
		}
		bool saveClicked = Widgets.ButtonText(saveRect, buttonLabel);
		GUI.enabled = prevEnabled;
		if (saveClicked)
		{
			if (!hasDraft)
			{
				SoundDefOf.Tick_Low.PlayOneShotOnCamera();
				Messages.Message(message ?? "Asq_PickerSave_NoGenes".Translate(), MessageTypeDefOf.RejectInput, historical: false);
				return;
			}
			ConfirmSaveTemplate();
		}
		if (Mouse.IsOver(saveRect))
		{
			TooltipHandler.TipRegion(saveRect, selected == null ? "Asq_PickerSave_SaveNewDesc".Translate() : "Asq_PickerSave_UpdateButtonDesc".Translate());
		}
	}

	private void ConfirmSaveTemplate()
	{
		if (pendingEntry == null || pendingMatch == null || draftGeneSets.Count == 0 || pendingEntry.Packs.Count == 0)
		{
			Messages.Message("Asq_PickerSave_NoGenes".Translate(), MessageTypeDefOf.RejectInput, historical: false);
			return;
		}
		if (selected != null && GetSaveDiff(selected).Identical)
		{
			// 仅回车键会走到这里（按钮已禁用）：内容一致时更新是空操作，不写入任何数据。
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
			return;
		}
		if (selected == null)
		{
			string trimmed = (saveName ?? string.Empty).Trim();
			if (trimmed.Length == 0)
			{
				Messages.Message("Asq_PickerSave_NameEmpty".Translate(), MessageTypeDefOf.RejectInput, historical: false);
				return;
			}
			XenotypeIconDef iconDef = GeneAssemblerDialogAccess.GetIconDef(owner) ?? XenotypeIconDefOf.Basic;
			CustomXenogerm template = BuildTemplateFromDraft(trimmed, iconDef);
			XenogermTemplateEntry incomingEntry = TemplateLibrary.CreateLocalEntry(template);
			if (saveGlobal)
			{
				ExportedTemplate incoming = TemplateLibrary.FromGame(template);
				incoming.name = trimmed;
				ExportedTemplate? existingGlobal = TemplateStore.FindGlobalByName(trimmed);
				if (existingGlobal != null)
				{
					if (TemplateLibrary.SameStructureAndIcon(incomingEntry, TemplateLibrary.CreateGlobalEntry(existingGlobal)))
					{
						// 内容与图标完全一致：不覆盖、不写盘，直接定位到已有模板。
						RebuildEntries(GeneSourceKeys.GlobalTemplate(existingGlobal));
						list.Scroll = Vector2.zero;
						previewScroll = Vector2.zero;
						Messages.Message(
							"Asq_Template_ExportIdentical".Translate((existingGlobal.name ?? trimmed).Named("NAME")),
							MessageTypeDefOf.PositiveEvent,
							historical: false);
						return;
					}
					// 全局同名模板将被原地覆盖（保留 id 与位置），先做破坏性确认。
					Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
						"Asq_Template_ConfirmOverwriteGlobal".Translate(trimmed.Named("NAME")),
						() => DoSaveGlobalTemplate(incoming, existingGlobal, updated: true),
						destructive: true));
					return;
				}
				DoSaveGlobalTemplate(incoming, null, updated: false);
				return;
			}
			CustomXenogerm? existingLocal = TemplateStore.FindLocalByName(trimmed);
			if (existingLocal != null)
			{
				if (TemplateLibrary.SameStructureAndIcon(incomingEntry, TemplateLibrary.CreateLocalEntry(existingLocal)))
				{
					// 内容与图标完全一致：不覆盖、不写盘，直接定位到已有模板。
					RebuildEntries(GeneSourceKeys.LocalTemplate(existingLocal.name));
					list.Scroll = Vector2.zero;
					previewScroll = Vector2.zero;
					Messages.Message(
						"Asq_Template_ImportAlreadyExists".Translate(trimmed.Named("NAME")),
						MessageTypeDefOf.NeutralEvent,
						historical: false);
					return;
				}
				// 同名模板会被 CustomXenogermDatabase.Add 静默移除，先做破坏性覆盖确认。
				Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
					"Asq_Source_ConfirmOverwriteTemplate".Translate(trimmed.Named("NAME")),
					() => DoSaveLocalTemplate(template, updated: true),
					destructive: true));
				return;
			}
			DoSaveLocalTemplate(template, updated: false);
			return;
		}

		if (selected.IsGlobal)
		{
			ExportedTemplate? target = selected.GlobalTemplate;
			if (target == null || !selected.Source.CanRename)
			{
				Messages.Message("Asq_PickerSave_TargetUnavailable".Translate(), MessageTypeDefOf.RejectInput, historical: false);
				return;
			}
			// 更新：保留所选全局模板的名称、图标定义与 id，仅替换基因组内容。
			string targetName = target.name ?? string.Empty;
			XenotypeIconDef targetIcon = selected.IconDef ?? XenotypeIconDefOf.Basic;
			CustomXenogerm updatedTemplate = BuildTemplateFromDraft(targetName, targetIcon);
			ExportedTemplate incoming = TemplateLibrary.FromGame(updatedTemplate);
			incoming.name = targetName;
			if (!target.iconDefName.NullOrEmpty())
			{
				incoming.iconDefName = target.iconDefName;
			}
			if (!GetSaveDiff(selected).Identical)
			{
				// 覆盖全局模板内容不可恢复，先做破坏性确认。
				Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
					"Asq_PickerSave_ConfirmUpdate".Translate(targetName.Named("NAME")),
					() => DoSaveGlobalTemplate(incoming, target, updated: true),
					destructive: true));
				return;
			}
			DoSaveGlobalTemplate(incoming, target, updated: true);
			return;
		}

		CustomXenogerm? targetTemplate = selected.LocalTemplate;
		if (targetTemplate == null || !selected.Source.CanRename)
		{
			Messages.Message("Asq_PickerSave_TargetUnavailable".Translate(), MessageTypeDefOf.RejectInput, historical: false);
			return;
		}
		// 更新：保留所选模板的名称与图标，仅替换基因组内容。
		string targetLocalName = targetTemplate.name ?? string.Empty;
		CustomXenogerm updatedLocalTemplate = BuildTemplateFromDraft(targetLocalName, targetTemplate.iconDef ?? XenotypeIconDefOf.Basic);
		if (!GetSaveDiff(selected).Identical)
		{
			// 更新会按名移除旧模板后重建，内容不可恢复；与新建覆盖保持一致，先做破坏性确认。
			Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
				"Asq_PickerSave_ConfirmUpdate".Translate(targetLocalName.Named("NAME")),
				() => DoSaveLocalTemplate(updatedLocalTemplate, updated: true),
				destructive: true));
			return;
		}
		DoSaveLocalTemplate(updatedLocalTemplate, updated: true);
	}

	private void DoSaveLocalTemplate(CustomXenogerm template, bool updated)
	{
		if (!TemplateStore.AddOrReplaceLocal(template, out string error))
		{
			Messages.Message(
				error.NullOrEmpty() ? "Asq_Source_SaveTemplateFailed".Translate() : error,
				MessageTypeDefOf.RejectInput,
				historical: false);
			return;
		}
		FinishTemplateSaved(template.name ?? string.Empty, updated, global: false);
	}

	private void DoSaveGlobalTemplate(ExportedTemplate incoming, ExportedTemplate? overwrite, bool updated)
	{
		if (!TemplateStore.SaveGlobal(incoming, overwrite, out ExportedTemplate? saved, out _, out string error) || saved == null)
		{
			Messages.Message(
				error.NullOrEmpty() ? "Asq_Template_ExportFailed".Translate() : error,
				MessageTypeDefOf.CautionInput,
				historical: false);
			return;
		}
		FinishTemplateSaved(saved.name ?? incoming.name ?? string.Empty, updated, global: true);
	}

	private void FinishTemplateSaved(string name, bool updated, bool global)
	{
		// 模板已成功写入：后续收尾即使抛异常也不能改报“保存失败”。
		try
		{
			GeneAssemblerDialogAccess.SetName(owner, name);
		}
		catch (Exception ex)
		{
			Log.Error("[AsqGeneAssemblerPreview] 保存模板后同步装配器名称失败：\n" + ex);
		}
		try
		{
			string messageKey;
			if (global)
			{
				messageKey = updated ? "Asq_PickerSave_UpdatedGlobal" : "Asq_PickerSave_SavedGlobal";
			}
			else
			{
				messageKey = updated ? "Asq_PickerSave_Updated" : "XenogermTemplateSaved";
			}
			Messages.Message(messageKey.Translate(name.Named("NAME")), MessageTypeDefOf.PositiveEvent, historical: false);
			SoundDefOf.Tick_High.PlayOneShotOnCamera();
		}
		catch (Exception ex)
		{
			Log.Error("[AsqGeneAssemblerPreview] 保存模板后显示提示失败：\n" + ex);
		}
		try
		{
			Close();
		}
		catch (Exception ex)
		{
			Log.Error("[AsqGeneAssemblerPreview] 保存模板后关闭选择器失败：\n" + ex);
		}
	}

	private void DrawFooter(Rect footer, XenogermTemplateEntry? entry, TemplateMatch? match, int architeStock)
	{
		float buttonY = footer.yMin + 2f;
		if (Widgets.ButtonText(new Rect(footer.xMin, buttonY, PickerLayout.CloseButtonWidth, PickerLayout.ActionButtonHeight), "Close".Translate()))
		{
			Close();
		}

		int neededArchites = 0;
		if (entry != null)
		{
			GetTemplateTotals(entry, out _, out _, out neededArchites);
		}
		// VCT 超凡植入体开启后装配器不再消耗超凡胶囊：库存照常显示，但不再标记为不足。
		bool vctArchiteImplant = VctArchiteCompat.IsEnabled;
		bool architesShort = !vctArchiteImplant && neededArchites > 0 && architeStock < neededArchites;
		string stockLabel = architeStock.ToString();

		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		float stockX = footer.xMin + PickerLayout.CloseButtonWidth + 8f;
		float stockTextWidth = Text.CalcSize(stockLabel).x;
		Rect stockRect = new Rect(stockX, buttonY, ArchiteStockIconSize + ArchiteStockIconGap + stockTextWidth + 4f, PickerLayout.ActionButtonHeight);
		DrawArchiteStockLabel(stockRect, stockLabel, architesShort);
		Text.Font = oldFont;
		if (Mouse.IsOver(stockRect))
		{
			TooltipHandler.TipRegion(stockRect, BuildArchiteStockTooltip(architeStock, neededArchites, entry != null, architesShort));
		}

		if (entry == null || match == null)
		{
			return;
		}

		bool canLoad = match.CanLoad;
		AssemblerUIState? uiState = AssemblerUIState.Peek(owner);
		Text.Font = GameFont.Small;
		float actionLeft;
		if (uiState?.ActiveSandbox != null)
		{
			// 沙盒模式：右侧为“替换并载入”（主按钮，保持主按钮最小宽度），左侧紧邻“追加”；两者载入成功后都关闭窗口。
			Rect replaceRect = new Rect(footer.xMax - PickerLayout.PrimaryButtonMinWidth, buttonY, PickerLayout.PrimaryButtonMinWidth, PickerLayout.ActionButtonHeight);
			string replaceLabel = "Asq_Source_LoadReplace".Translate();
			string appendLabel = "Asq_Source_LoadAppend".Translate();
			float appendWidth = Mathf.Max(PickerLayout.SecondaryButtonMinWidth, Text.CalcSize(appendLabel).x + 24f);
			Rect appendRect = new Rect(replaceRect.xMin - 8f - appendWidth, buttonY, appendWidth, PickerLayout.ActionButtonHeight);
			actionLeft = appendRect.xMin;
			if (Widgets.ButtonText(replaceRect, replaceLabel))
			{
				LoadIntoSandbox(entry, replace: true);
				return;
			}
			if (Mouse.IsOver(replaceRect))
			{
				TooltipHandler.TipRegion(replaceRect, "Asq_Source_LoadReplaceDesc".Translate());
			}
			if (Widgets.ButtonText(appendRect, appendLabel))
			{
				LoadIntoSandbox(entry, replace: false);
				return;
			}
			if (Mouse.IsOver(appendRect))
			{
				TooltipHandler.TipRegion(appendRect, "Asq_Source_LoadAppendDesc".Translate());
			}
		}
		else
		{
			string loadLabel = "LoadGameButton".Translate();
			Rect loadRect = new Rect(footer.xMax - PickerLayout.PrimaryButtonMinWidth, buttonY, PickerLayout.PrimaryButtonMinWidth, PickerLayout.ActionButtonHeight);
			actionLeft = loadRect.xMin;
			// 与原版模板列表一致：加载按钮不按匹配结果禁用，缺少基因包的提示与原有加载行为交由 ApplyTemplate 处理。
			if (Widgets.ButtonText(loadRect, loadLabel))
			{
				LoadEntry(entry, match);
				return;
			}
			if (Mouse.IsOver(loadRect))
			{
				if (!canLoad)
				{
					TooltipHandler.TipRegion(loadRect, "Asq_Template_NoPacksToLoad".Translate());
				}
				else if (entry.IsGlobal)
				{
					TooltipHandler.TipRegion(loadRect, "Asq_Template_LoadGlobalTooltip".Translate());
				}
			}
		}

		int missing;
		if (match.Loose)
		{
			missing = match.Coverage?.MissingCount ?? 0;
		}
		else
		{
			missing = 0;
			for (int i = 0; i < match.StrictPacks.Count; i++)
			{
				if (match.StrictPacks[i] == null)
				{
					missing++;
				}
			}
		}

		// 最终代谢率：按当前条目实际可载入的基因包 + 当前预览角色模拟，与角色预览面板同源同缓存。
		// 宽度足够时附带饥饿率倍率，否则只显示数值。
		float contentLeft = stockRect.xMax + 8f;
		float contentRight = actionLeft - 8f;
		float finalMetabolismWidth = Mathf.Max(0f, contentRight - contentLeft);
		if (finalMetabolismWidth >= 60f)
		{
			// 汇总/对比不改变匹配结果：始终保留最终代谢率与缺少基因包警告，不绘制中性“汇总提示”。
			GenePreviewContext context = GetTemplatePreviewContext(entry, match);
			GenePreviewSnapshot? snapshot = context.Pawn != null && context.Selection.AllGenes.Count > 0
				? previewState.Cache.GetSnapshot(context.Pawn, context.IncomingGenes, emptySelectionClearsXenogenes: false)
				: null;
			float fullWidth = ImplantPreviewUtil.MeasureFinalMetabolismLabel(snapshot, includeHunger: true);
			bool includeHunger = fullWidth <= finalMetabolismWidth;
			float measuredWidth = includeHunger ? fullWidth : ImplantPreviewUtil.MeasureFinalMetabolismLabel(snapshot);
			float finalWidth = Mathf.Min(finalMetabolismWidth, measuredWidth);
			Rect finalRect = new(contentLeft, buttonY, finalWidth, PickerLayout.ActionButtonHeight);
			ImplantPreviewUtil.DrawFinalMetabolismLabel(finalRect, snapshot, TextAnchor.MiddleLeft, includeHunger);
			contentLeft = finalRect.xMax + 8f;
		}

		if (missing > 0)
		{
			float infoX = contentLeft;
			Rect infoRect = new Rect(infoX, buttonY, Mathf.Max(0f, actionLeft - 8f - infoX), PickerLayout.ActionButtonHeight);
			Color old = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Text.Anchor = TextAnchor.MiddleRight;
			string missingText = match.Loose
				? "Asq_Template_LooseMissingBeforeLoad".Translate(missing)
				: "Asq_Template_MissingBeforeLoad".Translate(missing);
			Widgets.Label(infoRect, missingText.Truncate(infoRect.width));
			GUI.color = old;
			Text.Anchor = TextAnchor.UpperLeft;
		}
	}

	// 与原版 DrawBiostats 一致：图标 + 数值，不带文字标签；悬停时叠加原版高亮。
	private static void DrawArchiteStockLabel(Rect rect, string label, bool insufficient)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Small;
		float iconY = rect.center.y - ArchiteStockIconSize * 0.5f;
		Texture2D? iconTex = GeneUtility.ARCTex?.Texture;
		if (iconTex != null)
		{
			GUI.color = Color.white;
			GUI.DrawTexture(new Rect(rect.xMin, iconY, ArchiteStockIconSize, ArchiteStockIconSize), iconTex);
		}
		float textX = rect.xMin + ArchiteStockIconSize + ArchiteStockIconGap;
		Rect textRect = new(textX, rect.y, Mathf.Max(0f, rect.xMax - textX), rect.height);
		Text.Anchor = TextAnchor.MiddleLeft;
		GUI.color = insufficient ? GeneAssemblerDrawUtil.OrangeColor : Color.white;
		Widgets.Label(textRect, label.Truncate(textRect.width));
		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
		if (Mouse.IsOver(rect))
		{
			Widgets.DrawHighlight(rect);
		}
	}

	/// <summary>对齐最终代谢率提示：给出库存、模板需求与是否充足，而不是泛泛的原版说明。</summary>
	private static string BuildArchiteStockTooltip(int stock, int needed, bool hasTemplate, bool insufficient)
	{
		string text = "Asq_Template_ArchiteTooltip_Title".Translate().Colorize(ColoredText.TipSectionTitleColor);
		text += "\n\n" + "Asq_Template_ArchiteTooltip_Stock".Translate(stock);
		if (VctArchiteCompat.IsEnabled)
		{
			text += "\n" + "Asq_Template_ArchiteTooltip_VctNotConsumed".Translate().Colorize(ColoredText.SubtleGrayColor);
			return text;
		}
		if (!hasTemplate)
		{
			text += "\n" + "Asq_Template_ArchiteTooltip_NoTemplate".Translate().Colorize(ColoredText.SubtleGrayColor);
		}
		else
		{
			text += "\n" + "Asq_Template_ArchiteTooltip_Required".Translate(needed);
			if (needed <= 0)
			{
				text += "\n" + "Asq_Template_ArchiteTooltip_NotNeeded".Translate().Colorize(ColoredText.SubtleGrayColor);
			}
			else if (insufficient)
			{
				text += "\n" + "Asq_Template_ArchiteTooltip_Short".Translate(needed - stock).Colorize(GeneAssemblerDrawUtil.WarnColor);
			}
			else
			{
				text += "\n" + "Asq_Template_ArchiteTooltip_Enough".Translate().Colorize(GeneAssemblerDrawUtil.OkColor);
			}
		}
		return text;
	}

	private void ConfirmDeleteTemplate(XenogermTemplateEntry entry)
	{
		if (entry == null || !entry.Source.CanDelete)
		{
			return;
		}
		if (entry.Source is CustomXenotypeSource customSource)
		{
			CustomXenotype custom = customSource.Custom;
			// 存档列表条目只读（CanDelete=false，理论不可达，这里再兜底）；磁盘条目只删除对应 .xtp 文件。
			if (customSource.IsFromSaveDatabase)
			{
				Messages.Message("Asq_Source_XenotypeSaveOnlyReadOnly".Translate(), MessageTypeDefOf.RejectInput, historical: false);
				return;
			}
			Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("Asq_Source_ConfirmDeleteXenotypeFile".Translate(customSource.Name.Named("NAME")), () =>
			{
				if (!XenogermXenotypeConversion.TryDeleteCustomXenotype(custom, isFromSaveDatabase: false, out string error))
				{
					if (!error.NullOrEmpty())
					{
						Messages.Message(error, MessageTypeDefOf.RejectInput, historical: false);
					}
					return;
				}
				if (selected == entry)
				{
					selected = null;
				}
				RebuildEntries();
				previewScroll = Vector2.zero;
			}, destructive: true));
			return;
		}

		if (entry.LocalTemplate == null && entry.GlobalTemplate == null)
		{
			return;
		}
		string displayName = entry.Name ?? string.Empty;
		XenogermTemplateEntry captured = entry;
		Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("ConfirmDelete".Translate(displayName), () =>
		{
			bool removed = true;
			if (captured.IsGlobal)
			{
				ExportedTemplate? global = captured.GlobalTemplate;
				if (global != null && !TemplateStore.RemoveGlobal(global, out string error))
				{
					removed = false;
					if (!error.NullOrEmpty())
					{
						Messages.Message(error, MessageTypeDefOf.CautionInput, historical: false);
					}
				}
			}
			else
			{
				CustomXenogerm? local = captured.LocalTemplate;
				if (local != null && !TemplateStore.RemoveLocal(local, out string error))
				{
					removed = false;
					if (!error.NullOrEmpty())
					{
						Messages.Message(error, MessageTypeDefOf.RejectInput, historical: false);
					}
				}
			}
			if (!removed)
			{
				return;
			}
			// 被删除的正是当前选中项时清空它，让重建列表选中第一个可见条目；否则保持当前选中项。
			if (selected == captured)
			{
				selected = null;
			}
			RebuildEntries();
			previewScroll = Vector2.zero;
		}, destructive: true));
	}

	/// <summary>全部基因定义都解析不到时阻止载入并提示（没有可应用的基因，清空选择会误导玩家）。</summary>
	private static bool ReportAllDefsMissingIfNeeded(XenogermTemplateEntry entry)
	{
		if (entry.Packs.Count > 0 || entry.MissingDefNames.Count == 0)
		{
			return false;
		}
		Messages.Message("Asq_Source_AllDefsMissingLoadBlocked".Translate(entry.Name.Named("NAME")), MessageTypeDefOf.RejectInput, historical: false);
		return true;
	}

	private void LoadEntry(XenogermTemplateEntry entry, TemplateMatch match)
	{
		if (ReportAllDefsMissingIfNeeded(entry))
		{
			return;
		}
		// 沙盒模式下所有来源都只载入沙盒，不写本存档模板库或任何文件。
		if (AssemblerUIState.Peek(owner)?.ActiveSandbox != null)
		{
			LoadIntoSandbox(entry, replace: true);
			return;
		}
		// 所有来源（含全局模板）都只应用当前选择 / 名称 / 图标，不产生任何持久化副作用。
		if (ApplyTemplate(entry, match))
		{
			Close();
		}
	}

	/// <summary>
	/// 沙盒模式载入任意来源：只改沙盒选择（替换 / 追加）+ 名称锁 / 图标 / 名称，不触碰 dialog.selectedGenepacks 与真实基因库；
	/// 沙盒基因库（GenesInOrder）中缺失的基因跳过并提示。追加模式不改名称、名称锁定和图标。
	/// </summary>
	private void LoadIntoSandbox(XenogermTemplateEntry entry, bool replace)
	{
		if (ReportAllDefsMissingIfNeeded(entry))
		{
			return;
		}
		AssemblerUIState? uiState = AssemblerUIState.Peek(owner);
		SandboxSession? sandbox = uiState?.ActiveSandbox;
		if (uiState == null || sandbox == null)
		{
			return;
		}
		try
		{
			string sourceName = entry.Name;
			List<GeneDef> genes = new List<GeneDef>();
			HashSet<GeneDef> seen = new HashSet<GeneDef>();
			List<string> missingNames = new List<string>();
			HashSet<string> missingSeen = new HashSet<string>(StringComparer.Ordinal);
			for (int p = 0; p < entry.Packs.Count; p++)
			{
				TemplatePackView pack = entry.Packs[p];
				for (int i = 0; i < pack.RawGenes.Count; i++)
				{
					string defName = pack.RawGenes[i];
					if (defName.NullOrEmpty())
					{
						continue;
					}
					GeneDef? gene = DefDatabase<GeneDef>.GetNamedSilentFail(defName);
					if (gene != null && sandbox.ContainsGene(gene))
					{
						if (seen.Add(gene))
						{
							genes.Add(gene);
						}
					}
					else if (missingSeen.Add(defName))
					{
						missingNames.Add(TemplateLibrary.FormatGeneName(defName));
					}
				}
			}
			if (replace)
			{
				SandboxSession.ReplaceSelection(owner, uiState, genes);
				GeneAssemblerDialogAccess.SetName(owner, sourceName);
				GeneAssemblerDialogAccess.SetNameLocked(owner, true);
				GeneAssemblerDialogAccess.SetIconDef(owner, entry.IconDef ?? XenotypeIconDefOf.Basic);
			}
			else
			{
				SandboxSession.AppendSelection(owner, uiState, genes);
			}
			InvalidateCaches();
			if (missingNames.Count > 0)
			{
				missingNames.Sort(StringComparer.OrdinalIgnoreCase);
				string text = "Asq_Source_LoadMissing".Translate(sourceName.Named("NAME"), missingNames.ToCommaList().Named("GENES"));
				Messages.Message(text, null, MessageTypeDefOf.CautionInput, historical: false);
			}
			SoundDefOf.Tick_High.PlayOneShotOnCamera();
			Close();
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 沙盒载入来源失败：\n" + ex, 0x4A1B5402);
			Messages.Message("Asq_Source_LoadFailed".Translate(), null, MessageTypeDefOf.CautionInput, historical: false);
		}
	}

	private bool ApplyTemplate(XenogermTemplateEntry entry, TemplateMatch match)
	{
		if (!ApplyTemplateCore(entry.Name, entry.IconDef ?? XenotypeIconDefOf.Basic, match))
		{
			return false;
		}
		// Xenotype Descriptions 兼容：把来源的自定义简介同步到装配器对话框（来源没有自定义简介时清掉旧值，避免残留）。
		XdCompat.ApplySourceDescriptionToDialog(owner, entry.Source);
		ReportMissingAfterApply(entry, match);
		return true;
	}

	private bool ApplyTemplateCore(string name, XenotypeIconDef iconDef, TemplateMatch match)
	{
		try
		{
			List<Genepack> valid = match.GetValidPacks();
			List<Genepack> selectedPacks = GeneAssemblerDialogAccess.GetSelected(owner);
			selectedPacks.Clear();
			selectedPacks.AddRange(valid);
			GeneAssemblerDialogAccess.SetName(owner, name);
			GeneAssemblerDialogAccess.SetNameLocked(owner, true);
			GeneAssemblerDialogAccess.SetIconDef(owner, iconDef);
			GeneAssemblerDialogAccess.NotifySelectionChanged(owner);
			InvalidateCaches();
			return true;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 应用来源失败：\n" + ex, 0x4A1B5403);
			Messages.Message("Asq_Source_LoadFailed".Translate(), null, MessageTypeDefOf.CautionInput, historical: false);
			return false;
		}
	}

	private void ReportMissingAfterApply(XenogermTemplateEntry entry, TemplateMatch match)
	{
		string templateName = entry.Name;
		if (match.Loose)
		{
			TemplateCoverage? coverage = match.Coverage;
			if (coverage == null)
			{
				return;
			}
			List<string> missingNames = new List<string>();
			foreach (string defName in coverage.Required)
			{
				if (!coverage.Covered.Contains(defName))
				{
					missingNames.Add(TemplateLibrary.FormatGeneName(defName));
				}
			}
			if (missingNames.Count > 0)
			{
				missingNames.Sort(StringComparer.OrdinalIgnoreCase);
				string key = entry.IsFlat ? "Asq_Source_LoadMissing" : "Asq_Template_LooseMissingMessage";
				string text = key.Translate(templateName.Named("NAME"), missingNames.ToCommaList().Named("GENES"));
				Messages.Message(text, null, MessageTypeDefOf.CautionInput, historical: false);
			}
			return;
		}

		List<string> missingPackLabels = new List<string>();
		for (int i = 0; i < entry.Packs.Count; i++)
		{
			if (i < match.StrictPacks.Count && match.StrictPacks[i] != null)
			{
				continue;
			}
			TemplatePackView pack = entry.Packs[i];
			string label;
			if (pack.Resolved != null && pack.Resolved.GenesListForReading.Count > 0)
			{
				label = pack.Resolved.Label;
			}
			else if (pack.RawGenes.Count > 0)
			{
				label = string.Join("/", pack.RawGenes.Select(TemplateLibrary.FormatGeneName));
			}
			else
			{
				label = "?";
			}
			missingPackLabels.Add(label);
		}

		if (missingPackLabels.Count > 0)
		{
			string text;
			if (missingPackLabels.Count == 1)
			{
				text = "MissingGenepackForXenogerm".Translate(templateName.Named("NAME")).ToString()
					+ ": " + missingPackLabels[0].CapitalizeFirst();
			}
			else
			{
				text = "MissingGenepacksForXenogerm".Translate(missingPackLabels.Count.Named("COUNT"), templateName.Named("NAME")).ToString();
			}
			Messages.Message(text, null, MessageTypeDefOf.CautionInput, historical: false);
		}
	}
}