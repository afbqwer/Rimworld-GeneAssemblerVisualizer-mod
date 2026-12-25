using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>选择窗口条目来源种类；分区顺序与枚举顺序一致。</summary>
internal enum GeneSourceKind
{
	LocalTemplate,
	GlobalTemplate,
	/// <summary>当前存档 customXenotypeDatabase 里的自定义异种型（存档内快照，只读）。</summary>
	SaveCustomXenotype,
	/// <summary>磁盘上的自定义异种型 .xtp 文件（可重命名/删除文件）。</summary>
	CustomXenotype,
	XenotypeDef
}

/// <summary>来源默认匹配口径：模板按基因组严格/宽松匹配，异种型按基因集合覆盖匹配。</summary>
internal enum MatchMode
{
	PackStrict,
	GeneCoverage
}

/// <summary>
/// 选择窗口的统一来源适配层：本存档模板、全局模板、自定义异种型、原版/Mod 异种型都实现这一接口。
/// 适配器只读，不写任何数据库。
/// </summary>
internal interface IGeneSource
{
	GeneSourceKind Kind { get; }

	/// <summary>刷新/导出/转换后重新定位选中项的稳定键。</summary>
	string StableKey { get; }

	string Name { get; }

	Texture2D? Icon { get; }

	/// <summary>写入对话框/模板时使用的图标定义；异种型定义没有此项（取 Basic）。</summary>
	XenotypeIconDef? IconDef { get; }

	MatchMode DefaultMatchMode { get; }

	bool CanRename { get; }

	bool CanDelete { get; }

	bool CanExportToGlobal { get; }

	bool CanConvertToXenotype { get; }

	bool CanSaveAsTemplate { get; }

	CustomXenogerm? Template { get; }

	ExportedTemplate? Exported { get; }

	CustomXenotype? CustomXenotype { get; }

	XenotypeDef? XenotypeDef { get; }
}

internal static class GeneSourceKeys
{
	private const string LocalPrefix = "local:";
	private const string GlobalPrefix = "global:";
	private const string CustomFilePrefix = "custom:file:";
	private const string CustomNamePrefix = "custom:name:";
	private const string SaveCustomPrefix = "saved:";
	private const string DefPrefix = "def:";

	public static string LocalTemplate(string? name)
	{
		return LocalPrefix + (name ?? string.Empty);
	}

	public static string GlobalTemplate(ExportedTemplate dto)
	{
		string id = dto?.id?.Trim() ?? string.Empty;
		if (id.Length > 0)
		{
			return GlobalPrefix + id;
		}
		// 兜底：旧数据理论上已在设置读档时补齐 id；缺失时退回内容键保证可用。
		return GlobalPrefix + TemplateLibrary.CanonicalTemplateKey(dto);
	}

	public static string CustomXenotype(CustomXenotype custom)
	{
		if (!custom.fileName.NullOrEmpty())
		{
			return CustomFilePrefix + custom.fileName;
		}
		return CustomNamePrefix + (custom.name ?? string.Empty);
	}

	public static string CustomXenotypeFile(string fileName)
	{
		return CustomFilePrefix + fileName;
	}

	/// <summary>当前存档列表条目的稳定键，前缀与磁盘 .xtp 条目区分，避免同一条目在两侧出现时键冲突。</summary>
	public static string SaveCustomXenotype(CustomXenotype custom)
	{
		if (!custom.name.NullOrEmpty())
		{
			return SaveCustomPrefix + "name:" + custom.name;
		}
		if (!custom.fileName.NullOrEmpty())
		{
			return SaveCustomPrefix + "file:" + custom.fileName;
		}
		return SaveCustomPrefix + "?";
	}

	public static string XenotypeDef(XenotypeDef def)
	{
		return DefPrefix + def.defName;
	}
}

internal sealed class LocalTemplateSource : IGeneSource
{
	private readonly CustomXenogerm template;

	public LocalTemplateSource(CustomXenogerm template)
	{
		this.template = template;
	}

	public GeneSourceKind Kind => GeneSourceKind.LocalTemplate;

	public string StableKey => GeneSourceKeys.LocalTemplate(Name);

	public string Name => template.name ?? string.Empty;

	public Texture2D? Icon => IconDef?.Icon;

