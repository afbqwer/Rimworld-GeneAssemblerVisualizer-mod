using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 富文本截断结果缓存，挂在快照实例上（随快照重建 / 丢弃，不跨窗口、不做静态共享）。
/// 仅在 OnGUI 单线程内访问，不加锁。
/// <para>容量边界策略：条目数达到 <see cref="MaxEntries"/> 时整表清空（拖动窗口改宽度时每帧新宽度只产生有限的键，
/// 由上限兜住无界增长）；若宽度落到历史宽度区间之外且相差悬殊（窗口被大幅缩放 / 停靠到另一种尺寸），也整表清空。
/// 正常同行布局里不同调用点的宽度（值列 / 描述列 / 对比前后段）彼此接近，不会触发误清。</para>
/// </summary>
internal sealed class TruncationCache
{
	/// <summary>条目上限：达到后整表清空。</summary>
	internal const int MaxEntries = 2048;

	/// <summary>宽度大幅变化判定：超出已见宽度区间 [min, max] 的这一比例且超过绝对下限时清空。</summary>
	private const float WidthOutlierRatio = 0.5f;
	private const float WidthOutlierMinDelta = 64f;

	// Text.CalcSize 的输出依赖当前 Text.Font / Text.Anchor / Text.WordWrap，这三项与宽度一并纳入 key。
	private readonly Dictionary<(string Text, float Width, GameFont Font, TextAnchor Anchor, bool WordWrap), string> cache = new();

	private float minWidth = float.NaN;
	private float maxWidth = float.NaN;

	/// <summary>当前条目数（调试 / 自检用）。</summary>
	internal int Count => cache.Count;

	public string TruncateRich(string? text, float width)
	{
		if (string.IsNullOrEmpty(text))
		{
			return string.Empty;
		}
		if (cache.Count > 0 && IsWidthOutlier(width))
		{
			cache.Clear();
			minWidth = width;
			maxWidth = width;
		}
		else if (float.IsNaN(minWidth))
		{
			minWidth = width;
			maxWidth = width;
		}
		else
		{
			if (width < minWidth)
			{
				minWidth = width;
			}
			if (width > maxWidth)
			{
				maxWidth = width;
			}
		}
		(string Text, float Width, GameFont Font, TextAnchor Anchor, bool WordWrap) key = (text, width, Text.Font, Text.Anchor, Text.WordWrap);
		if (cache.TryGetValue(key, out string? cached))
		{
			return cached;
		}
		string result = RichTextUtil.Compute(text, width);
		if (cache.Count >= MaxEntries)
		{
			cache.Clear();
			// 清空后以当前宽度为新区间起点，避免残留旧区间导致连续误清。
			minWidth = width;
			maxWidth = width;
		}
		cache[key] = result;
		return result;
	}

	private bool IsWidthOutlier(float width)
	{
		bool below = width < minWidth && minWidth - width > Math.Max(WidthOutlierMinDelta, Math.Abs(minWidth) * WidthOutlierRatio);
		bool above = width > maxWidth && width - maxWidth > Math.Max(WidthOutlierMinDelta, Math.Abs(maxWidth) * WidthOutlierRatio);
		return below || above;
	}
}