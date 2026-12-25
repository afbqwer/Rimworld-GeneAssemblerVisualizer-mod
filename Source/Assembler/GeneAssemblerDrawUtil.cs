using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

internal static class GeneAssemblerDrawUtil
{
	// 基因卡尺寸直接复用原版 GeneCreationDialogBase.GeneSize（87×68），随原版排版同步。
	public static readonly float GeneCardWidth = GeneCreationDialogBase.GeneSize.x;

	public static readonly float GeneCardHeight = GeneCreationDialogBase.GeneSize.y;

	// 原版 DrawBiostats 占用 34px，但实际文字/高亮可延伸到 38px；额外预留 4px 间距，避免压到基因卡。
	public const float BiostatsWidth = GeneUIUtility.BiostatsWidth;

	// 紧凑基因组块左右各留 4px 内边距；基因卡纵向上下也用同一内边距。
	public const float CompactPackPadding = 4f;

	public static readonly float GeneTileWidth = CompactPackPadding * 2f + BiostatsWidth + GeneCardWidth;

	// 原版基因组块高度：基因卡高度 + 上下各 4px 内边距（68 + 8 = 76）。
	public static readonly float GeneTileHeight = GeneCardHeight + CompactPackPadding * 2f;

	public const float TileGap = 4f;

	public static float CompactPackRowStep => GeneTileHeight + TileGap;

	// 预览面板与模板选择器共用的迷你基因组块：小图标默认 48×48，可切换为与原版一致的 64×64 全尺寸图标。
	public const float MiniPackGeneSize = 48f;

	public const float MiniPackFullGeneSize = 64f;

	/// <summary>Tiny 文本条基准高度：小尺寸名字条与所有尺寸的上部属性条都使用 13px。</summary>
	private const float MiniPackTextBarHeight = 13f;

	public const float MiniPackGeneGap = 3f;

	public const float MiniPackGap = 4f;

	public static float MiniPackActiveGeneSize => AsqGeneAssemblerPreviewSettings.miniIconFullSize ? MiniPackFullGeneSize : MiniPackGeneSize;

	public static float MiniPackActiveHeight => MiniPackActiveGeneSize;

	public static float MiniPackActiveRowStep => MiniPackActiveHeight + MiniPackGap;

	public static readonly Color ArchiteStatColor = new(0.45f, 0.92f, 0.55f, 1f);

	public static readonly Color ComplexityStatColor = new(0.45f, 0.76f, 1f, 1f);

	public static readonly Color MetabolismStatColor = new(1f, 0.45f, 0.42f, 1f);

	public static readonly Color SelectedOutline = new(1f, 1f, 0.7f, 1f);

	public static readonly Color UnselectedOutline = new(1f, 1f, 1f, 0.14f);

	public static readonly Color TileBackground = new(0.11f, 0.11f, 0.11f, 0.55f);

	public static readonly Color OkColor = new(0.48f, 0.88f, 0.58f, 1f);

	public static readonly Color FailColor = new(0.96f, 0.44f, 0.42f, 1f);

	public static readonly Color WarnColor = new(0.95f, 0.78f, 0.38f, 1f);

	/// <summary>与悬停基因冲突时的 1px 红框颜色。</summary>
	public static readonly Color ConflictBorderColor = new(1f, 0.32f, 0.30f, 0.95f);

	/// <summary>冲突基因的半透明红底高光（替代原先几乎看不见的 4% 白高光叠加）。</summary>
	public static readonly Color ConflictFillColor = new(1f, 0.28f, 0.25f, 0.30f);

	/// <summary>搜索结果（单基因组整体 / 多基因组中的命中基因卡）使用的半透明黄色高光。</summary>
	public static readonly Color SearchFillColor = new(0.95f, 0.78f, 0.38f, 0.18f);

	/// <summary>含收藏基因的基因组底色高光（画在内容下层）。</summary>
	public static readonly Color FavoriteFillColor = new(0.22f, 0.85f, 0.42f, 0.20f);

	/// <summary>含收藏基因的基因组上层薄染，确保不透明基因图标也呈现绿色。</summary>
	public static readonly Color FavoriteOverlayColor = new(0.20f, 0.82f, 0.38f, 0.14f);

	/// <summary>含收藏基因的基因组 1px 绿色边框。</summary>
	public static readonly Color FavoriteBorderColor = new(0.42f, 0.95f, 0.54f, 0.95f);

