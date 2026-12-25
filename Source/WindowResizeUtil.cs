using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 为启用了原版 <see cref="Window.resizeable"/> 的窗口设置更合理的缩放下限，
/// 并提供“只在标题区域拖动”的自行实现（不使用原版 <see cref="Window.draggable"/>，原版会把整个窗口都当作拖拽热区，容易误拖）。
/// 原版 <see cref="WindowResizer"/> 默认下限为 150×150，会把带列表/预览的窗口压到无法使用。
/// 反射失败时不做任何事，窗口仍可正常使用（只是沿用原版下限）。
/// </summary>
internal static class WindowResizeUtil
{
	private static readonly FieldInfo? ResizerField = AccessTools.Field(typeof(Window), "resizer");

	private static readonly FieldInfo? ResizeLaterField = AccessTools.Field(typeof(Window), "resizeLater");

	private static readonly FieldInfo? ResizeLaterRectField = AccessTools.Field(typeof(Window), "resizeLaterRect");

	/// <summary>当前正在通过标题区域拖动的窗口。同一时间只允许拖动一个窗口。</summary>
	private static Window? titleDragWindow;

	/// <summary>按下瞬间鼠标在窗口内容坐标系（即 DoWindowContents 的 rect 坐标系）中的位置，用于保持抓取点与鼠标对齐。</summary>
	private static Vector2 titleDragGrabLocal;

	public static void ApplyMinSize(Window window, float minWidth, float minHeight)
	{
		if (window == null || ResizerField == null)
		{
			return;
		}
		try
		{
			if (ResizerField.GetValue(window) is WindowResizer resizer)
			{
				resizer.minWindowSize = new Vector2(minWidth, minHeight);
			}
		}
		catch
		{
			// 只影响缩放下限，不影响窗口功能，静默回退原版默认下限。
		}
	}

	/// <summary>
	/// 开启窗口缩放，并确保 <see cref="WindowResizer"/> 已经创建、最小尺寸已经写入。
	/// 原版 <see cref="Window.WindowOnGUI"/> 只在封装的绘制回调之前检查 <c>resizeable</c> 并懒创建
	/// <c>resizer</c>；如果等到绘制回调里才把 <c>resizeable</c> 改成 true，同一帧后续的
	/// <c>resizer.DoResizeControl</c> 会因为 <c>resizer</c> 为 null 而抛异常。
	/// 这里先反射补齐并写入最小尺寸，再打开开关，保证任何时机调用都安全。
	/// 同时强制关闭原版整窗拖拽（<c>draggable = false</c>），拖动改由各窗口在绘制标题时调用
	/// <see cref="HandleTitleDrag"/> 自行实现。
	/// </summary>
	public static void EnableResize(Window window, float minWidth, float minHeight)
	{
		if (window == null)
		{
			return;
		}
		window.draggable = false;
		if (ResizerField == null)
		{
			return;
		}
		try
		{
			if (ResizerField.GetValue(window) is not WindowResizer resizer)
			{
				resizer = new WindowResizer();
				ResizerField.SetValue(window, resizer);
			}
			resizer.minWindowSize = new Vector2(minWidth, minHeight);
			window.resizeable = true;
		}
		catch
		{
			// 拿不到原版私有字段时保持不可缩放，窗口仍可正常使用。
		}
	}

	/// <summary>把窗口矩形夹在屏幕范围内：位置不超出屏幕，宽高不超过屏幕。</summary>
	public static Rect ClampRectToScreen(Rect rect)
	{
		float screenWidth = Mathf.Max(1f, UI.screenWidth);
		float screenHeight = Mathf.Max(1f, UI.screenHeight);
		float width = Mathf.Min(rect.width, screenWidth);
		float height = Mathf.Min(rect.height, screenHeight);
		float x = Mathf.Clamp(rect.x, 0f, Mathf.Max(0f, screenWidth - width));
		float y = Mathf.Clamp(rect.y, 0f, Mathf.Max(0f, screenHeight - height));
		return new Rect(x, y, width, height);
	}

