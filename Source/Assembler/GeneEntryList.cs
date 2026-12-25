using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>左侧条目列表单行的视觉数据，与具体条目类型（模板条目 / 异种胚芽 / 人物）无关。</summary>
internal sealed class GeneEntryRowPresentation
{
	public Texture? Icon;

	/// <summary>为 false 时不绘制行首图标，文本直接从行首开始。</summary>
	public bool ShowIcon = true;

	/// <summary>行首图标边长；人物选择器使用更大的肖像。</summary>
	public float IconSize = 36f;

	/// <summary>为 false 时原样绘制图标（人物肖像不染色）；为 true 时按 XenotypeDef.IconColor 着色。</summary>
	public bool TintIcon = true;

	public string Name = string.Empty;

	public string SubText = string.Empty;

	public Color SubTextColor = GeneAssemblerDrawUtil.SubtleGray;

	/// <summary>副标题尾部追加的彩色状态（如不可植入原因），绘制在基础副标题之后。</summary>
	public string? SubTextExtra;

	public Color SubTextExtraColor = GeneAssemblerDrawUtil.FailColor;

	/// <summary>为 false 时不绘制右侧生统三属性列（人物选择器把摘要放进副标题，右侧只留信息卡按钮）。</summary>
	public bool ShowStats = true;

	/// <summary>行内基因小图标数量；配合 <see cref="GetGeneIcon"/> 按需取图标，避免为展示复制集合。</summary>
	public int GeneIconCount;

	public Func<int, GeneDef>? GetGeneIcon;

	/// <summary>返回 true 时该位置基因图标置灰（模板条目中基因库缺失的基因）。</summary>
	public Func<int, bool>? IsGeneDimmed;

	/// <summary>自定义基因悬停提示；为 null 时使用原版基因名 + 描述。</summary>
	public Func<int, string>? GetGeneTooltip;

	public int Complexity;

	public int Metabolism;

	public int Archites;

	/// <summary>超凡胶囊库存不足以支撑该条目时，给超凡属性行叠加橙色高亮。</summary>
	public bool HighlightArchitesInsufficient;

	/// <summary>非空时在行右侧绘制原版信息卡按钮。</summary>
	public Thing? InfoCardThing;

	public string? IconTooltip;

	public string? NameTooltip;

	/// <summary>整行悬停提示（不含操作按钮区域）。</summary>
	public Func<string>? RowTooltip;

	public Action? RenameAction;

	public Action? DeleteAction;

	public string DeleteTooltipKey = "DeleteThisXenogerm";
}

/// <summary>宿主为共用列表提供的回调与文案配置。</summary>
internal sealed class GeneEntryListSkin<T> where T : class
{
	public required Func<T, GeneEntryRowPresentation> BuildRow { get; init; }

	public required Func<T, bool> IsSelected { get; init; }

	/// <summary>点击行（非操作按钮）时调用；返回 true 表示本帧停止继续绘制后续行（如快速选择直接载入）。</summary>
	public required Func<T, bool> OnClick { get; init; }

	/// <summary>快速选择模式：鼠标悬停即切换选中项。</summary>
	public Action<T>? OnHoverSelect { get; init; }

	/// <summary>搜索框下方的筛选按钮行（模板选择器的全部 / 模板 / 异种型）。</summary>
	public Action<Rect>? DrawFilters { get; init; }

	/// <summary>搜索框与列表之间的额外卡片（保存模式的“保存为新模板”入口）；返回占用高度。</summary>
	public Func<Rect, float>? DrawBelowSearch { get; init; }

	public Action? OnSearchChanged { get; init; }

	/// <summary>无匹配状态点击“清除搜索”后调用，宿主在此重置筛选条件。</summary>
	public Action? OnClearSearch { get; init; }

	/// <summary>搜索框悬停提示文案键；人物选择器可替换为更贴切的占位说明。</summary>
	public string SearchPlaceholderKey { get; init; } = "Asq_Source_SearchPlaceholder";

	/// <summary>列表为空且未处于搜索状态时显示的文案键；为 null 时统一显示无匹配状态。</summary>
	public string? EmptyTextKey { get; init; }

	/// <summary>宿主还有额外的筛选条件（非搜索）生效时返回 true，空列表应显示无匹配状态而不是空来源文案。</summary>
	public Func<bool>? HasActiveFilter { get; init; }
}

/// <summary>共用列表中的一行：分区标题或条目。</summary>
internal sealed class GeneEntryListRow<T> where T : class
{
	public string? Header;

