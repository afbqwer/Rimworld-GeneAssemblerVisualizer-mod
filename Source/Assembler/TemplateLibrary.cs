using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>模板内的一个基因组在界面/匹配层使用的视图：原始 defName 集合 + 当前环境能解析出的 GeneSet。</summary>
internal sealed class TemplatePackView
{
	/// <summary>导出/存档时的原始基因 defName（去重），包含当前环境缺失的 defName。</summary>
	public readonly List<string> RawGenes = new List<string>();

	/// <summary>基因组显示名（本地取 GeneSet.Label，全局取 DTO label）；用于内容结构比较与转存时保留分组名。</summary>
	public string Label = string.Empty;

	/// <summary>当前环境能解析出的基因；整包基因都缺失时为 null。</summary>
	public GeneSet? Resolved;

	/// <summary>该包在导出时有基因在当前环境解析不到。</summary>
	public bool HasMissingGenes;
}

/// <summary>全局模板导入本存档时的失真报告：当前环境解析不到、会被丢弃的基因。</summary>
internal sealed class TemplateImportReport
{
	public readonly List<string> DroppedDefNames = new List<string>();

	/// <summary>因基因全部缺失而整包被跳过的基因组数量。</summary>
	public int DroppedPackCount;

	public bool HasLoss => DroppedDefNames.Count > 0 || DroppedPackCount > 0;

	private readonly HashSet<string> droppedSeen = new HashSet<string>(StringComparer.Ordinal);

	public void AddDropped(string defName)
	{
		if (!defName.NullOrEmpty() && droppedSeen.Add(defName))
		{
			DroppedDefNames.Add(defName);
		}
	}
}

/// <summary>模板选择器列表中的条目：本存档模板、全局模板、自定义异种型与异种型定义统一成同一种视图。</summary>
internal sealed class XenogermTemplateEntry
{
	/// <summary>条目来源适配器（种类、名称、图标、能力标记均为只读）。</summary>
	public IGeneSource Source = null!;

	/// <summary>仅本存档模板有值；全局模板与扁平来源为 null。</summary>
	public CustomXenogerm? LocalTemplate => Source.Template;

	/// <summary>仅全局模板有值；本存档模板与扁平来源为 null。</summary>
	public ExportedTemplate? GlobalTemplate => Source.Exported;

	public bool IsGlobal;

	/// <summary>全局条目对应的 ModSettings 数据；本存档条目为 null。</summary>
	public ExportedTemplate? Exported;

	public readonly List<TemplatePackView> Packs = new List<TemplatePackView>();

	/// <summary>模板要求的全部基因 defName（跨基因组去重；全局模板包含当前缺失的 defName）。</summary>
	public readonly HashSet<string> RequiredGenes = new HashSet<string>(StringComparer.Ordinal);

	/// <summary>条目引用的、当前环境解析不到的基因 defName（全局模板与异种型定义适用）。</summary>
	public readonly List<string> MissingDefNames = new List<string>();

	public GeneSourceKind Kind => Source.Kind;

	/// <summary>扁平来源（自定义异种型 / 异种型定义）：没有基因包分组，按基因集合覆盖口径匹配。</summary>
	public bool IsFlat => Kind == GeneSourceKind.CustomXenotype || Kind == GeneSourceKind.SaveCustomXenotype || Kind == GeneSourceKind.XenotypeDef;

	public string Name => Source.Name;

	public CustomXenotype? CustomXenotype => Source.CustomXenotype;

	public XenotypeDef? XenotypeDef => Source.XenotypeDef;

	public Texture2D? Icon => Source.Icon;

	/// <summary>套用到对话框/模板时的图标定义；异种型定义返回 null（调用方回退 Basic）。</summary>
	public XenotypeIconDef? IconDef => Source.IconDef;
}

