using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

internal enum GenePreviewMode
{
	Assembler,
	ImplantConfirm,
	ImplantReadOnly,
	ImplantSelect,
	TemplatePreview,
	/// <summary>原版基因页签（ITab_Genes）内的汇总入口。</summary>
	GenesTab,
	/// <summary>沙盒导入窗口的只读汇总入口：不绑定 Pawn，也不按目标种族过滤 HAR。</summary>
	SandboxImportSummary,
	/// <summary>DMSSR 基因农场操作预览：对目标 Pawn 做“移除基因 / 追加系谱基因”的增量模拟。</summary>
	GeneFarm
}

/// <summary>宿主在预览面板内部、模式页签与正文之间插入的次级控件区（如 ITab 对比对象选择栏的说明行）。</summary>
internal delegate void GenePreviewSubHeaderDrawer(Rect inner, ref float y);

/// <summary>
/// 宿主在顶部工具栏行右侧剩余区域插入的控件（如 ITab 对比对象按钮，与模式页签同一行）。
/// <paramref name="trailingLeft"/> 为模式页签右侧（含间距）的可用左边界；空间不足时回调自行换行并推进 <paramref name="totalHeight"/>。
/// </summary>
internal delegate void GenePreviewToolbarTrailingDrawer(Rect inner, Rect row, float trailingLeft, ref float totalHeight);

/// <summary>
/// 共用预览面板的绘制上下文：由装配器视图或异种胚芽植入流程构造。
/// </summary>
internal sealed class GenePreviewContext
{
	public Pawn? Pawn;

	/// <summary>Xenotype Descriptions 兼容：仅用于顶部异种简介展示的小人（对比模式尚未选择对比对象时为目标 Pawn，不参与任何模拟）。</summary>
	public Pawn? DescriptionPawn;

	public GenePreviewMode Mode = GenePreviewMode.Assembler;

	private SelectionSummary? selection;

	/// <summary>
	/// 仅对比模式需要的选择摘要。汇总模式不读取它，构造上下文时保持惰性，
	/// 首次访问（切到对比模式/对比绘制）时才运行 SelectionSummaryBuilder，避免汇总预览为每个候选人物做一次完整模拟。
	/// </summary>
	private List<GeneDef>? selectionSourceGenes;

	public SelectionSummary Selection
	{
		get => selection ??= selectionSourceGenes != null
			? SelectionSummaryBuilder.FromGenes(selectionSourceGenes)
			: new SelectionSummary();
		set
		{
			selection = value;
			selectionSourceGenes = null;
		}
	}

	public IReadOnlyList<GeneDef> IncomingGenes = Array.Empty<GeneDef>();

	/// <summary>仅装配器模式使用。</summary>
	public BuildSummary? Build;

	/// <summary>仅装配器模式使用，供清除/移除等编辑操作回调使用。</summary>
	public Dialog_CreateXenogerm? Dialog;

	/// <summary>植入模式使用：名称、图标、描述来源。</summary>
	public Xenogerm? Xenogerm;

	/// <summary>汇总模式唯一输入：带来源的基因集合。对比模式不使用。</summary>
	public IReadOnlyList<GeneSourceEntry> SummarySources = Array.Empty<GeneSourceEntry>();

	/// <summary>装配器汇总“预览人物本身”页签使用的来源：目标 Pawn 自身的系谱 + 异种基因。</summary>
	public IReadOnlyList<GeneSourceEntry> SummaryPawnSources = Array.Empty<GeneSourceEntry>();

	/// <summary>基因页签对比模式：把所选胚芽基因按植入语义模拟到目标 Pawn 上（但不显示装配/植入信息分组）。</summary>
	public bool ImplantCompare;

	/// <summary>基因页签对比模式缺少对比对象时的提示（null 表示已选择）。</summary>
	public string? CompareMissingTitle;

	public string? CompareMissingDesc;

	/// <summary>
	/// 工具栏右侧附加控件回调：在模式页签同一行的右侧剩余区域绘制（ITab_Genes 的对比对象按钮）。
	/// 空间不足时可换到第二行（推进 totalHeight）；为 null 时不绘制。
	/// </summary>
	public GenePreviewToolbarTrailingDrawer? DrawToolbarTrailing;

	/// <summary>
	/// 对比模式下面板内部的次级控件绘制回调：在顶部模式页签（已留出页签加粗边框间距）之后、正文之前调用，
	/// 负责绘制并推进 y。用于 ITab_Genes 对比对象选择栏的说明行，保证“模式页签（含对比按钮）→ 说明行 → 内容”的顺序。
	/// </summary>
	public GenePreviewSubHeaderDrawer? DrawSubHeader;

