using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>模板 → 自定义异种型的构建计划（纯数据，校验与保存都基于它）。</summary>
internal sealed class TemplateToXenotypePlan
{
	public readonly List<GeneDef> Genes = new List<GeneDef>();

	/// <summary>模板里存在、但当前环境解析不到的基因 defName（不写入异种型）。</summary>
	public readonly List<string> MissingDefNames = new List<string>();

	public string DefaultName = string.Empty;

	/// <summary>Xenotype Descriptions 兼容：随转换带入自定义异种型文件的自定义简介（空串表示未设置）。</summary>
	public string Description = string.Empty;

	public XenotypeIconDef? IconDef;

	/// <summary>构建计划时发生异常；此时计划可能只包含部分基因，不允许继续转换。</summary>
	public bool BuildFailed;
}

/// <summary>模板 → 自定义异种型的校验结果：阻断项与可确认的警告项。</summary>
internal sealed class TemplateConversionValidation
{
	public readonly List<string> Blockers = new List<string>();

	public readonly List<string> Warnings = new List<string>();

	public bool WillOverwriteFile;

	public bool CanConfirm => Blockers.Count == 0;
}

/// <summary>
/// 模板（本存档 / 全局）→ 自定义异种型文件，以及自定义异种型 → 本存档模板 的纯逻辑服务。
/// 只负责构建、校验与落盘/入库；界面交互全部留在对话框里。
/// </summary>
internal static class XenogermXenotypeConversion
{
	public const int MaxCustomXenotypeFiles = 200;

	public const int MaxNameLength = 40;

	private const int LogKeyBuildPlanFailed = 0x4A1B5701;
	private const int LogKeySaveXenotypeFailed = 0x4A1B5702;
	private const int LogKeyRenameXenotypeFailed = 0x4A1B5705;
	private const int LogKeyDeleteXenotypeFailed = 0x4A1B5706;

	/// <summary>
	/// 构建模板 → 异种型计划：本地与全局模板统一按条目 Packs 的 RawGenes 在当前环境重新解析，
	/// 缺定义的 defName 单独记录；最后按原版顺序排序。
	/// </summary>
	public static TemplateToXenotypePlan BuildTemplateToXenotypePlan(XenogermTemplateEntry entry)
	{
		TemplateToXenotypePlan plan = new TemplateToXenotypePlan
		{
			DefaultName = entry.Name,
			Description = XdCompat.GetStoredDescription(entry.Source),
			IconDef = entry.IconDef ?? XenotypeIconDefOf.Basic
		};

		try
		{
			HashSet<GeneDef> seen = new HashSet<GeneDef>();
			Dictionary<string, GeneDef?> resolved = new Dictionary<string, GeneDef?>(StringComparer.Ordinal);
			HashSet<string> missingSeen = new HashSet<string>(StringComparer.Ordinal);
			for (int p = 0; p < entry.Packs.Count; p++)
			{
				TemplatePackView pack = entry.Packs[p];
				for (int i = 0; i < pack.RawGenes.Count; i++)
				{
					string defName = pack.RawGenes[i];
					if (defName.NullOrEmpty())
					{
						continue;
					}
					if (!resolved.TryGetValue(defName, out GeneDef? gene))
					{
						gene = DefDatabase<GeneDef>.GetNamedSilentFail(defName);
						resolved[defName] = gene;
					}
					if (gene == null)
					{
						if (missingSeen.Add(defName))
						{
							plan.MissingDefNames.Add(defName);
						}
						continue;
					}
					if (seen.Add(gene))
					{
						plan.Genes.Add(gene);
					}
				}
			}
			PreviewGeneRules.SortGeneDefs(plan.Genes);
		}
		catch (Exception ex)
		{
			plan.BuildFailed = true;
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 构建异种型转换计划失败：\n" + ex, LogKeyBuildPlanFailed);
		}

		return plan;
	}