	public XenotypeIconDef? IconDef => template.iconDef ?? XenotypeIconDefOf.Basic;

	public MatchMode DefaultMatchMode => MatchMode.PackStrict;

	public bool CanRename => true;

	public bool CanDelete => true;

	public bool CanExportToGlobal => true;

	public bool CanConvertToXenotype => true;

	public bool CanSaveAsTemplate => false;

	public CustomXenogerm? Template => template;

	public ExportedTemplate? Exported => null;

	public CustomXenotype? CustomXenotype => null;

	public XenotypeDef? XenotypeDef => null;
}

internal sealed class GlobalTemplateSource : IGeneSource
{
	private readonly ExportedTemplate dto;

	private readonly XenotypeIconDef iconDef;

	public GlobalTemplateSource(ExportedTemplate dto)
	{
		this.dto = dto;
		iconDef = string.IsNullOrEmpty(dto.iconDefName)
			? XenotypeIconDefOf.Basic
			: DefDatabase<XenotypeIconDef>.GetNamedSilentFail(dto.iconDefName) ?? XenotypeIconDefOf.Basic;
	}

	public GeneSourceKind Kind => GeneSourceKind.GlobalTemplate;

	public string StableKey => GeneSourceKeys.GlobalTemplate(dto);

	public string Name => dto.name ?? string.Empty;

	public Texture2D? Icon => iconDef.Icon;

	public XenotypeIconDef? IconDef => iconDef;

	public MatchMode DefaultMatchMode => MatchMode.PackStrict;

	public bool CanRename => true;

	public bool CanDelete => true;

	public bool CanExportToGlobal => false;

	public bool CanConvertToXenotype => true;

	public bool CanSaveAsTemplate => false;

	public CustomXenogerm? Template => null;

	public ExportedTemplate? Exported => dto;

	public CustomXenotype? CustomXenotype => null;

	public XenotypeDef? XenotypeDef => null;
}

internal sealed class CustomXenotypeSource : IGeneSource
{
	public readonly CustomXenotype Custom;

	/// <summary>true = 来自当前存档 customXenotypeDatabase（只读）；false = 来自磁盘 .xtp 文件。</summary>
	public readonly bool IsFromSaveDatabase;

	public CustomXenotypeSource(CustomXenotype custom, bool isFromSaveDatabase)
	{
		Custom = custom;
		IsFromSaveDatabase = isFromSaveDatabase;
	}

	public GeneSourceKind Kind => IsFromSaveDatabase ? GeneSourceKind.SaveCustomXenotype : GeneSourceKind.CustomXenotype;

	public string StableKey => IsFromSaveDatabase ? GeneSourceKeys.SaveCustomXenotype(Custom) : GeneSourceKeys.CustomXenotype(Custom);

	public string Name
	{
		get
		{
			if (!Custom.name.NullOrEmpty())
			{
				return Custom.name;
			}
			if (!Custom.fileName.NullOrEmpty())
			{
				return Custom.fileName;
			}
			return "?";
		}
	}

	public Texture2D? Icon => IconDef?.Icon;

	public XenotypeIconDef? IconDef => Custom.IconDef;

	public MatchMode DefaultMatchMode => MatchMode.GeneCoverage;

	// 存档列表（customXenotypeDatabase）中的条目在原版语义下是游戏内快照，本模组按只读处理：
	// 只有磁盘 .xtp 文件来源才允许重命名或删除文件。
	public bool CanRename => !IsFromSaveDatabase;

	public bool CanDelete => !IsFromSaveDatabase;

	public bool CanExportToGlobal => false;

	public bool CanConvertToXenotype => false;

	public bool CanSaveAsTemplate => true;

	public CustomXenogerm? Template => null;

	public ExportedTemplate? Exported => null;

	public CustomXenotype? CustomXenotype => Custom;

	public XenotypeDef? XenotypeDef => null;

	public string OriginTooltipKey => IsFromSaveDatabase ? "Asq_Source_OriginSaveOnly" : "Asq_Source_OriginFileOnly";
}

internal sealed class XenotypeDefSource : IGeneSource
{
	private readonly XenotypeDef def;

	public XenotypeDefSource(XenotypeDef def)
	{
		this.def = def;
	}

	public GeneSourceKind Kind => GeneSourceKind.XenotypeDef;

