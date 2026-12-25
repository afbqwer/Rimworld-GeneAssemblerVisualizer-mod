using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>人物分组：仅用于展示分组与排序，不作为候选资格判断。</summary>
internal enum PawnPickerCategory
{
	Colonist = 0,
	PrisonerOrSlave = 1,
	Other = 2
}

/// <summary>沙盒导入与植入目标选择共用的人物展示辅助：肖像、分组、副标题、搜索文本、基因图标。</summary>
internal static class PawnPickerSupport
{
	public const float RowPortraitSize = 52f;

	public const float HeaderPortraitSize = 44f;

	/// <summary>按优先级判定展示分组，避免重叠：囚犯与奴隶 → 殖民者 → 其他。</summary>
	public static PawnPickerCategory Classify(Pawn pawn, bool forImplantTarget)
	{
		if (pawn.IsPrisonerOfColony || pawn.IsSlaveOfColony)
		{
			return PawnPickerCategory.PrisonerOrSlave;
		}
		bool colonist = forImplantTarget ? pawn.IsColonistPlayerControlled : pawn.IsColonist;
		if (colonist)
		{
			return PawnPickerCategory.Colonist;
		}
		return PawnPickerCategory.Other;
	}

	public static string CategoryLabelKey(PawnPickerCategory category, bool forImplantTarget)
	{
		if (forImplantTarget)
		{
			return category switch
			{
				PawnPickerCategory.Colonist => "Asq_ImplantTarget_SectionColonist",
				PawnPickerCategory.PrisonerOrSlave => "Asq_ImplantTarget_SectionPrisonerOrSlave",
				_ => "Asq_ImplantTarget_SectionGhoulOrOther"
			};
		}
		return category switch
		{
			PawnPickerCategory.Colonist => "Asq_SandboxImport_SectionColonist",
			PawnPickerCategory.PrisonerOrSlave => "Asq_SandboxImport_SectionPrisonerOrSlave",
			_ => "Asq_SandboxImport_SectionOther"
		};
	}

	public static bool IsValidPawnOnCurrentMap(Pawn? pawn)
	{
		return pawn != null && GeneAssemblerUtil.IsValidOnCurrentMap(pawn) && pawn.genes != null;
	}

	/// <summary>副标题：原版信息卡里的种族描述“种族 (异种类型)”。</summary>
	public static string BuildSubtitle(Pawn pawn)
	{
		string race = pawn.def?.LabelCap.ToString() ?? string.Empty;		
		string xenotype = pawn.genes?.XenotypeLabelCap.ToString() ?? "Unknown".Translate().CapitalizeFirst();
		return "Asq_PawnPicker_Subtitle".Translate(race, xenotype);
	}

	public static string BuildRowTooltip(Pawn pawn)
	{
		return ImplantPreviewUtil.BuildPawnTooltip(pawn);
	}

	/// <summary>全部基因（系谱 + 异种）去重排序后的图标列表；人物选择窗口统一使用。</summary>
	public static List<GeneDef> BuildAllGeneIcons(Pawn pawn)
	{
		List<GeneDef> icons = new();
		HashSet<GeneDef> seen = new();
		Pawn_GeneTracker? tracker = pawn.genes;
		if (tracker != null)
		{
			AppendGeneDefs(tracker.Endogenes, icons, seen);
			AppendGeneDefs(tracker.Xenogenes, icons, seen);
		}
		SortIcons(icons);
		return icons;
	}

	private static void AppendGeneDefs(List<Gene>? genes, List<GeneDef> icons, HashSet<GeneDef> seen)
	{
		if (genes == null)
		{
			return;
		}
		for (int i = 0; i < genes.Count; i++)
		{
			GeneDef? def = genes[i]?.def;
			if (def != null && seen.Add(def))
			{
				icons.Add(def);
			}
		}
	}

	public static void SortIcons(List<GeneDef> icons)
	{
		icons.Sort(GeneRowIconOrder.Compare);
		GeneRowIconOrder.CapPriorityArchites(icons, x => x);
	}

	public static string BuildSearchText(Pawn pawn, IReadOnlyList<GeneDef>? extraGenes)
	{
		StringBuilder sb = new StringBuilder(160);
		sb.Append(pawn.LabelShortCap).Append('\n');
		sb.Append(pawn.KindLabel).Append('\n');
		sb.Append(pawn.def?.LabelCap.ToString()).Append('\n');
		sb.Append(pawn.genes?.XenotypeLabelCap.ToString()).Append('\n');
		if (extraGenes != null)
		{
			for (int i = 0; i < extraGenes.Count; i++)
			{
				GeneDef? gene = extraGenes[i];
				if (gene != null)
				{
					sb.Append(gene.defName).Append('\n');
					sb.Append(gene.label).Append('\n');
				}
			}
		}
		return sb.ToString();
	}