	/// <summary>直接用一组基因构建“保存到文件”计划（用于本存档自定义异种型 / 异种型定义）：去重并按原版顺序排序。</summary>
	public static TemplateToXenotypePlan BuildFlatXenotypePlan(IEnumerable<GeneDef>? genes, string? defaultName, XenotypeIconDef? iconDef, IReadOnlyList<string>? missingDefNames = null, string? description = null)
	{
		TemplateToXenotypePlan plan = new TemplateToXenotypePlan
		{
			DefaultName = defaultName ?? string.Empty,
			Description = XdCompat.Normalize(description),
			IconDef = iconDef ?? XenotypeIconDefOf.Basic
		};
		try
		{
			HashSet<GeneDef> seen = new HashSet<GeneDef>();
			if (genes != null)
			{
				foreach (GeneDef? gene in genes)
				{
					if (gene != null && seen.Add(gene))
					{
						plan.Genes.Add(gene);
					}
				}
			}
			if (missingDefNames != null)
			{
				HashSet<string> missingSeen = new HashSet<string>(StringComparer.Ordinal);
				for (int i = 0; i < missingDefNames.Count; i++)
				{
					string defName = missingDefNames[i];
					if (!defName.NullOrEmpty() && missingSeen.Add(defName))
					{
						plan.MissingDefNames.Add(defName);
					}
				}
			}
			PreviewGeneRules.SortGeneDefs(plan.Genes);
		}
		catch (Exception ex)
		{
			plan.BuildFailed = true;
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 构建异种型保存计划失败：\n" + ex, LogKeyBuildPlanFailed);
		}
		return plan;
	}

	public static CustomXenotype BuildTemplateToXenotype(TemplateToXenotypePlan plan, string name, bool inheritable)
	{
		CustomXenotype custom = new CustomXenotype
		{
			name = (name ?? string.Empty).Trim(),
			inheritable = inheritable,
			iconDef = plan.IconDef ?? XenotypeIconDefOf.Basic
		};
		for (int i = 0; i < plan.Genes.Count; i++)
		{
			custom.genes.Add(plan.Genes[i]);
		}
		// Xenotype Descriptions 兼容：自定义异种型文件由原版 SaveXenotype → ExposeData 落盘，
		// 它的 ExposeData 后置补丁会把这里写入 DescriptionStore 的简介存成 xgdDescription。
		if (!string.IsNullOrEmpty(plan.Description))
		{
			XdCompat.SetDescription(custom, plan.Description);
		}
		return custom;
	}

	/// <summary>
	/// 校验模板 → 异种型：阻断项（空名、非法字符、无基因、缺前置基因、互斥冲突且未忽略限制、文件数超限）
	/// 与警告项（可遗传 + 超凡基因、代谢合计越界）。同名文件只设置 WillOverwriteFile，由对话框二次确认。
	/// </summary>
	public static TemplateConversionValidation ValidateTemplateToXenotype(TemplateToXenotypePlan plan, string? name, bool inheritable, bool ignoreRestrictions)
	{
		TemplateConversionValidation result = new TemplateConversionValidation();
		if (plan.BuildFailed)
		{
			result.Blockers.Add("Asq_Source_ConvertBuildFailed".Translate());
		}
		string trimmed = name?.Trim() ?? string.Empty;
		if (trimmed.Length == 0)
		{
			result.Blockers.Add("XenotypeNameCannotBeEmpty".Translate());
		}
		else if (!CharacterCardUtility.ValidNameRegex.IsMatch(trimmed))
		{
			result.Blockers.Add("Asq_Source_NameInvalidChars".Translate());
		}

		if (plan.Genes.Count == 0)
		{
			result.Blockers.Add("MessageNoSelectedGenes".Translate());
		}

		HashSet<GeneDef> geneSet = new HashSet<GeneDef>(plan.Genes);
		for (int i = 0; i < plan.Genes.Count; i++)
		{
			GeneDef gene = plan.Genes[i];
			if (gene.prerequisite != null && !geneSet.Contains(gene.prerequisite))
			{
				result.Blockers.Add(("MessageGeneMissingPrerequisite".Translate(gene.label).CapitalizeFirst() + ": " + gene.prerequisite.LabelCap).ToString());
			}
		}

		bool hasConflict = false;
		for (int i = 0; i < plan.Genes.Count && !hasConflict; i++)
		{
			GeneDef a = plan.Genes[i];
			if (PreviewGeneRules.IsRandomChosen(a))
			{
				continue;
			}
			for (int j = i + 1; j < plan.Genes.Count; j++)
			{
				GeneDef b = plan.Genes[j];
				if (PreviewGeneRules.IsRandomChosen(b))
				{
					continue;
				}
				if (PreviewGeneRules.ConflictsWith(a, b))
				{
					hasConflict = true;
					break;
				}
			}
		}
		if (hasConflict && !ignoreRestrictions)
		{
			result.Blockers.Add("MessageConflictingGenesPresent".Translate());
		}

		List<GeneDef> activeGenes = PreviewGeneRules.NonOverriddenGenes(plan.Genes, xenogene: true);
		int metabolism = 0;
		int archites = 0;
		for (int i = 0; i < activeGenes.Count; i++)
		{
			metabolism += activeGenes[i].biostatMet;
			archites += activeGenes[i].biostatArc;
		}

		if (inheritable && archites > 0)
		{
			result.Warnings.Add("XenotypeBreaksLimits_Archites".Translate());
		}
		if (metabolism > GeneTuning.BiostatRange.TrueMax)
		{
			result.Warnings.Add("XenotypeBreaksLimits_Exceeds".Translate("Metabolism".Translate().Named("STAT"), metabolism.Named("VALUE"), GeneTuning.BiostatRange.TrueMax.Named("MAX")).CapitalizeFirst());
		}
		else if (metabolism < GeneTuning.BiostatRange.TrueMin)
		{
			result.Warnings.Add("XenotypeBreaksLimits_Below".Translate("Metabolism".Translate().Named("STAT"), metabolism.Named("VALUE"), GeneTuning.BiostatRange.TrueMin.Named("MIN")).CapitalizeFirst());
		}

		if (trimmed.Length > 0)
		{
			try
			{
				if (GenFilePaths.AllCustomXenotypeFiles.EnumerableCount() >= MaxCustomXenotypeFiles)
				{
					result.Blockers.Add("MessageTooManyCustomXenotypes".Translate());
				}
			}
			catch (Exception)
			{
				// 枚举目录失败时不阻止校验之外的保存流程，落盘阶段仍会兜底。
			}
			try
			{
				string fileName = GenFile.SanitizedFileName(trimmed);
				result.WillOverwriteFile = File.Exists(GenFilePaths.AbsFilePathForXenotype(fileName));
			}
			catch (Exception)
			{
				result.WillOverwriteFile = false;
			}
		}

		return result;
	}