	public T? Item;

	public float Y;

	public float Height;

	public bool IsHeader => Header != null;
}

/// <summary>
/// 模板选择器与手术异种胚芽选择窗口共用的左侧条目列表。
/// 统一负责外框、搜索框、筛选/附加区域、滚动与虚拟化、分区标题、行内布局（图标 / 名称 / 副标题 / 基因小图标 / 三属性 / 操作按钮）。
/// </summary>
internal sealed class GeneEntryListView<T> where T : class
{
	// 行间距与行内几何：与模板选择器原有视觉保持一致。
	public const float EntryGap = 3f;

	public const float EntryActionIconSize = 24f;

	public const float EntryActionIconGap = 6f;

	public const float EntryActionIconTopOffset = EntrySubLineOffset;

	public const float CompactEntryActionIconTopOffset = 10f;

	public const float EntryGeneIconSize = 22f;

	public const float EntryGeneIconGap = 0f;

	// 与原版 Dialog_SelectXenogerm 一致：视觉图标 22px，悬停/点击判定区域在高度上额外延伸。
	public const float EntryGeneIconHitPaddingY = 5f;

	// 名字与说明整体上移，为下方图标行腾出空间（行高仍为 FixedEntryHeight）。
	public const float EntryTextTopOffset = 4f;

	public const float EntrySubLineOffset = 20f;

	public const float EntryGeneRowTopOffset = 45f;

	// 紧凑行（人物选择器）：去掉基因小图标上下的悬停外扩与行内额外留白，图标行上移 5px，行高相应减少 10px。
	public const float CompactEntryGeneRowTopOffset = 40f;

	public static readonly float CompactEntryHeight = CompactEntryGeneRowTopOffset + EntryGeneIconSize + 4f;

	// 原版基因组的生统组件（GeneUIUtility.DrawBiostats）：纵向每行步长为 GeneSize.y / 3，上下各留 4px。
	public static readonly float BiostatRowStep = GeneCreationDialogBase.GeneSize.y / 3f;

	public const float BiostatPadding = 4f;

	// 原版 BiostatsWidth = 38 是按单个基因组的数值宽度设计的；这里显示多个基因组 / 整支胚芽的总和，加宽避免数值被压缩。
	public const float BiostatWidth = 50f;

	// 固定为三行三属性的高度，保证不同条目的列表行高一致，也让等距虚拟滚动成立。
	public static readonly float FixedEntryHeight = BiostatRowStep * 3f + BiostatPadding * 2f;

	public static readonly float EntryStride = FixedEntryHeight + EntryGap;

	/// <summary>人物选择器使用紧凑行高：去掉基因小图标上下额外尺寸，列表更紧凑。</summary>
	public bool CompactRows;

	public float RowHeight => CompactRows ? CompactEntryHeight : FixedEntryHeight;

	public float RowStride => RowHeight + EntryGap;

	// Widgets.DrawOptionSelected 会把选中框向外扩 3px 绘制；滚动区内必须留出同样宽的边距，否则首项描边会被裁掉。
	public const float SelectionBorderOutset = 3f;

	public const float ScrollBarWidth = 16f;

	public const float FilterButtonHeight = PickerLayout.FilterButtonHeight;

	public const float SectionHeaderHeight = 24f;

	public readonly List<GeneEntryListRow<T>> Rows = new();

	public float ContentHeight;

	public float LastOutHeight;

	public Vector2 Scroll;

	public readonly QuickSearchWidget Search = new();

	public void Clear()
	{
		Rows.Clear();
		ContentHeight = 0f;
	}

	public void AddHeader(string text, ref float y)
	{
		Rows.Add(new GeneEntryListRow<T>
		{
			Header = text,
			Y = y,
			Height = SectionHeaderHeight
		});
		y += SectionHeaderHeight;
	}

	public void AddItem(T item, ref float y)
	{
		Rows.Add(new GeneEntryListRow<T>
		{
			Item = item,
			Y = y,
			Height = RowHeight
		});
		y += RowStride;
	}

	public void Finish(float y)
	{
		ContentHeight = Rows.Count == 0 ? 0f : y + SelectionBorderOutset;
	}

