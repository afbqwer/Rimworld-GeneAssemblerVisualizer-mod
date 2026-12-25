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

	/// <summary>已选基因包面板的一次性布局结果：可视高度受行数 / 窗口高度限制，总高度为完整内容高度，超出时可滚动。</summary>
	private readonly struct SelectionDrawerLayout
	{
		public readonly float UsableWidth;

		public readonly float VisibleHeight;

		public readonly float TotalHeight;

		public SelectionDrawerLayout(float usableWidth, float visibleHeight, float totalHeight)
		{
			UsableWidth = usableWidth;
			VisibleHeight = visibleHeight;
			TotalHeight = totalHeight;
		}
	}

	private static float SelectionDrawerFullWidth(float drawerWidth)
	{
		return Mathf.Max(1f, drawerWidth - SelectionDrawerXPad * 2f);
	}

	/// <summary>
	/// 计算已选基因包面板总高度，并给出内容布局。面板高度随已选内容自动收缩，最多显示 SelectionDrawerMaxRows 行；
	/// 窗口很矮时继续压缩内容高度，优先保证主区域至少 120 高、底部生统区不被压扁。
	/// 仅当内容超出可视高度、需要滚动时才为竖向滚动条预留宽度，并按扣除后的宽度重新排版。
	/// </summary>
	private static float MeasureSelectionDrawerHeight(Rect windowRect, float bottomH, List<Genepack> packs, out SelectionDrawerLayout layout)
	{
		float rowCap = SelectionDrawerMaxRows * GeneAssemblerDrawUtil.MiniPackActiveHeight
			+ (SelectionDrawerMaxRows - 1) * GeneAssemblerDrawUtil.MiniPackGap;
		float mainTopOffset = HeaderHeight + 1f + ToolbarHeight + 3f;
		float windowCap = windowRect.height - mainTopOffset - 120f - 6f - bottomH - 6f - FooterHeight - 6f - SelectionDrawerChromeHeight;
		float minHeight = GeneAssemblerDrawUtil.MiniPackActiveHeight;
		float cap = Mathf.Max(minHeight, Mathf.Min(rowCap, windowCap));

		float fullWidth = SelectionDrawerFullWidth(windowRect.width);
		float usableWidth = fullWidth;
		float totalHeight = MeasureSelectionDrawerContentHeight(packs, fullWidth);
		if (totalHeight > cap + 0.01f)
		{
			// 出现竖向滚动条：内容改按扣除滚动条后的宽度排版，换行结果可能变化，需重新测量；
			// 若变窄后反而不再溢出（大基因块收窄后与相邻块排进同一行），仍按无滚动条的全宽布局。
			float narrowerWidth = Mathf.Max(1f, fullWidth - SelectionDrawerScrollbarWidth);
			float narrowerHeight = MeasureSelectionDrawerContentHeight(packs, narrowerWidth);
			if (narrowerHeight > cap + 0.01f)
			{
				usableWidth = narrowerWidth;
				totalHeight = narrowerHeight;
			}
		}
		float visibleHeight = Mathf.Clamp(totalHeight, minHeight, cap);
		layout = new SelectionDrawerLayout(usableWidth, visibleHeight, totalHeight);
		return SelectionDrawerChromeHeight + visibleHeight;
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
	private static void DrawSelectionDrawer(Dialog_CreateXenogerm dialog, Rect rect, SelectionDrawerLayout layout, AssemblerUIState state, AssemblerView view)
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

			float usableWidth = layout.UsableWidth;
			Rect outRect = new(rect.xMin + SelectionDrawerXPad, rect.yMin + SelectionDrawerTopPad,
				rect.width - SelectionDrawerXPad * 2f, layout.VisibleHeight);
			if (outRect.width <= 1f || outRect.height <= 1f)
			{
				return;
			}
			float maxScroll = Mathf.Max(0f, layout.TotalHeight - outRect.height);
			Vector2 scroll = state.SelectionDrawerScroll;
			scroll.x = 0f;
			scroll.y = Mathf.Clamp(scroll.y, 0f, maxScroll);
			state.SelectionDrawerScroll = scroll;
			// 视图高度用完整内容高度，超过可视高度时 Widgets.BeginScrollView 才会出现滚动条并允许滚动。
			Rect viewRect = new(0f, 0f, usableWidth, Mathf.Max(layout.TotalHeight, outRect.height));

			GUI.BeginGroup(outRect);
			try
			{
				Widgets.BeginScrollView(outRect.AtZero(), ref state.SelectionDrawerScroll, viewRect);
				// 滚轮事件可能把滚动值推出有效范围，这里收敛后再用于本帧可见性判断。
				state.SelectionDrawerScroll.x = 0f;
				state.SelectionDrawerScroll.y = Mathf.Clamp(state.SelectionDrawerScroll.y, 0f, maxScroll);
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