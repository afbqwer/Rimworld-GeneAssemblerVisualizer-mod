using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

internal enum AssemblerSearchMode
{
	/// <summary>普通文本搜索：基因组名 / 基因名 / 分类名。</summary>
	Text,
	/// <summary>抑制模式：!关键词，查找能抵消 / 抑制目标基因的基因。</summary>
	Suppress,
	/// <summary>Mod 过滤模式：@关键词，查找 modContentPack.Name 匹配关键词的 Mod 所含的基因。</summary>
	Mod,
	/// <summary>属性过滤模式：#A/#C/#M+数字，按基因的超凡胶囊 / 复杂度 / 代谢效率精确筛选，后面可再接关键词。</summary>
	Attr
}

/// <summary>属性过滤模式对应的基因字段。</summary>
internal enum GeneAttrKind
{
	None,
	Archites,
	Complexity,
	Metabolism
}

internal readonly struct AssemblerSearchQuery
{
	public readonly AssemblerSearchMode Mode;

	/// <summary>普通 / 抑制 / Mod 模式为关键词；属性过滤模式为 # 片段之后的关键词（可为空）。</summary>
	public readonly string Term;

	public readonly GeneAttrKind AttrKind;

	public readonly int AttrValue;

	public bool IsSpecial => Mode != AssemblerSearchMode.Text;

	public AssemblerSearchQuery(AssemblerSearchMode mode, string term)
		: this(mode, term, GeneAttrKind.None, 0)
	{
	}

	public AssemblerSearchQuery(AssemblerSearchMode mode, string term, GeneAttrKind attrKind, int attrValue)
	{
		Mode = mode;
		Term = term;
		AttrKind = attrKind;
		AttrValue = attrValue;
	}
}

/// <summary>一次特殊搜索模式的解析结果：命中的基因，以及抑制模式下的目标基因与对应关系。</summary>
internal sealed class AssemblerSearchResult
{
	public readonly HashSet<GeneDef> MatchedGenes = new();

	/// <summary>抑制模式下名称匹配关键词的目标基因。</summary>
	public readonly List<GeneDef> TargetGenes = new();

	/// <summary>抑制模式下：命中基因 → 它能抵消 / 抑制的目标基因列表。</summary>
	public readonly Dictionary<GeneDef, List<GeneDef>> TargetsBySuppressor = new();

	/// <summary>属性过滤模式：筛选的字段与目标值。</summary>
	public GeneAttrKind AttrKind;

	public int AttrValue;

	/// <summary>属性过滤模式：# 片段之后的关键词过滤器；没有关键词时为 null。</summary>
	public QuickSearchFilter? TextFilter;

	public bool IsAttrFilter => AttrKind != GeneAttrKind.None;

	/// <summary>基因的指定属性字段是否精确等于目标值（不做文本判断）。</summary>
	public bool MatchesAttr(GeneDef? def)
	{
		if (def == null)
		{
			return false;
		}
		return AttrKind switch
		{
			GeneAttrKind.Archites => def.biostatArc == AttrValue,
			GeneAttrKind.Complexity => def.biostatCpx == AttrValue,
			GeneAttrKind.Metabolism => def.biostatMet == AttrValue,
			_ => false
		};
	}
}

/// <summary>
/// 装配器搜索框的扩展搜索模式解析与匹配。
/// 索引（exclusionTag → 基因、Mod 名 → 基因）按需构建一次并缓存，查询结果也做小容量缓存，
/// 这样每次重建视图（选中变化 / 悬停等）和连续输入时不必反复扫描整个 GeneDef 数据库。
/// </summary>
internal static class AssemblerSearch
{
	private const int MaxCachedQueries = 48;

	private static readonly Dictionary<string, AssemblerSearchResult> QueryCache = new(StringComparer.Ordinal);

	private static readonly Dictionary<GeneDef, List<GeneDef>> SuppressorsByTarget = new();

	private static readonly AssemblerSearchResult EmptyMatches = new();