	public string StableKey => GeneSourceKeys.XenotypeDef(def);

	public string Name => def.label.NullOrEmpty() ? def.defName : def.LabelCap.ToString();

	public Texture2D? Icon => def.Icon;

	public XenotypeIconDef? IconDef => null;

	public MatchMode DefaultMatchMode => MatchMode.GeneCoverage;

	public bool CanRename => false;

	public bool CanDelete => false;

	public bool CanExportToGlobal => false;

	public bool CanConvertToXenotype => false;

	public bool CanSaveAsTemplate => false;

	public CustomXenogerm? Template => null;

	public ExportedTemplate? Exported => null;

	public CustomXenotype? CustomXenotype => null;

	public XenotypeDef? XenotypeDef => def;

	/// <summary>原版/官方 DLC 显示“原版”，其他 Mod 显示 Mod 名。</summary>
	public string EntryTag
	{
		get
		{
			ModContentPack? mod = def.modContentPack;
			if (mod == null || mod.IsOfficialMod)
			{
				return "Asq_Source_EntryVanillaTag".Translate();
			}
			string name = mod.Name;
			if (!name.NullOrEmpty())
			{
				return name;
			}
			return mod.PackageId;
		}
	}
}

/// <summary>构建选择窗口的全部来源条目（只读快照，每次 RebuildEntries 重建）。</summary>
internal static class GeneSourceCatalog
{
	private const int LogKeyLocalTemplatesFailed = 0x4A1B5601;
	private const int LogKeyGlobalTemplatesFailed = 0x4A1B5602;
	private const int LogKeyCustomXenotypesFailed = 0x4A1B5603;
	private const int LogKeyXenotypeDefsFailed = 0x4A1B5604;
	private const int LogKeySaveCustomXenotypesFailed = 0x4A1B5605;

	public static List<XenogermTemplateEntry> BuildAllEntries()
	{
		List<XenogermTemplateEntry> entries = new List<XenogermTemplateEntry>();
		foreach (IGeneSource source in BuildAllSources())
		{
			XenogermTemplateEntry? entry = TemplateLibrary.CreateEntry(source);
			if (entry != null)
			{
				entries.Add(entry);
			}
		}
		return entries;
	}

	public static List<IGeneSource> BuildAllSources()
	{
		List<IGeneSource> sources = new List<IGeneSource>();
		AddLocalTemplates(sources);
		AddGlobalTemplates(sources);
		AddSaveCustomXenotypes(sources);
		AddCustomXenotypeFiles(sources);
		AddXenotypeDefs(sources);
		return sources;
	}

