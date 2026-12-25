using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// Def 展示名统一入口：优先使用本地化 label；原版 HeadTypeDef / FurDef 等没有 label 的 Def 回退到 defName。
/// 界面内联显示（胶囊、汇总值）对回退的 defName 做字符数截断，工具提示使用完整 defName。
/// </summary>
internal static class PreviewDefLabel
{
	/// <summary>单值内联显示（汇总值等）回退 defName 时的最大字符数。</summary>
	public const int MaxInlineDefNameLength = 24;

	/// <summary>外形变化胶囊内每个 defName 的最大字符数：胶囊同时含前后两个名称与“头型：{0} → {1}”模板，需要更短的上限。</summary>
	public const int MaxPillDefNameLength = 12;

	private const string Ellipsis = "…";

	/// <summary>完整展示名：优先 LabelCap，无 label 时回退完整 defName。</summary>
	public static string Full(Def? def, string? nullFallback = null)
	{
		if (def == null)
		{
			return nullFallback ?? string.Empty;
		}
		string label = def.LabelCap.ToString();
		if (!label.NullOrEmpty())
		{
			return label;
		}
		return def.defName ?? string.Empty;
	}

	/// <summary>内联展示名：优先 LabelCap，无 label 时回退截断后的 defName。</summary>
	public static string Inline(Def? def, string? nullFallback = null, int maxDefNameLength = MaxInlineDefNameLength)
	{
		if (def == null)
		{
			return nullFallback ?? string.Empty;
		}
		string label = def.LabelCap.ToString();
		if (!label.NullOrEmpty())
		{
			return label;
		}
		return Truncate(def.defName, maxDefNameLength);
	}

	/// <summary>中间省略截断：保留头尾字符，避免 Female_AverageNormal / Female_AveragePointy 截成同一个名称。</summary>
	private static string Truncate(string? defName, int maxLength)
	{
		if (defName.NullOrEmpty())
		{
			return string.Empty;
		}
		if (maxLength <= 0)
		{
			return string.Empty;
		}
		if (defName!.Length <= maxLength)
		{
			return defName;
		}
		if (maxLength == 1)
		{
			return Ellipsis;
		}
		int keep = maxLength - 1;
		int head = (keep + 1) / 2;
		int tail = keep - head;
		return defName.Substring(0, head) + Ellipsis + defName.Substring(defName.Length - tail);
	}
}