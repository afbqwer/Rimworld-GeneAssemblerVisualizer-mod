using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 模板持久化服务层：统一收口本存档模板与全局模板的查询、新增、覆盖、改名、删除与设置落盘。
/// UI 只通过本类修改模板数据，不再直接写 CustomXenogermDatabase / globalTemplates / ModSettings。
/// </summary>
internal static class TemplateStore
{
	private const int LogKeyLocalSaveFailed = 0x4A1B6B01;
	private const int LogKeyLocalRemoveFailed = 0x4A1B6B02;

	public static List<CustomXenogerm> LocalTemplates => Find.CustomXenogermDatabase.CustomXenogermsForReading;

	public static List<ExportedTemplate> GlobalTemplates
	{
		get
		{
			AsqGeneAssemblerPreviewSettings.globalTemplates ??= new List<ExportedTemplate>();
			return AsqGeneAssemblerPreviewSettings.globalTemplates;
		}
	}

	/// <summary>
	/// 本存档模板按名字查找：先按原版精确名字匹配（与 CustomXenogermDatabase.Add 的移除语义一致），
	/// 找不到再按 Trim 后精确匹配，用于识别原版界面可能留下的首尾空白遗留名（如 "Foo "）。
	/// </summary>
	public static CustomXenogerm? FindLocalByName(string? name)
	{
		if (name == null)
		{
			return null;
		}
		List<CustomXenogerm> list = LocalTemplates;
		string trimmed = name.Trim();
		CustomXenogerm? trimmedMatch = null;
		for (int i = 0; i < list.Count; i++)
		{
			CustomXenogerm? template = list[i];
			if (template == null)
			{
				continue;
			}
			string raw = template.name ?? string.Empty;
			if (string.Equals(raw, name, StringComparison.Ordinal))
			{
				return template;
			}
			if (trimmedMatch == null && trimmed.Length > 0 && string.Equals(raw.Trim(), trimmed, StringComparison.Ordinal))
			{
				trimmedMatch = template;
			}
		}
		return trimmedMatch;
	}