	public static Texture GetFallbackIcon(Pawn pawn)
	{
		return pawn.genes?.Xenotype?.Icon ?? XenotypeIconDefOf.Basic.Icon;
	}

	public static float ShowPortraitsToggleWidth()
	{
		return Mathf.Max(80f, Text.CalcSize("Asq_PawnPicker_ShowPortraits".Translate()).x + 30f);
	}

	public static float QuickSelectToggleWidth()
	{
		return Mathf.Max(80f, Text.CalcSize("Asq_PawnPicker_QuickSelect".Translate()).x + 30f);
	}

	/// <summary>选择人物窗口右上角“快速选择”开关：悬停即选中，点击直接确认并关闭窗口。</summary>
	public static void DrawQuickSelectToggle(Rect rect, ref bool quickSelectMode)
	{
		bool value = quickSelectMode;
		Widgets.CheckboxLabeled(rect, "Asq_PawnPicker_QuickSelect".Translate(), ref value);
		if (value != quickSelectMode)
		{
			quickSelectMode = value;
			AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.quickPawnSelect, value);
			AsqGeneAssemblerPreviewSettings.Flush();
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
		}
		if (Mouse.IsOver(rect))
		{
			TooltipHandler.TipRegion(rect, "Asq_PawnPicker_QuickSelectDesc".Translate());
		}
	}

	/// <summary>窗口右上角“显示肖像”开关：切换后立即写入设置文件。</summary>
	public static void DrawShowPortraitsToggle(Rect rect)
	{
		bool value = AsqGeneAssemblerPreviewSettings.showPawnPortraits;
		Widgets.CheckboxLabeled(rect, "Asq_PawnPicker_ShowPortraits".Translate(), ref value);
		if (value != AsqGeneAssemblerPreviewSettings.showPawnPortraits)
		{
			AsqGeneAssemblerPreviewSettings.Set(ref AsqGeneAssemblerPreviewSettings.showPawnPortraits, value);
			AsqGeneAssemblerPreviewSettings.Flush();
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
		}
		if (Mouse.IsOver(rect))
		{
			TooltipHandler.TipRegion(rect, "Asq_PawnPicker_ShowPortraitsDesc".Translate());
		}
	}
}

/// <summary>窗口实例内的人物肖像缓存：只在 Repaint 事件取图，每帧限量烘焙，窗口关闭即释放。</summary>
internal sealed class PawnPortraitCache
{
	// 首次烘焙一张人物肖像（含渲染树与 GPU 上传）约 2~3ms；每帧最多烘焙一张，其余行先用异种型图标占位，后续帧补齐。
	private const int MaxBakesPerFrame = 1;

	private readonly Dictionary<(Pawn, float), Texture?> cache = new();

	private bool loggedFailure;

	private int bakeFrame = -1;

	private int bakesThisFrame;

	public Texture? Get(Pawn pawn, float size)
	{
		if (cache.TryGetValue((pawn, size), out Texture? cached))
		{
			return cached;
		}
		// 行肖像与头部肖像尺寸不同：同一人物任一尺寸已烘焙过就直接复用纹理（缩放到目标矩形绘制），避免重复烘焙。
		float otherSize = size == PawnPickerSupport.RowPortraitSize
			? PawnPickerSupport.HeaderPortraitSize
			: PawnPickerSupport.RowPortraitSize;
		if (cache.TryGetValue((pawn, otherSize), out Texture? other))
		{
			return other;
		}
		if (Event.current == null || Event.current.type != EventType.Repaint)
		{
			return null;
		}
		int frame = Time.frameCount;
		if (frame != bakeFrame)
		{
			bakeFrame = frame;
			bakesThisFrame = 0;
		}
		if (bakesThisFrame >= MaxBakesPerFrame)
		{
			return null;
		}
		bakesThisFrame++;
		Texture? result = null;
		try
		{
			result = PortraitsCache.Get(pawn, new Vector2(size, size), Rot4.South);
		}
		catch (Exception ex)
		{
			if (!loggedFailure)
			{
				loggedFailure = true;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取人物肖像失败，已回退到异种型图标：\n" + ex, 0x4A1B2C7A);
			}
		}
		cache[(pawn, size)] = result;
		return result;
	}

	/// <summary>解析列表行 / 右栏头部图标：优先肖像原样绘制，失败回退当前异种型图标并按 IconColor 着色。</summary>
	public (Texture Icon, bool Tint) ResolveIcon(Pawn pawn, float size)
	{
		Texture? portrait = Get(pawn, size);
		if (portrait != null)
		{
			return (portrait, false);
		}
		return (PawnPickerSupport.GetFallbackIcon(pawn), true);
	}

	public void Remove(Pawn pawn)
	{
		cache.Remove((pawn, PawnPickerSupport.RowPortraitSize));
		cache.Remove((pawn, PawnPickerSupport.HeaderPortraitSize));
	}

	public void Clear()
	{
		cache.Clear();
	}
}