	/// <summary>把指定行滚入可视区（键盘 ↑/↓ 导航使用）。</summary>
	public void EnsureRowVisible(GeneEntryListRow<T> row)
	{
		if (LastOutHeight <= 0f)
		{
			return;
		}
		float top = row.Y - SelectionBorderOutset;
		float bottom = row.Y + row.Height + EntryGap + SelectionBorderOutset;
		if (top < Scroll.y)
		{
			Scroll.y = top;
		}
		else if (bottom > Scroll.y + LastOutHeight)
		{
			Scroll.y = bottom - LastOutHeight;
		}
		Scroll.y = Mathf.Clamp(Scroll.y, 0f, Mathf.Max(0f, ContentHeight - LastOutHeight));
	}

	/// <summary>绘制整栏（外框 + 搜索框 + 可选筛选/附加区域 + 滚动列表）。返回 true 表示本帧绘制被终止（快速选择载入）。</summary>
	public bool Draw(Rect rect, GeneEntryListSkin<T> skin)
	{
		bool stop = false;
		Widgets.DrawMenuSection(rect);
		Rect inner = rect.ContractedBy(4f);

		Rect searchRect = new(inner.xMin, inner.yMin, inner.width, QuickSearchWidget.WidgetHeight);
		Search.OnGUI(searchRect, () =>
		{
			Scroll = Vector2.zero;
			skin.OnSearchChanged?.Invoke();
		});
		if (Mouse.IsOver(searchRect))
		{
			TooltipHandler.TipRegion(searchRect, skin.SearchPlaceholderKey.Translate());
		}

		Rect outRect;
		if (skin.DrawBelowSearch != null)
		{
			Rect area = new(inner.xMin, searchRect.yMax + 4f, inner.width, Mathf.Max(0f, inner.yMax - searchRect.yMax - 4f));
			float used = skin.DrawBelowSearch(area);
			float top = area.yMin + used + 4f;
			outRect = new Rect(inner.xMin, top, inner.width, Mathf.Max(0f, inner.yMax - top));
		}
		else if (skin.DrawFilters != null)
		{
			Rect filterRow = new(inner.xMin, searchRect.yMax + 2f, inner.width, FilterButtonHeight);
			skin.DrawFilters(filterRow);
			outRect = new Rect(inner.xMin, filterRow.yMax + 4f, inner.width, Mathf.Max(0f, inner.yMax - filterRow.yMax - 4f));
		}
		else
		{
			outRect = new Rect(inner.xMin, searchRect.yMax + 4f, inner.width, Mathf.Max(0f, inner.yMax - searchRect.yMax - 4f));
		}
		LastOutHeight = outRect.height;

		if (Rows.Count == 0)
		{
			if (skin.EmptyTextKey != null && !Search.filter.Active && !(skin.HasActiveFilter?.Invoke() ?? false))
			{
				DrawCenteredSubtle(outRect, skin.EmptyTextKey.Translate());
			}
			else
			{
				DrawNoMatchState(outRect, skin);
			}
			return false;
		}

		float contentHeight = ContentHeight;
		// 只有在确实需要滚动条时才为滚动条预留宽度，否则列表左右留白不对称（右侧平白多出 16px）。
		bool needsScrollbar = contentHeight > outRect.height;
		float viewWidth = outRect.width - (needsScrollbar ? ScrollBarWidth : 0f);
		Scroll.y = Mathf.Clamp(Scroll.y, 0f, Mathf.Max(0f, contentHeight - outRect.height));
		Rect viewRect = new(0f, 0f, viewWidth, contentHeight);
		try
		{
			Widgets.BeginScrollView(outRect, ref Scroll, viewRect);
			Rect containingRect = new(0f, Scroll.y, viewWidth, outRect.height);
			float viewYMin = Scroll.y - 4f;
			float viewYMax = Scroll.y + outRect.height + 4f;
			for (int i = 0; i < Rows.Count; i++)
			{
				GeneEntryListRow<T> rowData = Rows[i];
				if (rowData.Y + rowData.Height < viewYMin || rowData.Y > viewYMax)
				{
					continue;
				}
				if (rowData.IsHeader)
				{
					DrawSectionHeader(rowData, viewWidth);
					continue;
				}
				T? item = rowData.Item;
				if (item == null)
				{
					continue;
				}
				Rect row = new(SelectionBorderOutset, rowData.Y, viewWidth - SelectionBorderOutset * 2f, RowHeight);
				if (!row.Overlaps(containingRect))
				{
					continue;
				}
				if (DrawEntryRow(row, item, skin))
				{
					stop = true;
					break;
				}
			}
		}
		finally
		{
			Widgets.EndScrollView();
		}
		return stop;
	}

