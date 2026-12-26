using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 本模组滚动视图的统一入口：与 <see cref="Widgets.BeginScrollView"/> / <see cref="Widgets.EndScrollView"/> 一一对应。
/// 滚轮的实际滚动发生在 <see cref="Widgets.EndScrollView"/> 内部的 <c>GUI.EndScrollView</c>（按 Event.current.delta 计算并写入待生效滚动值），
/// 因此倍率在这里、调用 Widgets.EndScrollView 之前临时缩放 Event.current.delta，并在 finally 中还原，避免影响同一事件里的其他消费者。
/// 只影响本模组自己的滚动视图，不改变原版与其他模组的滚动速度。
/// </summary>
internal static class ModScrollView
{
	public static void Begin(Rect outRect, ref Vector2 scrollPosition, Rect viewRect, bool showScrollbars = true)
	{
		Widgets.BeginScrollView(outRect, ref scrollPosition, viewRect, showScrollbars);
	}

	public static void End()
	{
		Event? current = Event.current;
		float multiplier = AsqGeneAssemblerPreviewSettings.scrollSpeedMultiplier;
		if (current == null || current.type != EventType.scrollWheel || multiplier == 1f)
		{
			Widgets.EndScrollView();
			return;
		}

		Vector2 original = current.delta;
		current.delta = original * multiplier;
		try
		{
			Widgets.EndScrollView();
		}
		finally
		{
			// 无论 EndScrollView 是否抛异常，都还原原始 delta；事件是否被消费由 GUI.EndScrollView 自身的 Use() 决定。
			current.delta = original;
		}
	}
}