using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>宽松模式覆盖结果：只按模板总基因集合匹配，忽略分组与重复基因。</summary>
internal sealed class TemplateCoverage
{
	public readonly HashSet<string> Required = new HashSet<string>(StringComparer.Ordinal);

	public readonly HashSet<string> Covered = new HashSet<string>(StringComparer.Ordinal);

	public readonly List<Genepack> SelectedPacks = new List<Genepack>();

	public readonly Dictionary<string, Genepack> Provider = new Dictionary<string, Genepack>(StringComparer.Ordinal);

	public int MissingCount => Required.Count - Covered.Count;
}

/// <summary>按基因库快照预计算的单个基因包基因集合；同一份库缓存下被所有模板匹配复用。</summary>
internal sealed class CachedPackGenes
{
	public readonly Genepack Pack;

	public readonly HashSet<string> Genes;

	public CachedPackGenes(Genepack pack, HashSet<string> genes)
	{
		Pack = pack;
		Genes = genes;
	}
}

/// <summary>一份模板在当前基因库下的匹配结果（严格或宽松二选一）。</summary>
internal sealed class TemplateMatch
{
	public bool Loose;

	/// <summary>严格模式：与 entry.Packs 一一对应的可用基因包；没有则为 null。</summary>
	public readonly List<Genepack?> StrictPacks = new List<Genepack?>();

	public TemplateCoverage? Coverage;

	public bool CanLoad
	{
		get
		{
			if (Loose)
			{
				return Coverage != null && Coverage.SelectedPacks.Count > 0;
			}

			for (int i = 0; i < StrictPacks.Count; i++)
			{
				Genepack? pack = StrictPacks[i];
				if (pack != null && !pack.Destroyed)
				{
					return true;
				}
			}
			return false;
		}
	}

	public List<Genepack> GetValidPacks()
	{
		List<Genepack> result = new List<Genepack>();
		if (Loose)
		{
			if (Coverage != null)
			{
				for (int i = 0; i < Coverage.SelectedPacks.Count; i++)
				{
					Genepack pack = Coverage.SelectedPacks[i];
					if (pack != null && !pack.Destroyed)
					{
						result.Add(pack);
					}
				}
			}
			return result;
		}

		for (int i = 0; i < StrictPacks.Count; i++)
		{
			Genepack? pack = StrictPacks[i];
			if (pack != null && !pack.Destroyed)
			{
				result.Add(pack);
			}
		}
		return result;
	}
}

internal static class TemplateMatching
{
	/// <summary>严格模式：每个模板基因组必须找到一个基因集合完全相同的库存基因包（原版语义）。</summary>
	public static TemplateMatch MatchStrict(XenogermTemplateEntry entry, List<Genepack> library)
	{
		TemplateMatch match = new TemplateMatch
		{
			Loose = false
		};

		List<Genepack> remaining = new List<Genepack>(library);
		for (int i = 0; i < entry.Packs.Count; i++)
		{
			TemplatePackView packView = entry.Packs[i];
			Genepack? found = null;
			if (packView.RawGenes.Count > 0)
			{
				HashSet<string> rawSet = new HashSet<string>(packView.RawGenes, StringComparer.Ordinal);
				for (int j = 0; j < remaining.Count; j++)
				{
					Genepack? candidate = remaining[j];
					if (candidate == null || candidate.Destroyed || candidate.GeneSet == null)
					{
						continue;
					}
					if (GenepackMatchesSet(candidate, rawSet))
					{
						found = candidate;
						remaining.RemoveAt(j);
						break;
					}
				}
			}
			match.StrictPacks.Add(found);
		}

		return match;
	}

	/// <summary>按基因库列表预计算每个基因包的去重基因集合；库变化时重建，避免每个模板重复分配 HashSet。</summary>
	public static List<CachedPackGenes> BuildPackGeneSets(List<Genepack> library)
	{
		List<CachedPackGenes> cached = new List<CachedPackGenes>(library.Count);
		for (int i = 0; i < library.Count; i++)
		{
			Genepack? pack = library[i];
			if (pack == null || pack.Destroyed || pack.GeneSet == null)
			{
				continue;
			}

			HashSet<string> genes = new HashSet<string>(StringComparer.Ordinal);
			List<GeneDef> list = pack.GeneSet.GenesListForReading;
			for (int j = 0; j < list.Count; j++)
			{
				GeneDef? gene = list[j];
				if (gene != null)
				{
					genes.Add(gene.defName);
				}
			}

			if (genes.Count > 0)
			{
				cached.Add(new CachedPackGenes(pack, genes));
			}
		}
		return cached;
	}

	/// <summary>
	/// 宽松模式：只要求库存基因包的并集覆盖模板总基因集合 R。
	/// 可用包必须不含模板外基因；重复基因自动忽略；贪心覆盖可覆盖的全部基因。
	/// </summary>
	public static TemplateMatch MatchLoose(XenogermTemplateEntry entry, List<CachedPackGenes> libraryPacks)
	{
		return new TemplateMatch
		{
			Loose = true,
			Coverage = MatchLooseCore(entry.RequiredGenes, libraryPacks)
		};
	}