	private static Dictionary<string, List<GeneDef>>? tagBuckets;

	private static Dictionary<string, List<GeneDef>>? genesByModName;

	private static List<string>? modNames;

	private static int indexedDefCount = -1;

	private static GeneDef? indexedSampleDef;

	public static AssemblerSearchQuery Parse(string? rawText)
	{
		string trimmed = rawText?.Trim() ?? string.Empty;
		if (trimmed.Length > 0 && trimmed[0] == '!')
		{
			return new AssemblerSearchQuery(AssemblerSearchMode.Suppress, trimmed.Substring(1).Trim());
		}
		if (trimmed.Length > 0 && trimmed[0] == '@')
		{
			return new AssemblerSearchQuery(AssemblerSearchMode.Mod, trimmed.Substring(1).Trim());
		}
		if (trimmed.Length > 0 && trimmed[0] == '#' && TryParseAttr(trimmed, out GeneAttrKind attrKind, out int attrValue, out string rest))
		{
			return new AssemblerSearchQuery(AssemblerSearchMode.Attr, rest, attrKind, attrValue);
		}
		return new AssemblerSearchQuery(AssemblerSearchMode.Text, trimmed);
	}

	/// <summary>
	/// 解析 #A/#C/#M+数字（大小写不敏感，数字可带正负号）；数字之后的剩余文本作为普通关键词继续搜索。
	/// 语法不合法时返回 false，整段按普通文本搜索处理。
	/// </summary>
	private static bool TryParseAttr(string trimmed, out GeneAttrKind kind, out int value, out string rest)
	{
		kind = GeneAttrKind.None;
		value = 0;
		rest = string.Empty;
		if (trimmed.Length < 3 || trimmed[0] != '#')
		{
			return false;
		}
		switch (char.ToLowerInvariant(trimmed[1]))
		{
			case 'a':
				kind = GeneAttrKind.Archites;
				break;
			case 'c':
				kind = GeneAttrKind.Complexity;
				break;
			case 'm':
				kind = GeneAttrKind.Metabolism;
				break;
			default:
				return false;
		}
		int pos = 2;
		if (pos < trimmed.Length && (trimmed[pos] == '-' || trimmed[pos] == '+'))
		{
			pos++;
		}
		int digitsStart = pos;
		while (pos < trimmed.Length && trimmed[pos] >= '0' && trimmed[pos] <= '9')
		{
			pos++;
		}
		if (pos == digitsStart || !int.TryParse(trimmed.Substring(2, pos - 2), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value))
		{
			kind = GeneAttrKind.None;
			return false;
		}
		rest = trimmed.Substring(pos).Trim();
		return true;
	}

	/// <summary>
	/// 解析特殊模式的匹配结果；普通文本模式返回 false（仍走 QuickSearchFilter 原有逻辑）。
	/// 返回结果只读，调用方不要修改。
	/// </summary>
	public static bool TryGetSearchResult(AssemblerSearchQuery query, out AssemblerSearchResult result)
	{
		if (!query.IsSpecial)
		{
			result = EmptyMatches;
			return false;
		}
		if (query.Mode != AssemblerSearchMode.Attr && query.Term.Length == 0)
		{
			result = EmptyMatches;
			return true;
		}
		EnsureIndex();

		string key = query.Mode switch
		{
			AssemblerSearchMode.Suppress => "!" + query.Term.ToLowerInvariant(),
			AssemblerSearchMode.Mod => "@" + query.Term.ToLowerInvariant(),
			_ => "#" + (int)query.AttrKind + ":" + query.AttrValue.ToString(CultureInfo.InvariantCulture) + " " + query.Term.ToLowerInvariant()
		};
		if (QueryCache.TryGetValue(key, out AssemblerSearchResult? cached))
		{
			result = cached;
			return true;
		}

		AssemblerSearchResult resolved = query.Mode switch
		{
			AssemblerSearchMode.Suppress => ResolveSuppressMatches(query.Term),
			AssemblerSearchMode.Mod => ResolveModMatches(query.Term),
			_ => ResolveAttrMatches(query.AttrKind, query.AttrValue, query.Term)
		};

		if (QueryCache.Count >= MaxCachedQueries)
		{
			QueryCache.Clear();
		}
		QueryCache[key] = resolved;
		result = resolved;
		return true;
	}