	/// <summary>是否在预览面板顶部绘制人物标题行；植入窗口由自身紧凑标题提供目标信息，不再重复。</summary>
	public bool ShowPawnHeader = true;

	/// <summary>只读汇总模式：跳过顶部“对比 / 汇总”工具栏与来源范围页签，直接按 SummarySources 绘制汇总正文。</summary>
	public bool SummaryOnly;

	/// <summary>是否绘制顶部工具栏；沙盒导入汇总设为 false。</summary>
	public bool ShowPreviewToolbar = true;

	/// <summary>基因农场操作预览：本次将被移除的基因（基因窃取）。</summary>
	public IReadOnlyList<GeneDef> FarmRemovedGenes = Array.Empty<GeneDef>();

	/// <summary>与 <see cref="FarmRemovedGenes"/> 对齐：每枚待移除基因在目标身上的实际归属（系谱 / 异种）。</summary>
	public IReadOnlyList<GeneOrigin> FarmRemovedOrigins = Array.Empty<GeneOrigin>();

	/// <summary>基因农场操作预览：本次将追加为系谱基因的基因（基因重建）。</summary>
	public IReadOnlyList<GeneDef> FarmAddedGenes = Array.Empty<GeneDef>();

	/// <summary>
	/// 基因农场增量预览的自定义快照提供器：按目标 Pawn 返回“移除 / 追加系谱”模拟结果，
	/// 为 null 时走默认植入语义（<see cref="GenePreviewCache.GetSnapshot(Pawn?, IReadOnlyList{GeneDef}?, bool)"/>）。
	/// </summary>
	public Func<Pawn, GenePreviewSnapshot?>? SnapshotProvider;

	public bool AllowPawnChange => Mode == GenePreviewMode.Assembler;

	public bool AllowEdit => Mode == GenePreviewMode.Assembler;

	public bool IsImplant => ImplantCompare || Mode is GenePreviewMode.ImplantConfirm or GenePreviewMode.ImplantReadOnly
		or GenePreviewMode.ImplantSelect or GenePreviewMode.TemplatePreview;

	public bool IsTemplatePreview => Mode == GenePreviewMode.TemplatePreview;

	public bool IsGeneFarm => Mode == GenePreviewMode.GeneFarm;

	/// <summary>基因农场预览始终是“移除 / 追加系谱”的增量模拟。</summary>
	public bool IsGeneFarmDelta => IsGeneFarm;

	/// <summary>
	/// 传给 <see cref="GenePreviewCache.GetSnapshot(Pawn?, IReadOnlyList{GeneDef}?, bool)"/> 的空选择语义：
	/// 仅真正的植入预览在传入空列表时表示“植入空胚芽”；模板预览的空列表只是初始状态，保持目标当前基因。
	/// 面板、页脚与悬停快捷预览必须统一取本属性，否则缓存键在 true/false 间来回失配，每帧重复模拟。
	/// </summary>
	public bool EmptySelectionClearsXenogenes => IsImplant && !IsTemplatePreview;

	public bool IsGenesTab => Mode == GenePreviewMode.GenesTab;

	/// <summary>DMSSR 基因农场：基因窃取（移除）与基因重建（追加系谱）的增量预览上下文。</summary>
	public static GenePreviewContext CreateGeneFarmDelta(Pawn? pawn, IReadOnlyList<GeneDef>? removedGenes, IReadOnlyList<GeneDef>? addedGenes, Func<Pawn, GenePreviewSnapshot?> snapshotProvider)
	{
		List<GeneDef> removed = CopyNonNull(removedGenes);
		List<GeneDef> added = CopyNonNull(addedGenes);
		List<GeneOrigin> removedOrigins = ResolveRemovedOrigins(pawn, removed);
		return new GenePreviewContext
		{
			Pawn = pawn,
			Mode = GenePreviewMode.GeneFarm,
			Selection = SelectionSummaryBuilder.FromGenes(added),
			IncomingGenes = added,
			FarmRemovedGenes = removed,
			FarmRemovedOrigins = removedOrigins,
			FarmAddedGenes = added,
			SummarySources = GeneSourceEntry.FromGenes(added, GeneOrigin.Endogene),
			SnapshotProvider = snapshotProvider,
			ShowPawnHeader = false,
			ShowPreviewToolbar = false
		};
	}