	/// <summary>
	/// 自行实现的标题栏拖拽：只允许在 <paramref name="titleRect"/>（窗口内容坐标系，与 DoWindowContents 的
	/// <c>inRect</c> 一致）内按下并拖动。各窗口先关闭原版 <c>draggable</c>，再在绘制标题时调用本方法。
	/// 按下时记录抓取点；拖动时按鼠标位移平移 <c>windowRect</c>，并夹在屏幕范围内。
	/// 更新窗口位置仍须通过 <see cref="MoveWindowNextEvent"/>，因为回调中直接写 <c>windowRect</c>
	/// 会被 <c>GUI.Window</c> 的返回值覆盖。
	/// </summary>
	public static void HandleTitleDrag(Window window, Rect titleRect)
	{
		if (window == null)
		{
			return;
		}
		Event? ev = Event.current;
		if (ev == null)
		{
			return;
		}
		// 之前拖动的窗口可能已经关闭，清掉残留引用，避免挡住新窗口的拖动。
		if (titleDragWindow != null && titleDragWindow != window && !titleDragWindow.IsOpen)
		{
			titleDragWindow = null;
		}

		switch (ev.type)
		{
			case EventType.MouseDown:
				if (ev.button != 0 || titleDragWindow != null)
				{
					return;
				}
				if (!titleRect.Contains(ev.mousePosition))
				{
					return;
				}
				// 内容坐标换算到窗口根坐标：内容区四周缩进了原版 Window.StandardMargin。
				Vector2 windowPoint = ev.mousePosition + new Vector2(Window.StandardMargin, Window.StandardMargin);
				// 多个窗口重叠时，只有鼠标所在的最上层窗口可以开始拖动，避免点到上层窗口却拖走下层窗口；
				// 被上层模态窗口拦截输入（absorbInputAroundWindow）的窗口也不能拖动。
				Vector2 screenPoint = window.windowRect.position + windowPoint;
				if (Find.WindowStack.GetWindowAt(screenPoint) != window || !Find.WindowStack.GetsInput(window))
				{
					return;
				}
				// 原版关闭按钮（X）绘制在窗口右上角，即使标题栏与其有极小重叠也不把按下当作拖动。
				if (IsOverCloseButton(window, windowPoint))
				{
					return;
				}
				titleDragWindow = window;
				titleDragGrabLocal = ev.mousePosition;
				ev.Use();
				break;
			case EventType.MouseDrag:
				if (titleDragWindow != window)
				{
					return;
				}
				if (ev.button != 0 || !Input.GetMouseButton(0))
				{
					titleDragWindow = null;
					return;
				}
				// 本事件开始时 windowRect 与 ev.mousePosition 处于同一坐标系：窗口是从这里平移的，
				// 所以直接用“当前窗口左上角 + 本次鼠标相对按下点的位移”即可保持抓取点不跳动。
				Vector2 pos = window.windowRect.position + (ev.mousePosition - titleDragGrabLocal);
				Rect clamped = ClampRectToScreen(new Rect(pos.x, pos.y, window.windowRect.width, window.windowRect.height));
				window.windowRect = clamped;
				MoveWindowNextEvent(window, clamped);
				ev.Use();
				break;
			case EventType.MouseUp:
				if (titleDragWindow != window)
				{
					return;
				}
				titleDragWindow = null;
				break;
		}
	}

	/// <summary>原版右上角关闭按钮（18×18）的命中判断，坐标与窗口根坐标一致。</summary>
	private static bool IsOverCloseButton(Window window, Vector2 windowPoint)
	{
		if (!window.doCloseX)
		{
			return false;
		}
		return new Rect(window.windowRect.width - 22f, 4f, 18f, 18f).Contains(windowPoint);
	}

	/// <summary>
	/// 在绘制回调里把新的窗口矩形交给原版 <see cref="Window.WindowOnGUI"/> 的下一次调用。
	/// 原版只在回调开始前读取 <c>resizeLater</c>（缩放控件本身就是用这套机制改窗口尺寸），
	/// 回调中直接写 <c>windowRect</c> 会被 <c>GUI.Window</c> 的返回值覆盖。
	/// </summary>
	public static bool MoveWindowNextEvent(Window window, Rect rect)
	{
		if (window == null || !window.resizeable || ResizeLaterField == null || ResizeLaterRectField == null)
		{
			return false;
		}
		try
		{
			ResizeLaterRectField.SetValue(window, rect);
			ResizeLaterField.SetValue(window, true);
			return true;
		}
		catch
		{
			return false;
		}
	}

	/// <summary>关闭窗口缩放与自行拖拽的拖动状态（例如切回原版界面时恢复原版窗口行为）。</summary>
	public static void DisableResize(Window window)
	{
		if (window == null)
		{
			return;
		}
		window.draggable = false;
		window.resizeable = false;
		if (titleDragWindow == window)
		{
			titleDragWindow = null;
		}
	}
}