internal static class TemplateLibrary
{
	/// <summary>把游戏内的模板转成纯字符串 DTO；顺序/分组保留，基因内去重。</summary>
	public static ExportedTemplate FromGame(CustomXenogerm template)
	{
		string description = string.Empty;
		bool descriptionReadFailed = false;
		if (XdCompat.IsAvailable)
		{
			if (XdCompat.TryGetDescription(template, out string? rawDescription))
			{
				description = XdCompat.Normalize(rawDescription);
			}
			else
			{
				// 运行期反射读取失败：不清空目标全局模板已有简介，交由 SaveGlobal 保留旧值。
				descriptionReadFailed = true;
			}
		}
		ExportedTemplate dto = new ExportedTemplate
		{
			name = template.name ?? string.Empty,
			iconDefName = (template.iconDef ?? XenotypeIconDefOf.Basic).defName,
			description = description,
			descriptionReadFailed = descriptionReadFailed
		};

		List<GeneSet>? genesets = template.genesets;
		if (genesets == null)
		{
			return dto;
		}

		for (int i = 0; i < genesets.Count; i++)
		{
			GeneSet? geneset = genesets[i];
			if (geneset == null)
			{
				continue;
			}

			ExportedGeneSet exportedSet = new ExportedGeneSet();
			HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
			List<GeneDef> genes = geneset.GenesListForReading;
			for (int j = 0; j < genes.Count; j++)
			{
				GeneDef? gene = genes[j];
				if (gene != null && seen.Add(gene.defName))
				{
					exportedSet.genes.Add(gene.defName);
				}
			}

			if (exportedSet.genes.Count == 0)
			{
				continue;
			}

			exportedSet.label = genes.Count > 0 ? geneset.Label : string.Empty;
			dto.geneSets.Add(exportedSet);
		}

		return dto;
	}

	/// <summary>基因组规范键：基因种类集合排序后拼接；忽略顺序、Label 和重复基因。</summary>
	public static string CanonicalGeneKey(IEnumerable<string>? defNames)
	{
		if (defNames == null)
		{
			return string.Empty;
		}
		return string.Join("\u001F", defNames
			.Where(n => !n.NullOrEmpty())
			.Distinct(StringComparer.Ordinal)
			.OrderBy(n => n, StringComparer.Ordinal));
	}

	/// <summary>模板规范键：各基因组规范键排序后拼接，保留同名基因组的个数（两个相同的包算两个包）。忽略顺序、分组 Label。</summary>
	public static string CanonicalTemplateKey(ExportedTemplate? template)
	{
		if (template?.geneSets == null)
		{
			return string.Empty;
		}

		return string.Join("\u001E", template.geneSets
			.Where(s => s?.genes != null)
			.Select(s => CanonicalGeneKey(s.genes))
			.Where(k => k.Length > 0)
			.OrderBy(k => k, StringComparer.Ordinal));
	}

	/// <summary>条目内容规范键：与 CanonicalTemplateKey 同口径，但基于界面视图的原始 defName。</summary>
	public static string CanonicalEntryKey(XenogermTemplateEntry? entry)
	{
		if (entry?.Packs == null)
		{
			return string.Empty;
		}

		return string.Join("\u001E", entry.Packs
			.Select(p => CanonicalGeneKey(p?.RawGenes))
			.Where(k => k.Length > 0)
			.OrderBy(k => k, StringComparer.Ordinal));
	}

	/// <summary>两个条目的基因组成是否相同：忽略基因组顺序、Label 与包内基因顺序。</summary>
	public static bool SameGeneComposition(XenogermTemplateEntry? a, XenogermTemplateEntry? b)
	{
		if (a == null || b == null)
		{
			return false;
		}
		string keyA = CanonicalEntryKey(a);
		string keyB = CanonicalEntryKey(b);
		return keyA.Length > 0 && string.Equals(keyA, keyB, StringComparison.Ordinal);
	}

