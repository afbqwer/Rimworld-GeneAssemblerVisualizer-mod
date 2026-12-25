using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

internal sealed class PackInfo
{
	public Genepack Pack = null!;

	public List<GeneDef> Genes = new();

	/// <summary>搜索激活时该基因组中匹配搜索词的基因（用于多基因组的逐基因高亮）。</summary>
	public HashSet<GeneDef> MatchedGenes = new();

	/// <summary>抑制模式下：命中的基因 → 它在该次搜索中能抵消 / 抑制的目标基因（用于悬停提示写出目标基因）。</summary>
	public Dictionary<GeneDef, List<GeneDef>>? MatchedGeneTargets;

	public string Label = string.Empty;

	/// <summary>基因集合的稳定签名（单基因取 defName，多基因排序后以 | 连接）；用于冗余折叠与去重判定，随基础扫描缓存。</summary>
	public string Signature = string.Empty;

	public int GeneCount => Genes.Count;

	public bool Unpowered;

	public bool Selected;

	/// <summary>该基因包的纯数据生统合计（本地结算，不调用 GeneSet.ComplexityTotal 等原版属性）。</summary>
	public int Complexity;

	public int Metabolism;

	public int Archites;

	/// <summary>“隐藏冗余”折叠后，本组里当前被选中的副本；仅折叠组的代表会填充，其余为 null。</summary>
	public List<Genepack>? SelectedGroupPacks;

	public bool Redundant;

	public bool NewForPawn;

	public bool OverridesGermline;

	public bool ContainsSuppressed;

	/// <summary>该基因组是否包含至少一个已收藏基因。</summary>
	public bool ContainsFavorite;

	/// <summary>紧凑基因库悬停提示缓存（按基因）；与当前视图实例同生命周期，避免悬停时每个 OnGUI 事件重建文案。</summary>
	public Dictionary<GeneDef, string>? GeneTooltips;

	public bool MatchesSearch = true;

	public bool Visible;

	public int DuplicateCount = 1;

	/// <summary>沙盒伪包在 GenesInOrder 中的稳定次序；正常模式的真实基因包为 -1（排序 tie-break 改用 ThingID）。</summary>
	public int SandboxOrder = -1;

	public bool IsSingleGene => Genes.Count == 1;
}

internal sealed class PackCategoryGroup
{
	public GeneCategoryDef? Category;

	public List<PackInfo> Packs = new();
}

internal sealed class BuildCheck
{
	public string Label = string.Empty;

	public string Detail = string.Empty;

	public string Tooltip = string.Empty;

	public bool Ok;

	/// <summary>false 表示仅作中性提示，不参与 CanStart / 红字阻断（例如原版 CanAccept 并不检查的供电状态）。</summary>
	public bool Blocking = true;
}

internal sealed class BuildSummary
{
	public List<BuildCheck> Checks = new();

	public bool CanStart;

	public string FirstFailure = string.Empty;

	public string AllFailuresTooltip = string.Empty;

	public string DurationText = string.Empty;

	public string DurationTooltip = string.Empty;

	public int Complexity;

	public int Metabolism;

	public int Archites;

	public int MaxComplexity;

	/// <summary>视图是否来自窗口级沙盒模式；沙盒下不参与装配（CanStart 恒为 false）。</summary>
	public bool IsSandbox;

	public int LastPassedCount => Checks.Count(c => c.Ok);

	/// <summary>未通过但不阻断开工的中性提示（如供电不足），供底部/构建面板以非失败样式展示。</summary>
	public IEnumerable<BuildCheck> FailedNotices => Checks.Where(c => !c.Blocking && !c.Ok);
}

internal sealed class AssemblerView
{
	public SelectionSummary Selection = new();

	public List<PackInfo> AllPacks = new();

	public List<PackInfo> FilteredPacks = new();

	public List<PackCategoryGroup> SingleGroups = new();

	public List<PackInfo> MultiPacks = new();