	/// <summary>按原版 GenesListForReading 顺序（异种在前、系谱在后）解析每枚待移除基因第一枚同名基因的实际归属。</summary>
	private static List<GeneOrigin> ResolveRemovedOrigins(Pawn? pawn, List<GeneDef> removed)
	{
		List<GeneOrigin> origins = new(removed.Count);
		List<Gene>? xenogenes = pawn?.genes?.Xenogenes;
		for (int i = 0; i < removed.Count; i++)
		{
			GeneDef def = removed[i];
			bool isXenogene = false;
			if (xenogenes != null)
			{
				for (int j = 0; j < xenogenes.Count; j++)
				{
					if (xenogenes[j]?.def == def)
					{
						isXenogene = true;
						break;
					}
				}
			}
			origins.Add(isXenogene ? GeneOrigin.Xenogene : GeneOrigin.Endogene);
		}
		return origins;
	}

	private static List<GeneDef> CopyNonNull(IReadOnlyList<GeneDef>? genes)
	{
		List<GeneDef> list = new(genes?.Count ?? 0);
		if (genes == null)
		{
			return list;
		}
		for (int i = 0; i < genes.Count; i++)
		{
			GeneDef? gene = genes[i];
			if (gene != null)
			{
				list.Add(gene);
			}
		}
		return list;
	}

	public static GenePreviewContext CreateAssembler(Dialog_CreateXenogerm dialog, Pawn? pawn, SelectionSummary selection, BuildSummary build)
	{
		return new GenePreviewContext
		{
			Pawn = pawn,
			Mode = GenePreviewMode.Assembler,
			Selection = selection,
			IncomingGenes = selection.AllGenes,
			SummarySources = GeneSourceEntry.FromGenes(selection.AllGenes, GeneOrigin.Xenogene),
			SummaryPawnSources = BuildPawnSources(pawn),
			Build = build,
			Dialog = dialog
		};
	}

	/// <summary>从 Pawn 自身基因追踪器构造带来源条目：系谱在前、异种在后，与原版追踪器顺序一致。</summary>
	private static List<GeneSourceEntry> BuildPawnSources(Pawn? pawn)
	{
		List<GeneSourceEntry> sources = new();
		Pawn_GeneTracker? tracker = pawn?.genes;
		if (tracker == null)
		{
			return sources;
		}
		// P3-10：对齐原版 GeneUIUtility.RecacheGenes，存在肤色覆盖系谱基因时隐藏 Melanin 系谱基因。
		List<Gene> endogenes = tracker.Endogenes;
		bool hideMelanin = false;
		for (int i = 0; i < endogenes.Count; i++)
		{
			if (endogenes[i]?.def?.skinColorOverride != null)
			{
				hideMelanin = true;
				break;
			}
		}
		for (int i = 0; i < endogenes.Count; i++)
		{
			Gene? gene = endogenes[i];
			if (gene?.def == null || (hideMelanin && gene.def.endogeneCategory == EndogeneCategory.Melanin))
			{
				continue;
			}
			sources.Add(new GeneSourceEntry(gene.def, GeneOrigin.Endogene, gene));
		}
		sources.AddRange(GeneSourceEntry.FromGeneInstances(tracker.Xenogenes, GeneOrigin.Xenogene));
		return sources;
	}

	public static GenePreviewContext CreateImplant(Pawn? pawn, Xenogerm? xenogerm, GenePreviewMode mode)
	{
		List<GeneDef> genes = new();
		List<GeneDef>? source = xenogerm?.GeneSet?.GenesListForReading;
		if (source != null)
		{
			for (int i = 0; i < source.Count; i++)
			{
				GeneDef? gene = source[i];
				if (gene != null)
				{
					genes.Add(gene);
				}
			}
		}
		return new GenePreviewContext
		{
			Pawn = pawn,
			Mode = mode == GenePreviewMode.Assembler ? GenePreviewMode.ImplantConfirm : mode,
			Selection = SelectionSummaryBuilder.FromGenes(genes),
			IncomingGenes = genes,
			SummarySources = GeneSourceEntry.FromGenes(genes, GeneOrigin.Xenogene),
			Xenogerm = xenogerm,
			ShowPawnHeader = false
		};
	}

	/// <summary>
	/// 模板选择器的效果预览：按“把模板基因植入到当前预览 pawn”的语义模拟，
	/// 按“把模板基因植入到当前预览 pawn”的语义模拟，展示共用面板的可折叠预览分组，不提供任何编辑操作。
	/// </summary>
	public static GenePreviewContext CreateTemplate(Pawn? pawn, IReadOnlyList<GeneDef> incomingGenes)
	{
		List<GeneDef> genes = new();
		if (incomingGenes != null)
		{
			for (int i = 0; i < incomingGenes.Count; i++)
			{
				GeneDef? gene = incomingGenes[i];
				if (gene != null)
				{
					genes.Add(gene);
				}
			}
		}
		SelectionSummary selection = SelectionSummaryBuilder.FromGenes(genes);
		return new GenePreviewContext
		{
			Pawn = pawn,
			Mode = GenePreviewMode.TemplatePreview,
			Selection = selection,
			IncomingGenes = selection.AllGenes,
			SummarySources = GeneSourceEntry.FromGenes(selection.AllGenes, GeneOrigin.Xenogene),
			ShowPawnHeader = true
		};
	}

