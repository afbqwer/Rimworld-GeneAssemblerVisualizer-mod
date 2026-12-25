using System;
using System.Collections.Generic;
using Verse;
using UnityEngine;

namespace AsqGeneAssemblerPreview;

internal enum PreviewSection
{
	Appearance,
	Skills,
	Traits,
	Stats,
	Genes,
	Build,
	ImplantInfo,
	// 以下为汇总专用分区（对比模式下不可见）。
	Abilities,
	OtherEffects,
	// F-04：情绪 / 想法分区，对比与汇总模式均可见。
	Thoughts
}

/// <summary>预览面板的展示模式：对比模式（当前基因 vs 模拟后）与汇总模式（只看基因集合自身修正）。</summary>
internal enum PreviewViewMode
{
	Compare,
	Summary
}

/// <summary>装配器汇总模式的两个来源页签：预览人物自身基因 / 将装配的异种胚芽基因集。</summary>
internal enum AssemblerSummaryTab
{
	TargetPawn,
	AssembledSet
}

/// <summary>汇总模式的基因来源过滤范围。</summary>
internal enum GenePreviewScope
{
	All,
	Endogenes,
	Xenogenes
}

/// <summary>汇总模式基因区的临时排序：点击三大属性胶囊切换，再点同项还原。</summary>
internal enum SummaryGeneSort
{
	None,
	Complexity,
	Metabolism,
	Archites
}

/// <summary>
/// 共用预览面板的界面状态（折叠分组、滚动位置、悬停基因、本窗口的快照缓存）。
/// 装配器状态继承本类型；植入预览 / 模板选择器窗口各自持有一个实例。
/// </summary>
internal class GenePreviewState
{
	// 默认顺序：外形预览下方紧接目标人物基因，再是技能 / 特性 / 属性 / 能力等。
	// 构造时从 Mod 设置读取（含拖拽排序结果）；未保存过顺序时即默认顺序。
	public readonly List<PreviewSection> SectionOrder = PreviewSectionOrderUtil.LoadFromSettings();

	/// <summary>本次窗口内的预览偏好（分组顺序 / 折叠状态）是否改动过、尚未落盘。</summary>
	private bool previewPrefsPendingFlush;

	/// <summary>本窗口独立的外形对比状态（朝向、影子 Pawn、调试会话归属）；窗口关闭时随状态一起释放。</summary>
	public readonly PreviewAppearanceState Appearance = new();

	/// <summary>本窗口独立的预览快照缓存；窗口关闭时随状态一起释放。</summary>
	public readonly GenePreviewCache Cache = new();

	/// <summary>外形“快捷预览”专用的快照缓存（在当前选择上追加鼠标悬停基因），避免与主快照缓存互相覆盖。</summary>
	public readonly GenePreviewCache QuickCache = new();

	/// <summary>汇总模式快照缓存：按来源列表 + 范围过滤复用，不读取 Pawn；窗口关闭时随状态一起释放。</summary>
	public readonly GeneSummaryCache SummaryCache = new();

	/// <summary>对比 / 汇总模式；仅当前窗口实例有效，不写设置、不存档。</summary>
	public PreviewViewMode Mode = PreviewViewMode.Compare;

	/// <summary>汇总模式的来源过滤范围（全部基因 / 异种基因 / 系谱基因）；仅 Pawn 来源使用，默认全部基因。</summary>
	public GenePreviewScope Scope = GenePreviewScope.All;

	/// <summary>装配器汇总模式的来源页签（仅装配器窗口使用，实例内状态）。</summary>
	public AssemblerSummaryTab AssemblerSummaryTab = AssemblerSummaryTab.TargetPawn;

	/// <summary>汇总模式基因区按三大属性降序排序的临时状态；None 表示原版顺序。</summary>
	public SummaryGeneSort SummaryGeneSort = SummaryGeneSort.None;

	public Vector2 PreviewScroll;

	/// <summary>处于折叠状态的预览分组（从 Mod 设置加载；默认全部展开）；折叠状态跨窗口、跨存档共享。</summary>
	public readonly HashSet<PreviewSection> CollapsedSections = PreviewSectionOrderUtil.LoadCollapsedFromSettings();

	/// <summary>当前按下的分组标题栏（可能是点击折叠，也可能是开始拖拽排序）。</summary>
	public PreviewSection? DraggingSection;

	/// <summary>是否已超过拖拽阈值，进入分组排序状态。</summary>
	public bool DragActive;

	public Vector2 DragStartMouse;

	/// <summary>属性变化区是否显示“当前属性总值 → 模拟后属性总值”，而不是只比较基因直接修正。</summary>
	public bool ShowStatTotals;

	public GeneDef? HoveredGene;

	/// <summary>本帧鼠标悬停到的基因；帧末再写回 HoveredGene，这样同一帧内所有卡片都能基于上一帧的悬停状态高亮冲突。</summary>
	public GeneDef? HoveredGeneNext;

	public bool IsSectionCollapsed(PreviewSection section)
	{
		return CollapsedSections.Contains(section);
	}

	public void ToggleSection(PreviewSection section)
	{
		if (!CollapsedSections.Add(section))
		{
			CollapsedSections.Remove(section);
		}
		// 折叠状态同样是跨窗口、跨存档共享的界面偏好：写回 Mod 设置，并在本帧面板绘制结束时统一落盘一次。
		AsqGeneAssemblerPreviewSettings.SetCollapsedPreviewSections(CollapsedSections);
		previewPrefsPendingFlush = true;
	}

	/// <summary>把当前分组顺序写回 Mod 设置（只在顺序变化时标记待落盘，拖拽过程中不写文件）。</summary>
	public void PersistSectionOrder()
	{
		AsqGeneAssemblerPreviewSettings.SetPreviewSectionOrder(PreviewSectionOrderUtil.ToNames(SectionOrder));
		previewPrefsPendingFlush = true;
	}

	/// <summary>
	/// 分组拖拽结束（鼠标已抬起）或折叠点击后统一写盘一次，让基因页签等没有独立关闭窗口的宿主也能保存偏好；
	/// 普通窗口仍沿用关闭时 Flush，这里写入后脏标记已清除，不会重复写。
	/// </summary>
	public void FlushPendingPreviewPrefs()
	{
		if (!previewPrefsPendingFlush || DraggingSection.HasValue)
		{
			return;
		}

		previewPrefsPendingFlush = false;
		try
		{
			AsqGeneAssemblerPreviewSettings.Flush();
		}
		catch (Exception ex)
		{
			// 本方法在面板绘制的 finally 中调用：写入异常不能掩盖原本的绘制异常，也不能打断当前帧。
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 保存预览分组偏好失败：\n" + ex, 0x4A1B2C74);
		}
	}
}