	/// <summary>把目标基因列表格式化成简短文案（最多列出前 6 个，其余以数量概括）。</summary>
	public static string FormatGeneNames(IReadOnlyList<GeneDef> genes)
	{
		const int max = 6;
		if (genes == null || genes.Count == 0)
		{
			return string.Empty;
		}
		string text = Verse.GenText.CapitalizeFirst(string.Join(", ",
			genes.Take(max).Where(g => g != null).Select(g => g.LabelCap.ToString())));
		if (genes.Count > max)
		{
			text += " " + "Asq_MoreGenesSuffix".Translate(genes.Count - max);
		}
		return text;
	}

	/// <summary>Def 重载 / 换局时清空静态索引与查询缓存。</summary>
	public static void ClearCaches()
	{
		QueryCache.Clear();
		SuppressorsByTarget.Clear();
		tagBuckets = null;
		genesByModName = null;
		modNames = null;
		indexedDefCount = -1;
		indexedSampleDef = null;
	}

	/// <summary>
	/// 找到名称包含关键词的目标基因，返回目标基因自身，以及所有在冲突中可能压制它们（顺序更靠前或随机冲突）的基因。
	/// 使用 exclusionTag 倒排表，避免对每个目标基因遍历全部 GeneDef。
	/// </summary>
	private static AssemblerSearchResult ResolveSuppressMatches(string term)
	{
		AssemblerSearchResult result = new();
		List<GeneDef> allDefs = DefDatabase<GeneDef>.AllDefsListForReading;
		for (int i = 0; i < allDefs.Count; i++)
		{
			GeneDef target = allDefs[i];
			if (target == null || target.label.NullOrEmpty()
				|| BsCompat.ShouldHideInPicker(target)
				|| WvcCompat.ShouldHideInPicker(target)
				|| AgCompat.ShouldHideInPicker(target)
				|| target.label.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0)
			{
				continue;
			}
			result.TargetGenes.Add(target);
			// 目标基因自身也算命中（便于直接找到 / 选取它），但不记入 TargetsBySuppressor，避免提示成“自我抑制”。
			result.MatchedGenes.Add(target);
			List<GeneDef> suppressors = GetSuppressorsOf(target);
			for (int j = 0; j < suppressors.Count; j++)
			{
				GeneDef suppressor = suppressors[j];
				result.MatchedGenes.Add(suppressor);
				if (!result.TargetsBySuppressor.TryGetValue(suppressor, out List<GeneDef>? targets))
				{
					targets = new List<GeneDef>();
					result.TargetsBySuppressor[suppressor] = targets;
				}
				targets.Add(target);
			}
		}
		return result;
	}

	private static List<GeneDef> GetSuppressorsOf(GeneDef target)
	{
		if (SuppressorsByTarget.TryGetValue(target, out List<GeneDef>? cached))
		{
			return cached;
		}
		List<GeneDef> suppressors = new();
		List<string>? tags = target.exclusionTags;
		if (tags != null && tagBuckets != null)
		{
			HashSet<GeneDef>? seen = null;
			for (int i = 0; i < tags.Count; i++)
			{
				string tag = tags[i];
				if (tag.NullOrEmpty() || !tagBuckets.TryGetValue(tag, out List<GeneDef>? bucket))
				{
					continue;
				}
				for (int j = 0; j < bucket.Count; j++)
				{
					GeneDef candidate = bucket[j];
					// 桶内候选必然与目标共享这个 tag，冲突检查恒为真，直接走冲突已知的判定。
					if (candidate == null || candidate == target || !PreviewGeneRules.SuppressesWhenConflicting(candidate, target))
					{
						continue;
					}
					seen ??= new HashSet<GeneDef>();
					if (seen.Add(candidate))
					{
						suppressors.Add(candidate);
					}
				}
			}
		}
		SuppressorsByTarget[target] = suppressors;
		return suppressors;
	}