	/// <summary>按原版方式写入自定义异种型文件；写后校验文件确实存在，随后清空原版磁盘缓存。</summary>
	public static bool TrySaveXenotype(CustomXenotype custom, out string error)
	{
		error = string.Empty;
		try
		{
			string fileName = GenFile.SanitizedFileName(custom.name ?? string.Empty);
			string absPath = GenFilePaths.AbsFilePathForXenotype(fileName);
			GameDataSaveLoader.SaveXenotype(custom, absPath);
			CharacterCardUtility.cachedCustomXenotypes = null;
			if (!File.Exists(absPath))
			{
				error = "Asq_Source_SaveXenotypeFailed".Translate();
				return false;
			}
			return true;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 保存自定义异种型失败：\n" + ex, LogKeySaveXenotypeFailed);
			error = "Asq_Source_SaveXenotypeFailed".Translate();
			return false;
		}
	}

	/// <summary>自定义异种型的去重基因列表（按原版顺序排序），用于统计与存为模板。</summary>
	public static List<GeneDef> CollectCustomXenotypeGenes(CustomXenotype custom)
	{
		List<GeneDef> genes = new List<GeneDef>();
		HashSet<GeneDef> seen = new HashSet<GeneDef>();
		if (custom.genes != null)
		{
			for (int i = 0; i < custom.genes.Count; i++)
			{
				GeneDef? gene = custom.genes[i];
				if (gene != null && seen.Add(gene))
				{
					genes.Add(gene);
				}
			}
		}
		PreviewGeneRules.SortGeneDefs(genes);
		return genes;
	}

	/// <summary>自定义异种型 → 本存档模板：每个基因一个单基因基因组，不保存可遗传标记。</summary>
	public static CustomXenogerm BuildTemplateFromCustomXenotype(CustomXenotype custom, string name)
	{
		CustomXenogerm template = new CustomXenogerm
		{
			name = (name ?? string.Empty).Trim(),
			iconDef = custom.IconDef
		};
		List<GeneDef> genes = CollectCustomXenotypeGenes(custom);
		for (int i = 0; i < genes.Count; i++)
		{
			GeneSet geneset = new GeneSet();
			geneset.AddGene(genes[i]);
			geneset.SetNameDirect(genes[i].LabelCap.ToString());
			template.genesets.Add(geneset);
		}
		// Xenotype Descriptions 兼容：自定义异种型 → 本存档模板时把简介一并带到新模板对象。
		XdCompat.CopyDescription(custom, template);
		return template;
	}