	/// <summary>全局模板按 Trim + 忽略大小写的显示名查找；空名不参与冲突匹配。</summary>
	public static ExportedTemplate? FindGlobalByName(string? name)
	{
		string trimmed = (name ?? string.Empty).Trim();
		if (trimmed.Length == 0)
		{
			return null;
		}
		List<ExportedTemplate> list = GlobalTemplates;
		for (int i = 0; i < list.Count; i++)
		{
			ExportedTemplate? template = list[i];
			if (template != null && string.Equals((template.name ?? string.Empty).Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
			{
				return template;
			}
		}
		return null;
	}

	public static ExportedTemplate? FindGlobalById(string? id)
	{
		string trimmed = (id ?? string.Empty).Trim();
		if (trimmed.Length == 0)
		{
			return null;
		}
		List<ExportedTemplate> list = GlobalTemplates;
		for (int i = 0; i < list.Count; i++)
		{
			ExportedTemplate? template = list[i];
			if (template != null && string.Equals((template.id ?? string.Empty).Trim(), trimmed, StringComparison.Ordinal))
			{
				return template;
			}
		}
		return null;
	}

	public static bool AddOrReplaceLocal(CustomXenogerm template, out string error)
	{
		error = string.Empty;
		if (template == null)
		{
			error = "Asq_Source_SaveTemplateFailed".Translate();
			return false;
		}
		try
		{
			string trimmedName = (template.name ?? string.Empty).Trim();
			if (trimmedName.Length > 0)
			{
				// 规整首尾空白，避免原版界面遗留的 "Foo " 与新的 "Foo" 在列表里并存。
				template.name = trimmedName;
			}
			// CustomXenogermDatabase.Add 只按未 Trim 的精确名字移除旧模板；先记下 Trim 后同名的遗留条目，
			// 等 Add 成功后再补移除，失败时不丢任何旧数据。
			List<CustomXenogerm> legacyMatches = new List<CustomXenogerm>();
			if (trimmedName.Length > 0)
			{
				List<CustomXenogerm> list = LocalTemplates;
				for (int i = 0; i < list.Count; i++)
				{
					CustomXenogerm? existing = list[i];
					if (existing != null && !ReferenceEquals(existing, template)
						&& string.Equals((existing.name ?? string.Empty).Trim(), trimmedName, StringComparison.Ordinal))
					{
						legacyMatches.Add(existing);
					}
				}
			}
			Find.CustomXenogermDatabase.Add(template);
			if (Find.CustomXenogermDatabase.CustomXenogermsForReading.Contains(template))
			{
				for (int i = 0; i < legacyMatches.Count; i++)
				{
					Find.CustomXenogermDatabase.Remove(legacyMatches[i]);
				}
				return true;
			}
			error = "Asq_Source_SaveTemplateNotInList".Translate();
			return false;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 保存本存档模板失败：\n" + ex, LogKeyLocalSaveFailed);
			error = "Asq_Source_SaveTemplateFailed".Translate();
			return false;
		}
	}

	public static bool RenameLocal(CustomXenogerm template, string newName, out string error)
	{
		error = string.Empty;
		string trimmed = (newName ?? string.Empty).Trim();
		if (trimmed.Length == 0)
		{
			error = "NameIsInvalid".Translate();
			return false;
		}
		string oldName = template.name ?? string.Empty;
		if (string.Equals(oldName, trimmed, StringComparison.Ordinal))
		{
			return true;
		}
		List<CustomXenogerm> list = LocalTemplates;
		for (int i = 0; i < list.Count; i++)
		{
			CustomXenogerm? other = list[i];
			if (other != null && !ReferenceEquals(other, template)
				&& string.Equals((other.name ?? string.Empty).Trim(), trimmed, StringComparison.Ordinal))
			{
				error = "Asq_Template_RenameDuplicate".Translate(trimmed.Named("NAME"));
				return false;
			}
		}
		template.name = trimmed;
		return true;
	}

	public static bool RemoveLocal(CustomXenogerm template, out string error)
	{
		error = string.Empty;
		try
		{
			if (!Find.CustomXenogermDatabase.Remove(template))
			{
				error = "Asq_Template_DeleteFailed".Translate();
				return false;
			}
			return true;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 删除本存档模板失败：\n" + ex, LogKeyLocalRemoveFailed);
			error = "Asq_Template_DeleteFailed".Translate();
			return false;
		}
	}

	/// <summary>把本地模板导出到全局库；overwrite 非空时原地替换内容并保留其 id 与列表位置。</summary>
	public static bool ExportLocalToGlobal(CustomXenogerm localTemplate, ExportedTemplate? overwrite, out ExportedTemplate? saved, out bool created, out string error)
	{
		saved = null;
		created = false;
		error = string.Empty;
		if (localTemplate == null)
		{
			error = "Asq_Template_ExportFailed".Translate();
			return false;
		}
		ExportedTemplate incoming = TemplateLibrary.FromGame(localTemplate);
		incoming.name = (incoming.name ?? string.Empty).Trim();
		if (incoming.name.Length == 0)
		{
			error = "Asq_PickerSave_NameEmpty".Translate();
			return false;
		}
		if (incoming.geneSets.Count == 0)
		{
			error = "Asq_Template_ExportFailed".Translate();
			return false;
		}
		return SaveGlobal(incoming, overwrite, out saved, out created, out error);
	}

	/// <summary>写入全局模板：overwrite 为空时分配新 id 并追加；非空时原地替换并保留其 id 与位置。写设置失败自动回滚。</summary>
	public static bool SaveGlobal(ExportedTemplate incoming, ExportedTemplate? overwrite, out ExportedTemplate? saved, out bool created, out string error)
	{
		saved = null;
		created = false;
		error = string.Empty;
		if (incoming == null)
		{
			error = "Asq_Template_ExportFailed".Translate();
			return false;
		}
		incoming.name = (incoming.name ?? string.Empty).Trim();
		incoming.iconDefName ??= string.Empty;
		incoming.description = XdCompat.Normalize(incoming.description);
		incoming.geneSets ??= new List<ExportedGeneSet>();
		if (incoming.geneSets.Count == 0)
		{
			error = "Asq_PickerSave_NoGenes".Translate();
			return false;
		}
		string incomingName = incoming.name;
		string incomingIcon = incoming.iconDefName;
		string incomingDescription = incoming.description;
		List<ExportedGeneSet> incomingSets = incoming.geneSets;

		List<ExportedTemplate> list = GlobalTemplates;
		ExportedTemplate? sameName = incomingName.Length > 0 ? FindGlobalByName(incomingName) : null;
		if (sameName != null && !ReferenceEquals(sameName, overwrite))
		{
			error = "Asq_Template_RenameDuplicate".Translate(incomingName.Named("NAME"));
			return false;
		}
		if (overwrite == null)
		{
			incoming.id = EnsureUniqueId(list, null, incoming.id);
			list.Add(incoming);
			if (!SaveSettingsChecked(out error))
			{
				list.Remove(incoming);
				return false;
			}
			saved = incoming;
			created = true;
			return true;
		}

		if (list.IndexOf(overwrite) < 0)
		{
			return SaveGlobal(incoming, null, out saved, out created, out error);
		}

		string oldId = overwrite.id ?? string.Empty;
		string oldName = overwrite.name ?? string.Empty;
		string oldIcon = overwrite.iconDefName ?? string.Empty;
		string oldDescription = overwrite.description ?? string.Empty;
		List<ExportedGeneSet> oldSets = overwrite.geneSets ?? new List<ExportedGeneSet>();

		// Xenotype Descriptions 未安装 / 不可用时本地模板读不到简介（新导出为空），不要借此抹掉全局模板里已有的简介；
		// 兼容可用但本次导出读取来源简介失败时同样保留旧值；仅“读取成功且确实为空”才视为用户清空简介。
		if (incomingDescription.Length == 0 && (!XdCompat.IsAvailable || incoming.descriptionReadFailed))
		{
			incomingDescription = oldDescription;
		}

		overwrite.id = EnsureUniqueId(list, overwrite, oldId.Length > 0 ? oldId : incoming.id);
		overwrite.name = incomingName;
		overwrite.iconDefName = incomingIcon;
		overwrite.description = incomingDescription;
		overwrite.geneSets = incomingSets;

		if (!SaveSettingsChecked(out error))
		{
			overwrite.id = oldId;
			overwrite.name = oldName;
			overwrite.iconDefName = oldIcon;
			overwrite.description = oldDescription;
			overwrite.geneSets = oldSets;
			return false;
		}

		saved = overwrite;
		created = false;
		return true;
	}

	public static bool RenameGlobal(ExportedTemplate template, string newName, out string error)
	{
		error = string.Empty;
		if (template == null)
		{
			error = "Asq_PickerSave_TargetUnavailable".Translate();
			return false;
		}
		string trimmed = (newName ?? string.Empty).Trim();
		if (trimmed.Length == 0)
		{
			error = "NameIsInvalid".Translate();
			return false;
		}
		string oldName = template.name ?? string.Empty;
		if (string.Equals(oldName, trimmed, StringComparison.Ordinal))
		{
			return true;
		}
		List<ExportedTemplate> list = GlobalTemplates;
		for (int i = 0; i < list.Count; i++)
		{
			ExportedTemplate? other = list[i];
			if (other != null && !ReferenceEquals(other, template)
				&& string.Equals((other.name ?? string.Empty).Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
			{
				error = "Asq_Template_RenameDuplicate".Translate(trimmed.Named("NAME"));
				return false;
			}
		}
		template.name = trimmed;
		if (!SaveSettingsChecked(out error))
		{
			template.name = oldName;
			return false;
		}
		return true;
	}

	public static bool RemoveGlobal(ExportedTemplate template, out string error)
	{
		error = string.Empty;
		if (template == null)
		{
			return true;
		}
		List<ExportedTemplate> list = GlobalTemplates;
		int index = list.IndexOf(template);
		if (index < 0)
		{
			return true;
		}
		list.RemoveAt(index);
		if (!SaveSettingsChecked(out error))
		{
			list.Insert(Math.Min(index, list.Count), template);
			return false;
		}
		return true;
	}

	private static bool SaveSettingsChecked(out string error)
	{
		error = string.Empty;
		if (AsqGeneAssemblerPreviewMod.SaveSettings())
		{
			// 设置写盘覆盖了全部当前值（含界面偏好），清掉脏标记避免关闭窗口时重复写入。
			AsqGeneAssemblerPreviewSettings.MarkSaved();
			return true;
		}
		error = "Asq_Template_SaveSettingsFailed".Translate();
		return false;
	}

	private static string EnsureUniqueId(List<ExportedTemplate> list, ExportedTemplate? self, string? preferred)
	{
		HashSet<string> used = new HashSet<string>(StringComparer.Ordinal);
		for (int i = 0; i < list.Count; i++)
		{
			ExportedTemplate? other = list[i];
			if (other == null || ReferenceEquals(other, self))
			{
				continue;
			}
			string otherId = (other.id ?? string.Empty).Trim();
			if (otherId.Length > 0)
			{
				used.Add(otherId);
			}
		}

		string id = (preferred ?? string.Empty).Trim();
		if (id.Length > 0 && !used.Contains(id))
		{
			return id;
		}
		do
		{
			id = Guid.NewGuid().ToString("N");
		}
		while (used.Contains(id));
		return id;
	}
}