	private static void DrawSectionHeader(GeneEntryListRow<T> rowData, float viewWidth)
	{
		Rect headerRect = new(SelectionBorderOutset + 2f, rowData.Y, Mathf.Max(20f, viewWidth - SelectionBorderOutset * 2f - 4f), rowData.Height);
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.LowerLeft;
		GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		Widgets.Label(headerRect, (rowData.Header ?? string.Empty).Truncate(headerRect.width));
		GUI.color = oldColor;
		Text.Anchor = oldAnchor;
		Text.Font = oldFont;
	}

	private void DrawNoMatchState(Rect outRect, GeneEntryListSkin<T> skin)
	{
		Text.Anchor = TextAnchor.MiddleCenter;
		Color oldColor = GUI.color;
		GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		Rect textRect = new(outRect.center.x - 100f, outRect.center.y - 30f, 200f, 24f);
		Widgets.Label(textRect, "Asq_Source_NoMatch".Translate());
		GUI.color = oldColor;
		Text.Anchor = TextAnchor.UpperLeft;

		string clearLabel = "Asq_Source_NoMatchClearSearch".Translate();
		float clearWidth = Mathf.Max(120f, Text.CalcSize(clearLabel).x + 24f);
		Rect clearRect = new(outRect.center.x - clearWidth / 2f, outRect.center.y, clearWidth, 30f);
		if (Widgets.ButtonText(clearRect, clearLabel))
		{
			Search.Reset();
			Scroll = Vector2.zero;
			skin.OnClearSearch?.Invoke();
		}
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

	private bool DrawEntryRow(Rect row, T item, GeneEntryListSkin<T> skin)
	{
		if (skin.OnHoverSelect != null && Mouse.IsOver(row) && !skin.IsSelected(item))
		{
			skin.OnHoverSelect(item);
		}
		bool isSelected = skin.IsSelected(item);
		Widgets.DrawOptionBackground(row, isSelected);

		GeneEntryRowPresentation p = skin.BuildRow(item);
		float statsWidth = p.ShowStats ? BiostatWidth : 0f;
		float statsX = row.xMax - 4f - statsWidth;

		// 右侧操作槽：按“删除 → 重命名 → 信息卡”顺序由右向左紧贴属性列排布。
		Rect deleteRect = default;
		Rect renameRect = default;
		Rect infoRect = default;
		bool hasDelete = p.DeleteAction != null;
		bool hasRename = p.RenameAction != null;
		bool hasInfo = p.InfoCardThing != null;
		float actionLeft = statsX;
		float actionRight = statsX - EntryActionIconGap;
		float actionY = row.yMin + (CompactRows ? CompactEntryActionIconTopOffset : EntryActionIconTopOffset);
		if (hasDelete)
		{
			deleteRect = new Rect(actionRight - EntryActionIconSize, actionY, EntryActionIconSize, EntryActionIconSize);
			actionLeft = deleteRect.xMin;
			actionRight = deleteRect.xMin - EntryActionIconGap;
		}
		if (hasRename)
		{
			renameRect = new Rect(actionRight - EntryActionIconSize, actionY, EntryActionIconSize, EntryActionIconSize);
			actionLeft = renameRect.xMin;
			actionRight = renameRect.xMin - EntryActionIconGap;
		}
		if (hasInfo)
		{
			infoRect = new Rect(actionRight - EntryActionIconSize, actionY, EntryActionIconSize, EntryActionIconSize);
			actionLeft = infoRect.xMin;
		}

		Color oldColor = GUI.color;
		Rect iconRect = default;
		float textLeft;
		if (p.ShowIcon)
		{
			float iconSize = Mathf.Min(p.IconSize, row.height - 4f);
			iconRect = new(row.xMin + 5f, row.yMin + (row.height - iconSize) / 2f, iconSize, iconSize);
			if (p.TintIcon)
			{
				GUI.color = XenotypeDef.IconColor;
			}
			GUI.DrawTexture(iconRect, p.Icon ?? BaseContent.BadTex);
			GUI.color = oldColor;
			textLeft = iconRect.xMax + 6f;
		}
		else
		{
			textLeft = row.xMin + 8f;
		}
		float fullTextWidth = Mathf.Max(20f, statsX - 4f - textLeft);
		float nameWidth = hasDelete || hasRename || hasInfo ? Mathf.Max(20f, actionLeft - 4f - textLeft) : fullTextWidth;
		float textTop = row.yMin + EntryTextTopOffset;

		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		Rect nameLabelRect = new(textLeft, textTop, nameWidth, 22f);
		Widgets.Label(nameLabelRect, p.Name.Truncate(nameWidth));
		Text.Font = GameFont.Tiny;
		Rect subRect = new(textLeft, textTop + EntrySubLineOffset, nameWidth, 18f);
		if (!string.IsNullOrEmpty(p.SubTextExtra))
		{
			string extra = " · " + p.SubTextExtra;
			float extraWidth = Mathf.Min(nameWidth * 0.62f, Text.CalcSize(extra).x + 2f);
			float baseWidth = Mathf.Max(0f, nameWidth - extraWidth);
			GUI.color = p.SubTextColor;
			Widgets.Label(subRect, p.SubText.Truncate(baseWidth));
			GUI.color = p.SubTextExtraColor;
			Widgets.Label(new Rect(subRect.xMin + baseWidth, subRect.yMin, extraWidth, subRect.height), extra.Truncate(extraWidth));
		}
		else
		{
			GUI.color = p.SubTextColor;
			Widgets.Label(subRect, p.SubText.Truncate(nameWidth));
		}
		GUI.color = oldColor;
		Text.Font = GameFont.Small;

		DrawGeneIcons(row, textLeft, fullTextWidth, p);

		if (p.ShowIcon && p.IconTooltip != null && Mouse.IsOver(iconRect))
		{
			TooltipHandler.TipRegion(iconRect, p.IconTooltip);
		}
		if (p.NameTooltip != null && Mouse.IsOver(nameLabelRect))
		{
			TooltipHandler.TipRegion(nameLabelRect, p.NameTooltip);
		}

		bool deleteClicked = false;
		if (hasDelete)
		{
			TooltipHandler.TipRegionByKey(deleteRect, p.DeleteTooltipKey);
			deleteClicked = Widgets.ButtonImage(deleteRect, TexButton.Delete, Color.white, GenUI.SubtleMouseoverColor);
			if (deleteClicked)
			{
				p.DeleteAction!.Invoke();
			}
		}

		bool renameClicked = false;
		if (hasRename)
		{
			TooltipHandler.TipRegionByKey(renameRect, "Rename");
			renameClicked = Widgets.ButtonImage(renameRect, TexButton.Rename);
			if (renameClicked)
			{
				p.RenameAction!.Invoke();
			}
		}

		bool infoClicked = false;
		if (hasInfo)
		{
			infoClicked = Widgets.InfoCardButton(infoRect.x, infoRect.y, p.InfoCardThing!);
		}

		if (p.ShowStats)
		{
			// 复用原版基因组块的三属性组件（图标+数值纵向排列），按实际行数居中。
			float statsHeight = BiostatRowCount(p.Metabolism, p.Archites) * BiostatRowStep + BiostatPadding * 2f;
			float statsY = row.yMin + (row.height - statsHeight) / 2f;
			if (p.HighlightArchitesInsufficient && p.Archites > 0)
			{
				int architeRow = BiostatRowCount(p.Metabolism, p.Archites) - 1;
				Rect architeRect = new(statsX, statsY + BiostatPadding + architeRow * BiostatRowStep, BiostatWidth, Text.LineHeightOf(GameFont.Small));
				Color orange = GeneAssemblerDrawUtil.OrangeColor;
				Widgets.DrawBoxSolid(architeRect, new Color(orange.r, orange.g, orange.b, 0.35f));
			}
			GeneAssemblerDrawUtil.DrawBiostatsWide(p.Complexity, p.Metabolism, p.Archites, statsX, statsY, BiostatPadding, BiostatWidth);
		}

		if (p.RowTooltip != null && Mouse.IsOver(row)
			&& !Mouse.IsOver(deleteRect) && !Mouse.IsOver(renameRect) && !Mouse.IsOver(infoRect))
		{
			TooltipHandler.TipRegion(row, p.RowTooltip, 128921381);
		}

		if (!deleteClicked && !renameClicked && !infoClicked && Widgets.ButtonInvisible(row))
		{
			return skin.OnClick(item);
		}
		return false;
	}

	private void DrawGeneIcons(Rect row, float textLeft, float textWidth, GeneEntryRowPresentation p)
	{
		int count = p.GeneIconCount;
		if (count <= 0 || p.GetGeneIcon == null || textWidth < EntryGeneIconSize)
		{
			return;
		}

		float iconY = row.yMin + (CompactRows ? CompactEntryGeneRowTopOffset : EntryGeneRowTopOffset);
		float hitPaddingY = CompactRows ? 0f : EntryGeneIconHitPaddingY;
		float step = EntryGeneIconSize + EntryGeneIconGap;

		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Tiny;
		GeneAssemblerDrawUtil.ComputeRowGeneIconLayout(count, textWidth, EntryGeneIconSize, step,
			out int shown, out int hidden, out string? badgeLabel, out float badgeWidth);

		Color oldColor = GUI.color;
		for (int i = 0; i < shown; i++)
		{
			GeneDef? gene = p.GetGeneIcon(i);
			if (gene == null)
			{
				continue;
			}
			Rect iconRect = new(textLeft + i * step, iconY, EntryGeneIconSize, EntryGeneIconSize);
			Rect iconHitRect = new(iconRect.x, iconRect.y - hitPaddingY, iconRect.width, iconRect.height + hitPaddingY * 2f);
			bool dimmed = p.IsGeneDimmed != null && p.IsGeneDimmed(i);
			GeneAssemblerDrawUtil.DrawMiniGeneIcon(iconRect, gene, dimmed: dimmed, conflictHighlight: false, allowDecorations: false);
			if (Mouse.IsOver(iconHitRect))
			{
				Widgets.DrawLightHighlight(iconHitRect);
				string tip = p.GetGeneTooltip != null
					? p.GetGeneTooltip(i)
					: gene.LabelCap.Colorize(ColoredText.TipSectionTitleColor) + "\n\n" + gene.DescriptionFull;
				TooltipHandler.TipRegion(iconHitRect, tip);
			}
		}

		if (badgeLabel != null && hidden > 0)
		{
			float badgeX = textLeft + (shown - 1) * step + EntryGeneIconSize + 2f;
			float badgeAvailable = Mathf.Max(0f, textLeft + textWidth - badgeX);
			Rect badgeRect = new(badgeX, iconY, Mathf.Min(badgeWidth + 2f, badgeAvailable), EntryGeneIconSize);
			Text.Anchor = TextAnchor.MiddleLeft;
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			Widgets.Label(badgeRect, badgeLabel);
			GUI.color = oldColor;
			Text.Anchor = TextAnchor.UpperLeft;
			if (Mouse.IsOver(badgeRect))
			{
				List<string> names = new();
				for (int i = shown; i < count; i++)
				{
					GeneDef? gene = p.GetGeneIcon(i);
					if (gene != null)
					{
						names.Add(gene.LabelCap.ToString());
					}
				}
				TooltipHandler.TipRegion(badgeRect, "Asq_Template_RowMoreGenes".Translate(hidden, string.Join(", ", names)));
			}
		}
		Text.Font = oldFont;
	}

	private static int BiostatRowCount(int metabolism, int archites)
	{
		int rows = 1;
		if (metabolism != 0)
		{
			rows++;
		}
		if (archites > 0)
		{
			rows++;
		}
		return rows;
	}
}

/// <summary>左侧列表行内基因小图标的排序规则：超凡基因优先且最多占前 4 位，其余按超凡胶囊数、复杂度、defName 排序。</summary>
internal static class GeneRowIconOrder
{
	public const int MaxPriorityArchiteIcons = 4;

