using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

internal static partial class Dialog_CreateXenogermUI
{
	private const float SelectionDrawerXPad = 6f;

	private const float SelectionDrawerTopPad = 4f;

	private const float SelectionDrawerBottomPad = 6f;

	/// <summary>与 Widgets.BeginScrollView 的垂直滚动条宽度保持一致，避免视图内容被滚动条压住。</summary>
	private const float SelectionDrawerScrollbarWidth = 16f;

	/// <summary>面板最多直接展示的行数，超出后改为滚动。</summary>
	private const int SelectionDrawerMaxRows = 3;

	private const float SelectionDrawerChromeHeight = SelectionDrawerTopPad + SelectionDrawerBottomPad;

	private static float SelectionDrawerUsableWidth(float drawerWidth)
	{
		return Mathf.Max(1f, drawerWidth - SelectionDrawerXPad * 2f - SelectionDrawerScrollbarWidth);
	}

	/// <summary>
	/// 计算已选基因包面板总高度，并给出内容区高度。面板高度随已选内容自动收缩，最多显示 SelectionDrawerMaxRows 行；
	/// 窗口很矮时继续压缩内容高度，优先保证主区域至少 120 高、底部生统区不被压扁。
	/// </summary>
	private static float MeasureSelectionDrawerHeight(Rect windowRect, float bottomH, List<Genepack> packs, out float contentHeight)
	{
		float usableWidth = SelectionDrawerUsableWidth(windowRect.width);
		float natural = MeasureSelectionDrawerContentHeight(packs, usableWidth);
		float rowCap = SelectionDrawerMaxRows * GeneAssemblerDrawUtil.MiniPackActiveHeight
			+ (SelectionDrawerMaxRows - 1) * GeneAssemblerDrawUtil.MiniPackGap;
		float mainTopOffset = HeaderHeight + 1f + ToolbarHeight + 3f;
		float windowCap = windowRect.height - mainTopOffset - 120f - 6f - bottomH - 6f - FooterHeight - 6f - SelectionDrawerChromeHeight;
		float minHeight = GeneAssemblerDrawUtil.MiniPackActiveHeight;
		float cap = Mathf.Max(minHeight, Mathf.Min(rowCap, windowCap));
		contentHeight = Mathf.Clamp(natural, minHeight, cap);
		return SelectionDrawerChromeHeight + contentHeight;
	}

	private static float MeasureSelectionDrawerContentHeight(List<Genepack> packs, float usableWidth)
	{
		float flowX = 0f;
		float flowY = 0f;
		bool any = false;
		for (int i = 0; i < packs.Count; i++)
		{
			Genepack? pack = packs[i];
			List<GeneDef>? genes = pack?.GeneSet?.GenesListForReading;
			if (genes == null || genes.Count == 0)
			{
				continue;
			}
			int visible = Mathf.Max(1, GeneAssemblerDrawUtil.MiniPackVisibleGenes(genes.Count, usableWidth));
			float width = Mathf.Min(GeneAssemblerDrawUtil.MiniPackWidth(visible), usableWidth);
			GeneAssemblerDrawUtil.PlaceMiniTile(width, 0f, usableWidth, ref flowX, ref flowY);
			any = true;
		}
		return any ? flowY + GeneAssemblerDrawUtil.MiniPackActiveHeight : 0f;
	}

	/// <summary>
	/// 页脚“已选基因包”按钮展开的下侧面板：无标题行，直接以迷你基因包组件横排展示当前已选基因组。
	/// 再次点击页脚“已选”按钮即可收起。左键点击基因组块移除（沙盒下移除沙盒选择），右键沿用基因组 / 基因菜单。
	/// </summary>
	private static void DrawSelectionDrawer(Dialog_CreateXenogerm dialog, Rect rect, float contentHeight, AssemblerUIState state, AssemblerView view)
	{
		SelectionSummary selection = view.Selection;
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		GUI.color = Color.white;
		try
		{
			Widgets.DrawMenuSection(rect);

			float usableWidth = SelectionDrawerUsableWidth(rect.width);
			Rect outRect = new(rect.xMin + SelectionDrawerXPad, rect.yMin + SelectionDrawerTopPad,
				rect.width - SelectionDrawerXPad * 2f, contentHeight);
			if (outRect.width <= 1f || outRect.height <= 1f)
			{
				return;
			}
			Vector2 scroll = state.SelectionDrawerScroll;
			scroll.x = 0f;
			scroll.y = Mathf.Clamp(scroll.y, 0f, Mathf.Max(0f, contentHeight - outRect.height));
			state.SelectionDrawerScroll = scroll;
			Rect viewRect = new(0f, 0f, usableWidth, contentHeight);

			GUI.BeginGroup(outRect);
			try
			{
				Widgets.BeginScrollView(outRect.AtZero(), ref state.SelectionDrawerScroll, viewRect);
				Rect containingRect = new(0f, state.SelectionDrawerScroll.y, usableWidth, outRect.height);
				float flowX = 0f;
				float flowY = 0f;
				List<Genepack> packs = selection.Packs;
				for (int i = 0; i < packs.Count; i++)
				{
					Genepack? pack = packs[i];
					List<GeneDef>? genes = pack?.GeneSet?.GenesListForReading;
					if (pack == null || genes == null || genes.Count == 0)
					{
						continue;
					}
					int visible = Mathf.Max(1, GeneAssemblerDrawUtil.MiniPackVisibleGenes(genes.Count, usableWidth));
					float width = Mathf.Min(GeneAssemblerDrawUtil.MiniPackWidth(visible), usableWidth);
					Rect tileRect = GeneAssemblerDrawUtil.PlaceMiniTile(width, 0f, usableWidth, ref flowX, ref flowY);
					if (tileRect.Overlaps(containingRect))
					{
						GenePreviewPanel.DrawMiniGenepackTile(tileRect, dialog, pack, selection, state, null);
					}
				}
			}
			finally
			{
				Widgets.EndScrollView();
				GUI.EndGroup();
			}
		}
		finally
		{
			GUI.color = oldColor;
			Text.Anchor = oldAnchor;
			Text.Font = oldFont;
		}
	}
}