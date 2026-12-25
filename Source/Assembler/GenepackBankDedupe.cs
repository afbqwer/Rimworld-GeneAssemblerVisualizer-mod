using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 基因库“去重”只做玩家在原版界面中本来就能逐个完成的操作：把重复或整包冗余的基因组从基因库弹出到地上。
/// 不创建、不销毁、不修改任何基因包的内容。
/// </summary>
public static class GenepackBankDedupe
{
	public sealed class Result
	{
		public int DuplicatePacksExtracted;
		public int RedundantMultiPacksExtracted;

		public int TotalExtracted => DuplicatePacksExtracted + RedundantMultiPacksExtracted;
	}

	public static Result Dedupe(Building_GeneAssembler assembler)
	{
		Result result = new();
		if (assembler == null)
		{
			return result;
		}

		try
		{
			List<Genepack> packs = assembler.GetGenepacks(true, true);
			if (packs == null || packs.Count == 0)
			{
				return result;
			}

			// Gene Data Center 兼容：数据中心的数据包（每个已收集基因一个单基因占位包）混在 GetGenepacks 结果里，
			// 它们不是基因库实体物品、也不能被弹出。必须排除，否则会被当成“已有单基因包”而把真实的多基因包 / 重复包弹出到地上。
			if (GdcCompat.IsInstalled)
			{
				packs = packs.Where(p => !GdcCompat.IsDataPack(p)).ToList();
				if (packs.Count == 0)
				{
					return result;
				}
			}

			Dictionary<Genepack, List<GeneDef>> packGenes = new();
			foreach (Genepack pack in packs)
			{
				if (pack == null)
				{
					continue;
				}
				List<GeneDef> genes = GetGeneDefs(pack);
				if (genes.Count != 0)
				{
					packGenes[pack] = genes;
				}
			}

			// 第一步：基因集合完全相同的基因包只保留一个（按 ThingID 稳定排序），其余弹出到地上。
			HashSet<Genepack> duplicates = new();
			foreach (IGrouping<string, Genepack> group in packGenes.Keys.GroupBy(p => MakeSignature(packGenes[p])))
			{
				List<Genepack> ordered = group.OrderBy(p => p.ThingID, StringComparer.Ordinal).ToList();
				if (ordered.Count <= 1)
				{
					continue;
				}
				foreach (Genepack duplicate in ordered.Skip(1))
				{
					duplicates.Add(duplicate);
				}
			}
			foreach (Genepack duplicate in duplicates)
			{
				if (ExtractPackToGround(assembler, duplicate))
				{
					result.DuplicatePacksExtracted++;
					packGenes.Remove(duplicate);
				}
			}

			// 第二步：多基因包的每个基因都已有对应单基因包时，整个多基因包弹出到地上。
			HashSet<GeneDef> singleGeneDefs = new(
				from entry in packGenes
				where entry.Value.Count == 1
				select entry.Value[0]);

			HashSet<Genepack> redundantMultiPacks = new();
			foreach (KeyValuePair<Genepack, List<GeneDef>> pair in packGenes.ToList())
			{
				if (pair.Value.Count >= 2 && IsRedundantMultiPack(pair.Value, singleGeneDefs))
				{
					redundantMultiPacks.Add(pair.Key);
				}
			}
			foreach (Genepack redundant in redundantMultiPacks)
			{
				if (ExtractPackToGround(assembler, redundant))
				{
					result.RedundantMultiPacksExtracted++;
					packGenes.Remove(redundant);
				}
			}

			return result;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 基因库去重过程出错：\n" + ex, 0x4A1B2C47);
			return result;
		}
	}

	private static bool IsRedundantMultiPack(List<GeneDef> genes, HashSet<GeneDef> singleGeneDefs)
	{
		foreach (GeneDef gene in genes)
		{
			if (gene == null || !singleGeneDefs.Contains(gene))
			{
				return false;
			}
		}
		return true;
	}

	private static List<GeneDef> GetGeneDefs(Genepack pack)
	{
		try
		{
			GeneSet? geneSet = pack.GeneSet;
			return geneSet?.GenesListForReading?.Where(g => g != null).ToList() ?? new List<GeneDef>();
		}
		catch (Exception ex)
		{
			Log.ErrorOnce($"[AsqGeneAssemblerPreview] 读取基因包 {pack?.ThingID} 的基因列表失败：{ex.Message}", 0x4A1B2C48);
			return new List<GeneDef>();
		}
	}

	private static string MakeSignature(IEnumerable<GeneDef> genes)
	{
		return string.Join("|", genes
			.Where(g => g != null)
			.Select(g => g.defName)
			.OrderBy(s => s, StringComparer.Ordinal));
	}

	private static bool ExtractPackToGround(Building_GeneAssembler assembler, Genepack pack)
	{
		if (pack == null || pack.Destroyed)
		{
			return false;
		}
		CompGenepackContainer? bank = assembler.GetGeneBankHoldingPack(pack);
		if (bank == null)
		{
			return false;
		}

		ThingOwner? directlyHeldThings = bank.GetDirectlyHeldThings();
		Map? map = bank.parent?.Map;
		if (directlyHeldThings == null || map == null)
		{
			return false;
		}
		IntVec3 dropCell = DropCell(bank);
		if (!directlyHeldThings.TryDrop(pack, dropCell, map, ThingPlaceMode.Near, out Thing _, null, null, true))
		{
			Log.Warning($"[AsqGeneAssemblerPreview] 未能将基因包 {pack} 从基因库取出。");
			return false;
		}
		return true;
	}

	private static IntVec3 DropCell(CompGenepackContainer bank)
	{
		Thing parent = bank.parent;
		return parent.def.hasInteractionCell ? parent.InteractionCell : parent.Position;
	}
}