	public static int Compare(GeneDef a, GeneDef b)
	{
		bool architeA = a.biostatArc > 0;
		bool architeB = b.biostatArc > 0;
		if (architeA != architeB)
		{
			return architeA ? -1 : 1;
		}
		int arcCompare = b.biostatArc.CompareTo(a.biostatArc);
		if (arcCompare != 0)
		{
			return arcCompare;
		}
		int cpxCompare = b.biostatCpx.CompareTo(a.biostatCpx);
		if (cpxCompare != 0)
		{
			return cpxCompare;
		}
		return string.CompareOrdinal(a.defName, b.defName);
	}

	/// <summary>只让前 4 个超凡基因占据优先位置，多出的超凡基因排到非超凡基因之后，避免挤掉普通基因。</summary>
	public static void CapPriorityArchites<T>(List<T> icons, Func<T, GeneDef> getGene)
	{
		int architeEnd = 0;
		while (architeEnd < icons.Count && getGene(icons[architeEnd]).biostatArc > 0)
		{
			architeEnd++;
		}
		if (architeEnd > MaxPriorityArchiteIcons)
		{
			List<T> extraArchites = icons.GetRange(MaxPriorityArchiteIcons, architeEnd - MaxPriorityArchiteIcons);
			icons.RemoveRange(MaxPriorityArchiteIcons, architeEnd - MaxPriorityArchiteIcons);
			icons.AddRange(extraArchites);
		}
	}
}