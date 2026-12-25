using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 富文本截断工具。原版 <see cref="GenText.Truncate"/> 在原始字符串上裸 <c>Substring</c>，
/// 遇到 `<color=#...>` 这类标签时可能把标签本身切断，留下残缺标签 / 颜色泄漏到后续文本。
/// 这里按可见文本宽度截断，保留截断点之前的高亮标签，丢弃残缺标签，并补齐仍未闭合的标签。
/// 仅配对 `<...>` 形式的标准标签；其他括号序列（如 WVC 自用的 (*...)(/...) 标记）在描述经过
/// ResolveTags 后已退化为纯文本，这里按普通字符透传，不做标签配对处理。
/// </summary>
internal static class RichTextUtil
{
	/// <summary>
/// 按可见文本宽度截断富文本；放不下时原样返回。截断结果保证标签配对完整，不会切坏 `<color=...>`。
/// 完整原文由调用方放进 tooltip，不受影响。
/// <para>本类不持有任何静态缓存 / 锁：记忆化由调用方传入挂在该次快照生命周期上的
/// <see cref="TruncationCache"/>；不传缓存时每次直接计算（一次性调用 / 退出路径）。</para>
/// </summary>
public static string TruncateRich(string? text, float width, TruncationCache? cache = null)
{
	if (string.IsNullOrEmpty(text))
	{
		return string.Empty;
	}
	return cache != null ? cache.TruncateRich(text, width) : Compute(text, width);
}

/// <summary>
/// 实际截断计算（不做缓存）。<see cref="TruncationCache"/> 在命中失败时调用；
/// 输出语义与原版 <see cref="GenText.Truncate"/> 对齐但保证标签完整。
/// </summary>
internal static string Compute(string value, float width)
	{
		if (Text.CalcSize(value).x <= width)
		{
			return value;
		}
		string plain = value.StripTags();
		if (plain.NullOrEmpty())
		{
			return string.Empty;
		}
		// 二分查找“能容纳省略号的最大可见前缀长度 k”，口径与原版 GenText.Truncate 的 do-while 线性收缩一致：
		// 判定条件为 CalcSize(plain[0..k] + "...").x <= width；宽度单调不减，二分有效。
		int visibleLimit = FindVisiblePrefix(plain, width, out bool cut);
		if (visibleLimit <= 0)
		{
			return cut ? "..." : string.Empty;
		}

		StringBuilder result = new(value.Length);
		Stack<string> openTags = new();
		int visible = 0;
		int i = 0;
		while (i < value.Length)
		{
			if (value[i] == '<')
			{
				int close = value.IndexOf('>', i);
				if (close < 0)
				{
					break; // 残缺标签，整段丢弃，不再向输出追加
				}
				string tag = value.Substring(i, close - i + 1);
				string tagName = ReadTagName(tag, out bool isClose, out bool selfClosing);
				if (!selfClosing && tagName.Length > 0)
				{
					if (isClose)
					{
						if (openTags.Count > 0 && openTags.Peek() == tagName)
						{
							openTags.Pop();
						}
					}
					else
					{
						openTags.Push(tagName);
					}
				}
				result.Append(tag);
				i = close + 1;
				continue;
			}
			if (visible >= visibleLimit)
			{
				break;
			}
			result.Append(value[i]);
			visible++;
			i++;
		}
		while (openTags.Count > 0)
		{
			result.Append("</" + openTags.Pop() + ">");
		}
		if (cut)
		{
			result.Append("...");
		}
		return result.ToString();
	}

	/// <summary>
	/// 求最大前缀长度 k（含 0），使 <c>plain[0..k] + "..."</c> 在 <paramref name="width"/> 内放得下；
	/// <paramref name="cut"/> 为 true 表示整段放不下、需要省略号（k &lt; plain.Length）。
	/// 与原版一致：即使 k=0 时 "..." 仍超宽，也按返回 "..." 处理（调用方兜底）。
	/// 依赖「前缀越长宽度不减」的单调性：仅在 WordWrap=false 且文本不含换行时成立（当前全部调用点满足；
	/// 若后续接入自动换行 / 含 '\n' 的文本，二分可能选中略超宽的前缀，需退化为线性收缩）。
	/// </summary>
	private static int FindVisiblePrefix(string plain, float width, out bool cut)
	{
		int lo = 0;
		int hi = plain.Length;
		int best = 0;
		while (lo <= hi)
		{
			int mid = (lo + hi) / 2;
			if (PrefixFits(plain, mid, width))
			{
				best = mid;
				lo = mid + 1;
			}
			else
			{
				hi = mid - 1;
			}
		}
		cut = best < plain.Length;
		return cut ? best : plain.Length;
	}

	private static bool PrefixFits(string plain, int length, float width)
	{
		string prefix = plain.Length == length ? plain : plain.Substring(0, length);
		return Text.CalcSize(prefix + "...").x <= width;
	}

	/// <summary>从标签文本（如 `<color=#8a8ae6>`、`</color>`）读出标签名（小写），并判断是否为闭合 / 自闭合标签。</summary>
	private static string ReadTagName(string tag, out bool isClose, out bool selfClosing)
	{
		isClose = tag.Length > 1 && tag[1] == '/';
		selfClosing = tag.EndsWith("/>");
		int start = isClose ? 2 : 1;
		int end = start;
		while (end < tag.Length && tag[end] != ' ' && tag[end] != '=' && tag[end] != '>' && tag[end] != '/')
		{
			end++;
		}
		return tag.Substring(start, end - start).ToLowerInvariant();
	}
}
