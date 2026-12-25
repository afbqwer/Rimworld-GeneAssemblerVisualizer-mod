using System;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// L1 共享规则：epsilon 判定、属性 / 能力可见性过滤、排序比较器与格式化文案。
/// 全工程仅此一份；旧的 GenePreviewStats 静态方法委托到这里，避免重复实现。
/// </summary>
internal static class GeneEffectFormatting
{
	/// <summary>与原版数值比较所用的极小容差。</summary>
	public const float Epsilon = 0.0001f;

	/// <summary>偏移量是否接近 0。</summary>
	public static bool IsZero(float value)
	{
		return Math.Abs(value) <= Epsilon;
	}

	/// <summary>系数是否接近 1。</summary>
	public static bool IsOne(float value)
	{
		return Math.Abs(value - 1f) <= Epsilon;
	}

	/// <summary>属性是否应在预览中展示（对齐旧 GenePreviewStats.ShouldShowStat）。</summary>
	public static bool ShouldShowStat(StatDef? stat)
	{
		return stat != null && !stat.alwaysHide && stat.CanShowWithLoadedMods();
	}

	/// <summary>属性排序：分类展示顺序 → 分类内优先级降序 → 名称忽略大小写 → defName 序号。</summary>
	public static int CompareStats(StatDef x, StatDef y)
	{
		int xOrder = x.category?.displayOrder ?? int.MaxValue;
		int yOrder = y.category?.displayOrder ?? int.MaxValue;
		int compare = xOrder.CompareTo(yOrder);
		if (compare != 0)
		{
			return compare;
		}
		compare = y.displayPriorityInCategory.CompareTo(x.displayPriorityInCategory);
		if (compare != 0)
		{
			return compare;
		}
		compare = string.Compare(x.label, y.label, StringComparison.OrdinalIgnoreCase);
		if (compare != 0)
		{
			return compare;
		}
		return string.Compare(x.defName, y.defName, StringComparison.Ordinal);
	}

	/// <summary>能力排序：listOrder → 名称忽略大小写 → defName 序号。</summary>
	public static int CompareCapacities(PawnCapacityDef x, PawnCapacityDef y)
	{
		int xOrder = x?.listOrder ?? int.MaxValue;
		int yOrder = y?.listOrder ?? int.MaxValue;
		int compare = xOrder.CompareTo(yOrder);
		if (compare != 0)
		{
			return compare;
		}
		compare = string.Compare(x?.label, y?.label, StringComparison.OrdinalIgnoreCase);
		if (compare != 0)
		{
			return compare;
		}
		return string.Compare(x?.defName, y?.defName, StringComparison.Ordinal);
	}

	/// <summary>数值升降方向：1 上升 / -1 下降 / 0 持平。</summary>
	public static int Direction(float before, float after)
	{
		if (after > before + Epsilon)
		{
			return 1;
		}
		if (after < before - Epsilon)
		{
			return -1;
		}
		return 0;
	}

	public static string FormatStatValue(StatDef stat, float value)
	{
		return stat.ValueToString(value, stat.toStringNumberSense);
	}

	public static string FormatOffset(StatDef stat, float value)
	{
		if (IsZero(value))
		{
			return "Asq_Preview_StatNone".Translate();
		}
		return stat.Worker.ValueToString(value, false, ToStringNumberSense.Offset);
	}

	public static string FormatFactor(StatDef stat, float value)
	{
		if (IsOne(value))
		{
			return "Asq_Preview_StatNone".Translate();
		}
		return stat.Worker.ValueToString(value, false, ToStringNumberSense.Factor);
	}

	public static string FormatCapacityOffset(float value)
	{
		if (IsZero(value))
		{
			return "Asq_Preview_StatNone".Translate();
		}
		return value.ToStringPercentSigned();
	}

	public static string FormatCapacityFactor(float value)
	{
		if (IsOne(value))
		{
			return "Asq_Preview_StatNone".Translate();
		}
		return "x" + value.ToStringPercent();
	}

	public static string FormatCapacitySetMax(float value)
	{
		if (Math.Abs(value - 999f) <= Epsilon)
		{
			return "Asq_Preview_StatNone".Translate();
		}
		return value.ToStringPercent("F0");
	}

	public static string FormatDamageFactor(float value)
	{
		return "x" + value.ToStringPercent();
	}

	/// <summary>心情数值（与原版一致带正负号，如 +10 / -6）。</summary>
	public static string FormatMoodEffect(float value)
	{
		return value.ToStringWithSign();
	}

	/// <summary>情绪 / 想法展示名：优先阶段 LabelCap，其次想法 LabelCap / 原文 / defName。</summary>
	public static string ThoughtLabel(ThoughtEffect? effect)
	{
		if (effect == null)
		{
			return string.Empty;
		}
		string? label = effect.Stage?.LabelCap;
		if (label.NullOrEmpty())
		{
			label = effect.Stage?.label;
		}
		if (label.NullOrEmpty())
		{
			label = effect.Thought?.LabelCap.ToString();
		}
		if (label.NullOrEmpty())
		{
			label = effect.Thought?.label;
		}
		if (label.NullOrEmpty())
		{
			label = effect.Thought?.defName;
		}
		return label ?? string.Empty;
	}

	/// <summary>对文本做稳定哈希（不依赖 string.GetHashCode，避免进程内不稳定）。</summary>
	public static int StableHash(string? text)
	{
		if (text == null)
		{
			return 0;
		}
		int hash = 23;
		for (int i = 0; i < text.Length; i++)
		{
			hash = hash * 31 + text[i];
		}
		return hash;
	}
}