	private static AssemblerSearchResult ResolveAttrMatches(GeneAttrKind kind, int value, string text)
	{
		QuickSearchFilter? filter = text.Length > 0 ? new QuickSearchFilter { Text = text } : null;
		AssemblerSearchResult result = new()
		{
			AttrKind = kind,
			AttrValue = value,
			TextFilter = filter
		};
		List<GeneDef> allDefs = DefDatabase<GeneDef>.AllDefsListForReading;
		for (int i = 0; i < allDefs.Count; i++)
		{
			GeneDef def = allDefs[i];
			if (def == null || BsCompat.ShouldHideInPicker(def) || WvcCompat.ShouldHideInPicker(def) || AgCompat.ShouldHideInPicker(def) || !result.MatchesAttr(def))
			{
				continue;
			}
			if (filter != null)
			{
				bool geneMatch = filter.Matches(def.label);
				bool categoryMatch = def.displayCategory != null && filter.Matches(def.displayCategory.label);
				if (!geneMatch && !categoryMatch)
				{
					continue;
				}
			}
			result.MatchedGenes.Add(def);
		}
		return result;
	}

	private static AssemblerSearchResult ResolveModMatches(string term)
	{
		AssemblerSearchResult result = new();
		if (genesByModName == null || modNames == null)
		{
			return result;
		}
		for (int i = 0; i < modNames.Count; i++)
		{
			string modName = modNames[i];
			if (modName.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0)
			{
				continue;
			}
			if (genesByModName.TryGetValue(modName, out List<GeneDef>? genes))
			{
				for (int j = 0; j < genes.Count; j++)
				{
					result.MatchedGenes.Add(genes[j]);
				}
			}
		}
		return result;
	}

	private static void EnsureIndex()
	{
		List<GeneDef> allDefs = DefDatabase<GeneDef>.AllDefsListForReading;
		// Def 重载 / 开发模式热重载后列表或 Def 实例会变化，指纹不一致时重建。
		if (tagBuckets != null && indexedDefCount == allDefs.Count
			&& (allDefs.Count == 0 || indexedSampleDef == allDefs[0]))
		{
			return;
		}
		BuildIndex(allDefs);
	}

	private static void BuildIndex(List<GeneDef> allDefs)
	{
		tagBuckets = new Dictionary<string, List<GeneDef>>(StringComparer.Ordinal);
		genesByModName = new Dictionary<string, List<GeneDef>>(StringComparer.Ordinal);
		modNames = new List<string>();
		for (int i = 0; i < allDefs.Count; i++)
		{
			GeneDef def = allDefs[i];
			if (def == null || BsCompat.ShouldHideInPicker(def) || WvcCompat.ShouldHideInPicker(def) || AgCompat.ShouldHideInPicker(def))
			{
				continue;
			}
			List<string>? tags = def.exclusionTags;
			if (tags != null)
			{
				for (int j = 0; j < tags.Count; j++)
				{
					string? tag = tags[j];
					if (tag.NullOrEmpty())
					{
						continue;
					}
					if (!tagBuckets.TryGetValue(tag, out List<GeneDef>? bucket))
					{
						bucket = new List<GeneDef>();
						tagBuckets[tag] = bucket;
					}
					bucket.Add(def);
				}
			}
			string modName = def.modContentPack?.Name ?? string.Empty;
			if (modName.Length > 0)
			{
				if (!genesByModName.TryGetValue(modName, out List<GeneDef>? genes))
				{
					genes = new List<GeneDef>();
					genesByModName[modName] = genes;
					modNames.Add(modName);
				}
				genes.Add(def);
			}
		}
		indexedDefCount = allDefs.Count;
		indexedSampleDef = allDefs.Count > 0 ? allDefs[0] : null;
		SuppressorsByTarget.Clear();
		QueryCache.Clear();
	}
}