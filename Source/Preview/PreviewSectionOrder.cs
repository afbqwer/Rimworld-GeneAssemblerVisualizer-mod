using System;
using System.Collections.Generic;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 预览面板分组顺序：代码内默认顺序、Mod 设置持久化字符串的互转与补全。
/// 持久化只存 <see cref="PreviewSection"/> 的枚举名，避免枚举值顺序调整破坏旧的设置文件。
/// </summary>
internal static class PreviewSectionOrderUtil
{
	/// <summary>新增分组时的默认插入位置：外形预览下方紧接目标人物基因，再是技能 / 特性 / 属性 / 能力等。</summary>
	public static readonly IReadOnlyList<PreviewSection> DefaultOrder = new[]
	{
		PreviewSection.Appearance,
		PreviewSection.Genes,
		PreviewSection.Skills,
		PreviewSection.Traits,
		PreviewSection.Thoughts,
		PreviewSection.Stats,
		PreviewSection.Abilities,
		PreviewSection.OtherEffects,
		PreviewSection.Build,
		PreviewSection.ImplantInfo
	};

	/// <summary>从 Mod 设置读取分组顺序；缺失 / 无效 / 重复项会被忽略，缺少的分组按默认顺序补到末尾。</summary>
	public static List<PreviewSection> LoadFromSettings()
	{
		return Parse(AsqGeneAssemblerPreviewSettings.previewSectionOrder);
	}

	/// <summary>把持久化的枚举名列表补全为每个分组恰好出现一次的顺序表。</summary>
	public static List<PreviewSection> Parse(List<string>? names)
	{
		List<PreviewSection> order = new(DefaultOrder.Count);
		HashSet<PreviewSection> seen = new();
		if (names != null)
		{
			for (int i = 0; i < names.Count; i++)
			{
				string name = names[i];
				if (string.IsNullOrEmpty(name))
				{
					continue;
				}

				// 只接受枚举名；数字字符串（如 "99"）即使能 TryParse 也必须是已定义成员。
				if (Enum.TryParse(name, ignoreCase: true, out PreviewSection section)
					&& Enum.IsDefined(typeof(PreviewSection), section)
					&& seen.Add(section))
				{
					order.Add(section);
				}
			}
		}

		for (int i = 0; i < DefaultOrder.Count; i++)
		{
			if (seen.Add(DefaultOrder[i]))
			{
				order.Add(DefaultOrder[i]);
			}
		}
		return order;
	}

	/// <summary>判断补齐后的顺序是否与代码内默认顺序完全一致。</summary>
	public static bool IsDefaultOrder(List<PreviewSection> order)
	{
		if (order == null || order.Count != DefaultOrder.Count)
		{
			return false;
		}

		for (int i = 0; i < DefaultOrder.Count; i++)
		{
			if (order[i] != DefaultOrder[i])
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>从 Mod 设置读取已折叠分组集合（与分组顺序共用同一套枚举名）；无效 / 重复项直接忽略。</summary>
	public static HashSet<PreviewSection> LoadCollapsedFromSettings()
	{
		return ParseCollapsed(AsqGeneAssemblerPreviewSettings.collapsedPreviewSections);
	}

	/// <summary>把持久化的折叠分组枚举名列表解析为集合；只接受已定义的枚举成员。</summary>
	public static HashSet<PreviewSection> ParseCollapsed(List<string>? names)
	{
		HashSet<PreviewSection> collapsed = new();
		if (names == null)
		{
			return collapsed;
		}

		for (int i = 0; i < names.Count; i++)
		{
			string name = names[i];
			if (string.IsNullOrEmpty(name))
			{
				continue;
			}

			if (Enum.TryParse(name, ignoreCase: true, out PreviewSection section)
				&& Enum.IsDefined(typeof(PreviewSection), section))
			{
				collapsed.Add(section);
			}
		}
		return collapsed;
	}

	/// <summary>把折叠集合转成按默认分组顺序排列的枚举名列表，保证设置文件内容稳定、便于比较。</summary>
	public static List<string> CollapsedToNames(HashSet<PreviewSection> collapsed)
	{
		List<string> names = new(collapsed.Count);
		if (collapsed.Count == 0)
		{
			return names;
		}

		for (int i = 0; i < DefaultOrder.Count; i++)
		{
			if (collapsed.Contains(DefaultOrder[i]))
			{
				names.Add(DefaultOrder[i].ToString());
			}
		}
		return names;
	}

	/// <summary>把分组顺序转成写入 Mod 设置的枚举名列表。</summary>
	public static List<string> ToNames(List<PreviewSection> order)
	{
		List<string> names = new(order.Count);
		for (int i = 0; i < order.Count; i++)
		{
			names.Add(order[i].ToString());
		}
		return names;
	}
}