	/// <summary>
	/// 与 <see cref="CustomXenogermDatabase.Add"/> 的原始 <c>c.name == name</c> 语义保持一致（不做 Trim），
	/// 保证界面提示“将覆盖”的名字就是 Add 实际会移除的旧模板。
	/// </summary>
	public static bool TemplateNameExists(string? name)
	{
		return TemplateStore.FindLocalByName(name) != null;
	}

	/// <summary>
	/// 写入当前存档模板库并校验确实出现在 CustomXenogermsForReading 中。
	/// Add 本身会移除同名旧模板，等价于原版覆盖语义。
	/// </summary>
	public static bool TrySaveTemplateToDatabase(CustomXenogerm template, out string error)
	{
		return TemplateStore.AddOrReplaceLocal(template, out error);
	}

	/// <summary>自定义异种型对应的磁盘 .xtp 路径：优先用加载时记录的真实文件名，避免名字与文件名不一致时删错文件。</summary>
	public static string GetCustomXenotypeFilePath(CustomXenotype custom)
	{
		string fileName = custom.fileName.NullOrEmpty() ? string.Empty : Path.GetFileName(custom.fileName);
		if (fileName.NullOrEmpty())
		{
			fileName = GenFile.SanitizedFileName(custom.name ?? string.Empty);
		}
		return GenFilePaths.AbsFilePathForXenotype(fileName);
	}

