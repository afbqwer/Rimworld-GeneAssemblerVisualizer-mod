// using System;
// using System.Collections.Generic;
// using System.Text;
// using RimWorld;
// using UnityEngine;
// using Verse;

// namespace AsqGeneAssemblerPreview;

// /// <summary>
// /// 基因提取器浮动菜单的“缺少单基因包”提示。
// /// 交互只发生在当前显示的地图上，地图一律取 <see cref="Find.CurrentMap"/>；
// /// 按内容指纹的 memo 存放在 <see cref="GeneAssemblerPreviewGameComponent"/> 上（每局一份，不持有 Map 引用）。
// /// </summary>
// public static class GeneExtractorHarnessTooltip
// {
// 	public static string BuildText(Pawn pawn)
// 	{
// 		if (!ModsConfig.BiotechActive || pawn?.genes == null)
// 		{
// 			return string.Empty;
// 		}
// 		Map? map = Find.CurrentMap;
// 		if (map == null)
// 		{
// 			return string.Empty;
// 		}
// 		// 校验 pawn 仍然有效：已销毁 / 死亡 / 未生成 / 不在当前地图时不残留旧提示。
// 		if (pawn.Destroyed || pawn.Dead || !pawn.Spawned || pawn.Map != map)
// 		{
// 			return string.Empty;
// 		}
// 		GeneAssemblerPreviewGameComponent.ExtractorTooltipCacheState? cache = GeneAssemblerPreviewGameComponent.Instance?.ExtractorTooltipCache;
// 		int signature = ComputeBankSignature(map, cache);
// 		if (cache != null && cache.TextCache != null && cache.TextFrame == Time.frameCount
// 			&& cache.TextPawnId == pawn.thingIDNumber && cache.TextSignature == signature)
// 		{
// 			return cache.TextCache;
// 		}
// 		string text = BuildTextCore(pawn, map, cache, signature);
// 		if (cache != null)
// 		{
// 			cache.TextFrame = Time.frameCount;
// 			cache.TextPawnId = pawn.thingIDNumber;
// 			cache.TextSignature = signature;
// 			cache.TextCache = text;
// 		}
// 		return text;
// 	}

// 	/// <summary>
// 	/// 轻量内容指纹：当前地图 uniqueID + 所有基因库建筑及其内部基因包的 ThingID、数量与基因集内容。
// 	/// 指纹包含地图 ID，切图后必然变化，缓存无需单独记录所属地图。
// 	/// 不再按 TicksGame（暂停时会失效 / 暂停时又不过期），搬运、装卸基因包或其它模组改动库内容也能及时反映。
// 	/// </summary>
// 	private static int ComputeBankSignature(Map map, GeneAssemblerPreviewGameComponent.ExtractorTooltipCacheState? cache)
// 	{
// 		if (cache != null && cache.SignatureFrame == Time.frameCount)
// 		{
// 			return cache.SignatureValue;
// 		}
// 		int hash = 17;
// 		hash = unchecked(hash * 31 + map.uniqueID);
// 		foreach (Thing thing in map.listerThings.ThingsOfDef(ThingDefOf.GeneBank))
// 		{
// 			hash = unchecked(hash * 31 + thing.thingIDNumber);
// 			if (thing is not Building building)
// 			{
// 				continue;
// 			}
// 			CompGenepackContainer? container = building.TryGetComp<CompGenepackContainer>();
// 			ThingOwner? held = container?.GetDirectlyHeldThings();
// 			if (held == null)
// 			{
// 				continue;
// 			}
// 			hash = unchecked(hash * 31 + held.Count);
// 			for (int i = 0; i < held.Count; i++)
// 			{
// 				if (held[i] is Genepack pack)
// 				{
// 					hash = unchecked(hash * 31 + pack.thingIDNumber);
// 					List<GeneDef>? genes = pack.GeneSet?.GenesListForReading;
// 					if (genes != null)
// 					{
// 						hash = unchecked(hash * 31 + genes.Count);
// 						for (int g = 0; g < genes.Count; g++)
// 						{
// 							GeneDef? def = genes[g];
// 							hash = unchecked(hash * 31 + (def?.defName?.GetHashCode() ?? 0));
// 						}
// 					}
// 				}
// 			}
// 		}
// 		if (cache != null)
// 		{
// 			cache.SignatureFrame = Time.frameCount;
// 			cache.SignatureValue = hash;
// 		}
// 		return hash;
// 	}