	/// <summary>
	/// 原版基因页签内的汇总入口：来源列表带 Origin（Pawn 为系谱 + 异种，GeneSetHolderBase 全为异种）。
	/// Pawn 可为 null（Genepack / Xenogerm / HumanEmbryo 等持有物），汇总不依赖 Pawn。
	/// </summary>
	public static GenePreviewContext CreateGenesTab(Pawn? pawn, IReadOnlyList<GeneSourceEntry> sources)
	{
		List<GeneSourceEntry> entries = new();
		List<GeneDef> genes = new();
		if (sources != null)
		{
			for (int i = 0; i < sources.Count; i++)
			{
				GeneSourceEntry entry = sources[i];
				if (entry.Gene != null)
				{
					entries.Add(entry);
					genes.Add(entry.Gene);
				}
			}
		}
		return new GenePreviewContext
		{
			Pawn = pawn,
			Mode = GenePreviewMode.GenesTab,
			selectionSourceGenes = genes,
			IncomingGenes = genes,
			SummarySources = entries,
			SummaryPawnSources = BuildPawnSources(pawn),
			ShowPawnHeader = true
		};
	}

	/// <summary>
	/// 基因页签对比模式：手动选择“目标 Pawn + 异种胚芽（或基因包）基因集”，
	/// 复用现有植入前→后模拟链路与共用预览面板；仍隐藏装配 / 植入信息分组。
	/// </summary>
	public static GenePreviewContext CreateGenesTabCompare(Pawn pawn, IReadOnlyList<GeneDef> genes, Xenogerm? xenogerm)
	{
		List<GeneDef> list = new();
		if (genes != null)
		{
			for (int i = 0; i < genes.Count; i++)
			{
				GeneDef? gene = genes[i];
				if (gene != null)
				{
					list.Add(gene);
				}
			}
		}
		SelectionSummary selection = SelectionSummaryBuilder.FromGenes(list);
		return new GenePreviewContext
		{
			Pawn = pawn,
			Mode = GenePreviewMode.GenesTab,
			Selection = selection,
			IncomingGenes = list,
			SummarySources = GeneSourceEntry.FromGenes(list, GeneOrigin.Xenogene),
			SummaryPawnSources = BuildPawnSources(pawn),
			Xenogerm = xenogerm,
			ImplantCompare = true,
			ShowPawnHeader = true
		};
	}

	/// <summary>
	/// 沙盒导入窗口的只读汇总：只含沙盒可用基因的带来源列表，保留 Origin；不绑定 Pawn（不按目标种族过滤 HAR）。
	/// </summary>
	public static GenePreviewContext CreateSandboxImportSummary(IReadOnlyList<GeneSourceEntry> availableEntries)
	{
		List<GeneSourceEntry> entries = new();
		if (availableEntries != null)
		{
			for (int i = 0; i < availableEntries.Count; i++)
			{
				GeneSourceEntry entry = availableEntries[i];
				if (entry.Gene != null)
				{
					entries.Add(entry);
				}
			}
		}
		return new GenePreviewContext
		{
			Pawn = null,
			Mode = GenePreviewMode.SandboxImportSummary,
			SummarySources = entries,
			IncomingGenes = Array.Empty<GeneDef>(),
			ShowPawnHeader = false,
			SummaryOnly = true,
			ShowPreviewToolbar = false
		};
	}

	/// <summary>
	/// 基因页签对比模式缺少对比对象：保留工具栏（可切回汇总），主体显示居中的选择提示。
	/// descriptionPawn 仅用于顶部异种简介展示（目标为 Pawn 时传入目标小人；不参与模拟与对比对象解析）。
	/// </summary>
	public static GenePreviewContext CreateGenesTabCompareMissing(string? title, string? desc, Pawn? descriptionPawn = null)
	{
		return new GenePreviewContext
		{
			Mode = GenePreviewMode.GenesTab,
			ShowPawnHeader = false,
			CompareMissingTitle = title,
			CompareMissingDesc = desc,
			DescriptionPawn = descriptionPawn
		};
	}
}