	private static void AddLocalTemplates(List<IGeneSource> sources)
	{
		try
		{
			List<CustomXenogerm> templates = Find.CustomXenogermDatabase.CustomXenogermsForReading;
			// 倒序遍历：CustomXenogermDatabase.Add 追加到列表末尾，倒序让最新保存的模板排在最前。
			for (int i = templates.Count - 1; i >= 0; i--)
			{
				CustomXenogerm? template = templates[i];
				if (template != null)
				{
					sources.Add(new LocalTemplateSource(template));
				}
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取本存档模板失败：\n" + ex, LogKeyLocalTemplatesFailed);
		}
	}

	private static void AddGlobalTemplates(List<IGeneSource> sources)
	{
		try
		{
			List<ExportedTemplate>? list = AsqGeneAssemblerPreviewSettings.globalTemplates;
			if (list == null)
			{
				return;
			}
			// 倒序遍历：导出的全局模板依次追加在末尾，倒序让最新导出的排在最前。
			for (int i = list.Count - 1; i >= 0; i--)
			{
				ExportedTemplate? dto = list[i];
				if (dto?.geneSets != null && TemplateLibrary.CanonicalTemplateKey(dto).Length > 0)
				{
					sources.Add(new GlobalTemplateSource(dto));
				}
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取全局模板失败：\n" + ex, LogKeyGlobalTemplatesFailed);
		}
	}

	/// <summary>
	/// 当前存档 customXenotypeDatabase.customXenotypes：作为独立来源分区列出（只读），
	/// 不与磁盘 .xtp 文件按名字或文件名合并去重，避免同名但基因不同的异种型被误判为同一条目。
	/// </summary>
	private static void AddSaveCustomXenotypes(List<IGeneSource> sources)
	{
		try
		{
			List<CustomXenotype>? saveList = Current.Game?.customXenotypeDatabase?.customXenotypes;
			if (saveList == null)
			{
				return;
			}
			List<CustomXenotypeSource> list = new List<CustomXenotypeSource>();
			for (int i = 0; i < saveList.Count; i++)
			{
				CustomXenotype? custom = saveList[i];
				if (custom != null)
				{
					list.Add(new CustomXenotypeSource(custom, isFromSaveDatabase: true));
				}
			}
			list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
			for (int i = 0; i < list.Count; i++)
			{
				sources.Add(list[i]);
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取当前存档自定义异种型列表失败：\n" + ex, LogKeySaveCustomXenotypesFailed);
		}
	}

	/// <summary>
	/// 磁盘 .xtp 文件（CharacterCardUtility.CustomXenotypesForReading）：独立来源分区列出，
	/// 不与存档列表合并；仅按文件名去掉同一文件的重复加载，不按名字去重。
	/// </summary>
	private static void AddCustomXenotypeFiles(List<IGeneSource> sources)
	{
		try
		{
			List<CustomXenotype>? disk = CharacterCardUtility.CustomXenotypesForReading;
			if (disk == null)
			{
				return;
			}
			List<CustomXenotypeSource> list = new List<CustomXenotypeSource>();
			HashSet<string> seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			for (int i = 0; i < disk.Count; i++)
			{
				CustomXenotype? custom = disk[i];
				if (custom == null)
				{
					continue;
				}
				if (!custom.fileName.NullOrEmpty() && !seenFiles.Add(custom.fileName))
				{
					continue;
				}
				list.Add(new CustomXenotypeSource(custom, isFromSaveDatabase: false));
			}
			list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
			for (int i = 0; i < list.Count; i++)
			{
				sources.Add(list[i]);
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取磁盘自定义异种型文件失败：\n" + ex, LogKeyCustomXenotypesFailed);
		}
	}

	private static void AddXenotypeDefs(List<IGeneSource> sources)
	{
		try
		{
			List<XenotypeDef> defs = DefDatabase<XenotypeDef>.AllDefsListForReading
				.Where(d => d != null && ((d.genes != null && d.genes.Any(g => g != null)) || XenotypeDefMissingGenes.HasMissing(d.genes)))
				.OrderByDescending(d => d.displayPriority)
				.ThenBy(d => d.label.NullOrEmpty() ? d.defName : d.label, StringComparer.OrdinalIgnoreCase)
				.ToList();
			for (int i = 0; i < defs.Count; i++)
			{
				sources.Add(new XenotypeDefSource(defs[i]));
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取异种型定义失败：\n" + ex, LogKeyXenotypeDefsFailed);
		}
	}

	/// <summary>条目行副标题里的来源短标签：自定义 / 原版 / Mod 名 / 全局。</summary>
	public static string GetEntryTag(IGeneSource source)
	{
		switch (source.Kind)
		{
			case GeneSourceKind.CustomXenotype:
			case GeneSourceKind.SaveCustomXenotype:
				return "Asq_Source_EntryCustomTag".Translate();
			case GeneSourceKind.XenotypeDef:
				return source is XenotypeDefSource defSource
					? defSource.EntryTag
					: "Asq_Source_EntryVanillaTag".Translate();
			case GeneSourceKind.GlobalTemplate:
				return "Asq_Template_GlobalTag".Translate();
			default:
				return "Asq_Source_KindLocalTemplate".Translate();
		}
	}

	/// <summary>搜索用：来源种类的中文/英文名称（随语言本地化）。</summary>
	public static string GetKindLabel(IGeneSource source)
	{
		return source.Kind switch
		{
			GeneSourceKind.LocalTemplate => "Asq_Source_KindLocalTemplate".Translate(),
			GeneSourceKind.GlobalTemplate => "Asq_Source_KindGlobalTemplate".Translate(),
			GeneSourceKind.SaveCustomXenotype => "Asq_Source_KindSaveCustomXenotype".Translate(),
			GeneSourceKind.CustomXenotype => "Asq_Source_KindCustomXenotype".Translate(),
			_ => "Asq_Source_KindXenotypeDef".Translate()
		};
	}
}