	private static bool IsSameCustomXenotypeEntry(CustomXenotype other, CustomXenotype custom, string oldFileName, string oldName)
	{
		if (ReferenceEquals(other, custom))
		{
			return true;
		}
		if (!oldFileName.NullOrEmpty() && !other.fileName.NullOrEmpty()
			&& string.Equals(Path.GetFileName(other.fileName), oldFileName, StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		return oldName.Length > 0 && string.Equals((other.name ?? string.Empty).Trim(), oldName, StringComparison.Ordinal);
	}

	/// <summary>
	/// 重命名磁盘上的自定义异种型 .xtp 文件。
	/// 新名字另存成功后删除旧文件（路径相同则原地覆盖），并清空原版磁盘缓存；
	/// 当前存档的 customXenotypeDatabase 条目视为只读快照，不做任何修改也不参与重名检查。
	/// 存档列表来源直接拒绝。失败时回滚内存字段与新写出的文件，返回 false 并给出本地化错误文案。
	/// </summary>
	public static bool TryRenameCustomXenotype(CustomXenotype custom, bool isFromSaveDatabase, string newName, out string? newStableKey, out string error)
	{
		newStableKey = null;
		error = string.Empty;
		if (custom == null)
		{
			return false;
		}
		if (isFromSaveDatabase)
		{
			error = "Asq_Source_XenotypeSaveOnlyReadOnly".Translate();
			return false;
		}
		string trimmed = (newName ?? string.Empty).Trim();
		if (trimmed.Length == 0)
		{
			error = "XenotypeNameCannotBeEmpty".Translate();
			return false;
		}
		if (!CharacterCardUtility.ValidNameRegex.IsMatch(trimmed))
		{
			error = "Asq_Source_NameInvalidChars".Translate();
			return false;
		}

		string oldName = custom.name ?? string.Empty;
		if (string.Equals(trimmed, oldName, StringComparison.Ordinal))
		{
			newStableKey = GeneSourceKeys.CustomXenotype(custom);
			return true;
		}

		string oldFileName = custom.fileName.NullOrEmpty() ? string.Empty : Path.GetFileName(custom.fileName);
		if (oldFileName.NullOrEmpty())
		{
			oldFileName = GenFile.SanitizedFileName(oldName);
		}
		string newFileName = GenFile.SanitizedFileName(trimmed);
		string oldPath = GenFilePaths.AbsFilePathForXenotype(oldFileName);
		string newPath = GenFilePaths.AbsFilePathForXenotype(newFileName);
		bool samePath = string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase);
		string duplicateError = "Asq_Source_RenameXenotypeDuplicate".Translate(trimmed.Named("NAME"));

		if (!samePath && File.Exists(newPath))
		{
			error = duplicateError;
			return false;
		}
		try
		{
			List<CustomXenotype> disk = CharacterCardUtility.CustomXenotypesForReading;
			for (int i = 0; i < disk.Count; i++)
			{
				CustomXenotype? other = disk[i];
				if (other == null || IsSameCustomXenotypeEntry(other, custom, oldFileName, oldName))
				{
					continue;
				}
				if (string.Equals((other.name ?? string.Empty).Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
				{
					error = duplicateError;
					return false;
				}
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 检查自定义异种型重名失败：\n" + ex, LogKeyRenameXenotypeFailed);
		}

		string oldCustomFileName = custom.fileName ?? string.Empty;
		{
			bool deleteOldFile = !samePath && File.Exists(oldPath);
			try
			{
				custom.name = trimmed;
				GameDataSaveLoader.SaveXenotype(custom, newPath);
				if (!File.Exists(newPath))
				{
					custom.name = oldName;
					custom.fileName = oldCustomFileName;
					CharacterCardUtility.cachedCustomXenotypes = null;
					error = "Asq_Source_SaveXenotypeFailed".Translate();
					return false;
				}
				if (deleteOldFile)
				{
					try
					{
						File.Delete(oldPath);
					}
					catch (Exception ex)
					{
						// 旧文件删不掉时回滚新文件，避免磁盘上留下两个内容相同的异种型。
						Log.ErrorOnce("[AsqGeneAssemblerPreview] 重命名自定义异种型时删除旧文件失败：\n" + ex, LogKeyRenameXenotypeFailed);
						try
						{
							if (File.Exists(newPath))
							{
								File.Delete(newPath);
							}
						}
						catch (Exception rollbackEx)
						{
							Log.ErrorOnce("[AsqGeneAssemblerPreview] 回滚新异种型文件失败：\n" + rollbackEx, LogKeyRenameXenotypeFailed);
						}
						custom.name = oldName;
						custom.fileName = oldCustomFileName;
						// 无论回滚是否删净新文件，都强制下次重新扫描磁盘，避免缓存与磁盘状态不一致。
						CharacterCardUtility.cachedCustomXenotypes = null;
						error = "Asq_Source_RenameXenotypeFailed".Translate();
						return false;
					}
				}
				CharacterCardUtility.cachedCustomXenotypes = null;
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 重命名自定义异种型失败：\n" + ex, LogKeyRenameXenotypeFailed);
				if (!samePath)
				{
					try
					{
						if (File.Exists(newPath))
						{
							File.Delete(newPath);
						}
					}
					catch (Exception rollbackEx)
					{
						Log.ErrorOnce("[AsqGeneAssemblerPreview] 回滚新异种型文件失败：\n" + rollbackEx, LogKeyRenameXenotypeFailed);
					}
				}
				custom.name = oldName;
				custom.fileName = oldCustomFileName;
				CharacterCardUtility.cachedCustomXenotypes = null;
				error = "Asq_Source_RenameXenotypeFailed".Translate();
				return false;
			}
		}

		newStableKey = GeneSourceKeys.CustomXenotype(custom);
		return true;
	}

	/// <summary>
	/// 删除磁盘上自定义异种型的 .xtp 文件并清空原版缓存；
	/// 当前存档的 customXenotypeDatabase 条目视为只读快照，不做任何修改；存档列表来源直接拒绝。
	/// </summary>
	public static bool TryDeleteCustomXenotype(CustomXenotype custom, bool isFromSaveDatabase, out string error)
	{
		error = string.Empty;
		if (custom == null)
		{
			return false;
		}
		if (isFromSaveDatabase)
		{
			error = "Asq_Source_XenotypeSaveOnlyReadOnly".Translate();
			return false;
		}
		try
		{
			string path = GetCustomXenotypeFilePath(custom);
			if (File.Exists(path))
			{
				File.Delete(path);
			}
			CharacterCardUtility.cachedCustomXenotypes = null;
			return true;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 删除自定义异种型失败：\n" + ex, LogKeyDeleteXenotypeFailed);
			error = "Asq_Source_DeleteXenotypeFailed".Translate();
			return false;
		}
	}
}