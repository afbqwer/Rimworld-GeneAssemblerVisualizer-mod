using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

internal enum PackFilterMode
{
	All,
	SingleGene,
	MultiGene
}

internal enum PackSortMode
{
	Category,
	Name,
	Complexity,
	Metabolism,
	GeneCount
}

/// <summary>
/// 每个打开的装配器对话框独立的界面状态（筛选、折叠、滚动位置、预览分组等）。
/// 用 ConditionalWeakTable 挂在对话框上，对话框关闭后自动释放。
/// </summary>
internal sealed class AssemblerUIState : GenePreviewState
{
	private static readonly ConditionalWeakTable<Dialog_CreateXenogerm, AssemblerUIState> States = new();

	public PackFilterMode Filter = PackFilterMode.All;

	public PackSortMode Sort = PackSortMode.Category;

	/// <summary>“隐藏冗余”复用 Mod 设置，跨对话框持久化。</summary>
	public bool HideRedundant
	{
		get => AsqGeneAssemblerPreviewSettings.hideRedundant;
		set => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.hideRedundant, value);
	}

	public bool PreviewOpen;

	/// <summary>右栏预览面板占主区域宽度的比例；持久化到 Mod 设置，可拖动左右分隔条调整。</summary>
	public float PreviewWidthRatio
	{
		get => AsqGeneAssemblerPreviewSettings.assemblerPreviewRatio;
		set => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.assemblerPreviewRatio, value);
	}

	/// <summary>当前是否正在按住左右分隔条拖动调整预览面板宽度。</summary>
	public bool DraggingPreviewSplitter;

	public bool PreviewInitialized;

	/// <summary>
	/// 装配器根窗口及其子窗口共用的预览目标人物（跨窗口记忆）。
	/// 只在根窗口存活期间有效：挂在根窗口的 AssemblerUIState 上，窗口关闭后随状态一起释放；
	/// 不放进每局组件 / 静态字段，避免持有超过窗口生命周期的 Pawn 引用。
	/// </summary>
	public Pawn? PreviewPawn;

	/// <summary>本次窗口因绘制异常临时回退到原版界面；不写入全局设置。</summary>
	private bool vanillaFallback;

	/// <summary>是否打开原版基因装配器界面；偏好持久化到 Mod 设置。</summary>
	public bool UseVanillaUI
	{
		get => vanillaFallback || AsqGeneAssemblerPreviewSettings.useVanillaUI;
		set
		{
			vanillaFallback = false;
			AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.useVanillaUI, value);
		}
	}

	/// <summary>迷你基因块小图标是否绘制原版基因背景；持久化到 Mod 设置。</summary>
	public bool MiniIconBackground
	{
		get => AsqGeneAssemblerPreviewSettings.miniIconBackground;
		set => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.miniIconBackground, value);
	}

	/// <summary>迷你基因块小图标是否显示基因名称；持久化到 Mod 设置。</summary>
	public bool MiniIconName
	{
		get => AsqGeneAssemblerPreviewSettings.miniIconName;
		set => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.miniIconName, value);
	}

	/// <summary>迷你基因块是否在顶部显示 A / C / M 属性；持久化到 Mod 设置。</summary>
	public bool MiniIconStats
	{
		get => AsqGeneAssemblerPreviewSettings.miniIconStats;
		set => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.miniIconStats, value);
	}

	/// <summary>迷你基因块是否使用 64×64 全尺寸图标；持久化到 Mod 设置。</summary>
	public bool MiniIconFullSize
	{
		get => AsqGeneAssemblerPreviewSettings.miniIconFullSize;
		set => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.miniIconFullSize, value);
	}

	/// <summary>装配器基因库是否使用迷你基因图标样式的紧凑显示；持久化到 Mod 设置。</summary>
	public bool CompactLibrary
	{
		get => AsqGeneAssemblerPreviewSettings.compactLibrary;
		set => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.compactLibrary, value);
	}

	/// <summary>“无分组”模式：开启后基因库不再按分类 / 多基因组分区，而是全部基因包平铺显示；持久化到 Mod 设置。</summary>
	public bool UngroupedLibrary
	{
		get => AsqGeneAssemblerPreviewSettings.ungroupedLibrary;
		set => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.ungroupedLibrary, value);
	}

	/// <summary>“仅收藏”开关：开启后只显示包含收藏基因的基因组；持久化到 Mod 设置。</summary>
	public bool FavoritesOnly
	{
		get => AsqGeneAssemblerPreviewSettings.favoritesOnly;
		set => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.favoritesOnly, value);
	}

	/// <summary>搜索“仅过滤”：开启后不隐藏不匹配项，只用黄色高亮展示搜索结果；持久化到 Mod 设置。</summary>
	public bool SearchFilterOnly
	{
		get => AsqGeneAssemblerPreviewSettings.searchFilterOnly;
		set => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.searchFilterOnly, value);
	}

	public void FallbackToVanillaUI()
	{
		vanillaFallback = true;
	}

	private bool multiCollapsed;

	/// <summary>多基因组分组是否折叠；变化时递增布局版本，让基因库高度缓存失效。</summary>
	public bool MultiCollapsed
	{
		get => multiCollapsed;
		set
		{
			if (multiCollapsed == value)
			{
				return;
			}
			multiCollapsed = value;
			LibraryCollapseVersion++;
		}
	}

	/// <summary>分类折叠状态版本；展开 / 收起时递增，用于复用基因库总高度缓存。</summary>
	public int LibraryCollapseVersion;

	public readonly Dictionary<GeneCategoryDef, bool> CollapsedCategories = new();

	public Vector2 LibraryScroll;

	/// <summary>
	/// 页脚“已选基因包”按钮展开的下侧面板是否打开；偏好持久化到 Mod 设置。
	/// 仅作为“已选 &gt; 0 时是否展开”的偏好读取，已选为 0 时面板仍由绘制处强制隐藏。
	/// </summary>
	public bool SelectionDrawerOpen
	{
		get => AsqGeneAssemblerPreviewSettings.selectionDrawerOpen;
		set => AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.selectionDrawerOpen, value);
	}

	/// <summary>页脚“清空”按钮是否已按下一次、正在等待第二次点击确认。</summary>
	public bool ClearSelectionConfirmArmed;

	/// <summary>页脚“基因组去重”按钮是否已按下一次、正在等待第二次点击确认。</summary>
	public bool DedupeConfirmArmed;

	/// <summary>已选基因包面板滚动位置。</summary>
	public Vector2 SelectionDrawerScroll;

	/// <summary>按当前选择 / 库 / 筛选 / 搜索结果构建好的视图缓存；内容变化时置脏重建。</summary>
	public AssemblerView? CachedView;

	/// <summary>全库基础扫描缓存；库快照 / 预览人物变化时自动失效，由 AssemblerViewBuilder 维护。</summary>
	public PackBaseCache? PackBaseCache;

	/// <summary>基因包显示标签缓存：同一基因包只读取一次 Genepack.Label，避免重建视图时重复触发标签解析。</summary>
	private readonly Dictionary<Genepack, string> packLabelCache = new();

	/// <summary>
	/// Gene Data Center 兼容：当前是否停留在“基因数据库”页签（仅在装配器接入数据中心时有效）。
	/// 每个对话框独立、不写入 Mod 设置，与 GDC 原版界面的页签状态一致。
	/// </summary>
	public bool DatabaseTab;

	/// <summary>Gene Data Center 兼容：基因数据库页是否只显示已收集的基因。</summary>
	public bool DatabaseOwnedOnly;

	/// <summary>Gene Data Center 兼容：本次对话框是否已触发过可收集基因集合的同步（RefreshFromEditor）。</summary>
	public bool GdcCollectableSynced;

	/// <summary>Gene Data Center 兼容：按数据库内容指纹缓存的基因数据库快照；数据库变化时由 GdcCompat 重建。</summary>
	public GdcDatabaseSnapshot? GdcSnapshot;

	public int GdcSnapshotFingerprint;

	/// <summary>Gene Data Center 兼容：基因数据库页可见性布局缓存（按视图实例、内容宽度、显示模式与筛选状态复用）。</summary>
	public AssemblerView? GdcLayoutView;

	public float GdcLayoutWidth;

	public bool GdcLayoutCompact;

	public bool GdcLayoutOwnedOnly;

	public bool GdcLayoutSearchActive;

	public bool GdcLayoutSearchFiltering;

	public bool GdcLayoutFullSize;

	public GdcDatabaseSnapshot? GdcLayoutSnapshot;

	public GdcDatabaseLayout? GdcLayout;

	/// <summary>
	/// 取基因包显示标签（已首字母大写）：沙盒伪包直接使用构建时保存的基因标签，
	/// 不读取 Genepack.Label（避免逐包语法解析）；真实基因包按 Genepack 缓存，只解析一次。
	/// </summary>
	public string GetPackDisplayLabel(Genepack? pack)
	{
		if (pack == null)
		{
			return string.Empty;
		}
		if (packLabelCache.TryGetValue(pack, out string? cached))
		{
			return cached;
		}
		// 沙盒伪包直接从会话取构建时保存的标签，不进入缓存，也不读取 Genepack.Label。
		SandboxSession? sandbox = ActiveSandbox;
		if (sandbox != null && sandbox.TryGetPackLabel(pack, out string sandboxLabel))
		{
			return sandboxLabel;
		}
		string label = pack.Label.CapitalizeFirst();
		packLabelCache[pack] = label;
		return label;
	}

	/// <summary>视图缓存是否需要在下一次绘制前重建。</summary>
	public bool ViewDirty = true;

	/// <summary>上一次构建视图时的外部状态指纹（研究 / 供电 / 工作组 / 处理器算力 / 胶囊库存）；变化时置脏重建。</summary>
	public int? ExternalStateKey;

	/// <summary>上次扫描外部状态指纹的帧号；同一帧的 Layout / Repaint / 输入事件复用一次扫描结果。</summary>
	public int ExternalStateCheckedFrame = -1;

	/// <summary>
	/// 世界侧外部状态快照的缓存 tick（-1 表示尚未计算）、对应装配器与显式世界变更序号。
	/// 缓存前提：世界侧状态（供电 / 工作组 / 处理器算力 / 连接基因库内容 / 胶囊库存）只随 tick 变化，
	/// 而装配器窗口 forcePause，暂停期间 TicksGame 不前进，所以快照只能在 tick 前进时或本窗口显式改库后重取。
	/// 已知限制：暂停期间由其他来源（逐帧 GameComponentUpdate / UI 补丁等非 tick 路径）改动的世界侧状态不会刷新，
	/// 直到下一次 tick 前进或重开窗口；原版范围内这些状态都只在 tick 中变化，可接受。
	/// </summary>
	public int WorldSnapshotTick = -1;

	public int WorldSnapshotAssemblerId;

	public int WorldSnapshotMutationSerial;

	/// <summary>暂停期间本窗口直接改动世界侧状态（去重 / 弹出基因包等）时递增，使世界快照缓存失效。</summary>
	public int WorldMutationSerial;

	public WorldStateSnapshot WorldSnapshot;

	/// <summary>
	/// 标记暂停期间发生了本窗口主导的世界侧变更；下一次外部状态检查会重取世界快照。
	/// 约定：任何在对话框打开期间改动世界侧状态（基因库内容 / 装配器 / 胶囊等，被 <see cref="WorldStateSnapshot"/> 读取的字段）的入口
	/// 都必须调用本方法；基因包增减类改库还必须经 <see cref="GeneAssemblerDialogAccess.RefreshGenepackLists"/> 同步原版列表。
	/// </summary>
	public void NotifyWorldMutated()
	{
		WorldMutationSerial++;
		// 重置本帧的扫描门控，让同一帧后续的 Repaint（或下一帧首个 OnGUI 事件）立即重取快照并把新指纹写回 ExternalStateKey；
		// 否则变更后的重建发生在同帧 Repaint，但 ExternalStateKey 仍是旧值，下一帧会再整窗重建一次。
		ExternalStateCheckedFrame = -1;
	}

	/// <summary>基因库内容总高度缓存键与结果；同一帧的多个 OnGUI 事件不再重复测量整库布局。</summary>
	public AssemblerView? LibraryHeightView;

	public float LibraryHeightContentWidth = -1f;

	public bool LibraryHeightCompact;

	public bool LibraryHeightFullSize;

	public bool LibraryHeightForceExpand;

	/// <summary>测量时视图是否处于无分组模式；切换后强制重新测量平铺高度。</summary>
	public bool LibraryHeightUngrouped;

	public int LibraryHeightCollapseVersion = -1;

	public float LibraryHeight;

	/// <summary>本次 OnGUI 调用是否已由新版界面绘制（替代旧的静态重入标记，按窗口状态承载）。</summary>
	public bool NewUiDrawnThisCall;

	/// <summary>
	/// 窗口级沙盒模式会话；默认 null，首次进入沙盒时创建并随对话框状态释放，不写设置、不持久化。
	/// 退出沙盒后会话保留（仅 Active=false），下次进入时还原上次的沙盒已选集合。
	/// </summary>
	public SandboxSession? Sandbox;

	/// <summary>当前处于激活状态的沙盒会话；未开启沙盒时为 null。</summary>
	public SandboxSession? ActiveSandbox => Sandbox is { Active: true } session ? session : null;

	/// <summary>标记视图缓存失效，下一次 OnGUI 重建。</summary>
	public void MarkViewDirty()
	{
		ViewDirty = true;
	}

	private AssemblerUIState()
	{
		foreach (GeneCategoryDef def in DefDatabase<GeneCategoryDef>.AllDefs)
		{
			CollapsedCategories[def] = false;
		}
	}

	public static AssemblerUIState Get(Dialog_CreateXenogerm dialog, float contentWidth)
	{
		AssemblerUIState state = GetOrCreate(dialog);
		if (!state.PreviewInitialized)
		{
			state.PreviewInitialized = true;
			// 宽屏默认展开预览；窄屏默认收起，避免左侧基因包区域被压得太窄。
			state.PreviewOpen = contentWidth >= 1080f;
		}
		return state;
	}

	/// <summary>取或创建挂在根窗口上的状态，不触发依赖绘制宽度的默认展开初始化（供打开窗口前写入初始预览目标使用）。</summary>
	public static AssemblerUIState GetOrCreate(Dialog_CreateXenogerm dialog)
	{
		return States.GetValue(dialog, _ => new AssemblerUIState());
	}

	public static AssemblerUIState? Peek(Dialog_CreateXenogerm dialog)
	{
		return States.TryGetValue(dialog, out AssemblerUIState? state) ? state : null;
	}

	public bool IsCollapsed(GeneCategoryDef? category)
	{
		return category != null
			&& CollapsedCategories.TryGetValue(category, out bool collapsed)
			&& collapsed;
	}

	public void SetCollapsed(GeneCategoryDef? category, bool collapsed)
	{
		if (category != null
			&& (!CollapsedCategories.TryGetValue(category, out bool current) || current != collapsed))
		{
			CollapsedCategories[category] = collapsed;
			LibraryCollapseVersion++;
		}
	}

	public void CollapseAll()
	{
		foreach (GeneCategoryDef def in DefDatabase<GeneCategoryDef>.AllDefs)
		{
			CollapsedCategories[def] = true;
		}
		multiCollapsed = true;
		LibraryCollapseVersion++;
	}

	public void ExpandAll()
	{
		foreach (GeneCategoryDef def in DefDatabase<GeneCategoryDef>.AllDefs)
		{
			CollapsedCategories[def] = false;
		}
		multiCollapsed = false;
		LibraryCollapseVersion++;
	}
}