using System.Runtime.CompilerServices;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 每个 <see cref="ITab_Genes"/> 实例一份的汇总入口状态：激活标记、当前选中物指纹与预览面板状态。
/// 用 <see cref="ConditionalWeakTable{TKey, TValue}"/> 挂载，页签实例释放后自动回收；
/// 切换选中物品时只重置滚动位置与快照缓存，保留模式 / 范围开关。
/// </summary>
internal sealed class GenesTabState
{
	/// <summary>汇总预览面板的界面状态；汇总模式默认范围为全部基因。</summary>
	public readonly GenePreviewState Preview = new()
	{
		Mode = PreviewViewMode.Summary,
		Scope = GenePreviewScope.All
	};

	/// <summary>查看目标为 Pawn 时，对比模式选择的异种胚芽（地图上的可用 Xenogerm）。</summary>
	public Xenogerm? CompareXenogerm;

	/// <summary>查看目标为异种胚芽/基因包等持有物时，对比模式选择的目标 Pawn。</summary>
	public Pawn? ComparePawn;

	/// <summary>缓存上下文对应的对比选择指纹（"xg:ThingID" / "pawn:ThingID" / 空）。</summary>
	public string? CachedCompareKey;

	/// <summary>汇总入口是否激活；未激活时沿用原版 <c>FillTab</c> 绘制。</summary>
	public bool Active;

	/// <summary>当前是否正在拖动顶部高度调整条。</summary>
	public bool ResizingHeight;

	/// <summary>开始拖动高度时的鼠标屏幕 y（UI 坐标、左上角原点），用于按位移换算新高度。</summary>
	public float ResizeStartMouseY;

	/// <summary>开始拖动高度时的页签高度。</summary>
	public float ResizeStartHeight;

	/// <summary>上一次绘制时选中物的 <see cref="Thing.ThingID"/>；用于检测切换选中物品。</summary>
	public string? SelectedThingId;

	/// <summary>缓存的预览上下文：只有选中物与来源基因内容变化时才重建（避免每帧重算 SelectionSummary）。</summary>
	public GenePreviewContext? CachedContext;

	/// <summary>缓存上下文对应的选中物 ID。</summary>
	public string? CachedContextThingId;

	/// <summary>缓存上下文对应的来源基因指纹（数量 / 顺序 / 引用 / 来源）。</summary>
	public int CachedContextHash;
}

/// <summary>按页签实例存取 <see cref="GenesTabState"/> 的弱引用表。</summary>
internal static class GenesTabStateTable
{
	private static readonly ConditionalWeakTable<ITab_Genes, GenesTabState> States = new();

	public static GenesTabState Get(ITab_Genes tab)
	{
		return States.GetValue(tab, _ => new GenesTabState());
	}
}