	/// <summary>无分组模式下全部可见基因包（单基因与多基因混合）的平铺显示顺序；非无分组模式为空。</summary>
	public List<PackInfo> FlatPacks = new();

	/// <summary>本视图是否按无分组模式构建：不生成分类 / 多基因组分区，改为平铺显示。</summary>
	public bool Ungrouped;

	public BuildSummary Build = new();

	/// <summary>本视图是否由窗口级沙盒模式构建。</summary>
	public bool IsSandbox;

	/// <summary>本次视图构建是否开启了“仅收藏”筛选。</summary>
	public bool FavoritesOnly;

	public bool SearchActive;

	/// <summary>搜索是否正在隐藏不匹配项（“仅过滤”开启时为 false，只靠黄色高亮展示结果）。</summary>
	public bool SearchFiltering;

	/// <summary>本次视图构建使用的搜索查询（含模式与去空白后的关键词）。</summary>
	public AssemblerSearchQuery SearchQuery = new(AssemblerSearchMode.Text, string.Empty);

	/// <summary>特殊搜索模式（! / @）的解析结果；普通文本搜索时为 null。</summary>
	public AssemblerSearchResult? SpecialSearchResult;

	public Pawn? Pawn;

	public int TotalLibraryCount;

	public int ShownLibraryCount;

	/// <summary>Gene Data Center 兼容：装配器已接入数据中心且数据库快照可用（左侧显示“基因库 / 基因数据库”页签）。</summary>
	public bool HasGdcDataCenter;

	/// <summary>Gene Data Center 兼容：本次视图使用的基因数据库快照（未接入数据中心时为 null）。</summary>
	public GdcDatabaseSnapshot? GdcDatabase;

	/// <summary>
	/// Gene Data Center 兼容：本对话框未过滤的基因库集合（含数据库数据包），用于判断数据库页里的基因为“本装配器可用”。
	/// 与 GDC 原版界面 state.library = dialog.libraryGenepacks 的语义一致。
	/// </summary>
	public HashSet<Genepack>? GdcLibrarySet;

	public bool HasRedundantSelected => Selection.RedundantPackList.Count > 0;

	/// <summary>当前基因库是否存在可去重内容；为 false 时页脚不显示“去重”按钮。</summary>
	public bool DedupeHasWork;

	/// <summary>底部选中警告提示的懒构建缓存；视图重建后自然失效。</summary>
	public string? SelectionWarningTooltip;

	/// <summary>页脚状态文案 / 颜色 / 提示缓存；依赖选择、构建结果与沙盒状态，视图重建后自动失效。</summary>
	public bool FooterComputed;

	public string FooterText = string.Empty;

	public string FooterTooltip = string.Empty;

	public Color FooterColor = Color.white;

	public bool FooterWarningTooltipPending;
}

/// <summary>
/// 世界侧外部状态快照：只保存纯世界数据，不含 arc / 沙盒 / VCT 开关等界面侧参数，
/// 因此可以按（TicksGame、装配器、显式世界变更序号）安全缓存；最终的比较指纹由调用方每帧
/// 无条件混入所有界面侧输入与这些字段组合而成，不再根据入参决定“混不混”某个字段。
/// </summary>
internal readonly record struct WorldStateSnapshot(
	bool ArchogeneticsFinished,
	bool PowerOn,
	bool Working,
	int MaxComplexity,
	int GeneBanksHash,
	int ColonyArchites);

/// <summary>
/// 全库基础扫描缓存：缓存与选择 / 搜索 / 筛选无关的逐包数据（标签、基因列表、生统、签名、与目标人物相关标记）。
/// 仅当库内容快照、预览人物或人物基因指纹变化时重建；搜索输入、切换筛选与选中变化只做轻量重建。
/// </summary>
internal sealed class PackBaseCache
{
	public List<Genepack> SourceSnapshot = new();

	public Pawn? Pawn;

	public int PawnFingerprint;

	public bool DedupeHasWork;

	public List<PackInfo> Packs = new();
}