	/// <summary>判断基因列表中是否至少有一个已收藏基因。</summary>
	public static bool ContainsFavoriteGene(IReadOnlyList<GeneDef>? genes)
	{
		if (genes == null)
		{
			return false;
		}
		for (int i = 0; i < genes.Count; i++)
		{
			if (AsqGeneAssemblerPreviewSettings.IsGeneFavorite(genes[i]))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>绘制含收藏基因基因组的 1px 绿框。</summary>
	public static void DrawFavoriteBorder(Rect rect)
	{
		Color old = GUI.color;
		GUI.color = FavoriteBorderColor;
		Widgets.DrawBox(rect, 1);
		GUI.color = old;
	}

	/// <summary>绘制冲突基因的 1px 红框。</summary>
	public static void DrawConflictBorder(Rect rect)
	{
		Color old = GUI.color;
		GUI.color = ConflictBorderColor;
		Widgets.DrawBox(rect, 1);
		GUI.color = old;
	}

	/// <summary>绘制搜索命中的 1px 黄框。</summary>
	public static void DrawSearchBorder(Rect rect)
	{
		Color old = GUI.color;
		GUI.color = WarnColor;
		Widgets.DrawBox(rect, 1);
		GUI.color = old;
	}

	/// <summary>橙色：提示会导致基因失效的警告（覆盖系谱、冲突抑制、基因库未供电等）。</summary>
	public static readonly Color OrangeColor = new(0.96f, 0.56f, 0.2f, 1f);

	public static readonly Color SubtleGray = new(0.68f, 0.68f, 0.72f, 1f);

	public static bool IsRepaintEvent()
	{
		return Event.current != null && Event.current.type == EventType.repaint;
	}

	/// <summary>紧凑基因组块宽度：左右内边距 + 生统列 + 横排基因卡。</summary>
	public static float CompactPackWidth(int geneCount)
	{
		int count = Mathf.Max(1, geneCount);
		return CompactPackPadding * 2f + BiostatsWidth + count * GeneCardWidth + (count - 1) * TileGap;
	}

	/// <summary>紧凑基因块单个条目所需的上下文；以值类型结构传入，避免每瓦片分配闭包。</summary>
	public readonly struct PackTileContext
	{
		public readonly PackInfo Info;

		public readonly SelectionSummary Selection;

		public readonly AssemblerUIState State;

		/// <summary>多基因组的搜索结果：true 时对 MatchedGenes 中的基因卡画 1px 黄框 + 半透明黄底。</summary>
		public readonly bool HighlightMatchedGenes;

		public PackTileContext(PackInfo info, SelectionSummary selection, AssemblerUIState state, bool highlightMatchedGenes = false)
		{
			Info = info;
			Selection = selection;
			State = state;
			HighlightMatchedGenes = highlightMatchedGenes;
		}
	}

	private static bool IsOverridden(GeneDef gene, PackTileContext context)
	{
		return context.Info.Selected && context.Selection.SuppressedSet.Contains(gene);
	}

	private static bool IsConflict(GeneDef gene, PackTileContext context)
	{
		GeneDef? hovered = context.State.HoveredGene;
		return hovered != null && hovered != gene && PreviewGeneRules.ConflictsWith(gene, hovered);
	}

	private static string? PackGeneTooltip(GeneDef gene, PackTileContext context)
	{
		return AssemblerTooltipUtil.BuildPackGeneTooltip(context.Info, gene, context.Selection);
	}

	/// <summary>
	/// 绘制装配器同款紧凑基因组块主体（左侧生统列 + 右侧横排基因卡）。调用前应先绘制背景。
	/// geneLimit 小于 0 时绘制全部基因；返回当前悬停的基因卡（没有则返回 null）。
	/// </summary>
	public static GeneDef? DrawCompactPackContent(
		Rect rect,
		IReadOnlyList<GeneDef> genes,
		int complexity,
		int metabolism,
		int archites,
		PackTileContext context,
		int geneLimit = -1)
	{
		float curX = rect.xMin + CompactPackPadding;
		GeneUIUtility.DrawBiostats(complexity, metabolism, archites, ref curX, rect.yMin, CompactPackPadding);
		curX += CompactPackPadding;
		int count = geneLimit < 0 ? genes.Count : Mathf.Min(geneLimit, genes.Count);
		GeneDef? hovered = null;
		for (int i = 0; i < count; i++)
		{
			GeneDef gene = genes[i];
			Rect cardRect = new(curX, rect.yMin + CompactPackPadding, GeneCardWidth, GeneCardHeight);
			bool overridden = IsOverridden(gene, context);
			bool conflict = IsConflict(gene, context);
			bool searchMatch = context.HighlightMatchedGenes && context.Info.MatchedGenes.Contains(gene);
			// 提示文案只在卡片悬停时再构造闭包，避免每个基因每事件分配一次。
			Func<string>? extraTooltip = null;
			if (Mouse.IsOver(cardRect))
			{
				GeneDef captured = gene;
				extraTooltip = () => PackGeneTooltip(captured, context) ?? string.Empty;
			}
			DrawGeneCardOnly(cardRect, gene, overridden, conflict, searchMatch, extraTooltip);
			if (Mouse.IsOver(cardRect))
			{
				hovered = gene;
				context.State.HoveredGeneNext = gene;
			}
			curX += GeneCardWidth + TileGap;
		}
		return hovered;
	}

	/// <summary>
	/// 命中测试：紧凑基因组块内鼠标所在的具体基因卡，不在任何基因卡上时返回 null。
	/// 坐标推进与 DrawCompactPackContent 完全一致（4px 内边距 + 原版 DrawBiostats 推进 34px + 4px 间距）。
	/// </summary>
	public static GeneDef? PackGeneAt(Rect rect, IReadOnlyList<GeneDef> genes, Vector2 point)
	{
		if (genes == null || !rect.Contains(point))
		{
			return null;
		}
		float curX = rect.xMin + CompactPackPadding + 34f + CompactPackPadding;
		float cardY = rect.yMin + CompactPackPadding;
		for (int i = 0; i < genes.Count; i++)
		{
			Rect cardRect = new(curX, cardY, GeneCardWidth, GeneCardHeight);
			if (cardRect.Contains(point))
			{
				return genes[i];
			}
			curX += GeneCardWidth + TileGap;
		}
		return null;
	}

	/// <summary>迷你基因组块在给定宽度内最多可显示的基因图标数量。</summary>
	public static int MiniPackVisibleGenes(int geneCount, float contentWidth)
	{
		if (geneCount <= 0)
		{
			return 0;
		}
		int maxVisible = Mathf.Max(1, Mathf.FloorToInt(
			(contentWidth + MiniPackGeneGap) / (MiniPackActiveGeneSize + MiniPackGeneGap)));
		return Mathf.Min(geneCount, maxVisible);
	}

	public static float MiniPackWidth(int visibleGenes)
	{
		if (visibleGenes <= 0)
		{
			return 0f;
		}
		return visibleGenes * MiniPackActiveGeneSize + (visibleGenes - 1) * MiniPackGeneGap;
	}

	public static Rect PlaceMiniTile(float width, float left, float contentWidth, ref float x, ref float y)
	{
		width = Mathf.Min(width, contentWidth);
		if (x > left && x + width > left + contentWidth + 0.01f)
		{
			x = left;
			y += MiniPackActiveRowStep;
		}
		Rect rect = new(x, y, width, MiniPackActiveHeight);
		x += width + MiniPackGap;
		return rect;
	}

	private sealed class MiniGeneStatsCache
	{
		public string? ArchiteLabel;

		public string ComplexityLabel = string.Empty;

		public string MetabolismLabel = string.Empty;

		public float ArchiteWidth;

		public float ComplexityWidth;

		public float MetabolismWidth;

		public float SlashWidth;

		public float ContentWidth;
	}

	private sealed class MiniGeneNameCache
	{
		public float Width = -1f;

		public string Text = string.Empty;
	}

	/// <summary>迷你图标属性条文案与宽度缓存；每个基因只做一次 Int→String 与 Text.CalcSize。</summary>
	private static readonly Dictionary<GeneDef, MiniGeneStatsCache> MiniGeneStatsCaches = new();

	/// <summary>迷你图标底部截断名称缓存；按基因与当前像素宽度复用，避免每个 OnGUI 事件重复截断测量。</summary>
	private static readonly Dictionary<GeneDef, MiniGeneNameCache> MiniGeneNameCaches = new();

	/// <summary>Def 重载 / 换语言后清理图标文本测量缓存。</summary>
	public static void ClearCaches()
	{
		MiniGeneStatsCaches.Clear();
		MiniGeneNameCaches.Clear();
	}

	/// <summary>
	/// 在迷你基因图标顶部绘制基因自身属性，使用紧凑的“A/C/M”数值格式（如 1/2/3）：
	/// 左起依次为超凡胶囊（绿色）、复杂性（蓝色）、代谢率（红色）；非超凡基因只显示后两项。
	/// </summary>
	private static void DrawMiniGeneStats(Rect iconRect, GeneDef gene, bool dimmed)
	{
		if (gene.biostatArc == 0 && gene.biostatCpx == 0 && gene.biostatMet == 0)
		{
			return;
		}
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		bool oldWordWrap = Text.WordWrap;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Tiny;
		Text.WordWrap = false;
		Text.Anchor = TextAnchor.MiddleLeft;
		try
		{
			if (!MiniGeneStatsCaches.TryGetValue(gene, out MiniGeneStatsCache? stats))
			{
				stats = BuildMiniGeneStatsCache(gene);
				MiniGeneStatsCaches[gene] = stats;
			}
			float contentWidth = stats.ContentWidth;
			float stripHeight = Mathf.Min(iconRect.height, MiniPackTextBarHeight);
			float stripY = iconRect.yMin + 1f;
			// 与底部基因名保持同一种背景样式：整行宽度、同样的 Tiny 行高、使用原版 TexUI.GrayTextBG。
			Rect stripRect = new(iconRect.x + 1f, stripY, Mathf.Max(1f, iconRect.width - 2f), stripHeight);
			GUI.color = Color.white;
			GUI.DrawTexture(stripRect, TexUI.GrayTextBG);
			GUI.color = oldColor;
			Color slashColor = new(0.86f, 0.86f, 0.90f, dimmed ? 0.72f : 0.90f);
			float x = iconRect.center.x - contentWidth / 2f;
			if (stats.ArchiteLabel != null)
			{
				DrawMiniStatSegment(new Rect(x, stripY, stats.ArchiteWidth, stripHeight), stats.ArchiteLabel, ArchiteStatColor);
				x += stats.ArchiteWidth;
				DrawMiniStatSegment(new Rect(x, stripY, stats.SlashWidth, stripHeight), "/", slashColor);
				x += stats.SlashWidth;
			}
			DrawMiniStatSegment(new Rect(x, stripY, stats.ComplexityWidth, stripHeight), stats.ComplexityLabel, ComplexityStatColor);
			x += stats.ComplexityWidth;
			DrawMiniStatSegment(new Rect(x, stripY, stats.SlashWidth, stripHeight), "/", slashColor);
			x += stats.SlashWidth;
			DrawMiniStatSegment(new Rect(x, stripY, stats.MetabolismWidth, stripHeight), stats.MetabolismLabel, MetabolismStatColor);
		}
		finally
		{
			GUI.color = oldColor;
			Text.WordWrap = oldWordWrap;
			Text.Anchor = oldAnchor;
			Text.Font = oldFont;
		}
	}

	/// <summary>调用前 Text.Font 已设为 Tiny，保证宽度缓存与绘制字体一致。</summary>
	private static MiniGeneStatsCache BuildMiniGeneStatsCache(GeneDef gene)
	{
		string? architeLabel = gene.biostatArc > 0 ? gene.biostatArc.ToString() : null;
		string complexityLabel = gene.biostatCpx.ToString();
		string metabolismLabel = gene.biostatMet.ToString();
		float slashWidth = Text.CalcSize("/").x;
		float architeWidth = architeLabel != null ? Text.CalcSize(architeLabel).x : 0f;
		float complexityWidth = Text.CalcSize(complexityLabel).x;
		float metabolismWidth = Text.CalcSize(metabolismLabel).x;
		return new MiniGeneStatsCache
		{
			ArchiteLabel = architeLabel,
			ComplexityLabel = complexityLabel,
			MetabolismLabel = metabolismLabel,
			SlashWidth = slashWidth,
			ArchiteWidth = architeWidth,
			ComplexityWidth = complexityWidth,
			MetabolismWidth = metabolismWidth,
			ContentWidth = architeWidth + complexityWidth + metabolismWidth + slashWidth * (architeLabel != null ? 2f : 1f)
		};
	}

	private static void DrawMiniStatSegment(Rect rect, string label, Color color)
	{
		Color oldColor = GUI.color;
		GUI.color = color;
		Widgets.Label(rect, label);
		GUI.color = oldColor;
	}

	private static Texture2D? miniGeneBgXeno;

	private static Texture2D? miniGeneBgEndo;

	private static Texture2D? miniGeneBgArchite;

	private static bool miniGeneBgsLoaded;

	/// <summary>
	/// 绘制单个 48×48 迷你基因图标；dimmed 用于被抑制、被覆盖或模板中缺失的基因组。
	/// allowDecorations 为 true 时按 Mod 设置绘制原版风格的基因背景与基因名称；
	/// 模板列表里的 22px 行内小图标传 false，保持紧凑样式。
	/// </summary>
	public static void DrawMiniGeneIcon(
		Rect iconRect,
		GeneDef gene,
		bool dimmed,
		bool conflictHighlight,
		GeneType geneType = GeneType.Xenogene,
		bool allowDecorations = true,
		Color? fillOverride = null,
		float dimmedIconAlpha = 0.55f)
	{
		bool showBackground = allowDecorations && AsqGeneAssemblerPreviewSettings.miniIconBackground;
		bool showName = allowDecorations && AsqGeneAssemblerPreviewSettings.miniIconName;
		bool showStats = allowDecorations && AsqGeneAssemblerPreviewSettings.miniIconStats;

		if (!allowDecorations)
		{
			// 行内小图标与对话框一致：原版 Dialog_SelectXenogerm 用 22×22 矩形 + 1.25 倍缩放绘制（视觉约 27.5px）。
			// 之前这里内缩 1.5px 再乘 0.9（视觉仅约 17px），虽然尺寸数值一样但看起来明显比原版小。
			Color rowIconColor = gene.IconColor;
			if (dimmed)
			{
				rowIconColor.a *= dimmedIconAlpha;
			}
			Widgets.DefIcon(iconRect, gene, null, 1.25f, null, false, rowIconColor);
			if (conflictHighlight)
			{
				DrawConflictBorder(iconRect);
			}
			return;
		}

		Color oldColor = GUI.color;
		Color fill = fillOverride ?? (dimmed
			? new Color(0.30f, 0.08f, 0.08f, 0.92f)
			: new Color(0.30f, 0.27f, 0.20f, 0.95f));

		if (showBackground && MiniGeneBackground(gene, geneType) is Texture2D background)
		{
			GUI.color = dimmed ? new Color(1f, 1f, 1f, 0.55f) : Color.white;
			GUI.DrawTexture(iconRect, background);
			GUI.color = Color.white;
			if (dimmed)
			{
				Widgets.DrawBoxSolid(iconRect, new Color(fill.r, fill.g, fill.b, 0.35f));
			}
		}
		else
		{
			Widgets.DrawBoxSolid(iconRect, fill);
		}
		GUI.color = oldColor;

		if (conflictHighlight)
		{
			Widgets.DrawBoxSolid(iconRect, ConflictFillColor);
		}

		Color iconColor = gene.IconColor;
		if (dimmed)
		{
			iconColor.a *= dimmedIconAlpha;
		}
		Widgets.DefIcon(iconRect, gene, null, 0.9f, null, false, iconColor);

		if (showStats)
		{
			DrawMiniGeneStats(iconRect, gene, dimmed);
		}

		if (showName)
		{
			DrawMiniGeneName(iconRect, gene, dimmed);
		}

		if (conflictHighlight)
		{
			DrawConflictBorder(iconRect);
		}
	}

	/// <summary>
	/// 绘制当前环境解析不到的基因占位图标：暗红底、红色问号边框；开启基因名设置时底部显示原始 defName。
	/// </summary>
	public static void DrawMiniMissingGeneIcon(Rect iconRect, string defName)
	{
		bool showName = AsqGeneAssemblerPreviewSettings.miniIconName && !defName.NullOrEmpty();
		float barHeight = 0f;
		if (showName)
		{
			barHeight = iconRect.height >= MiniPackFullGeneSize - 0.5f
				? Mathf.Min(iconRect.height, Text.LineHeightOf(GameFont.Tiny))
				: Mathf.Min(iconRect.height, MiniPackTextBarHeight);
		}

		Color oldColor = GUI.color;
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		bool oldWordWrap = Text.WordWrap;
		try
		{
			Widgets.DrawBoxSolid(iconRect, new Color(0.30f, 0.08f, 0.08f, 0.92f));
			GUI.color = FailColor;
			Widgets.DrawBox(iconRect, 1);

			Text.Font = GameFont.Medium;
			Text.Anchor = TextAnchor.MiddleCenter;
			Text.WordWrap = false;
			GUI.color = FailColor;
			Rect symbolRect = iconRect;
			symbolRect.yMax -= barHeight;
			Widgets.Label(symbolRect, "?");

			if (showName)
			{
				Rect labelRect = new(iconRect.x + 1f, iconRect.yMax - barHeight, Mathf.Max(1f, iconRect.width - 2f), barHeight);
				GUI.color = Color.white;
				GUI.DrawTexture(labelRect, TexUI.GrayTextBG);
				GUI.color = FailColor;
				Text.Font = GameFont.Tiny;
				Text.Anchor = TextAnchor.MiddleCenter;
				Widgets.Label(labelRect, defName.Truncate(labelRect.width));
			}
		}
		finally
		{
			GUI.color = oldColor;
			Text.WordWrap = oldWordWrap;
			Text.Anchor = oldAnchor;
			Text.Font = oldFont;
		}
	}

	/// <summary>
	/// 计算行内基因图标能显示几个以及右侧 “+N” 文字宽度（调用前需把 Text.Font 设为 Tiny）。
	/// 图标按槽位排布、实际按 1.25 倍缩放绘制（与原版行内图标一致）；徽标只占文字本身宽度，
	/// 不再为黑底方框额外预留内边距，避免能多放一个图标时右侧空出一格。
	/// </summary>
	public static void ComputeRowGeneIconLayout(int geneCount, float textWidth, float iconSize, float step,
		out int shown, out int hidden, out string? badgeLabel, out float badgeWidth)
	{
		shown = 0;
		hidden = 0;
		badgeLabel = null;
		badgeWidth = 0f;
		if (geneCount <= 0 || textWidth < iconSize)
		{
			return;
		}

		const float badgeGap = 2f;
		int maxIcons = Mathf.Max(1, Mathf.FloorToInt((textWidth - iconSize) / step) + 1);
		if (geneCount <= maxIcons)
		{
			shown = geneCount;
			return;
		}

		shown = maxIcons;
		while (shown >= 1)
		{
			hidden = geneCount - shown;
			if (hidden <= 0)
			{
				shown = geneCount;
				hidden = 0;
				badgeLabel = null;
				badgeWidth = 0f;
				return;
			}
			string label = "+" + hidden;
			float width = Text.CalcSize(label).x;
			float iconsRight = (shown - 1) * step + iconSize;
			if (iconsRight + badgeGap + width <= textWidth)
			{
				badgeLabel = label;
				badgeWidth = width;
				return;
			}
			shown--;
		}

		// 极窄情况：连 1 个图标加徽标都放不下，只画图标、不画徽标。
		shown = Mathf.Max(1, Mathf.Min(geneCount, maxIcons));
		hidden = Mathf.Max(0, geneCount - shown);
		badgeLabel = null;
		badgeWidth = 0f;
	}

	/// <summary>与原版 GeneUIUtility.DrawGeneBasics 一致的基因背景贴图选择。</summary>
	private static Texture2D? MiniGeneBackground(GeneDef gene, GeneType geneType)
	{
		if (!miniGeneBgsLoaded)
		{
			miniGeneBgsLoaded = true;
			miniGeneBgXeno = ContentFinder<Texture2D>.Get("UI/Icons/Genes/GeneBackground_Xenogene", false);
			miniGeneBgEndo = ContentFinder<Texture2D>.Get("UI/Icons/Genes/GeneBackground_Endogene", false);
			miniGeneBgArchite = ContentFinder<Texture2D>.Get("UI/Icons/Genes/GeneBackground_ArchiteGene", false);
		}
		if (gene.biostatArc > 0)
		{
			return miniGeneBgArchite;
		}
		return geneType == GeneType.Endogene ? miniGeneBgEndo : miniGeneBgXeno;
	}

	/// <summary>在迷你基因图标底部叠加原版风格的灰底基因名称（过长时截断，完整信息见悬停提示）。</summary>
	private static void DrawMiniGeneName(Rect iconRect, GeneDef gene, bool dimmed)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		bool oldWordWrap = Text.WordWrap;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Tiny;
		// 小尺寸名字条按 13px；64 全尺寸名字条恢复为 Tiny 实际行高（上部属性条仍固定 13px）。
		float barHeight = iconRect.height >= MiniPackFullGeneSize - 0.5f
			? Mathf.Min(iconRect.height, Text.LineHeightOf(GameFont.Tiny))
			: Mathf.Min(iconRect.height, MiniPackTextBarHeight);
		Rect labelRect = new(iconRect.x + 1f, iconRect.yMax - barHeight, Mathf.Max(1f, iconRect.width - 2f), barHeight);
		GUI.color = Color.white;
		GUI.DrawTexture(labelRect, TexUI.GrayTextBG);
		GUI.color = dimmed ? ColoredText.SubtleGrayColor : Color.white;
		// 名字文字在 13px 背景条内垂直居中（相比 LowerCenter 会随背景一起下移）。
		Text.Anchor = TextAnchor.MiddleCenter;
		// 迷你图标高度有限，名称强制单行显示，避免换行后遮住图标主体。
		Text.WordWrap = false;
		try
		{
			if (!MiniGeneNameCaches.TryGetValue(gene, out MiniGeneNameCache? cache))
			{
				cache = new MiniGeneNameCache();
				MiniGeneNameCaches[gene] = cache;
			}
			if (cache.Width != labelRect.width)
			{
				cache.Width = labelRect.width;
				cache.Text = gene.LabelCap.ToString().Truncate(labelRect.width);
			}
			Widgets.Label(labelRect, cache.Text);
		}
		finally
		{
			Text.WordWrap = oldWordWrap;
			GUI.color = oldColor;
			Text.Anchor = oldAnchor;
			Text.Font = oldFont;
		}
	}

	/// <summary>标准 87×68 基因卡（基因包与模板预览内使用）。</summary>
	public static void DrawGeneCardOnly(
		Rect cardRect,
		GeneDef gene,
		bool overridden,
		bool conflictHighlight,
		bool searchMatch,
		Func<string>? extraTooltip)
	{
		// 底色先画在基因内容下层：冲突红底优先于搜索黄底；边框在内容上层描 1px（冲突红框优先）。
		if (conflictHighlight)
		{
			Widgets.DrawBoxSolid(cardRect, ConflictFillColor);
		}
		else if (searchMatch)
		{
			Widgets.DrawBoxSolid(cardRect, SearchFillColor);
		}
		// BS-09：清空 BS 静态绘制缓存（pCache），避免上一次查看 BS 角色留下的机甲 / 饮血者底色与别名污染我方卡片；
		// 绘制结束后还原原值，不影响 BS 自己的基因页。
		object? bsSavedCache = BsCompat.ClearDrawCache();
		try
		{
			GeneUIUtility.DrawGeneDef(gene, cardRect, GeneType.Xenogene, extraTooltip, doBackground: false, clickable: false, overridden);
		}
		finally
		{
			BsCompat.RestoreDrawCache(bsSavedCache);
		}
		if (conflictHighlight)
		{
			DrawConflictBorder(cardRect);
		}
		else if (searchMatch)
		{
			DrawSearchBorder(cardRect);
		}
		if (Mouse.IsOver(cardRect))
		{
			Widgets.DrawLightHighlight(cardRect);
		}
	}

	/// <summary>
	/// 与 GeneUIUtility.DrawBiostats 同款的三属性纵向组件（图标+数值+悬停提示），
	/// 但数值区宽度可指定，用于展示多个基因组相加后的总和。
	/// </summary>
	public static void DrawBiostatsWide(int gcx, int met, int arc, float x, float y, float margin, float width)
	{
		float rowStep = GeneCreationDialogBase.GeneSize.y / 3f;
		float rowHeight = Text.LineHeightOf(GameFont.Small);
		float curY = y + margin;
		DrawBiostatRow(x, curY, width, rowHeight, GeneUtility.GCXTex, gcx.ToString(), "Complexity", "ComplexityDesc");
		if (met != 0)
		{
			curY += rowStep;
			DrawBiostatRow(x, curY, width, rowHeight, GeneUtility.METTex, met.ToStringWithSign(), "Metabolism", "MetabolismDesc");
		}
		if (arc > 0)
		{
			curY += rowStep;
			DrawBiostatRow(x, curY, width, rowHeight, GeneUtility.ARCTex, arc.ToString(), "ArchitesRequired", "ArchitesRequiredDesc");
		}
	}

	private static void DrawBiostatRow(float x, float y, float width, float rowHeight, CachedTexture icon, string value, string labelKey, string descKey)
	{
		Rect rowRect = new(x, y, width, rowHeight);
		Texture2D? tex = icon?.Texture;
		if (tex != null)
		{
			GUI.DrawTexture(new Rect(x, y, rowHeight, rowHeight), tex);
		}
		Text.Anchor = TextAnchor.MiddleRight;
		Widgets.LabelFit(new Rect(x + rowHeight, y, Mathf.Max(0f, width - rowHeight), rowHeight), value);
		Text.Anchor = TextAnchor.UpperLeft;
		if (Mouse.IsOver(rowRect))
		{
			Widgets.DrawLightHighlight(rowRect);
			TooltipHandler.TipRegion(rowRect, labelKey.Translate().CapitalizeFirst().Colorize(ColoredText.TipSectionTitleColor) + "\n\n" + descKey.Translate());
		}
	}

	/// <summary>横向排列复杂度/代谢/胶囊三个迷你统计，用于多基因包标题行与模板预览。</summary>
	public static float DrawInlineStats(float x, float y, int cpx, int met, int arc)
	{
		float curX = x;
		curX = DrawInlineStat(curX, y, GeneUtility.GCXTex, cpx.ToString(), "Complexity", "ComplexityDesc");
		if (met != 0)
		{
			curX = DrawInlineStat(curX, y, GeneUtility.METTex, met.ToStringWithSign(), "Metabolism", "MetabolismDesc");
		}
		if (arc > 0)
		{
			curX = DrawInlineStat(curX, y, GeneUtility.ARCTex, arc.ToString(), "ArchitesRequired", "ArchitesRequiredDesc");
		}
		return curX;
	}

	private static float DrawInlineStat(float x, float y, CachedTexture icon, string value, string labelKey, string descKey)
	{
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Tiny;
		Vector2 valueSize = Text.CalcSize(value);
		float width = 16f + 2f + valueSize.x + 8f;
		Rect rect = new(x, y, width, 18f);
		if (Mouse.IsOver(rect))
		{
			Widgets.DrawLightHighlight(rect);
			TooltipHandler.TipRegion(rect,
				labelKey.Translate().CapitalizeFirst().Colorize(ColoredText.TipSectionTitleColor) + "\n\n" + descKey.Translate());
		}
		Texture2D? tex = icon?.Texture;
		if (tex != null)
		{
			GUI.DrawTexture(new Rect(x, y + 1f, 16f, 16f), tex);
		}
		Text.Anchor = TextAnchor.MiddleLeft;
		Widgets.Label(new Rect(x + 18f, y, valueSize.x + 4f, 18f), value);
		Text.Anchor = TextAnchor.UpperLeft;
		Text.Font = oldFont;
		return x + width;
	}

	public static void DrawCheckMark(Rect rect, bool ok)
	{
		Color oldColor = GUI.color;
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.MiddleCenter;
		GUI.color = ok ? OkColor : FailColor;
		Widgets.Label(rect, ok ? "✓" : "✗");
		Text.Anchor = TextAnchor.UpperLeft;
		GUI.color = oldColor;
		Text.Font = oldFont;
	}

	public static int RowCount(int itemCount, int columns)
	{
		return itemCount <= 0 ? 0 : (itemCount + columns - 1) / columns;
	}

	public static void DrawCenteredMessage(Rect rect, string title, string desc)
	{
		Text.Anchor = TextAnchor.MiddleCenter;
		Widgets.Label(new Rect(rect.xMin, rect.center.y - 24f, rect.width, 24f), title);
		Color old = GUI.color;
		GUI.color = SubtleGray;
		Text.Font = GameFont.Tiny;
		Widgets.Label(new Rect(rect.xMin + 8f, rect.center.y, rect.width - 16f, 36f), desc);
		Text.Font = GameFont.Small;
		GUI.color = old;
		Text.Anchor = TextAnchor.UpperLeft;
	}

	/// <summary>原版生统表的饥饿率倍率文案（如“饥饿率 x150%”）。</summary>
	public static string HungerRateLabel(int metabolism)
	{
		return "HungerRate".Translate() + " x"
			+ GeneTuning.MetabolismToFoodConsumptionFactorCurve.Evaluate(metabolism).ToStringPercent();
	}

	/// <summary>“最终代谢率：”前缀（不含数值）。</summary>
	public static string FinalMetabolismPrefix => "Asq_Preview_FinalMetabolism".Translate(string.Empty);

	public static string FinalMetabolismValue(int metabolism)
	{
		return metabolism.ToStringWithSign();
	}

	/// <summary>最终代谢率后的饥饿率倍率段（含前置分隔空格）。</summary>
	public static string FinalMetabolismHungerPart(int metabolism)
	{
		return "  " + HungerRateLabel(metabolism);
	}

	/// <summary>最终代谢率完整纯文本（标签 + 数值 + 饥饿率倍率）。</summary>
	public static string FinalMetabolismLabel(int metabolism, bool includeHunger = true)
	{
		return FinalMetabolismPrefix + FinalMetabolismValue(metabolism)
			+ (includeHunger ? FinalMetabolismHungerPart(metabolism) : string.Empty);
	}

	/// <summary>
	/// 绘制最终代谢率：仅数值使用警示色，标签与饥饿率倍率保持普通白色。
	/// 空间不足时优先省略饥饿率倍率，再不足则整体截断。
	/// </summary>
	public static void DrawFinalMetabolismLabel(Rect rect, int metabolism, TextAnchor anchor, bool includeHunger = true)
	{
		string prefix = FinalMetabolismPrefix;
		string value = FinalMetabolismValue(metabolism);
		string suffix = includeHunger ? FinalMetabolismHungerPart(metabolism) : string.Empty;
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		try
		{
			if (!string.IsNullOrEmpty(suffix) && Text.CalcSize(prefix).x + Text.CalcSize(value).x + Text.CalcSize(suffix).x > rect.width)
			{
				suffix = string.Empty;
			}
			DrawSegmentedLabel(rect, prefix, value, suffix, FinalMetabolismColor(metabolism), anchor);
		}
		finally
		{
			Text.Font = oldFont;
		}
	}

	/// <summary>分段绘制：前缀 / 数值 / 后缀，仅数值使用指定颜色。</summary>
	public static void DrawSegmentedLabel(Rect rect, string prefix, string value, string suffix, Color valueColor, TextAnchor anchor)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		try
		{
			float prefixWidth = Text.CalcSize(prefix).x;
			float valueWidth = Text.CalcSize(value).x;
			float suffixWidth = string.IsNullOrEmpty(suffix) ? 0f : Text.CalcSize(suffix).x;
			if (prefixWidth + valueWidth > rect.width)
			{
				GUI.color = Color.white;
				Text.Anchor = TextAnchor.MiddleLeft;
				Widgets.Label(rect, (prefix + value + suffix).Truncate(rect.width));
				return;
			}
			float totalWidth = prefixWidth + valueWidth + suffixWidth;
			float x = anchor == TextAnchor.MiddleRight ? Mathf.Max(rect.xMin, rect.xMax - totalWidth) : rect.xMin;
			Text.Anchor = TextAnchor.MiddleLeft;
			GUI.color = Color.white;
			Widgets.Label(new Rect(x, rect.y, prefixWidth + 1f, rect.height), prefix);
			x += prefixWidth;
			GUI.color = valueColor;
			Widgets.Label(new Rect(x, rect.y, valueWidth + 1f, rect.height), value);
			x += valueWidth;
			if (!string.IsNullOrEmpty(suffix))
			{
				GUI.color = Color.white;
				float available = Mathf.Max(0f, rect.xMax - x);
				Widgets.Label(new Rect(x, rect.y, available, rect.height), suffix.Truncate(available));
			}
		}
		finally
		{
			GUI.color = oldColor;
			Text.Anchor = oldAnchor;
			Text.Font = oldFont;
		}
	}

	/// <summary>最终代谢率的警示配色：偏离基线越多越红，正值为绿。</summary>
	public static Color FinalMetabolismColor(int metabolism)
	{
		if (metabolism < -5 || metabolism > 5)
		{
			return Color.red;
		}
		if (metabolism < 0)
		{
			return Color.yellow;
		}
		if (metabolism > 0)
		{
			return Color.green;
		}
		return Color.gray;
	}
}