// 	/// <summary>基因库内容变化（存取 / 去重 / 拆分）后通知缓存失效。</summary>
// 	public static void NotifyBanksChanged()
// 	{
// 		GeneAssemblerPreviewGameComponent.Instance?.ExtractorTooltipCache.Clear();
// 	}

// 	private static HashSet<GeneDef> SingleGeneDefsInGeneBanksOnly(Map map, GeneAssemblerPreviewGameComponent.ExtractorTooltipCacheState? cache, int signature)
// 	{
// 		if (cache != null && cache.Singles != null && cache.Signature == signature)
// 		{
// 			return cache.Singles;
// 		}
// 		HashSet<GeneDef> singles = new HashSet<GeneDef>();
// 		CollectSingleGeneDefs(map, singles);
// 		if (cache != null)
// 		{
// 			cache.Signature = signature;
// 			cache.Singles = singles;
// 		}
// 		return singles;
// 	}

// 	private static void CollectSingleGeneDefs(Map map, HashSet<GeneDef> set)
// 	{
// 		foreach (Thing thing in map.listerThings.ThingsOfDef(ThingDefOf.GeneBank))
// 		{
// 			if (thing is not Building building)
// 			{
// 				continue;
// 			}
// 			CompGenepackContainer? container = building.TryGetComp<CompGenepackContainer>();
// 			if (container == null)
// 			{
// 				continue;
// 			}
// 			ThingOwner? directlyHeldThings = container.GetDirectlyHeldThings();
// 			if (directlyHeldThings == null)
// 			{
// 				continue;
// 			}
// 			for (int i = 0; i < directlyHeldThings.Count; i++)
// 			{
// 				if (directlyHeldThings[i] is Genepack genepack)
// 				{
// 					TryAddSingleGeneDef(genepack, set);
// 				}
// 			}
// 		}
// 	}

// 	private static void TryAddSingleGeneDef(Genepack genepack, HashSet<GeneDef> set)
// 	{
// 		GeneSet? geneSet = genepack.GeneSet;
// 		List<GeneDef>? genes = geneSet?.GenesListForReading;
// 		if (genes != null && genes.Count == 1)
// 		{
// 			GeneDef? gene = genes[0];
// 			if (gene != null)
// 			{
// 				set.Add(gene);
// 			}
// 		}
// 	}

// 	private static string BuildTextCore(Pawn pawn, Map map, GeneAssemblerPreviewGameComponent.ExtractorTooltipCacheState? cache, int signature)
// 	{
// 		HashSet<GeneDef> singlesInBanks = SingleGeneDefsInGeneBanksOnly(map, cache, signature);
// 		HashSet<GeneDef> missingDefs = new();
// 		foreach (Gene endogene in pawn.genes.Endogenes)
// 		{
// 			ConsiderGeneForMissing(endogene, singlesInBanks, missingDefs);
// 		}
// 		foreach (Gene xenogene in pawn.genes.Xenogenes)
// 		{
// 			ConsiderGeneForMissing(xenogene, singlesInBanks, missingDefs);
// 		}

// 		List<string> missingLabels = new();
// 		foreach (GeneDef def in missingDefs)
// 		{
// 			missingLabels.Add(def.LabelCap);
// 		}
// 		missingLabels.Sort(StringComparer.OrdinalIgnoreCase);
// 		if (missingLabels.Count == 0)
// 		{
// 			return Translator.Translate("Asq_GeneExtractor_AllSinglesPresent");
// 		}

// 		StringBuilder sb = new();
// 		sb.AppendLine(Translator.Translate("Asq_GeneExtractor_MissingSinglesHeader"));
// 		sb.AppendLine();
// 		foreach (string label in missingLabels)
// 		{
// 			sb.AppendLine("• " + label);
// 		}
// 		return sb.ToString().TrimEnd();
// 	}

// 	private static void ConsiderGeneForMissing(Gene gene, HashSet<GeneDef> singlesInBanks, HashSet<GeneDef> missingDefs)
// 	{
// 		if (gene != null && PreviewGeneRules.IsActive(gene, gene.pawn) && gene.def != null && !singlesInBanks.Contains(gene.def))
// 		{
// 			missingDefs.Add(gene.def);
// 		}
// 	}
// }