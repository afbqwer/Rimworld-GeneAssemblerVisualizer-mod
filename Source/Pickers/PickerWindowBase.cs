using System;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>四个选择器窗口共用的尺寸、区域与控件布局常量。</summary>
internal static class PickerLayout
{
	public const float InitialWidth = 1100f;

	public const float InitialHeight = 800f;

	public const float MinWidth = 760f;

	public const float MinHeight = 480f;

	public const float HeaderHeight = 36f;

	public const float FooterHeight = 42f;

	public const float FooterGap = 6f;

	public const float CloseButtonWidth = 140f;

	public const float PrimaryButtonMinWidth = 170f;

	public const float SecondaryButtonMinWidth = 110f;

	public const float ActionButtonHeight = 38f;

	public const float ColumnGap = 8f;

	public const float FilterButtonHeight = 24f;

	public const float SectionHeaderHeight = 24f;

	public const float LeftRatio = 0.40f;

	public const float LeftMinWidth = 310f;

	public const float LeftMaxWidth = 480f;

	public const float RightMinWidth = 260f;

	public static Vector2 InitialSize => new(
		Mathf.Min(InitialWidth, UI.screenWidth - 40f),
		Mathf.Min(InitialHeight, UI.screenHeight - 40f));

	public static Rect FooterRect(Rect inRect)
	{
		return new Rect(inRect.xMin, inRect.yMax - FooterHeight, inRect.width, FooterHeight);
	}

	public static Rect ContentRect(Rect inRect)
	{
		return new Rect(inRect.xMin, inRect.yMin + HeaderHeight, inRect.width, inRect.height - HeaderHeight - FooterHeight - FooterGap);
	}

	public static void ComputeColumns(Rect content, out Rect listRect, out Rect previewRect)
	{
		float listWidth = Mathf.Clamp(content.width * LeftRatio, LeftMinWidth, LeftMaxWidth);
		listWidth = Mathf.Min(listWidth, Mathf.Max(200f, content.width - ColumnGap - RightMinWidth));
		listRect = new Rect(content.xMin, content.yMin, listWidth, content.height);
		previewRect = new Rect(listRect.xMax + ColumnGap, content.yMin, content.width - listWidth - ColumnGap, content.height);
	}

	/// <summary>三段筛选按钮统一风格：ButtonText + 选中项 SelectedOutline 2px 描边。</summary>
	public static bool DrawFilterButton(Rect rect, string label, bool active)
	{
		bool clicked = Widgets.ButtonText(rect, label);
		if (active)
		{
			Color oldColor = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.SelectedOutline;
			Widgets.DrawBox(rect, 2);
			GUI.color = oldColor;
		}
		return clicked;
	}
}

/// <summary>选择器窗口薄基类：统一窗口开关、尺寸、最小尺寸、区域切分、键盘导航与绘制异常兜底。</summary>
internal abstract class PickerWindowBase : Window
{
	protected PickerWindowBase()
	{
		forcePause = false;
		absorbInputAroundWindow = true;
		closeOnAccept = false;
		closeOnCancel = true;
		closeOnClickedOutside = CloseOnClickedOutside;
		doCloseButton = false;
		doCloseX = true;
		// 拖动由各窗口在标题文字区域调用 WindowResizeUtil.HandleTitleDrag 自行实现，不使用原版整窗拖拽。
		draggable = false;
		resizeable = true;
	}

	/// <summary>点击窗口外是否关闭；默认与原版弹窗一致，沙盒导入等只读选择窗可覆写为 false 防误触。</summary>
	protected virtual bool CloseOnClickedOutside => true;

	public override Vector2 InitialSize => PickerLayout.InitialSize;

	public sealed override void DoWindowContents(Rect inRect)
	{
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		try
		{
			WindowResizeUtil.ApplyMinSize(this, PickerLayout.MinWidth, PickerLayout.MinHeight);
			DrawPickerContents(inRect);
		}
		catch (Exception ex)
		{
			HandleDrawException(ex);
		}
		finally
		{
			Text.Font = oldFont;
			Text.Anchor = oldAnchor;
			GUI.color = oldColor;
		}
	}

	protected abstract void DrawPickerContents(Rect inRect);

	protected abstract void HandleDrawException(Exception ex);

	/// <summary>
	/// 通用键盘导航：搜索框聚焦时把输入键留给搜索框；否则 ↑/↓ 在可见条目间移动（跳过分区标题）并滚入可视区，
	/// 回车触发主操作（仅当主操作可用）。
	/// </summary>
	protected static void HandlePickerKeyboardNavigation<T>(GeneEntryListView<T> list, Func<T?> getSelected,
		Action<T> select, Action? onPrimary, bool primaryEnabled) where T : class
	{
		Event? ev = Event.current;
		if (ev == null || ev.type != EventType.KeyDown)
		{
			return;
		}
		if (list.Search.CurrentlyFocused())
		{
			return;
		}
		if (ev.keyCode == KeyCode.DownArrow || ev.keyCode == KeyCode.UpArrow)
		{
			ev.Use();
			if (list.Rows.Count == 0)
			{
				return;
			}
			int delta = ev.keyCode == KeyCode.DownArrow ? 1 : -1;
			T? selected = getSelected();
			int currentIndex = -1;
			for (int i = 0; i < list.Rows.Count; i++)
			{
				if (list.Rows[i].Item != null && ReferenceEquals(list.Rows[i].Item, selected))
				{
					currentIndex = i;
					break;
				}
			}
			if (currentIndex < 0)
			{
				currentIndex = delta > 0 ? -1 : list.Rows.Count;
			}
			for (int i = currentIndex + delta; i >= 0 && i < list.Rows.Count; i += delta)
			{
				T? candidate = list.Rows[i].Item;
				if (candidate == null)
				{
					continue;
				}
				if (!ReferenceEquals(candidate, selected))
				{
					select(candidate);
					SoundDefOf.Tick_Low.PlayOneShotOnCamera();
				}
				list.EnsureRowVisible(list.Rows[i]);
				break;
			}
		}
		else if (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter)
		{
			if (primaryEnabled && onPrimary != null)
			{
				ev.Use();
				onPrimary();
			}
		}
	}
}
