using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// Humanoid Alien Races（HAR）可选兼容层：全部通过反射探测，不引用 AlienRace.dll。
/// 未安装 HAR 或探测失败时，所有接口都退化为“无 HAR 的原版语义”，绝不抛出异常给调用方。
/// 约定：
/// 1) 只读取真实 Pawn 的状态；所有写入都发生在传入的影子 Pawn 上。
/// 2) 可能触发随机数（通道 / 变体）的兼容调用由调用方放进 Rand.PushState 作用域；
///    本类里的复制与通道同步只写字段、不调用会惰性随机初始化的 getter。
/// 3) 反射探测的每个类型 / 成员都带功能归属与期望形状；HAR 版本变更导致缺失或类型不匹配时，
///    由 HarCompat.Diagnostics.cs 汇总一份包含实际成员清单的详细日志（见 ResolveMembers）。
/// </summary>
internal static partial class HarCompat
{
	private const string AlienThingDefTypeName = "AlienRace.ThingDef_AlienRace";

	private const string AlienPartGeneratorTypeName = "AlienRace.AlienPartGenerator";

	private const string AlienCompTypeName = "AlienRace.AlienPartGenerator+AlienComp";

	private const string BodyAddonGeneTypeName = "AlienRace.Utilities+BodyAddonGene";

	private const string AlienBackstoryDefTypeName = "AlienRace.AlienBackstoryDef";

	private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

	private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;

	private static readonly object SyncRoot = new();

	private static readonly Dictionary<ThingDef, HarRaceProfile?> ProfileCache = new();

	// (种族, 基因, 是否异种) → 是否允许。判定逻辑在本类内复刻（不调用 HAR 的 CanHaveGene，避免被其它 Mod 补丁附加副作用），
	// 并按三元组记忆化；每种族的限制列表、每个基因的 exclusionTags 都只通过反射读取 / 复制一次。
	private static readonly Dictionary<(ThingDef Race, GeneDef Gene, bool Xenogene), bool> CanHaveGeneCache = new();

	private static readonly Dictionary<ThingDef, HarGeneGateProfile?> GateProfileCache = new();

	private static readonly Dictionary<GeneDef, string[]> GeneExclusionTagCache = new();

	private static bool resolved;

	private static bool available;

	// ---- ThingDef_AlienRace / AlienSettings / AlienPartGenerator / StyleSettings / RaceRestriction ----

	private static FieldInfo? alienRaceField;

	private static FieldInfo? generalSettingsField;

	private static FieldInfo? styleSettingsField;

	private static FieldInfo? raceRestrictionField;

	private static FieldInfo? alienPartGeneratorField;

	private static PropertyInfo? headTypesProperty;

	private static FieldInfo? bodyTypesField;

	private static FieldInfo? defaultMaleBodyTypeField;

	private static FieldInfo? defaultFemaleBodyTypeField;

	private static MethodInfo? isValidStyleMethod;

	// ---- HAR 基因门禁数据（复刻 RaceRestrictionSettings.CanHaveGene 的字段，不调用 HAR 方法） ----

	private static Type? alienThingDefType;

	private static Type? raceRestrictionType;

	private static FieldInfo? chemicalSettingsField;

	private static FieldInfo? chemicalSettingChemicalField;

	private static FieldInfo? chemicalSettingIngestibleField;

	private static FieldInfo? geneRestrictedField;

	private static FieldInfo? geneRestrictedXenoField;

	private static FieldInfo? geneRestrictedEndoField;

	private static FieldInfo? randomBodyTypeBackstoriesField;

	// ---- AlienComp（渲染状态：颜色通道 / 变体 / 体饰） ----

	private static Type? alienCompType;

	private static FieldInfo? colorChannelsField;

	private static FieldInfo? colorChannelLinksField;

	private static PropertyInfo? colorChannelsProperty;

	private static Type? colorChannelsDictionaryType;

	private static Type? colorTupleType;

	private static FieldInfo? tupleFirstField;

	private static FieldInfo? tupleSecondField;

	private static FieldInfo? addonVariantsField;

	private static FieldInfo? addonColorsField;

	private static FieldInfo? bodyVariantField;

	private static FieldInfo? bodyMaskVariantField;

	private static FieldInfo? headVariantField;

	private static FieldInfo? headMaskVariantField;

	private static Type? bodyAddonGeneType;