	/// <summary>
	/// 给定必选基因集合与基因库快照，执行宽松模式的贪心覆盖并剔除冗余包。
	/// 沙盒退出写回也复用这份逻辑。
	/// </summary>
	public static TemplateCoverage MatchLooseCore(HashSet<string> requiredGenes, List<CachedPackGenes> libraryPacks)
	{
		TemplateCoverage coverage = new TemplateCoverage();
		coverage.Required.UnionWith(requiredGenes);

		List<CachedPackGenes> candidates = new List<CachedPackGenes>(libraryPacks.Count);
		for (int i = 0; i < libraryPacks.Count; i++)
		{
			CachedPackGenes cached = libraryPacks[i];
			if (cached.Pack.Destroyed || cached.Pack.GeneSet == null)
			{
				continue;
			}
			if (!cached.Genes.IsSubsetOf(coverage.Required))
			{
				continue;
			}
			candidates.Add(cached);
		}

		List<CachedPackGenes> selected = new List<CachedPackGenes>();
		while (coverage.Covered.Count < coverage.Required.Count)
		{
			int bestIndex = -1;
			int bestGain = 0;
			int bestSize = int.MaxValue;

			for (int i = 0; i < candidates.Count; i++)
			{
				HashSet<string> genes = candidates[i].Genes;
				int gain = 0;
				foreach (string gene in genes)
				{
					if (!coverage.Covered.Contains(gene))
					{
						gain++;
					}
				}

				if (gain > bestGain || (gain == bestGain && gain > 0 && genes.Count < bestSize))
				{
					bestIndex = i;
					bestGain = gain;
					bestSize = genes.Count;
				}
			}

			if (bestIndex < 0)
			{
				break;
			}

			CachedPackGenes chosen = candidates[bestIndex];
			candidates.RemoveAt(bestIndex);
			selected.Add(chosen);
			foreach (string gene in chosen.Genes)
			{
				if (coverage.Covered.Add(gene))
				{
					coverage.Provider[gene] = chosen.Pack;
				}
			}
		}

		// 贪心可能因后续包重叠而多选：剔除所有基因都能由其余已选包覆盖的冗余包，保持覆盖集合不变。
		for (int i = selected.Count - 1; i >= 0; i--)
		{
			CachedPackGenes candidate = selected[i];
			bool redundant = true;
			foreach (string gene in candidate.Genes)
			{
				bool coveredByOther = false;
				for (int j = 0; j < selected.Count; j++)
				{
					if (j != i && selected[j].Genes.Contains(gene))
					{
						coveredByOther = true;
						break;
					}
				}
				if (!coveredByOther)
				{
					redundant = false;
					break;
				}
			}
			if (redundant)
			{
				selected.RemoveAt(i);
			}
		}

		coverage.SelectedPacks.Clear();
		coverage.Covered.Clear();
		coverage.Provider.Clear();
		for (int i = 0; i < selected.Count; i++)
		{
			CachedPackGenes candidate = selected[i];
			coverage.SelectedPacks.Add(candidate.Pack);
			foreach (string gene in candidate.Genes)
			{
				if (coverage.Covered.Add(gene))
				{
					coverage.Provider[gene] = candidate.Pack;
				}
			}
		}

		return coverage;
	}

	/// <summary>
	/// 扁平来源（自定义异种型 / 异种型定义）：忽略分组的基因集合覆盖口径，与宽松模式共用同一套覆盖算法。
	/// </summary>
	public static TemplateMatch MatchFlat(XenogermTemplateEntry entry, List<CachedPackGenes> libraryPacks)
	{
		return new TemplateMatch
		{
			Loose = true,
			Coverage = MatchLooseCore(entry.RequiredGenes, libraryPacks)
		};
	}

	/// <summary>
	/// 沙盒模式来源匹配（模板与异种型通用）：来源要求的每个基因只要存在于沙盒基因库（GenesInOrder）即视为可用，
	/// 由对应的伪单基因基因包提供；不填写 Provider（tooltip 不显示“由某基因包提供”）。
	/// 不访问原版 dialog 的任何成员。
	/// </summary>
	public static TemplateMatch MatchSandbox(XenogermTemplateEntry entry, SandboxSession session)
	{
		TemplateCoverage coverage = new TemplateCoverage();
		coverage.Required.UnionWith(entry.RequiredGenes);
		for (int p = 0; p < entry.Packs.Count; p++)
		{
			TemplatePackView pack = entry.Packs[p];
			for (int i = 0; i < pack.RawGenes.Count; i++)
			{
				string defName = pack.RawGenes[i];
				if (defName.NullOrEmpty() || coverage.Covered.Contains(defName))
				{
					continue;
				}
				GeneDef? gene = DefDatabase<GeneDef>.GetNamedSilentFail(defName);
				if (gene != null && session.TryGetPack(gene, out Genepack pseudo) && !coverage.SelectedPacks.Contains(pseudo))
				{
					coverage.Covered.Add(defName);
					coverage.SelectedPacks.Add(pseudo);
				}
			}
		}
		return new TemplateMatch
		{
			Loose = true,
			Coverage = coverage
		};
	}

	private static bool GenepackMatchesSet(Genepack pack, HashSet<string> rawSet)
	{
		List<GeneDef> genes = pack.GeneSet.GenesListForReading;
		if (genes.Count != rawSet.Count)
		{
			return false;
		}
		for (int i = 0; i < genes.Count; i++)
		{
			GeneDef? gene = genes[i];
			if (gene == null || !rawSet.Contains(gene.defName))
			{
				return false;
			}
		}
		return true;
	}
}