	/// <summary>两个条目的结构是否相同：基因组数量、顺序、Label 以及每个基因组的基因集合都一致。</summary>
	public static bool SameStructure(XenogermTemplateEntry? a, XenogermTemplateEntry? b)
	{
		if (a == null || b == null || a.Packs.Count == 0 || a.Packs.Count != b.Packs.Count)
		{
			return false;
		}
		for (int i = 0; i < a.Packs.Count; i++)
		{
			TemplatePackView pa = a.Packs[i];
			TemplatePackView pb = b.Packs[i];
			if (!string.Equals(pa.Label ?? string.Empty, pb.Label ?? string.Empty, StringComparison.Ordinal))
			{
				return false;
			}
			if (!string.Equals(CanonicalGeneKey(pa.RawGenes), CanonicalGeneKey(pb.RawGenes), StringComparison.Ordinal))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>条目上保存的自定义简介（Xenotype Descriptions 兼容）；未安装或没有自定义简介时返回空串。</summary>
	public static string GetStoredDescription(XenogermTemplateEntry? entry)
	{
		return entry == null ? string.Empty : XdCompat.GetStoredDescription(entry.Source);
	}

	/// <summary>两个条目的自定义简介是否一致（未安装 Xenotype Descriptions 时恒为 true）。</summary>
	public static bool SameStoredDescription(XenogermTemplateEntry? a, XenogermTemplateEntry? b)
	{
		return string.Equals(GetStoredDescription(a), GetStoredDescription(b), StringComparison.Ordinal);
	}

	/// <summary>结构、图标与自定义简介都相同（导出/导入/保存同名时用于判定“无需写入”）。</summary>
	public static bool SameStructureAndIcon(XenogermTemplateEntry? a, XenogermTemplateEntry? b)
	{
		if (!SameStructure(a, b))
		{
			return false;
		}
		string iconA = (a!.IconDef ?? XenotypeIconDefOf.Basic).defName;
		string iconB = (b!.IconDef ?? XenotypeIconDefOf.Basic).defName;
		if (!string.Equals(iconA, iconB, StringComparison.Ordinal))
		{
			return false;
		}
		return SameStoredDescription(a, b);
	}

	public static XenogermTemplateEntry CreateLocalEntry(CustomXenogerm template)
	{
		return CreateEntry(new LocalTemplateSource(template))!;
	}

	/// <summary>按来源适配器构建条目；本地/全局保留分组，自定义异种型与异种型定义拆成单基因扁平基因组。</summary>
	public static XenogermTemplateEntry? CreateEntry(IGeneSource source)
	{
		switch (source.Kind)
		{
			case GeneSourceKind.LocalTemplate:
			{
				CustomXenogerm? template = source.Template;
				return template == null ? null : CreateLocalCore(source, template);
			}
			case GeneSourceKind.GlobalTemplate:
			{
				ExportedTemplate? dto = source.Exported;
				return dto == null ? null : CreateGlobalCore(source, dto);
			}
			case GeneSourceKind.CustomXenotype:
			case GeneSourceKind.SaveCustomXenotype:
			{
				CustomXenotype? custom = source.CustomXenotype;
				return custom == null ? null : CreateFlatEntry(source, custom.genes, custom.IconDef);
			}
			case GeneSourceKind.XenotypeDef:
			{
				XenotypeDef? def = source.XenotypeDef;
				if (def == null)
				{
					return null;
				}
				XenogermTemplateEntry defEntry = CreateFlatEntry(source, def.genes, XenotypeIconDefOf.Basic);
				defEntry.MissingDefNames.AddRange(XenotypeDefMissingGenes.GetMissing(def.genes));
				return defEntry;
			}
			default:
				return null;
		}
	}

	private static XenogermTemplateEntry CreateLocalCore(IGeneSource source, CustomXenogerm template)
	{
		XenogermTemplateEntry entry = new XenogermTemplateEntry
		{
			Source = source,
			IsGlobal = false,
			Exported = null
		};
		FillLocalPacks(entry, template);
		return entry;
	}

	private static XenogermTemplateEntry CreateGlobalCore(IGeneSource source, ExportedTemplate dto)
	{
		XenogermTemplateEntry entry = new XenogermTemplateEntry
		{
			Source = source,
			IsGlobal = true,
			Exported = dto
		};
		FillGlobalPacks(entry, dto);
		return entry;
	}

	private static XenogermTemplateEntry CreateFlatEntry(IGeneSource source, List<GeneDef>? genes, XenotypeIconDef iconDef)
	{
		XenogermTemplateEntry entry = new XenogermTemplateEntry
		{
			Source = source,
			IsGlobal = false,
			Exported = null
		};
		if (genes == null)
		{
			return entry;
		}

		HashSet<GeneDef> seen = new HashSet<GeneDef>();
		for (int i = 0; i < genes.Count; i++)
		{
			GeneDef? gene = genes[i];
			if (gene == null || !seen.Add(gene))
			{
				continue;
			}

			// 每个基因一个单基因基因组：模板预览、基因包匹配与存为模板的语义保持一致。
			GeneSet geneset = new GeneSet();
			geneset.AddGene(gene);
			string label = gene.LabelCap.ToString();
			geneset.SetNameDirect(label);
			TemplatePackView pack = new TemplatePackView
			{
				Resolved = geneset,
				Label = label
			};
			pack.RawGenes.Add(gene.defName);
			entry.Packs.Add(pack);
			entry.RequiredGenes.Add(gene.defName);
		}
		return entry;
	}

	private static void FillLocalPacks(XenogermTemplateEntry entry, CustomXenogerm template)
	{
		List<GeneSet>? genesets = template.genesets;
		if (genesets == null)
		{
			return;
		}

		for (int i = 0; i < genesets.Count; i++)
		{
			GeneSet? geneset = genesets[i];
			if (geneset == null)
			{
				continue;
			}

			TemplatePackView pack = new TemplatePackView
			{
				Resolved = geneset
			};
			HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
			List<GeneDef> genes = geneset.GenesListForReading;
			for (int j = 0; j < genes.Count; j++)
			{
				GeneDef? gene = genes[j];
				if (gene != null && seen.Add(gene.defName))
				{
					pack.RawGenes.Add(gene.defName);
				}
			}

			if (pack.RawGenes.Count == 0)
			{
				continue;
			}

			pack.Label = geneset.Label ?? string.Empty;
			entry.Packs.Add(pack);
			entry.RequiredGenes.UnionWith(pack.RawGenes);
		}
	}

	/// <summary>
	/// 解析全局模板：找到的基因构建 GeneSet，缺失的静默跳过；整包缺失的包保留在 Packs 里标记缺失。
	/// 绝不修改 DTO，也不为全局条目合成可写的 CustomXenogerm。
	/// </summary>
	private static void FillGlobalPacks(XenogermTemplateEntry entry, ExportedTemplate dto)
	{
		List<string> missing = new List<string>();
		HashSet<string> missingSet = new HashSet<string>(StringComparer.Ordinal);
		List<ExportedGeneSet>? exportedSets = dto.geneSets;
		if (exportedSets == null)
		{
			return;
		}

		for (int i = 0; i < exportedSets.Count; i++)
		{
			ExportedGeneSet? exportedSet = exportedSets[i];
			if (exportedSet?.genes == null)
			{
				continue;
			}

			TemplatePackView pack = new TemplatePackView
			{
				Label = exportedSet.label ?? string.Empty
			};
			HashSet<string> rawSeen = new HashSet<string>(StringComparer.Ordinal);
			for (int j = 0; j < exportedSet.genes.Count; j++)
			{
				string defName = exportedSet.genes[j];
				if (!defName.NullOrEmpty() && rawSeen.Add(defName))
				{
					pack.RawGenes.Add(defName);
				}
			}

			if (pack.RawGenes.Count == 0)
			{
				continue;
			}

			entry.RequiredGenes.UnionWith(pack.RawGenes);

			GeneSet geneset = new GeneSet();
			for (int j = 0; j < pack.RawGenes.Count; j++)
			{
				string defName = pack.RawGenes[j];
				GeneDef? gene = DefDatabase<GeneDef>.GetNamedSilentFail(defName);
				if (gene == null)
				{
					pack.HasMissingGenes = true;
					if (missingSet.Add(defName))
					{
						missing.Add(defName);
					}
					continue;
				}

				geneset.AddGene(gene);
			}

			if (geneset.GenesListForReading.Count > 0)
			{
				if (!pack.HasMissingGenes && !pack.Label.NullOrEmpty())
				{
					geneset.SetNameDirect(pack.Label);
				}
				pack.Resolved = geneset;
			}

			entry.Packs.Add(pack);
		}

		entry.MissingDefNames.AddRange(missing);
	}

	/// <summary>兼容旧调用：按 DTO 构建全局条目。</summary>
	public static XenogermTemplateEntry CreateGlobalEntry(ExportedTemplate dto)
	{
		return CreateEntry(new GlobalTemplateSource(dto))!;
	}

	/// <summary>
	/// 从任意模板条目（本地或全局）构建可写入本存档模板库的 CustomXenogerm。
	/// 始终按 RawGenes 在当前 DefDatabase 重新解析；解析不到的定义记入 report，绝不丢失记录。
	/// 保留基因组顺序与 Label；包内有基因缺失时不套用旧 Label。
	/// </summary>
	public static CustomXenogerm BuildLocalTemplate(XenogermTemplateEntry entry, out TemplateImportReport report)
	{
		report = new TemplateImportReport();
		CustomXenogerm template = new CustomXenogerm
		{
			name = (entry.Name ?? string.Empty).Trim(),
			iconDef = entry.IconDef ?? XenotypeIconDefOf.Basic
		};

		for (int p = 0; p < entry.Packs.Count; p++)
		{
			TemplatePackView pack = entry.Packs[p];
			GeneSet set = new GeneSet();
			for (int i = 0; i < pack.RawGenes.Count; i++)
			{
				string defName = pack.RawGenes[i];
				if (defName.NullOrEmpty())
				{
					continue;
				}
				GeneDef? gene = DefDatabase<GeneDef>.GetNamedSilentFail(defName);
				if (gene == null)
				{
					report.AddDropped(defName);
					continue;
				}
				set.AddGene(gene);
			}

			if (set.GenesListForReading.Count > 0)
			{
				if (!pack.HasMissingGenes && !pack.Label.NullOrEmpty())
				{
					set.SetNameDirect(pack.Label);
				}
				template.genesets.Add(set);
			}
			else if (pack.RawGenes.Count > 0)
			{
				report.DroppedPackCount++;
			}
		}

		// Xenotype Descriptions 兼容：全局模板里的自定义简介随导入一并带到新的本存档模板对象上。
		string storedDescription = XdCompat.GetStoredDescription(entry.Source);
		if (storedDescription.Length > 0)
		{
			XdCompat.SetDescription(template, storedDescription);
		}

		return template;
	}

	public static string FormatGeneName(string defName)
	{
		GeneDef? def = DefDatabase<GeneDef>.GetNamedSilentFail(defName);
		return def != null ? def.LabelCap.ToString() : defName;
	}

	/// <summary>按 defName 在基因组已解析结果中查找基因；当前环境解析不到时返回 null。</summary>
	public static GeneDef? ResolvePackGene(TemplatePackView pack, string? defName)
	{
		if (defName.NullOrEmpty())
		{
			return null;
		}
		GeneSet? geneset = pack.Resolved;
		if (geneset == null)
		{
			return null;
		}
		List<GeneDef> genes = geneset.GenesListForReading;
		for (int i = 0; i < genes.Count; i++)
		{
			GeneDef? gene = genes[i];
			if (gene != null && string.Equals(gene.defName, defName, StringComparison.Ordinal))
			{
				return gene;
			}
		}
		return null;
	}
}