	private static void EnsureResolved()
	{
		if (resolved)
		{
			return;
		}
		lock (SyncRoot)
		{
			if (resolved)
			{
				return;
			}
			try
			{
				ResolveMembers();
				resolved = true;
			}
			catch (Exception ex)
			{
				// 失败不置 resolved：下次调用重试（日志由 ErrorOnce 去重）。
				available = false;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] HAR 兼容初始化失败（阶段：ResolveMembers；HAR 程序集：" + DescribeHarAssembly(FindHarAssembly()) + "），按未安装 HAR 处理：\n" + ex, 0x5A170100);
			}
		}
	}

	private static void ResetMembers()
	{
		alienRaceField = null;
		generalSettingsField = null;
		styleSettingsField = null;
		raceRestrictionField = null;
		alienPartGeneratorField = null;
		headTypesProperty = null;
		bodyTypesField = null;
		defaultMaleBodyTypeField = null;
		defaultFemaleBodyTypeField = null;
		isValidStyleMethod = null;
		alienThingDefType = null;
		raceRestrictionType = null;
		chemicalSettingsField = null;
		chemicalSettingChemicalField = null;
		chemicalSettingIngestibleField = null;
		geneRestrictedField = null;
		geneRestrictedXenoField = null;
		geneRestrictedEndoField = null;
		CanHaveGeneCache.Clear();
		GateProfileCache.Clear();
		GeneExclusionTagCache.Clear();
		randomBodyTypeBackstoriesField = null;
		alienCompType = null;
		colorChannelsField = null;
		colorChannelLinksField = null;
		colorChannelsProperty = null;
		colorChannelsDictionaryType = null;
		colorTupleType = null;
		tupleFirstField = null;
		tupleSecondField = null;
		addonVariantsField = null;
		addonColorsField = null;
		bodyVariantField = null;
		bodyMaskVariantField = null;
		headVariantField = null;
		headMaskVariantField = null;
		bodyAddonGeneType = null;
	}

	private static void ResolveMembers()
	{
		ResetMembers();
		available = false;

		Assembly? harAssembly = FindHarAssembly();
		Type? alienType = AccessTools.TypeByName(AlienThingDefTypeName);
		if (alienType != null)
		{
			harAssembly ??= alienType.Assembly;
		}
		else if (harAssembly == null)
		{
			// 未安装 HAR：保持静默，所有接口按原版语义退化。
			return;
		}

		HarDiagnosticReport report = new();
		if (alienType == null)
		{
			report.Issue(FeatureAppearanceChain, ImpactAppearanceChain,
				$"类型 {AlienThingDefTypeName} 未找到（HAR 程序集已加载，可能已改名或移动命名空间）");
			report.DumpHarAssembly(harAssembly);
			PublishDiagnosticReport(report, harAssembly);
			return;
		}
		report.Pass();
		alienThingDefType = alienType;

		alienRaceField = ProbeField(alienType, "alienRace", PublicInstance, null, FeatureAppearanceChain, ImpactAppearanceChain, report);
		Type? alienSettingsType = alienRaceField?.FieldType;
		if (alienSettingsType != null)
		{
			generalSettingsField = ProbeField(alienSettingsType, "generalSettings", PublicInstance, null, FeatureAppearanceChain, ImpactAppearanceChain, report);
			styleSettingsField = ProbeField(alienSettingsType, "styleSettings", PublicInstance, null, FeatureStyle, ImpactStyle, report);
			raceRestrictionField = ProbeField(alienSettingsType, "raceRestriction", PublicInstance, null, FeatureGeneGate, ImpactGeneGate, report);

			// styleSettings 期望 Dictionary<Type, StyleSettings>，样式设置类型上提供 IsValidStyle(StyleItemDef, Pawn, bool) : bool。
			if (styleSettingsField != null)
			{
				Type styleSettingsFieldType = styleSettingsField.FieldType;
				Type[] styleDictArgs = styleSettingsFieldType.IsGenericType ? styleSettingsFieldType.GetGenericArguments() : Array.Empty<Type>();
				if (!typeof(IDictionary).IsAssignableFrom(styleSettingsFieldType) || styleDictArgs.Length != 2 || styleDictArgs[0] != typeof(Type))
				{
					report.Issue(FeatureStyle, ImpactStyle,
						$"字段 {alienSettingsType.FullName}.styleSettings 类型不匹配：期望 Dictionary<Type, StyleSettings>（键为 Type），实际 {DescribeType(styleSettingsFieldType)}");
					styleSettingsField = null;
				}
				else
				{
					Type styleSettingType = styleDictArgs[1];
					isValidStyleMethod = ProbeMethod(styleSettingType, "IsValidStyle", new[] { typeof(StyleItemDef), typeof(Pawn), typeof(bool) }, typeof(bool), FeatureStyle, ImpactStyle, report);
				}
			}
		}

		Type? generalType = generalSettingsField?.FieldType;
		if (generalType != null)
		{
			chemicalSettingsField = ProbeField(generalType, "chemicalSettings", PublicInstance, null, FeatureGeneGate, ImpactGeneGate, report);
			if (chemicalSettingsField != null)
			{
				Type chemicalListType = chemicalSettingsField.FieldType;
				Type[] chemicalArgs = chemicalListType.IsGenericType ? chemicalListType.GetGenericArguments() : Array.Empty<Type>();
				if (!typeof(IEnumerable).IsAssignableFrom(chemicalListType) || chemicalArgs.Length != 1)
				{
					report.Issue(FeatureGeneGate, ImpactGeneGate,
						$"字段 {generalType.FullName}.chemicalSettings 类型不匹配：期望 List<ChemicalSettings>，实际 {DescribeType(chemicalListType)}");
					chemicalSettingsField = null;
				}
				else
				{
					chemicalSettingChemicalField = ProbeField(chemicalArgs[0], "chemical", PublicInstance, typeof(ChemicalDef), FeatureGeneGate, ImpactGeneGate, report);
					chemicalSettingIngestibleField = ProbeField(chemicalArgs[0], "ingestible", PublicInstance, typeof(bool), FeatureGeneGate, ImpactGeneGate, report);
				}
			}
		}

		Type? partGeneratorType = null;
		alienPartGeneratorField = ProbeField(generalType, "alienPartGenerator", PublicInstance, null, FeatureAppearanceChain, ImpactAppearanceChain, report);
		if (alienPartGeneratorField != null)
		{
			partGeneratorType = alienPartGeneratorField.FieldType;
			headTypesProperty = ProbeProperty(partGeneratorType, "HeadTypes", PublicInstance, typeof(IEnumerable<HeadTypeDef>), FeatureHeadPool, ImpactHeadPool, report);
			bodyTypesField = ProbeField(partGeneratorType, "bodyTypes", PublicInstance, typeof(List<BodyTypeDef>), FeatureBodyPool, ImpactBodyPool, report);
			defaultMaleBodyTypeField = ProbeField(partGeneratorType, "defaultMaleBodyType", PublicInstance, typeof(BodyTypeDef), FeatureBodyPool, ImpactBodyPool, report);
			defaultFemaleBodyTypeField = ProbeField(partGeneratorType, "defaultFemaleBodyType", PublicInstance, typeof(BodyTypeDef), FeatureBodyPool, ImpactBodyPool, report);
		}

		raceRestrictionType = raceRestrictionField?.FieldType;
		if (raceRestrictionType != null)
		{
			ProbeGateFields(raceRestrictionType, report);
		}

		// 背景检查：AlienBackstoryDef.checkBodyType（静态 HashSet<BackstoryDef>）。
		Type? alienBackstoryType = AccessTools.TypeByName(AlienBackstoryDefTypeName);
		if (alienBackstoryType == null)
		{
			report.Issue(FeatureBackstory, ImpactBackstory, $"类型 {AlienBackstoryDefTypeName} 未找到");
			report.DumpHarAssembly(harAssembly);
		}
		else
		{
			report.Pass();
			randomBodyTypeBackstoriesField = ProbeField(alienBackstoryType, "checkBodyType", PublicStatic, typeof(HashSet<BackstoryDef>), FeatureBackstory, ImpactBackstory, report);
		}

		// BodyAddonGene 嵌套在静态类 AlienRace.Utilities 里：先取外层再取嵌套类型。
		Type? utilitiesType = AccessTools.TypeByName("AlienRace.Utilities");
		Type? bodyAddonType = utilitiesType?.GetNestedType("BodyAddonGene", BindingFlags.Public | BindingFlags.NonPublic);
		bodyAddonType ??= AccessTools.TypeByName(BodyAddonGeneTypeName);
		if (bodyAddonType == null)
		{
			report.Issue(FeatureBodyAddon, ImpactBodyAddon, utilitiesType != null
				? $"嵌套类型 {utilitiesType.FullName}+BodyAddonGene 未找到"
				: "类型 AlienRace.Utilities（含嵌套类型 BodyAddonGene）未找到");
			if (utilitiesType != null)
			{
				report.DumpType(utilitiesType);
			}
			else
			{
				report.DumpHarAssembly(harAssembly);
			}
		}
		else if (!typeof(DefModExtension).IsAssignableFrom(bodyAddonType))
		{
			report.Issue(FeatureBodyAddon, ImpactBodyAddon, $"类型 {bodyAddonType.FullName} 未继承 DefModExtension，无法作为基因的 modExtension 被识别");
		}
		else
		{
			report.Pass();
			bodyAddonGeneType = bodyAddonType;
		}

		// AlienComp 嵌套在 AlienPartGenerator 里：先取外层类型再取嵌套类型，避免 AccessTools 对 "+" 名称的解析差异。
		Type? partGeneratorOuter = partGeneratorType ?? AccessTools.TypeByName(AlienPartGeneratorTypeName);
		Type? alienComp = partGeneratorOuter?.GetNestedType("AlienComp", BindingFlags.Public | BindingFlags.NonPublic);
		alienComp ??= AccessTools.TypeByName(AlienCompTypeName);
		if (alienComp == null)
		{
			report.Issue(FeatureAppearanceChain, ImpactAppearanceChain, partGeneratorOuter != null
				? $"嵌套类型 {partGeneratorOuter.FullName}+AlienComp 未找到"
				: $"嵌套类型 {AlienCompTypeName} 未找到");
			if (partGeneratorOuter != null)
			{
				report.DumpType(partGeneratorOuter);
			}
			else
			{
				report.DumpHarAssembly(harAssembly);
			}
		}
		else
		{
			report.Pass();
			alienCompType = alienComp;
			ResolveAlienCompMembers(alienComp, report);
		}

		available = alienRaceField != null && alienPartGeneratorField != null && alienCompType != null;
		PublishDiagnosticReport(report, harAssembly);
	}

	/// <summary>AlienComp 的渲染状态字段：颜色通道 / 通道链接 / 体饰变体与颜色 / 头身变体。</summary>
	private static void ResolveAlienCompMembers(Type alienComp, HarDiagnosticReport report)
	{
		PropertyInfo? channelsProperty = alienComp.GetProperty("ColorChannels", PublicInstance);
		FieldInfo? channelsField = alienComp.GetField("colorChannels", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
		Type? dictType = null;
		Type? tupleType = null;
		if (channelsProperty != null && IsColorChannelDictionary(channelsProperty.PropertyType, out Type? propertyTuple))
		{
			colorChannelsProperty = channelsProperty;
			dictType = channelsProperty.PropertyType;
			tupleType = propertyTuple;
		}
		if (channelsField != null && IsColorChannelDictionary(channelsField.FieldType, out Type? fieldTuple))
		{
			colorChannelsField = channelsField;
			dictType ??= channelsField.FieldType;
			tupleType ??= fieldTuple;
		}
		if (channelsField == null)
		{
			string propertyText = channelsProperty != null ? DescribeType(channelsProperty.PropertyType) : "未找到";
			report.Issue(FeatureAlienComp, ImpactAlienComp,
				$"字段 {alienComp.FullName}.colorChannels 未找到（期望 Dictionary<string, ExposableValueTuple<Color, Color>>；属性 ColorChannels 实际类型：{propertyText}）");
			colorChannelsProperty = null;
			colorChannelsField = null;
			colorChannelsDictionaryType = null;
			colorTupleType = null;
			tupleFirstField = null;
			tupleSecondField = null;
		}
		else if (dictType == null || tupleType == null)
		{
			report.Issue(FeatureAlienComp, ImpactAlienComp,
				$"字段 {alienComp.FullName}.colorChannels 类型不匹配：期望 Dictionary<string, ExposableValueTuple<Color, Color>>（值含 public first / second : Color），实际 {DescribeType(channelsField.FieldType)}");
			colorChannelsProperty = null;
			colorChannelsField = null;
			colorChannelsDictionaryType = null;
			colorTupleType = null;
			tupleFirstField = null;
			tupleSecondField = null;
		}
		else
		{
			colorChannelsDictionaryType = dictType;
			colorTupleType = tupleType;
			tupleFirstField = ProbeField(tupleType, "first", PublicInstance, typeof(Color), FeatureAlienComp, ImpactAlienComp, report);
			tupleSecondField = ProbeField(tupleType, "second", PublicInstance, typeof(Color), FeatureAlienComp, ImpactAlienComp, report);
			if (tupleFirstField == null || tupleSecondField == null)
			{
				// 不完整的 tuple 无法安全读写，颜色通道整体停用。
				colorTupleType = null;
			}
		}

		colorChannelLinksField = ProbeField(alienComp, "colorChannelLinks", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, FeatureAlienComp, ImpactAlienComp, report);
		if (colorChannelLinksField != null)
		{
			Type linksType = colorChannelLinksField.FieldType;
			if (!typeof(IDictionary).IsAssignableFrom(linksType) || !HasParameterlessCtor(linksType))
			{
				report.Issue(FeatureAlienComp, ImpactAlienComp,
					$"字段 {alienComp.FullName}.colorChannelLinks 类型不匹配：期望可实例化的字典（如 Dictionary<string, ColorChannelLinkData>），实际 {DescribeType(linksType)}");
				colorChannelLinksField = null;
			}
		}

		addonVariantsField = ProbeListField(alienComp, "addonVariants", typeof(int), requireElementFields: false, report);
		addonColorsField = ProbeListField(alienComp, "addonColors", null, requireElementFields: true, report);
		bodyVariantField = ProbeField(alienComp, "bodyVariant", PublicInstance, typeof(int), FeatureAlienComp, ImpactAlienComp, report);
		bodyMaskVariantField = ProbeField(alienComp, "bodyMaskVariant", PublicInstance, typeof(int), FeatureAlienComp, ImpactAlienComp, report);
		headVariantField = ProbeField(alienComp, "headVariant", PublicInstance, typeof(int), FeatureAlienComp, ImpactAlienComp, report);
		headMaskVariantField = ProbeField(alienComp, "headMaskVariant", PublicInstance, typeof(int), FeatureAlienComp, ImpactAlienComp, report);
	}

	/// <summary>RaceRestrictionSettings 的实例 / 静态字段 + GeneralSettings.chemicalSettings 的字段形状。</summary>
	private static void ProbeGateFields(Type restrictionType, HarDiagnosticReport report)
	{
		ProbeField(restrictionType, "onlyHaveRaceRestrictedGenes", PublicInstance, typeof(bool), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "onlyHaveRaceRestrictedGenesXeno", PublicInstance, typeof(bool), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "onlyHaveRaceRestrictedGenesEndo", PublicInstance, typeof(bool), FeatureGeneGate, ImpactGeneGate, report);

		ProbeField(restrictionType, "whiteGeneList", PublicInstance, typeof(IEnumerable<GeneDef>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "blackGeneList", PublicInstance, typeof(IEnumerable<GeneDef>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "whiteGeneListXeno", PublicInstance, typeof(IEnumerable<GeneDef>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "blackGeneListXeno", PublicInstance, typeof(IEnumerable<GeneDef>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "whiteGeneListEndo", PublicInstance, typeof(IEnumerable<GeneDef>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "blackGeneListEndo", PublicInstance, typeof(IEnumerable<GeneDef>), FeatureGeneGate, ImpactGeneGate, report);

		ProbeField(restrictionType, "whiteGeneTags", PublicInstance, typeof(IEnumerable<string>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "blackGeneTags", PublicInstance, typeof(IEnumerable<string>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "whiteGeneTagsXeno", PublicInstance, typeof(IEnumerable<string>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "blackGeneTagsXeno", PublicInstance, typeof(IEnumerable<string>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "whiteGeneTagsEndo", PublicInstance, typeof(IEnumerable<string>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "blackGeneTagsEndo", PublicInstance, typeof(IEnumerable<string>), FeatureGeneGate, ImpactGeneGate, report);

		ProbeField(restrictionType, "blackEndoCategories", PublicInstance, typeof(IEnumerable<EndogeneCategory>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "blackEndoCategoriesXeno", PublicInstance, typeof(IEnumerable<EndogeneCategory>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "blackEndoCategoriesEndo", PublicInstance, typeof(IEnumerable<EndogeneCategory>), FeatureGeneGate, ImpactGeneGate, report);

		ProbeField(restrictionType, "geneRestricted", PublicStatic, typeof(HashSet<GeneDef>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "geneRestrictedXeno", PublicStatic, typeof(HashSet<GeneDef>), FeatureGeneGate, ImpactGeneGate, report);
		ProbeField(restrictionType, "geneRestrictedEndo", PublicStatic, typeof(HashSet<GeneDef>), FeatureGeneGate, ImpactGeneGate, report);
	}

	/// <summary>换局 / 读档 / 重载 Defs 时重置种族缓存与反射探测结果，下次调用重新探测。</summary>
	public static void ClearCaches()
	{
		lock (SyncRoot)
		{
			ProfileCache.Clear();
			ResetMembers();
			resolved = false;
			available = false;
		}
	}

	/// <summary>按种族 ThingDef 取 HAR 配置；非 HAR 种族或远未加载返回 null。</summary>
	public static HarRaceProfile? GetProfile(ThingDef? race)
	{
		if (race == null)
		{
			return null;
		}
		EnsureResolved();
		if (!available)
		{
			return null;
		}
		lock (SyncRoot)
		{
			if (ProfileCache.TryGetValue(race, out HarRaceProfile? cached))
			{
				return cached;
			}
			HarRaceProfile? profile = null;
			bool failed = false;
			try
			{
				// 非 HAR 种族（不是 ThingDef_AlienRace）直接视为无 HAR 配置，避免 FieldInfo.GetValue 抛 TargetException。
				if (alienThingDefType == null || !alienThingDefType.IsInstanceOfType(race))
				{
					ProfileCache[race] = null;
					return null;
				}
				object? settings = alienRaceField?.GetValue(race);
				if (settings != null)
				{
					object? general = generalSettingsField?.GetValue(settings);
					object? partGenerator = general != null ? alienPartGeneratorField?.GetValue(general) : null;
					if (partGenerator != null)
					{
						object? styleSettings = styleSettingsField?.GetValue(settings);
						profile = new HarRaceProfile(partGenerator, styleSettings);
					}
				}
			}
			catch (Exception ex)
			{
				failed = true;
				profile = null;
				Log.ErrorOnce($"[AsqGeneAssemblerPreview] 读取 HAR 种族配置失败（种族={race.defName}，ThingDef 类型={race.GetType().FullName}；成员：{DescribeMemberPath(alienRaceField)} → {DescribeMemberPath(generalSettingsField)} → {DescribeMemberPath(alienPartGeneratorField)}），按原版处理：\n{ex}", 0x5A170102);
			}
			// 异常结果不写缓存，避免一次瞬时错误把该种族永久降级。
			if (!failed)
			{
				ProfileCache[race] = profile;
			}
			return profile;
		}
	}

	/// <summary>基因是否带 HAR 的 BodyAddonGene（把体饰挂到基因上的 modExtension）。</summary>
	public static bool HasBodyAddonExtension(GeneDef? def)
	{
		if (def == null)
		{
			return false;
		}
		EnsureResolved();
		if (bodyAddonGeneType == null)
		{
			return false;
		}
		List<DefModExtension>? extensions = def.modExtensions;
		if (extensions == null)
		{
			return false;
		}
		for (int i = 0; i < extensions.Count; i++)
		{
			DefModExtension extension = extensions[i];
			if (extension != null && bodyAddonGeneType.IsInstanceOfType(extension))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// 镜像 HAR 对 Pawn_GeneTracker.AddGene 的前缀门禁（RaceRestrictionSettings.CanHaveGene）。
	/// 不调用 HAR 的 CanHaveGene 方法本体（其它 Mod 可能给它打补丁附加副作用），而是通过反射读取 HAR 的数据字段，
	/// 在本类复刻判定：全局集合 geneRestricted / geneRestrictedXeno / geneRestrictedEndo，以及种族 raceRestriction 的
	/// 白名单 / 黑名单 / 白色标签前缀 / 黑色标签前缀 / 内源类别与 generalSettings.CanUseChemical 的化学限制。
	/// 性能：结果按 (种族, 基因, 是否异种) 记忆化；每种族的限制列表与每个基因的 exclusionTags 只反射读取 / 复制一次，
	/// 前缀匹配改为数组循环（无 LINQ 与委托分配）。
	/// </summary>
	public static bool CanHaveGene(ThingDef? race, GeneDef? gene, bool xenogene)
	{
		if (race == null || gene == null)
		{
			return true;
		}
		EnsureResolved();
		if (!available || raceRestrictionField == null)
		{
			return true;
		}
		(ThingDef Race, GeneDef Gene, bool Xenogene) key = (race, gene, xenogene);
		lock (SyncRoot)
		{
			if (CanHaveGeneCache.TryGetValue(key, out bool cached))
			{
				return cached;
			}
		}
		if (!TryGetGateProfile(race, out HarGeneGateProfile? profile))
		{
			// 读取 HAR 数据失败：不缓存、按允许处理（与其它兼容入口的降级约定一致）。
			return true;
		}
		bool result = EvaluateCanHaveGene(gene, xenogene, profile);
		lock (SyncRoot)
		{
			CanHaveGeneCache[key] = result;
		}
		return result;
	}

	/// <summary>
	/// 取种族的基因限制数据（按 ThingDef 缓存）。返回值：false 表示读取失败（调用方应降级为允许）；
	/// profile 为 null 表示该种族没有 raceRestriction（非 ThingDef_AlienRace），与 HAR 一致：
	/// 此时仍会检查全局 geneRestricted* 集合，但种族级白名单必然不命中。
	/// </summary>
	private static bool TryGetGateProfile(ThingDef race, out HarGeneGateProfile? profile)
	{
		lock (SyncRoot)
		{
			if (GateProfileCache.TryGetValue(race, out profile))
			{
				return true;
			}
		}
		profile = null;
		if (alienThingDefType == null || !alienThingDefType.IsInstanceOfType(race))
		{
			lock (SyncRoot)
			{
				GateProfileCache[race] = null;
			}
			return true;
		}
		bool ok = true;
		try
		{
			object? alienRace = alienRaceField?.GetValue(race);
			object? restriction = alienRace != null ? raceRestrictionField?.GetValue(alienRace) : null;
			if (restriction != null)
			{
				object? general = generalSettingsField?.GetValue(alienRace);
				profile = ReadGateProfile(restriction, general);
			}
		}
		catch (Exception ex)
		{
			ok = false;
			profile = null;
			Log.ErrorOnce($"[AsqGeneAssemblerPreview] 读取 HAR 基因限制配置失败（种族={race.defName}，限制类型={raceRestrictionType?.FullName ?? "未知"}，通用设置类型={generalSettingsField?.FieldType.FullName ?? "未知"}），按允许处理：\n{ex}", 0x5A17010C);
		}
		if (ok)
		{
			lock (SyncRoot)
			{
				GateProfileCache[race] = profile;
			}
		}
		return ok;
	}

	/// <summary>复刻 RaceRestrictionSettings.CanHaveGene 的完整判定（含 raceRestriction == null 时仍检查全局集合的行为）。</summary>
	private static bool EvaluateCanHaveGene(GeneDef gene, bool xenogene, HarGeneGateProfile? profile)
	{
		string[] geneTags = GetGeneExclusionTags(gene);
		bool flag = true;

		// 1) 全局强制限制（geneRestricted）或种族 onlyHaveRaceRestrictedGenes：必须命中白名单才能继续。
		if (StaticGeneSetContains(geneRestrictedField, gene) || (profile != null && profile.OnlyRestricted))
		{
			flag = profile != null && (profile.WhiteGeneList.Contains(gene) || AnyTagStartsWith(geneTags, profile.WhiteGeneTags));
		}

		if (xenogene)
		{
			// 2a) 异种：受控基因（geneRestrictedXeno / onlyHaveRaceRestrictedGenesXeno）必须命中异种白名单。
			if (StaticGeneSetContains(geneRestrictedXenoField, gene) || (profile != null && profile.OnlyRestrictedXeno))
			{
				flag = flag && profile != null && (profile.WhiteGeneListXeno.Contains(gene) || AnyTagStartsWith(geneTags, profile.WhiteGeneTagsXeno));
			}
			// 3a) 异种黑名单。
			if (flag && profile != null
				&& (profile.BlackGeneListXeno.Contains(gene)
					|| AnyTagStartsWith(geneTags, profile.BlackGeneTagsXeno)
					|| profile.BlackEndoCategoriesXeno.Contains(gene.endogeneCategory)))
			{
				flag = false;
			}
		}
		else
		{
			// 2b) 系谱：受控基因（geneRestrictedEndo / onlyHaveRaceRestrictedGenesEndo）必须命中系谱白名单。
			if (StaticGeneSetContains(geneRestrictedEndoField, gene) || (profile != null && profile.OnlyRestrictedEndo))
			{
				flag = flag && profile != null && (profile.WhiteGeneListEndo.Contains(gene) || AnyTagStartsWith(geneTags, profile.WhiteGeneTagsEndo));
			}
			// 3b) 系谱黑名单。
			if (flag && profile != null
				&& (profile.BlackGeneListEndo.Contains(gene)
					|| AnyTagStartsWith(geneTags, profile.BlackGeneTagsEndo)
					|| profile.BlackEndoCategoriesEndo.Contains(gene.endogeneCategory)))
			{
				flag = false;
			}
		}

		// 4) 化学限制（即 HAR GeneralSettings.CanUseChemical：存在 chemical == gene.chemical 且 ingestible == false 的条目即拒绝）。
		if (flag && gene.chemical != null && profile != null && profile.BannedChemicals.Contains(gene.chemical))
		{
			flag = false;
		}

		// 5) 通用黑名单（只在前面全部通过时才判定，与 HAR 的 if (flag) 分支一致）。
		if (flag && profile != null
			&& (profile.BlackGeneList.Contains(gene)
				|| AnyTagStartsWith(geneTags, profile.BlackGeneTags)
				|| profile.BlackEndoCategories.Contains(gene.endogeneCategory)))
		{
			flag = false;
		}
		return flag;
	}

	private static bool StaticGeneSetContains(FieldInfo? field, GeneDef gene)
	{
		if (field == null)
		{
			return false;
		}
		try
		{
			return field.GetValue(null) is HashSet<GeneDef> set && set.Contains(gene);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce($"[AsqGeneAssemblerPreview] 读取 HAR 全局基因限制集合失败（{field.DeclaringType?.FullName}.{field.Name}，实际字段类型={DescribeType(field.FieldType)}），本项按未限制处理：\n{ex}", 0x5A17010F);
			return false;
		}
	}

	/// <summary>取基因 exclusionTags 的数组副本（每个基因只读一次列表；元素为 null 时由匹配循环跳过）。</summary>
	private static string[] GetGeneExclusionTags(GeneDef gene)
	{
		lock (SyncRoot)
		{
			if (GeneExclusionTagCache.TryGetValue(gene, out string[]? cached))
			{
				return cached;
			}
		}
		List<string>? tags = gene.exclusionTags;
		string[] result = tags == null || tags.Count == 0 ? Array.Empty<string>() : tags.ToArray();
		lock (SyncRoot)
		{
			GeneExclusionTagCache[gene] = result;
		}
		return result;
	}

	/// <summary>镜像 HAR 的 exclusionTags.Any(t =&gt; tagList.Any(t.StartsWith))，纯数组循环。</summary>
	private static bool AnyTagStartsWith(string[] geneTags, string[] tagPrefixes)
	{
		if (geneTags.Length == 0 || tagPrefixes.Length == 0)
		{
			return false;
		}
		for (int i = 0; i < geneTags.Length; i++)
		{
			string? tag = geneTags[i];
			if (tag == null)
			{
				continue;
			}
			for (int j = 0; j < tagPrefixes.Length; j++)
			{
				string? prefix = tagPrefixes[j];
				if (prefix != null && tag.StartsWith(prefix))
				{
					return true;
				}
			}
		}
		return false;
	}

	/// <summary>反射读取一个种族的 RaceRestrictionSettings 与化学限制，复制为只读快照（列表内容不再触碰 HAR 对象）。</summary>
	private static HarGeneGateProfile ReadGateProfile(object restriction, object? general)
	{
		Type type = restriction.GetType();
		return new HarGeneGateProfile
		{
			OnlyRestricted = ReadBoolMember(type, restriction, "onlyHaveRaceRestrictedGenes"),
			OnlyRestrictedXeno = ReadBoolMember(type, restriction, "onlyHaveRaceRestrictedGenesXeno"),
			OnlyRestrictedEndo = ReadBoolMember(type, restriction, "onlyHaveRaceRestrictedGenesEndo"),
			WhiteGeneList = ReadGeneSetMember(type, restriction, "whiteGeneList"),
			WhiteGeneTags = ReadStringListMember(type, restriction, "whiteGeneTags"),
			BlackGeneList = ReadGeneSetMember(type, restriction, "blackGeneList"),
			BlackGeneTags = ReadStringListMember(type, restriction, "blackGeneTags"),
			BlackEndoCategories = ReadEndoCategorySetMember(type, restriction, "blackEndoCategories"),
			WhiteGeneListXeno = ReadGeneSetMember(type, restriction, "whiteGeneListXeno"),
			WhiteGeneTagsXeno = ReadStringListMember(type, restriction, "whiteGeneTagsXeno"),
			BlackGeneListXeno = ReadGeneSetMember(type, restriction, "blackGeneListXeno"),
			BlackGeneTagsXeno = ReadStringListMember(type, restriction, "blackGeneTagsXeno"),
			BlackEndoCategoriesXeno = ReadEndoCategorySetMember(type, restriction, "blackEndoCategoriesXeno"),
			WhiteGeneListEndo = ReadGeneSetMember(type, restriction, "whiteGeneListEndo"),
			WhiteGeneTagsEndo = ReadStringListMember(type, restriction, "whiteGeneTagsEndo"),
			BlackGeneListEndo = ReadGeneSetMember(type, restriction, "blackGeneListEndo"),
			BlackGeneTagsEndo = ReadStringListMember(type, restriction, "blackGeneTagsEndo"),
			BlackEndoCategoriesEndo = ReadEndoCategorySetMember(type, restriction, "blackEndoCategoriesEndo"),
			BannedChemicals = ReadBannedChemicals(general)
		};
	}

	private static bool ReadBoolMember(Type type, object obj, string fieldName)
	{
		return type.GetField(fieldName, PublicInstance)?.GetValue(obj) is bool value && value;
	}

	private static HashSet<GeneDef> ReadGeneSetMember(Type type, object obj, string fieldName)
	{
		HashSet<GeneDef> set = new();
		if (type.GetField(fieldName, PublicInstance)?.GetValue(obj) is IEnumerable list)
		{
			foreach (object? item in list)
			{
				if (item is GeneDef gene)
				{
					set.Add(gene);
				}
			}
		}
		return set;
	}

	private static string[] ReadStringListMember(Type type, object obj, string fieldName)
	{
		if (type.GetField(fieldName, PublicInstance)?.GetValue(obj) is not IEnumerable list)
		{
			return Array.Empty<string>();
		}
		List<string> tags = new();
		foreach (object? item in list)
		{
			if (item is string tag)
			{
				tags.Add(tag);
			}
		}
		return tags.Count == 0 ? Array.Empty<string>() : tags.ToArray();
	}

	private static HashSet<EndogeneCategory> ReadEndoCategorySetMember(Type type, object obj, string fieldName)
	{
		HashSet<EndogeneCategory> set = new();
		if (type.GetField(fieldName, PublicInstance)?.GetValue(obj) is IEnumerable list)
		{
			foreach (object? item in list)
			{
				if (item is EndogeneCategory category)
				{
					set.Add(category);
				}
			}
		}
		return set;
	}

	/// <summary>复刻 GeneralSettings.CanUseChemical：列出所有 ingestible == false 的 chemical。</summary>
	private static HashSet<ChemicalDef> ReadBannedChemicals(object? general)
	{
		HashSet<ChemicalDef> banned = new();
		if (general == null || chemicalSettingsField == null)
		{
			return banned;
		}
		if (chemicalSettingsField.GetValue(general) is not IEnumerable settings)
		{
			return banned;
		}
		foreach (object? entry in settings)
		{
			if (entry == null)
			{
				continue;
			}
			if (chemicalSettingChemicalField?.GetValue(entry) is ChemicalDef chemical
				&& chemicalSettingIngestibleField?.GetValue(entry) is bool ingestible
				&& !ingestible)
			{
				banned.Add(chemical);
			}
		}
		return banned;
	}

	/// <summary>一个种族的基因限制只读快照（从 HAR 的 RaceRestrictionSettings / GeneralSettings 复制而来）。</summary>
	private sealed class HarGeneGateProfile
	{
		public bool OnlyRestricted;

		public bool OnlyRestrictedXeno;

		public bool OnlyRestrictedEndo;

		public HashSet<GeneDef> WhiteGeneList = new();

		public string[] WhiteGeneTags = Array.Empty<string>();

		public HashSet<GeneDef> BlackGeneList = new();

		public string[] BlackGeneTags = Array.Empty<string>();

		public HashSet<EndogeneCategory> BlackEndoCategories = new();

		public HashSet<GeneDef> WhiteGeneListXeno = new();

		public string[] WhiteGeneTagsXeno = Array.Empty<string>();

		public HashSet<GeneDef> BlackGeneListXeno = new();

		public string[] BlackGeneTagsXeno = Array.Empty<string>();

		public HashSet<EndogeneCategory> BlackEndoCategoriesXeno = new();

		public HashSet<GeneDef> WhiteGeneListEndo = new();

		public string[] WhiteGeneTagsEndo = Array.Empty<string>();

		public HashSet<GeneDef> BlackGeneListEndo = new();

		public string[] BlackGeneTagsEndo = Array.Empty<string>();

		public HashSet<EndogeneCategory> BlackEndoCategoriesEndo = new();

		public HashSet<ChemicalDef> BannedChemicals = new();
	}

	/// <summary>童年 / 成年背景是否在 HAR 的 checkBodyType 列表中（HAR 会对这类角色随机重选体型）。</summary>
	public static bool ForcesRandomBodyType(Pawn? pawn)
	{
		if (pawn?.story == null)
		{
			return false;
		}
		EnsureResolved();
		if (randomBodyTypeBackstoriesField == null)
		{
			return false;
		}
		// 近似口径（HAR 1.7）：HAR 只检查成年槽位 GetBackstory(BackstorySlot.Adulthood)。
		try
		{
			if (randomBodyTypeBackstoriesField.GetValue(null) is not HashSet<BackstoryDef> set)
			{
				return false;
			}
			BackstoryDef? adulthood = pawn.story.Adulthood;
			return adulthood != null && set.Contains(adulthood);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce($"[AsqGeneAssemblerPreview] 读取 HAR checkBodyType 背景列表失败（{DescribeMemberPath(randomBodyTypeBackstoriesField)}），按不强制随机处理：\n{ex}", 0x5A17010A);
			return false;
		}
	}

	/// <summary>
	/// 把真实 Pawn 的 HAR 渲染状态复制到影子 Pawn（颜色通道 / 通道链接 / 头身变体 / 体饰变体与颜色）。
	/// 直写字段，不调用 CopyAlienData（它会触发源 Pawn 的 EnsureGraphicsInitialized），也不触发影子的随机 getter。
	/// 必须在 Rand.PushState 作用域内调用（当前实现不抽随机数，但保留约定以防 HAR 后续版本在字段初始化时抽随机）。
	/// </summary>
	public static void CopyAlienState(Pawn? source, Pawn? shadow)
	{
		if (source == null || shadow == null)
		{
			return;
		}
		EnsureResolved();
		if (!available || alienCompType == null)
		{
			return;
		}
		try
		{
			object? srcComp = FindAlienComp(source);
			object? dstComp = FindAlienComp(shadow);
			if (srcComp == null || dstComp == null)
			{
				return;
			}
			CopyColorChannels(srcComp, dstComp);
			CopyColorChannelLinks(srcComp, dstComp);
			CopyListField(addonVariantsField, srcComp, dstComp, cloneElements: false);
			CopyListField(addonColorsField, srcComp, dstComp, cloneElements: true);
			CopyIntField(bodyVariantField, srcComp, dstComp);
			CopyIntField(bodyMaskVariantField, srcComp, dstComp);
			CopyIntField(headVariantField, srcComp, dstComp);
			CopyIntField(headMaskVariantField, srcComp, dstComp);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce($"[AsqGeneAssemblerPreview] 复制 HAR 影子角色渲染状态失败（源={source.def?.defName}，影子={shadow.def?.defName}，AlienComp 类型={alienCompType?.FullName}；影子可能显示随机外观）：\n{ex}", 0x5A170104);
		}
	}

	/// <summary>
	/// 把模拟后外观的发色 / 肤色同步到影子的 HAR 颜色通道（与 HAR AlienComp.UpdateColors 在真实角色上覆盖的
	/// hair / skin / skinBase 三个通道同口径）。只改通道 first，不触发通道链接重算与随机数。
	/// 必须在 ApplyAppearance 之后、CopyAlienState 之后调用。
	/// </summary>
	public static void SyncAlienChannels(Pawn? shadow, PreviewAppearanceSpec? spec)
	{
		if (shadow == null || spec == null)
		{
			return;
		}
		EnsureResolved();
		if (!available || colorChannelsField == null || colorChannelsDictionaryType == null || colorTupleType == null)
		{
			return;
		}
		try
		{
			object? comp = FindAlienComp(shadow);
			if (comp == null)
			{
				return;
			}
			IDictionary channels = EnsureShadowChannels(comp);
			SetChannelFirst(channels, "hair", spec.HairColor);
			SetChannelFirst(channels, "skin", ResolveShadowSkinColor(shadow, spec));
			SetChannelFirst(channels, "skinBase", spec.SkinColorBase);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce($"[AsqGeneAssemblerPreview] 同步 HAR 影子角色颜色通道失败（影子={shadow.def?.defName}，颜色字典类型={DescribeType(colorChannelsDictionaryType)}，值类型={DescribeType(colorTupleType)}）：\n{ex}", 0x5A170105);
		}
	}

	private static object? FindAlienComp(Pawn pawn)
	{
		if (alienCompType == null)
		{
			return null;
		}
		List<ThingComp>? comps = pawn.AllComps;
		if (comps == null)
		{
			return null;
		}
		for (int i = 0; i < comps.Count; i++)
		{
			ThingComp comp = comps[i];
			if (comp != null && alienCompType.IsInstanceOfType(comp))
			{
				return comp;
			}
		}
		return null;
	}

	private static void CopyColorChannels(object src, object dst)
	{
		if (colorChannelsField == null || colorChannelsDictionaryType == null || colorTupleType == null)
		{
			return;
		}
		object? srcValue = colorChannelsField.GetValue(src);
		if (srcValue is not IDictionary srcDict || srcDict.Count == 0)
		{
			return;
		}
		IDictionary clone = (IDictionary)Activator.CreateInstance(colorChannelsDictionaryType)!;
		foreach (DictionaryEntry entry in srcDict)
		{
			clone[entry.Key] = CloneTuple(entry.Value, colorTupleType, tupleFirstField, tupleSecondField);
		}
		colorChannelsField.SetValue(dst, clone);
	}

	private static void CopyColorChannelLinks(object src, object dst)
	{
		if (colorChannelLinksField == null)
		{
			return;
		}
		object? srcValue = colorChannelLinksField.GetValue(src);
		if (srcValue is IDictionary srcDict)
		{
			IDictionary clone = (IDictionary)Activator.CreateInstance(colorChannelLinksField.FieldType)!;
			foreach (DictionaryEntry entry in srcDict)
			{
				// 值的类型是 HAR 内部类且渲染阶段只读；浅拷贝条目避免和真实角色共享容器即可。
				clone[entry.Key] = entry.Value;
			}
			colorChannelLinksField.SetValue(dst, clone);
		}
		else
		{
			colorChannelLinksField.SetValue(dst, Activator.CreateInstance(colorChannelLinksField.FieldType));
		}
	}

	private static void CopyListField(FieldInfo? field, object src, object dst, bool cloneElements)
	{
		if (field == null)
		{
			return;
		}
		object? srcValue = field.GetValue(src);
		if (srcValue == null)
		{
			field.SetValue(dst, null);
			return;
		}
		if (srcValue is not IList list)
		{
			return;
		}
		IList clone = (IList)Activator.CreateInstance(field.FieldType)!;
		Type? elementType = field.FieldType.IsGenericType ? field.FieldType.GetGenericArguments()[0] : null;
		FieldInfo[]? elementFields = null;
		if (cloneElements && elementType != null)
		{
			elementFields = elementType.GetFields(PublicInstance);
		}
		for (int i = 0; i < list.Count; i++)
		{
			object? item = list[i];
			if (cloneElements && item != null && elementType != null)
			{
				object? itemClone = Activator.CreateInstance(elementType);
				if (itemClone != null && elementFields != null)
				{
					for (int f = 0; f < elementFields.Length; f++)
					{
						elementFields[f].SetValue(itemClone, elementFields[f].GetValue(item));
					}
				}
				clone.Add(itemClone);
			}
			else
			{
				clone.Add(item);
			}
		}
		field.SetValue(dst, clone);
	}

	private static void CopyIntField(FieldInfo? field, object src, object dst)
	{
		if (field == null)
		{
			return;
		}
		object? value = field.GetValue(src);
		if (value is int)
		{
			field.SetValue(dst, value);
		}
	}

	private static object? CloneTuple(object? value, Type tupleType, FieldInfo? firstField, FieldInfo? secondField)
	{
		if (value == null)
		{
			return null;
		}
		object? clone = Activator.CreateInstance(tupleType);
		if (clone == null)
		{
			return null;
		}
		if (firstField != null)
		{
			firstField.SetValue(clone, firstField.GetValue(value));
		}
		if (secondField != null)
		{
			secondField.SetValue(clone, secondField.GetValue(value));
		}
		return clone;
	}

	/// <summary>影子还没有颜色通道字典时，构造一份与原版 HAR 同键的默认通道（不抽随机数）。</summary>
	private static IDictionary EnsureShadowChannels(object comp)
	{
		object? existing = colorChannelsField!.GetValue(comp);
		if (existing is IDictionary existingDict && existingDict.Count > 0)
		{
			return existingDict;
		}
		IDictionary created = (IDictionary)Activator.CreateInstance(colorChannelsDictionaryType!)!;
		AddChannel(created, "base", Color.white, Color.white);
		AddChannel(created, "hair", Color.clear, Color.clear);
		AddChannel(created, "skin", Color.clear, Color.clear);
		AddChannel(created, "skinBase", Color.clear, Color.clear);
		AddChannel(created, "tattoo", Color.clear, Color.clear);
		AddChannel(created, "favorite", Color.clear, Color.clear);
		AddChannel(created, "ideo", Color.clear, Color.clear);
		AddChannel(created, "mech", Color.clear, Color.clear);
		colorChannelsField.SetValue(comp, created);
		if (colorChannelLinksField != null)
		{
			try
			{
				colorChannelLinksField.SetValue(comp, Activator.CreateInstance(colorChannelLinksField.FieldType));
			}
			catch (Exception ex)
			{
				// 通道链接缺失只影响自定义通道联动，不影响基础渲染；但必须留下可定位的日志。
				Log.ErrorOnce($"[AsqGeneAssemblerPreview] 初始化 HAR 影子角色颜色通道链接失败（{DescribeMemberPath(colorChannelLinksField)}，字段类型={DescribeType(colorChannelLinksField.FieldType)}）：\n{ex}", 0x5A170110);
			}
		}
		return created;
	}

	private static void AddChannel(IDictionary channels, string name, Color first, Color second)
	{
		if (colorTupleType == null || channels.Contains(name))
		{
			return;
		}
		object? tuple = Activator.CreateInstance(colorTupleType);
		if (tuple == null)
		{
			return;
		}
		tupleFirstField?.SetValue(tuple, first);
		tupleSecondField?.SetValue(tuple, second);
		channels[name] = tuple;
	}

	private static void SetChannelFirst(IDictionary channels, string name, Color color)
	{
		if (!channels.Contains(name))
		{
			AddChannel(channels, name, color, Color.clear);
			return;
		}
		object? tuple = channels[name];
		if (tuple != null)
		{
			tupleFirstField?.SetValue(tuple, color);
		}
	}

	/// <summary>与 HAR UpdateColors 的 skin 通道同口径：优先取 story.SkinColor（含覆盖色 / 变异体 / Hediff 着色）。</summary>
	private static Color ResolveShadowSkinColor(Pawn shadow, PreviewAppearanceSpec spec)
	{
		try
		{
			Pawn_StoryTracker? story = shadow.story;
			// 只有私有字段已初始化时才调用 SkinColor getter，避免触发会懒加黑色素基因的分支。
			if (story != null && PreviewAppearanceReflection.GetStorySkinColorBase(story).HasValue)
			{
				return story.SkinColor;
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce($"[AsqGeneAssemblerPreview] 计算 HAR 影子肤色失败（影子={shadow.def?.defName}），回退为预览推导色：\n{ex}", 0x5A170106);
		}
		return spec.EffectiveSkinColor;
	}

	/// <summary>单个 HAR 种族的外形规则视图（全部来自 HAR 运行时对象；缺字段时对应方法降级为放行）。</summary>
	internal sealed class HarRaceProfile
	{
		private readonly object partGenerator;

		private readonly object? styleSettings;

		private readonly Dictionary<Type, Func<StyleItemDef, Pawn, bool, bool>?> styleValidators = new();

		private HashSet<HeadTypeDef>? allowedHeads;

		private bool allowedHeadsResolved;

		private List<BodyTypeDef>? allowedBodyTypes;

		private bool bodyTypesResolved;

		private BodyTypeDef? defaultMaleBodyType;

		private BodyTypeDef? defaultFemaleBodyType;

		internal HarRaceProfile(object partGenerator, object? styleSettings)
		{
			this.partGenerator = partGenerator;
			this.styleSettings = styleSettings;
		}

		/// <summary>该头型是否在 HAR 种族的头部池（alienPartGenerator.HeadTypes）内。</summary>
		public bool IsHeadAllowed(HeadTypeDef? head)
		{
			if (head == null)
			{
				return false;
			}
			if (!allowedHeadsResolved)
			{
				try
				{
					object? value = headTypesProperty?.GetValue(partGenerator);
					if (value is IEnumerable<HeadTypeDef> list)
					{
						HashSet<HeadTypeDef> set = new HashSet<HeadTypeDef>();
						foreach (HeadTypeDef item in list)
						{
							if (item != null)
							{
								set.Add(item);
							}
						}
						allowedHeads = set;
					}
					// 解析成功才置位；失败时下次调用重试。
					allowedHeadsResolved = true;
				}
				catch (Exception ex)
				{
					allowedHeads = null;
					Log.ErrorOnce($"[AsqGeneAssemblerPreview] 读取 HAR 头部池失败（{DescribeMemberPath(headTypesProperty)}，partGenerator 类型={partGenerator.GetType().FullName}），按原版放行：\n{ex}", 0x5A170107);
				}
			}
			// 字段缺失或 HAR 未配置 headTypes（HAR 自身会回退到默认原版头池）时不额外限制。
			return allowedHeads == null || allowedHeads.Contains(head);
		}

		private void ResolveBodyTypes()
		{
			if (bodyTypesResolved)
			{
				return;
			}
			try
			{
				allowedBodyTypes = bodyTypesField?.GetValue(partGenerator) as List<BodyTypeDef>;
				defaultMaleBodyType = defaultMaleBodyTypeField?.GetValue(partGenerator) as BodyTypeDef;
				defaultFemaleBodyType = defaultFemaleBodyTypeField?.GetValue(partGenerator) as BodyTypeDef;
				// 解析成功才置位；失败时下次调用重试。
				bodyTypesResolved = true;
			}
			catch (Exception ex)
			{
				allowedBodyTypes = null;
				Log.ErrorOnce($"[AsqGeneAssemblerPreview] 读取 HAR 体型池失败（{DescribeMemberPath(bodyTypesField)}，partGenerator 类型={partGenerator.GetType().FullName}），按原版处理：\n{ex}", 0x5A170108);
			}
		}

		/// <summary>
		/// 镜像 HAR HarmonyPatches.CheckBodyType 的确定性版本：按种族体型池裁剪候选体型，
		/// 需要随机重选时取 defName 排序第一个（保持预览的稳定挑选口径，不调用 Rand）。
		/// 无体型池限制 / 池为空时返回 null 表示交给调用方的原版结果。
		/// </summary>
		public BodyTypeDef? CheckBodyType(Pawn pawn, BodyTypeDef? candidate, bool forceRandom)
		{
			ResolveBodyTypes();
			if (allowedBodyTypes == null || allowedBodyTypes.Count == 0)
			{
				return null;
			}
			List<BodyTypeDef> list = new();
			for (int i = 0; i < allowedBodyTypes.Count; i++)
			{
				BodyTypeDef item = allowedBodyTypes[i];
				if (item != null && !list.Contains(item))
				{
					list.Add(item);
				}
			}
			if (list.Count == 0)
			{
				return null;
			}
			DevelopmentalStage stage = pawn.DevelopmentalStage;
			if ((stage == DevelopmentalStage.Baby || stage == DevelopmentalStage.Newborn) && list.Contains(BodyTypeDefOf.Baby))
			{
				return BodyTypeDefOf.Baby;
			}
			if (stage.Juvenile() && list.Contains(BodyTypeDefOf.Child))
			{
				return BodyTypeDefOf.Child;
			}
			list.Remove(BodyTypeDefOf.Baby);
			list.Remove(BodyTypeDefOf.Child);
			// 镜像 HAR 1.7 实际运行时行为：男性移除 defaultFemaleBodyType，女性移除 defaultMaleBodyType（与直觉相反，照搬 IL）。
			if (pawn.gender == Gender.Male && defaultFemaleBodyType != null && list.Contains(defaultFemaleBodyType) && list.Count > 1)
			{
				list.Remove(defaultFemaleBodyType);
			}
			if (pawn.gender == Gender.Female && defaultMaleBodyType != null && list.Contains(defaultMaleBodyType) && list.Count > 1)
			{
				list.Remove(defaultMaleBodyType);
			}
			if (!forceRandom && candidate != null && list.Contains(candidate))
			{
				return candidate;
			}
			if (list.Count == 0)
			{
				return null;
			}
			list.Sort((a, b) => string.CompareOrdinal(a.defName, b.defName));
			return list[0];
		}

		/// <summary>
		/// 镜像 HAR 对 PawnStyleItemChooser.WantsToUseStyle 的前后缀组合效果：
		/// 带 override 标签的校验与普通校验同时通过才允许使用该样式（hasStyle=false 时只允许 alienNoStyle 标签样式）。
		/// </summary>
		public bool IsStyleAllowed(StyleItemDef? item, Pawn? pawn)
		{
			if (item == null || pawn == null || styleSettings == null || isValidStyleMethod == null)
			{
				return true;
			}
			try
			{
				Type itemType = item.GetType();
				if (!styleValidators.TryGetValue(itemType, out Func<StyleItemDef, Pawn, bool, bool>? validator))
				{
					validator = null;
					if (styleSettings is IDictionary dict)
					{
						object? style = dict[itemType];
						if (style != null)
						{
							validator = isValidStyleMethod.CreateDelegate(typeof(Func<StyleItemDef, Pawn, bool, bool>), style) as Func<StyleItemDef, Pawn, bool, bool>;
						}
					}
					// 只缓存成功解析的委托；缺失类型每次直接放行（不缓存 null，避免瞬时失败永久生效）。
					if (validator != null)
					{
						styleValidators[itemType] = validator;
					}
				}
				if (validator == null)
				{
					return true;
				}
				return validator(item, pawn, true) && validator(item, pawn, false);
			}
			catch (Exception ex)
			{
				Log.ErrorOnce($"[AsqGeneAssemblerPreview] HAR 样式校验失败（样式类型={item.GetType().FullName}，样式设置类型={styleSettings.GetType().FullName}，{DescribeMemberPath(isValidStyleMethod)}），按原版放行：\n{ex}", 0x5A170109);
				return true;
			}
		}
	}
}