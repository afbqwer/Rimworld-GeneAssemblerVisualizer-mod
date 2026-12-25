using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

internal static class AssemblerViewBuilder
{
	public static AssemblerView Build(Dialog_CreateXenogerm dialog, AssemblerUIState state)
	{
		AssemblerView view = new();
		Pawn? pawn = state.PreviewPawn;
		view.Pawn = pawn;

		SandboxSession? sandbox = state.ActiveSandbox;
		view.IsSandbox = sandbox != null;
		List<Genepack> selectedPacks = sandbox != null ? sandbox.SelectedPacks : GeneAssemblerDialogAccess.GetSelected(dialog);
		SelectionSummary selection = BuildSelection(dialog, selectedPacks);
		view.Selection = selection;

		HashSet<Genepack> selectedSet = new(selectedPacks);
		// 沙盒伪包不来自基因库，不存在未供电标记。
		HashSet<Genepack> unpoweredSet = sandbox != null
			? new HashSet<Genepack>()
			: new HashSet<Genepack>(GeneAssemblerDialogAccess.GetUnpowered(dialog));
		QuickSearchWidget quickSearch = GeneAssemblerDialogAccess.GetQuickSearch(dialog);
		bool searchActive = quickSearch.filter.Active;
		view.SearchActive = searchActive;
		view.FavoritesOnly = state.FavoritesOnly;
		view.Ungrouped = state.UngroupedLibrary;
		view.SearchFiltering = searchActive && !state.SearchFilterOnly;
		AssemblerSearchResult? specialResult = null;
		if (searchActive)
		{
			AssemblerSearchQuery searchQuery = AssemblerSearch.Parse(quickSearch.filter.Text);
			view.SearchQuery = searchQuery;
			if (AssemblerSearch.TryGetSearchResult(searchQuery, out AssemblerSearchResult result))
			{
				specialResult = result;
				view.SpecialSearchResult = result;
			}
		}
		// 沙盒模式下列表来源改为对话框私有的伪单基因基因包缓存。
		List<Genepack> library = sandbox != null ? sandbox.AllPacks : GeneAssemblerDialogAccess.GetLibrary(dialog);
		if (sandbox == null && GdcCompat.IsInstalled)
		{
			// Gene Data Center 兼容：数据中心会把数据库里的数据包混进基因库列表，原版界面由 GDC 的 DrawSection 补丁
			// 把它们从基因库分区过滤掉；新版界面在这里过滤，让它们只在“基因数据库”页签出现。
			// 模板匹配仍使用未过滤的 GetLibrary，与 GDC 原版 LoadTemplate 允许使用已数字化基因的行为一致。
			Building_GeneAssembler? gdcAssembler = GeneAssemblerDialogAccess.GetAssembler(dialog);
			if (GdcCompat.HasDataCenter(gdcAssembler))
			{
				GdcCompat.EnsureCollectableSynced(state);
				view.GdcDatabase = GdcCompat.GetSnapshot(state);
				if (view.GdcDatabase != null)
				{
					view.HasGdcDataCenter = true;
					view.GdcLibrarySet = new HashSet<Genepack>(library);
				}
			}
			library = FilterOutGdcDataPacks(library);
		}
		view.TotalLibraryCount = library.Count;

		List<PackInfo> rawInfos = GetOrBuildBaseInfos(state, library, sandbox, pawn);
		for (int i = 0; i < rawInfos.Count; i++)
		{
			PackInfo info = rawInfos[i];
			Genepack pack = info.Pack;
			info.Selected = selectedSet.Contains(pack);
			info.Unpowered = unpoweredSet.Contains(pack);
			info.Redundant = info.Selected
				? selection.IsRedundant(pack)
				: AllGenesInSet(info.Genes, selection.ActiveSet);
			info.ContainsSuppressed = info.Selected && AnyGeneInSet(info.Genes, selection.SuppressedSet);
			info.ContainsFavorite = AnyFavoriteGene(info.Genes);
			info.DuplicateCount = 1;
			info.SelectedGroupPacks = null;
			info.Visible = false;
			info.MatchesSearch = true;
			if (info.MatchedGenes.Count > 0)
			{
				info.MatchedGenes.Clear();
			}
			info.MatchedGeneTargets = null;
			info.GeneTooltips = null;

			if (searchActive)
			{
				if (specialResult != null)
				{
					if (specialResult.IsAttrFilter)
					{
						// 属性过滤模式（#A/#C/#M）：按基因字段精确筛选，若带关键词再按基因名 / 分类名 / 基因组名过滤。
						QuickSearchFilter? attrText = specialResult.TextFilter;
						bool matched = false;
						bool hasAttrGene = false;
						for (int j = 0; j < info.Genes.Count; j++)
						{
							GeneDef gene = info.Genes[j];
							if (!specialResult.MatchesAttr(gene))
							{
								continue;
							}
							hasAttrGene = true;
							if (attrText == null || specialResult.MatchedGenes.Contains(gene))
							{
								info.MatchedGenes.Add(gene);
								matched = true;
							}
						}
						if (!matched && hasAttrGene && attrText != null && attrText.Matches(info.Label))
						{
							// 关键词只命中基因组名时整块高亮，与普通文本搜索的处理一致。
							matched = true;
						}
						info.MatchesSearch = matched;
					}
					else
					{
						// 特殊模式（! 抑制 / @ Mod）：只按基因匹配，且命中基因直接高亮；
						// 集合已在上面按查询解析并缓存，这里仅做 O(基因数) 的哈希查找。
						bool matched = false;
						for (int j = 0; j < info.Genes.Count; j++)
						{
							GeneDef gene = info.Genes[j];
							if (specialResult.MatchedGenes.Contains(gene))
							{
								info.MatchedGenes.Add(gene);
								if (specialResult.TargetsBySuppressor.TryGetValue(gene, out List<GeneDef>? targets) && targets.Count > 0)
								{
									info.MatchedGeneTargets ??= new Dictionary<GeneDef, List<GeneDef>>();
									info.MatchedGeneTargets[gene] = targets;
								}
								matched = true;
							}
						}
						info.MatchesSearch = matched;
					}
				}
				else
				{
					bool matched = quickSearch.filter.Matches(info.Label);
					for (int j = 0; j < info.Genes.Count; j++)
					{
						GeneDef gene = info.Genes[j];
						bool geneMatch = quickSearch.filter.Matches(gene.label);
						bool categoryMatch = gene.displayCategory != null && quickSearch.filter.Matches(gene.displayCategory.label);
						if (geneMatch || categoryMatch)
						{
							info.MatchedGenes.Add(gene);
							matched = true;
						}
					}
					info.MatchesSearch = matched;
				}
			}
		}

		if (state.HideRedundant)
		{
			Dictionary<string, List<PackInfo>> duplicateGroups = new();
			List<string> groupOrder = new();
			for (int i = 0; i < rawInfos.Count; i++)
			{
				PackInfo info = rawInfos[i];
				string key = info.Signature;
				if (!duplicateGroups.TryGetValue(key, out List<PackInfo>? group))
				{
					group = new List<PackInfo>();
					duplicateGroups[key] = group;
					groupOrder.Add(key);
				}
				group.Add(info);
			}
			for (int i = 0; i < groupOrder.Count; i++)
			{
				List<PackInfo> group = duplicateGroups[groupOrder[i]];
				PackInfo representative = ChooseRepresentative(group, state.Filter);
				representative.DuplicateCount = group.Count;
				ApplyGroupSelection(representative, group, selection);
				AddPackToView(view, representative, state, searchActive);
			}
		}
		else
		{
			for (int i = 0; i < rawInfos.Count; i++)
			{
				AddPackToView(view, rawInfos[i], state, searchActive);
			}
		}

		view.ShownLibraryCount = view.FilteredPacks.Count;
		BuildGroups(view, state);
		view.Build = BuildSummaryFor(dialog, selection, pawn, sandbox);
		// 复用基础扫描结果判断去重按钮是否显示；该判定只依赖库内容（签名与基因集合），随基础缓存一起复用。
		view.DedupeHasWork = sandbox == null && state.PackBaseCache != null && state.PackBaseCache.DedupeHasWork;
		if (searchActive)
		{
			// “仅过滤”开启时列表保留全部（受筛选模式限制的）基因组，无结果提示按是否还有可见匹配项判断。
			bool anyMatchedVisible = false;
			for (int i = 0; i < view.AllPacks.Count; i++)
			{
				PackInfo info = view.AllPacks[i];
				if (info.Visible && info.MatchesSearch)
				{
					anyMatchedVisible = true;
					break;
				}
			}
			quickSearch.noResultsMatched = !anyMatchedVisible;
		}
		return view;
	}

	/// <summary>
	/// Gene Data Center 兼容：从基因库列表里剔除 GDC 基因数据库的数据包（每个已收集基因一个单基因占位包）。
	/// 没有数据包时原样返回入参列表，避免无谓分配。
	/// </summary>
	private static List<Genepack> FilterOutGdcDataPacks(List<Genepack> library)
	{
		List<Genepack>? filtered = null;
		for (int i = 0; i < library.Count; i++)
		{
			Genepack pack = library[i];
			if (GdcCompat.IsDataPack(pack))
			{
				if (filtered == null)
				{
					filtered = new List<Genepack>(library.Count - 1);
					for (int j = 0; j < i; j++)
					{
						filtered.Add(library[j]);
					}
				}
				continue;
			}
			filtered?.Add(pack);
		}
		return filtered ?? library;
	}

	/// <summary>
	/// 与 GenepackBankDedupe.Dedupe 同样的判定：存在重复基因集合的包，或存在全部基因都有对应单基因包的多基因包。
	/// 直接基于视图构建时已缓存的 rawInfos 计算，不重新扫描基因库；仅在视图重建时调用。
	/// 只统计可弹出的真实基因包（<see cref="GenepackBankDedupe.IsEjectableBankPack"/>）：GDC 数据包与基因节点等
	/// 虚拟持有者里的包弹不走，不能算作可去重内容，否则会出现“有去重按钮却什么也弹不走”的假阳性。
	/// </summary>
	private static bool ComputeDedupeHasWork(List<PackInfo> rawInfos)
	{
		if (rawInfos.Count < 2)
		{
			return false;
		}
		HashSet<string> seenSignatures = new();
		HashSet<GeneDef> singleGeneDefs = new();
		List<PackInfo> multiPacks = new();
		for (int i = 0; i < rawInfos.Count; i++)
		{
			PackInfo info = rawInfos[i];
			if (!GenepackBankDedupe.IsEjectableBankPack(info.Pack))
			{
				continue;
			}
			if (!seenSignatures.Add(info.Signature))
			{
				return true;
			}
			if (info.Genes.Count == 1)
			{
				singleGeneDefs.Add(info.Genes[0]);
			}
			else
			{
				multiPacks.Add(info);
			}
		}
		if (singleGeneDefs.Count == 0)
		{
			return false;
		}
		for (int i = 0; i < multiPacks.Count; i++)
		{
			List<GeneDef> genes = multiPacks[i].Genes;
			bool allCovered = true;
			for (int j = 0; j < genes.Count; j++)
			{
				if (!singleGeneDefs.Contains(genes[j]))
				{
					allCovered = false;
					break;
				}
			}
			if (allCovered)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// 取全库基础 PackInfo：仅在库内容快照、预览人物或其基因指纹变化时重建；否则复用已缓存的标签 / 基因列表 / 生统 / 签名。
	/// 命中缓存时不会重新读取任何 Genepack.Label，也不会重复执行生统与人物相关判定。
	/// </summary>
	private static List<PackInfo> GetOrBuildBaseInfos(AssemblerUIState state, List<Genepack> library, SandboxSession? sandbox, Pawn? pawn)
	{
		int pawnFingerprint = pawn?.genes != null ? GenePreviewCache.GetPawnFingerprint(pawn) : 0;
		PackBaseCache? cache = state.PackBaseCache;
		if (cache != null
			&& cache.Pawn == pawn
			&& cache.PawnFingerprint == pawnFingerprint
			&& SourceMatches(cache.SourceSnapshot, library))
		{
			return cache.Packs;
		}

		HashSet<GeneDef> pawnActiveGenes = new();
		List<GeneDef> pawnEndogenes = new();
		if (pawn?.genes != null)
		{
			List<Gene> pawnGenes = pawn.genes.GenesListForReading;
			for (int i = 0; i < pawnGenes.Count; i++)
			{
				Gene? gene = pawnGenes[i];
				if (gene?.def != null && PreviewGeneRules.IsActive(gene, pawn))
				{
					pawnActiveGenes.Add(gene.def);
				}
			}
			List<Gene> endogenes = pawn.genes.Endogenes;
			for (int i = 0; i < endogenes.Count; i++)
			{
				Gene? gene = endogenes[i];
				if (gene?.def != null && PreviewGeneRules.IsActive(gene, pawn))
				{
					pawnEndogenes.Add(gene.def);
				}
			}
		}

		List<PackInfo> infos = new(library.Count);
		// 整个库扫描期间复用同一份去重/冲突判定缓冲区，避免每个基因包各自新建集合。
		PreviewGeneRules.BiostatScratch biostatScratch = new();
		for (int i = 0; i < library.Count; i++)
		{
			Genepack? pack = library[i];
			if (pack?.GeneSet == null)
			{
				continue;
			}
			List<GeneDef> genes = pack.GeneSet.GenesListForReading;
			if (genes == null || genes.Count == 0)
			{
				continue;
			}
			PackInfo info = new()
			{
				Pack = pack,
				Label = state.GetPackDisplayLabel(pack),
				SandboxOrder = sandbox != null ? i : -1
			};
			for (int j = 0; j < genes.Count; j++)
			{
				GeneDef? gene = genes[j];
				if (gene != null)
				{
					info.Genes.Add(gene);
				}
			}
			if (info.Genes.Count == 0)
			{
				continue;
			}
			PreviewGeneRules.GetGeneSetBiostats(pack.GeneSet, biostatScratch, out info.Complexity, out info.Metabolism, out info.Archites);
			info.Signature = BuildDuplicateKey(info.Genes);
			info.NewForPawn = pawn != null && AnyGeneNotInSet(info.Genes, pawnActiveGenes);
			info.OverridesGermline = pawn != null && pawnEndogenes.Count > 0 && AnyGeneOverridesGermline(info.Genes, pawnEndogenes);
			infos.Add(info);
		}

		state.PackBaseCache = new PackBaseCache
		{
			SourceSnapshot = new List<Genepack>(library),
			Pawn = pawn,
			PawnFingerprint = pawnFingerprint,
			DedupeHasWork = sandbox == null && ComputeDedupeHasWork(infos),
			Packs = infos
		};
		return infos;
	}

	private static bool SourceMatches(List<Genepack> snapshot, List<Genepack> library)
	{
		if (snapshot.Count != library.Count)
		{
			return false;
		}
		for (int i = 0; i < snapshot.Count; i++)
		{
			if (!ReferenceEquals(snapshot[i], library[i]))
			{
				return false;
			}
		}
		return true;
	}

	private static bool AllGenesInSet(List<GeneDef> genes, HashSet<GeneDef> set)
	{
		for (int i = 0; i < genes.Count; i++)
		{
			if (!set.Contains(genes[i]))
			{
				return false;
			}
		}
		return true;
	}

	private static bool AnyGeneInSet(List<GeneDef> genes, HashSet<GeneDef> set)
	{
		for (int i = 0; i < genes.Count; i++)
		{
			if (set.Contains(genes[i]))
			{
				return true;
			}
		}
		return false;
	}

	private static bool AnyGeneNotInSet(List<GeneDef> genes, HashSet<GeneDef> set)
	{
		for (int i = 0; i < genes.Count; i++)
		{
			if (!set.Contains(genes[i]))
			{
				return true;
			}
		}
		return false;
	}

	private static bool AnyFavoriteGene(List<GeneDef> genes)
	{
		for (int i = 0; i < genes.Count; i++)
		{
			if (AsqGeneAssemblerPreviewSettings.IsGeneFavorite(genes[i]))
			{
				return true;
			}
		}
		return false;
	}

	private static bool AnyGeneOverridesGermline(List<GeneDef> genes, List<GeneDef> endogenes)
	{
		for (int i = 0; i < genes.Count; i++)
		{
			if (GermlineUtil.WouldOverrideGermline(genes[i], endogenes))
			{
				return true;
			}
		}
		return false;
	}

	private static string BuildDuplicateKey(List<GeneDef> genes)
	{
		if (genes.Count == 1)
		{
			return genes[0].defName;
		}
		List<string> names = new(genes.Count);
		for (int i = 0; i < genes.Count; i++)
		{
			names.Add(genes[i].defName);
		}
		names.Sort(StringComparer.Ordinal);
		return string.Join("|", names);
	}

	private static bool PassesMode(PackInfo info, PackFilterMode mode)
	{
		return mode switch
		{
			PackFilterMode.SingleGene => info.IsSingleGene,
			PackFilterMode.MultiGene => !info.IsSingleGene,
			_ => true
		};
	}

	/// <summary>
	/// 折叠组只渲染一张卡片：选中状态取“组内是否有被选副本”，而不是代表副本自己的 Selected。
	/// 这样选中/取消选中只改高亮，不会让代表副本换人、卡片换名字或换排序位置。
	/// </summary>
	private static void ApplyGroupSelection(PackInfo representative, List<PackInfo> group, SelectionSummary selection)
	{
		List<Genepack>? selectedCopies = null;
		bool redundant = true;
		bool suppressed = false;
		for (int i = 0; i < group.Count; i++)
		{
			PackInfo member = group[i];
			if (!member.Selected)
			{
				continue;
			}
			(selectedCopies ??= new List<Genepack>()).Add(member.Pack);
			if (redundant && !selection.IsRedundant(member.Pack))
			{
				redundant = false;
			}
			if (!suppressed)
			{
				for (int j = 0; j < member.Genes.Count; j++)
				{
					if (selection.SuppressedSet.Contains(member.Genes[j]))
					{
						suppressed = true;
						break;
					}
				}
			}
		}
		if (selectedCopies == null)
		{
			return;
		}
		representative.Selected = true;
		representative.SelectedGroupPacks = selectedCopies;
		representative.Redundant = redundant;
		representative.ContainsSuppressed = suppressed;
	}

	private static PackInfo ChooseRepresentative(List<PackInfo> group, PackFilterMode mode)
	{
		// 代表只看过滤模式 / 供电状态 / ThingID，不看 Selected；
		// 否则选中状态一变就可能换一份副本渲染，多基因副本名字不同会让卡片跳位。
		PackInfo best = group[0];
		for (int i = 1; i < group.Count; i++)
		{
			PackInfo candidate = group[i];
			bool candidateMode = PassesMode(candidate, mode);
			bool bestMode = PassesMode(best, mode);
			if (candidateMode != bestMode)
			{
				if (candidateMode)
				{
					best = candidate;
				}
				continue;
			}
			if (candidate.Unpowered != best.Unpowered)
			{
				if (!candidate.Unpowered)
				{
					best = candidate;
				}
				continue;
			}
			if (TieBreakOrder(candidate) < TieBreakOrder(best))
			{
				best = candidate;
			}
		}
		return best;
	}

	/// <summary>排序 / 代表选择的稳定次序键：沙盒伪包使用 GenesInOrder 索引（伪包 ThingID 全为 0）。</summary>
	private static int TieBreakOrder(PackInfo info)
	{
		return info.SandboxOrder >= 0 ? info.SandboxOrder : info.Pack.thingIDNumber;
	}

	private static void AddPackToView(AssemblerView view, PackInfo info, AssemblerUIState state, bool searchActive)
	{
		bool passMode = PassesMode(info, state.Filter);
		// “仅收藏”开启时只保留至少包含一个收藏基因的基因组。
		bool passFavorite = !state.FavoritesOnly || info.ContainsFavorite;
		// “仅过滤”开启时搜索不隐藏不匹配项，仅由黄色高亮展示搜索结果。
		bool passSearch = !searchActive || state.SearchFilterOnly || info.MatchesSearch;
		// 可见性只由过滤模式、收藏筛选与搜索决定，与当前选中项无关：否则选中多基因组会把同基因的单基因包隐藏，导致左侧布局跳动。
		// “隐藏冗余”只在 Build 里把基因集合完全相同的副本折叠为一项（×N）；已被所选覆盖的包只保留冗余提示样式。
		info.Visible = passMode && passSearch && passFavorite;
		view.AllPacks.Add(info);
		if (info.Visible)
		{
			view.FilteredPacks.Add(info);
		}
	}

	private static SelectionSummary BuildSelection(Dialog_CreateXenogerm dialog, List<Genepack> selectedPacks)
	{
		return SelectionSummaryBuilder.FromGenepacks(selectedPacks);
	}

	private static void BuildGroups(AssemblerView view, AssemblerUIState state)
	{
		if (view.Ungrouped)
		{
			// 无分组模式：不生成分类 / 多基因组分区，所有可见基因组按统一排序平铺到同一列表。
			view.FlatPacks.AddRange(SortFlatPacks(view.FilteredPacks, state.Sort));
			return;
		}

		List<PackInfo> single = view.FilteredPacks.Where(p => p.GeneCount == 1).ToList();
		List<PackInfo> multi = view.FilteredPacks.Where(p => p.GeneCount > 1).ToList();

		foreach (IGrouping<GeneCategoryDef?, PackInfo> group in single
			.GroupBy(p => p.Genes[0].displayCategory)
			.OrderByDescending(g => g.Key?.displayPriorityInXenotype ?? float.MinValue)
			.ThenBy(g => g.Key?.label ?? string.Empty))
		{
			PackCategoryGroup categoryGroup = new() { Category = group.Key };
			categoryGroup.Packs.AddRange(SortSinglePacks(group, state.Sort));
			view.SingleGroups.Add(categoryGroup);
		}
		view.MultiPacks.AddRange(SortMultiPacks(multi, state.Sort));
	}

	private static IEnumerable<PackInfo> SortSinglePacks(IEnumerable<PackInfo> packs, PackSortMode sort)
	{
		switch (sort)
		{
			case PackSortMode.Name:
				return packs.OrderBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ThenBy(TieBreakOrder);
			case PackSortMode.Complexity:
				return packs.OrderByDescending(p => p.Genes[0].biostatCpx).ThenBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ThenBy(TieBreakOrder);
			case PackSortMode.Metabolism:
				return packs.OrderByDescending(p => p.Genes[0].biostatMet).ThenBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ThenBy(TieBreakOrder);
			case PackSortMode.GeneCount:
			case PackSortMode.Category:
			default:
				return packs
					.OrderBy(p => p.Genes[0].displayOrderInCategory)
					.ThenBy(p => p.Genes[0].label, StringComparer.OrdinalIgnoreCase)
					.ThenBy(TieBreakOrder);
		}
	}

	/// <summary>无分组模式下的统一排序：单基因与多基因基因组放在同一列表中比较，不分区。</summary>
	private static IEnumerable<PackInfo> SortFlatPacks(IEnumerable<PackInfo> packs, PackSortMode sort)
	{
		switch (sort)
		{
			case PackSortMode.Name:
				return packs.OrderBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ThenBy(TieBreakOrder);
			case PackSortMode.Complexity:
				return packs.OrderByDescending(p => p.Complexity).ThenBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ThenBy(TieBreakOrder);
			case PackSortMode.Metabolism:
				return packs.OrderByDescending(p => p.Metabolism).ThenBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ThenBy(TieBreakOrder);
			case PackSortMode.GeneCount:
				return packs.OrderByDescending(p => p.GeneCount).ThenBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ThenBy(TieBreakOrder);
			case PackSortMode.Category:
			default:
				return packs
					.OrderByDescending(p => p.Genes[0].displayCategory?.displayPriorityInXenotype ?? float.MinValue)
					.ThenBy(p => p.Genes[0].displayCategory?.label ?? string.Empty, StringComparer.OrdinalIgnoreCase)
					.ThenBy(p => p.Genes[0].displayOrderInCategory)
					.ThenBy(p => p.Label, StringComparer.OrdinalIgnoreCase)
					.ThenBy(TieBreakOrder);
		}
	}

	private static IEnumerable<PackInfo> SortMultiPacks(IEnumerable<PackInfo> packs, PackSortMode sort)
	{
		switch (sort)
		{
			case PackSortMode.Name:
				return packs.OrderBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ThenBy(TieBreakOrder);
			case PackSortMode.Complexity:
				return packs.OrderByDescending(p => p.Complexity).ThenBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ThenBy(TieBreakOrder);
			case PackSortMode.Metabolism:
				return packs.OrderByDescending(p => p.Metabolism).ThenBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ThenBy(TieBreakOrder);
			case PackSortMode.GeneCount:
				return packs.OrderByDescending(p => p.GeneCount).ThenBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ThenBy(TieBreakOrder);
			case PackSortMode.Category:
			default:
				return packs
					.OrderByDescending(p => p.Genes[0].displayCategory?.displayPriorityInXenotype ?? float.MinValue)
					.ThenBy(p => p.Genes[0].displayCategory?.label ?? string.Empty, StringComparer.OrdinalIgnoreCase)
					.ThenBy(p => p.Genes[0].displayOrderInCategory)
					.ThenBy(p => p.Label, StringComparer.OrdinalIgnoreCase)
					.ThenBy(TieBreakOrder);
		}
	}

	private static BuildSummary BuildSummaryFor(Dialog_CreateXenogerm dialog, SelectionSummary selection, Pawn? pawn, SandboxSession? sandbox)
	{
		BuildSummary summary = new()
		{
			IsSandbox = sandbox != null
		};
		Building_GeneAssembler? assembler = GeneAssemblerDialogAccess.GetAssembler(dialog);
		// 沙盒期间 dialog.selectedGenepacks 与派生字段保持普通模式选择不变，不反映沙盒选择；
		// 沙盒视图必须用沙盒选择按原版规则即时计算生统数值。
		int gcx = sandbox != null ? sandbox.Complexity : GeneAssemblerDialogAccess.GetGcx(dialog);
		int met = sandbox != null ? sandbox.Metabolism : GeneAssemblerDialogAccess.GetMet(dialog);
		int arc = sandbox != null ? sandbox.Archites : GeneAssemblerDialogAccess.GetArc(dialog);
		int maxGcx = GeneAssemblerDialogAccess.GetMaxGcx(dialog);
		int liveMaxGcx = assembler != null ? assembler.MaxComplexity() : maxGcx;
		summary.Complexity = gcx;
		summary.Metabolism = met;
		summary.Archites = arc;
		// 对齐原版：复杂度上限只取对话框构造时快照的 maxGCX（原版 CanAccept 同样只比这一项）。
		summary.MaxComplexity = maxGcx;

		// 名称：对齐原版 CanAccept —— xenotypeName == null 允许，非 null 且 trim 后为空才失败。
		string? rawName = GeneAssemblerDialogAccess.GetRawName(dialog);
		string name = rawName?.Trim() ?? string.Empty;
		bool nameOk = rawName == null || !name.NullOrEmpty();
		summary.Checks.Add(new BuildCheck
		{
			Label = "XenotypeName".Translate().CapitalizeFirst(),
			Detail = name.NullOrEmpty() ? "—" : name,
			Ok = nameOk,
			Tooltip = "XenotypeNameCannotBeEmpty".Translate()
		});

		// 已选基因包
		summary.Checks.Add(new BuildCheck
		{
			Label = "SelectedGenepacks".Translate(),
			Detail = selection.Packs.Count.ToString(),
			Ok = selection.Packs.Count > 0,
			Tooltip = "MessageNoSelectedGenepacks".Translate()
		});

		// 复杂度
		bool complexityOk = gcx <= maxGcx;
		string complexityDetail = $"{gcx} / {maxGcx}";
		if (liveMaxGcx < maxGcx)
		{
			complexityDetail += " (" + "Asq_BuildCheck_PoweredCapacity".Translate(liveMaxGcx) + ")";
		}
		summary.Checks.Add(new BuildCheck
		{
			Label = "Complexity".Translate().CapitalizeFirst(),
			Detail = complexityDetail,
			Ok = complexityOk,
			Tooltip = "ComplexityDesc".Translate() + "\n\n" + "MaxComplexityDesc".Translate()
		});

		// 代谢下限
		int minMet = GeneTuning.BiostatRange.TrueMin;
		bool ignoreRestrictions = GeneAssemblerDialogAccess.IsIgnoreRestrictions(dialog);
		summary.Checks.Add(new BuildCheck
		{
			Label = "Metabolism".Translate().CapitalizeFirst(),
			Detail = met.ToStringWithSign() + " / " + minMet.ToStringWithSign(),
			Ok = ignoreRestrictions || met >= minMet,
			Tooltip = "MetabolismTooLowToCreateXenogerm".Translate(met.Named("AMOUNT"), minMet.Named("MIN")).ToString()
		});

		// 前置基因
		List<string> missingPrereqs = new();
		HashSet<GeneDef> selectedDefs = new(selection.AllGenes);
		HashSet<GeneDef> seen = new();
		for (int i = 0; i < selection.AllGenes.Count; i++)
		{
			GeneDef gene = selection.AllGenes[i];
			if (gene.prerequisite != null && !selectedDefs.Contains(gene.prerequisite) && seen.Add(gene))
			{
				missingPrereqs.Add(gene.label.CapitalizeFirst() + " → " + gene.prerequisite.LabelCap);
			}
		}
		summary.Checks.Add(new BuildCheck
		{
			Label = "Asq_BuildCheck_Prerequisites".Translate(),
			Detail = missingPrereqs.Count == 0 ? "—" : missingPrereqs.Count.ToString(),
			Ok = missingPrereqs.Count == 0,
			Tooltip = missingPrereqs.Count == 0
				? "Asq_BuildCheck_PrerequisitesOk".Translate()
				: "MessageGeneMissingPrerequisite".Translate(CapitalizeFirstSafe(missingPrereqs[0])).ToString()
		});

		// Archogenetics 研究
		bool architesNeeded = arc > 0;
		bool archResearchOk = !architesNeeded || ResearchProjectDefOf.Archogenetics.IsFinished;
		summary.Checks.Add(new BuildCheck
		{
			Label = "Asq_BuildCheck_ResearchProject".Translate() + ": " + ResearchProjectDefOf.Archogenetics.LabelCap,
			Detail = architesNeeded ? (archResearchOk ? "OK" : "—") : "—",
			Ok = archResearchOk,
			Tooltip = "AssemblingRequiresResearch".Translate(ResearchProjectDefOf.Archogenetics).ToString()
		});

		// 建筑胶囊库存：没有拱基因时不扫描整图。
		// VCT 超凡植入体开启后，装配器不再需要 / 消耗超凡胶囊（VCT 把 Building_GeneAssembler.Start 的 architesRequired 置 0），
		// 这里不再按殖民地库存拦截，也不扫描整图。
		bool vctArchiteImplant = VctArchiteCompat.IsEnabled;
		int stock = architesNeeded && !vctArchiteImplant ? CountColonyArchites(assembler) : 0;
		bool archCapsulesOk = !architesNeeded || vctArchiteImplant || assembler?.MapHeld == null || stock >= arc;
		summary.Checks.Add(new BuildCheck
		{
			Label = "ArchitesRequired".Translate().CapitalizeFirst(),
			Detail = architesNeeded ? (vctArchiteImplant ? "—" : assembler?.MapHeld == null ? arc.ToString() : $"{stock} / {arc}") : "0 / 0",
			Ok = archCapsulesOk,
			Tooltip = vctArchiteImplant
				? "Asq_BuildCheck_ArchitesNotConsumed".Translate().ToString()
				: "NotEnoughArchites".Translate().ToString()
		});

		// 基因库供电：一次扫连接的基因库，把“所在库未供电”的包收进 HashSet，避免每已选包重复扫描。
		int unpoweredBanks = 0;
		// 沙盒伪包不来自任何基因库，跳过整图基因库扫描。
		if (assembler != null && sandbox == null)
		{
			HashSet<Genepack> unpoweredSet = new(GeneAssemblerDialogAccess.GetUnpowered(dialog));
			HashSet<Genepack> packsInUnpoweredBank = CollectPacksInUnpoweredBanks(assembler);
			for (int i = 0; i < selection.Packs.Count; i++)
			{
				Genepack pack = selection.Packs[i];
				if (unpoweredSet.Contains(pack) || packsInUnpoweredBank.Contains(pack))
				{
					unpoweredBanks++;
				}
			}
		}
		// 以下两条供电检查不在原版 CanAccept 中（原版只在后续 CanBeWorkedOnNow 里拦截），
		// 因此仅作中性提示、Blocking=false，不计入 CanStart 与红字失败文案，避免与原版按钮行为矛盾。
		summary.Checks.Add(new BuildCheck
		{
			Label = "Asq_BuildCheck_GeneBanksPowered".Translate(),
			Detail = unpoweredBanks == 0 ? "OK" : unpoweredBanks.ToString(),
			Ok = unpoweredBanks == 0,
			Blocking = false,
			Tooltip = "GenepackUnusableGenebankUnpowered".Translate().ToString()
		});

		// 装配器供电
		CompPowerTrader? assemblerPower = assembler?.TryGetComp<CompPowerTrader>();
		bool assemblerPowered = assembler != null && (assemblerPower == null || assemblerPower.PowerOn);
		summary.Checks.Add(new BuildCheck
		{
			Label = "Asq_BuildCheck_AssemblerPowered".Translate(),
			Detail = assemblerPowered ? "OK" : "—",
			Ok = assemblerPowered,
			Blocking = false,
			Tooltip = "CannotUseNoPower".Translate().ToString()
		});

		summary.CanStart = sandbox == null && summary.Checks.All(c => !c.Blocking || c.Ok);
		if (sandbox == null)
		{
			BuildCheck? firstFailed = summary.Checks.FirstOrDefault(c => c.Blocking && !c.Ok);
			if (firstFailed != null)
			{
				summary.FirstFailure = firstFailed.Label + ": " + firstFailed.Detail;
				summary.AllFailuresTooltip = string.Join("\n", summary.Checks
					.Where(c => c.Blocking && !c.Ok)
					.Select(c => "• " + c.Label + (c.Detail.NullOrEmpty() || c.Detail == "—" ? string.Empty : ": " + c.Detail)));
			}

			if (selection.Packs.Count > 0 && assembler != null)
			{
				float speed = assembler.GetStatValue(StatDefOf.AssemblySpeedFactor);
				if (speed <= 0.001f)
				{
					speed = 1f;
				}
				int numTicks = Mathf.RoundToInt((float)Mathf.RoundToInt(GeneTuning.ComplexityToCreationHoursCurve.Evaluate(gcx) * 2500f) / speed);
				summary.DurationText = "RecombineDuration".Translate() + ": " + numTicks.ToStringTicksToPeriod();
				summary.DurationTooltip = "RecombineDurationDesc".Translate().ToString();
			}
		}
		return summary;
	}

	private static string CapitalizeFirstSafe(string text)
	{
		return text.NullOrEmpty() ? string.Empty : char.ToUpperInvariant(text[0]) + text.Substring(1);
	}

	/// <summary>
	/// 视图缓存之外、但会影响底部校验提示的外部状态（研究完成 / 供电 / 工作组状态 / 处理器算力 / 连接基因库供电与内容 / 蓝图胶囊库存）的轻量指纹。
	/// 每个 OnGUI 事件算一次，变化时让视图重建，避免提示滞留在旧状态。
	/// 昂贵的世界侧读取先缓存成与界面参数无关的 <see cref="WorldStateSnapshot"/>，只随 tick、装配器引用或显式世界变更失效；
	/// 界面侧输入（装配器引用、沙盒开关、已选基因的超凡胶囊需求、VCT 开关）每帧无条件混入最终指纹。
	/// </summary>
	internal static int ComputeExternalStateKey(Dialog_CreateXenogerm dialog)
	{
		Building_GeneAssembler? assembler = GeneAssemblerDialogAccess.GetAssembler(dialog);
		AssemblerUIState? state = AssemblerUIState.Peek(dialog);
		SandboxSession? sandbox = state?.ActiveSandbox;
		int arc = sandbox != null ? sandbox.Archites : GeneAssemblerDialogAccess.GetArc(dialog);
		// 世界侧状态（供电 / 工作组 / 处理器算力 / 连接基因库内容 / 胶囊库存）正常情况下只随 tick 变化；
		// 装配器窗口 forcePause，暂停期间 TicksGame 不前进，按 tick 缓存可避免每帧重复扫描 ConnectedFacilities
		// （含 GDC 数据中心上百个数据包）与地图上的胶囊库存。暂停期间本窗口主导的改库（去重 / 弹出基因包）通过
		// NotifyWorldMutated 递增序号强制重取快照。
		// 注意：新增任何在对话框打开期间改动世界侧状态的入口，都必须调用 AssemblerUIState.NotifyWorldMutated，
		// 否则暂停期间（tick 不变）快照不会重取；暂停期间来自其他 Mod 的非 tick 变动不在支持范围内（见 WorldSnapshotTick 注释）。
		int ticks = Find.TickManager.TicksGame;
		int assemblerId = assembler != null ? assembler.thingIDNumber : 0;
		WorldStateSnapshot snapshot;
		if (state != null
			&& state.WorldSnapshotTick == ticks
			&& state.WorldSnapshotAssemblerId == assemblerId
			&& state.WorldSnapshotMutationSerial == state.WorldMutationSerial)
		{
			snapshot = state.WorldSnapshot;
		}
		else
		{
			snapshot = CaptureWorldStateSnapshot(assembler);
			if (state != null)
			{
				state.WorldSnapshot = snapshot;
				state.WorldSnapshotTick = ticks;
				state.WorldSnapshotAssemblerId = assemblerId;
				state.WorldSnapshotMutationSerial = state.WorldMutationSerial;
			}
		}
		// 所有影响派生结果的输入无条件混入：界面侧输入可能在暂停期间随点击 / 设置变化，不能用来决定哈希形状。
		int key = 17;
		key = key * 31 + (assembler != null ? 1 : 0);
		key = key * 31 + (assembler != null && assembler.def.IsResearchFinished ? 1 : 0);
		key = key * 31 + (sandbox != null ? 1 : 0);
		key = key * 31 + arc;
		key = key * 31 + (VctArchiteCompat.IsEnabled ? 1 : 0);
		key = key * 31 + (snapshot.ArchogeneticsFinished ? 1 : 0);
		key = key * 31 + (snapshot.PowerOn ? 1 : 0);
		key = key * 31 + (snapshot.Working ? 1 : 0);
		key = key * 31 + snapshot.MaxComplexity;
		key = key * 31 + snapshot.GeneBanksHash;
		key = key * 31 + snapshot.ColonyArchites;
		return key;
	}

	/// <summary>采集一次纯世界侧快照（不含 arc / 沙盒 / VCT 开关等界面侧参数）；一次开窗通常只调用一次。</summary>
	private static WorldStateSnapshot CaptureWorldStateSnapshot(Building_GeneAssembler? assembler)
	{
		return new WorldStateSnapshot(
			ResearchProjectDefOf.Archogenetics.IsFinished,
			assembler != null && assembler.PowerOn,
			assembler != null && assembler.Working,
			assembler != null ? assembler.MaxComplexity() : 0,
			HashConnectedGeneBanks(23, assembler),
			CountColonyArchites(assembler));
	}

	/// <summary>连接基因库的供电状态、内部基因包数量与 ThingID 指纹：仅库断电/恢复或包进出时也触发视图重建。</summary>
	private static int HashConnectedGeneBanks(int key, Building_GeneAssembler? assembler)
	{
		List<Thing>? facilities = assembler?.ConnectedFacilities;
		if (facilities == null)
		{
			return key * 31;
		}
		key = key * 31 + facilities.Count;
		for (int i = 0; i < facilities.Count; i++)
		{
			Thing facility = facilities[i];
			if (facility == null)
			{
				continue;
			}
			CompGenepackContainer? bank = facility.TryGetComp<CompGenepackContainer>();
			if (bank == null)
			{
				continue;
			}
			CompPowerTrader? power = facility.TryGetComp<CompPowerTrader>();
			key = key * 31 + facility.thingIDNumber;
			key = key * 31 + (power == null ? 0 : (power.PowerOn ? 1 : 2));
			List<Genepack> contained = bank.ContainedGenepacks;
			key = key * 31 + (contained?.Count ?? 0);
			if (contained != null)
			{
				for (int j = 0; j < contained.Count; j++)
				{
					key = key * 31 + (contained[j]?.thingIDNumber ?? 0);
				}
			}
		}
		return key;
	}

	internal static int CountColonyArchites(Building_GeneAssembler? assembler)
	{
		Map? map = assembler?.MapHeld;
		if (map == null)
		{
			return 0;
		}
		int total = 0;
		List<Thing> things = map.listerThings.ThingsOfDef(ThingDefOf.ArchiteCapsule);
		for (int i = 0; i < things.Count; i++)
		{
			Thing thing = things[i];
			if (!thing.Position.Fogged(map))
			{
				total += thing.stackCount;
			}
		}
		return total;
	}

	/// <summary>一次扫描装配器连接的所有基因库，收集“所在基因库未供电”的基因包。</summary>
	private static HashSet<Genepack> CollectPacksInUnpoweredBanks(Building_GeneAssembler assembler)
	{
		HashSet<Genepack> result = new();
		List<Thing>? facilities = assembler.ConnectedFacilities;
		if (facilities == null)
		{
			return result;
		}
		for (int i = 0; i < facilities.Count; i++)
		{
			Thing facility = facilities[i];
			if (facility == null)
			{
				continue;
			}
			CompGenepackContainer? bank = facility.TryGetComp<CompGenepackContainer>();
			if (bank == null)
			{
				continue;
			}
			CompPowerTrader? power = facility.TryGetComp<CompPowerTrader>();
			if (power != null && !power.PowerOn)
			{
				List<Genepack> contained = bank.ContainedGenepacks;
				for (int j = 0; j < contained.Count; j++)
				{
					if (contained[j] != null)
					{
						result.Add(contained[j]);
					}
				}
			}
		}
		return result;
	}
}
