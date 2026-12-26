using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// Big and Small（BS，工坊 2925432336）可选兼容层：全部通过反射探测，编译期不引用 BigAndSmall.dll / BSXeno.dll。
/// 未安装 BS 或探测失败时，所有接口退化为“无 BS 的原版语义”，防御式 try-catch，绝不向 UI 绘制 / 提示 / 缓存路径抛异常。
/// 约定：
/// 1) 只读取第三方 / 原版字段与属性 getter；本类不反射调用第三方方法、不构造第三方对象、不创建第三方委托。
/// 2) 唯一的第三方静态字段写入是 DrawGeneSection.pCache 的保存 / 清空 / 还原（卡片绘制窗口内临时隔离，finally 还原），
///    属功能必需，见 <see cref="ClearDrawCache"/> / <see cref="RestoreDrawCache"/> 注释。
/// 3) 反射成员在首次解析后缓存；按 Def 的结果缓存记忆化，避免每帧扫描 modExtensions。
/// 4) 类型 / 成员缺失或签名不匹配时，由 BsCompat.Diagnostics.cs 一次性汇总诊断报告（见 ResolveMembers）。
/// </summary>
internal static partial class BsCompat
{
	/// <summary>BS 占位基因（前置 / 条件未满足时挂在被抑制基因上）的 defName。</summary>
	public const string DummyGeneDefName = "BS_OverrideDummyGene";

	/// <summary>BS 禁止植入异种胚胎的基因 defName（Xenogerm.PawnIdeoDisallowsImplanting 补丁按此名匹配）。</summary>
	public const string NoXenogermsGeneDefName = "BS_NoXenogerms";

	private const string PawnExtensionTypeName = "BigAndSmall.PawnExtension";

	private const string GenePrerequisitesTypeName = "BigAndSmall.GenePrerequisites";

	private const string ProductionGeneSettingsTypeName = "BigAndSmall.ProductionGeneSettings";

	private const string DrawGeneSectionTypeName = "BigAndSmall.DrawGeneSection";

	private const string PrerequisiteSetTypeName = "BigAndSmall.PrerequisiteSet";

	/// <summary>我方未建模、仅在基因提示文本里追加的 BS 扩展类型名（PawnExtension 的派生子类由 IsInstanceOfType 一并命中）。</summary>
	private static readonly string[] ExtensionTypeNames =
	{
		PawnExtensionTypeName,
		GenePrerequisitesTypeName,
		ProductionGeneSettingsTypeName
	};

	private static readonly object SyncRoot = new();

	private static bool resolved;

	private static bool available;

	private static Type? pawnExtensionType;

	private static FieldInfo? hideInGenePickerField;

	private static FieldInfo? forceGenderField;

	private static FieldInfo? ignoreForceGenderField;

	private static Type? drawGeneSectionType;

	private static FieldInfo? pCacheField;

	// 模拟前置 / 附带基因重算所需的扩展字段（只读，不调用 BS 方法）。
	private static Type? prerequisitesType;

	private static FieldInfo? prereqSetsField;

	private static FieldInfo? bundledGenesField;

	private static FieldInfo? forcedEndogenesField;

	private static FieldInfo? immutableEndogenesField;

	private static FieldInfo? forcedXenogenesField;

	private static Type? prereqSetType;

	private static FieldInfo? prereqSetTypeField;

	private static FieldInfo? prereqSetListField;

	private static FieldInfo? prereqSetAllOfField;

	private static FieldInfo? prereqSetNoneOfField;

	// 基因是否应从选择器（沙盒 / 搜索）隐藏的结果缓存；Def 重载后由 ClearCaches 清掉。
	private static readonly Dictionary<GeneDef, bool> HidePickerCache = new();

	// 基因是否携带未建模 BS 扩展的结果缓存；Def 重载后由 ClearCaches 清掉。
	private static readonly Dictionary<GeneDef, bool> UnsupportedExtensionCache = new();

	// 基因 bundledGenes 连带清单的 Def 级缓存（纯定义数据，与模拟集无关）；Def 重载后由 ClearCaches 清掉。
	private static readonly Dictionary<GeneDef, List<GeneDef>> BundledGenesCache = new();

	// 种族强制内源 / 异种基因的 ThingDef 级缓存（纯定义数据）；Def 重载后由 ClearCaches 清掉。
	private static readonly Dictionary<ThingDef, List<GeneDef>> RaceForcedEndogenesCache = new();

	private static readonly Dictionary<ThingDef, List<GeneDef>> RaceForcedXenogenesCache = new();

	/// <summary>BS 是否可用（探测到 PawnExtension 类型即视为已安装）。</summary>
	public static bool IsAvailable
	{
		get
		{
			EnsureResolved();
			return available;
		}
	}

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
				// 仅在探测正常返回后置位；异常时保持 false，下次调用重试（日志由 ErrorOnce 去重）。
				resolved = true;
			}
			catch (Exception ex)
			{
				// 初始化阶段的意外异常：按未安装 BS 处理。诊断报告已在 ResolveMembers 内发布；这里仅兜底一条去重日志。
				available = false;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] BS 兼容初始化失败，按未安装 BS 处理：\n" + ex, 0x5B170001);
			}
		}
	}

	private static void ResolveMembers()
	{
		ResetMembers();
		available = false;

		Assembly? bsAssembly = FindBsAssembly();
		Type? pawnExtType = AccessTools.TypeByName(PawnExtensionTypeName);
		if (pawnExtType != null)
		{
			// 以 PawnExtension 实际所在程序集（BigAndSmall.dll）为准：FindBsAssembly 也可能先命中同模组的 BSXeno.dll，
			// 若沿用会把诊断里的“BS 程序集”与类型清单指到错误程序集。
			bsAssembly = pawnExtType.Assembly;
		}
		else if (bsAssembly == null)
		{
			// 未安装 BS：保持静默，所有接口按原版语义退化。
			return;
		}

		BsDiagnosticReport report = new();
		if (pawnExtType == null)
		{
			report.Issue(FeaturePicker, ImpactPicker,
				$"类型 {PawnExtensionTypeName} 未找到（BS 程序集已加载，可能已改名或移动命名空间）");
			report.DumpBsAssembly(bsAssembly);
			PublishDiagnosticReport(report, bsAssembly);
			return;
		}
		report.Pass();
		pawnExtensionType = pawnExtType;

		// 选择器隐藏标记：hideInGenePicker : bool。
		hideInGenePickerField = ProbeField(pawnExtType, "hideInGenePicker", PublicInstance, typeof(bool), FeaturePicker, ImpactPicker, report);

		// 强制性别：forceGender 为 Nullable<Gender>（装箱后即 Gender，不强校验字段类型）；ignoreForceGender : bool。
		forceGenderField = ProbeField(pawnExtType, "forceGender", PublicInstance, null, FeatureGender, ImpactGender, report);
		ignoreForceGenderField = ProbeField(pawnExtType, "ignoreForceGender", PublicInstance, typeof(bool), FeatureGender, ImpactGender, report);

		// 未建模扩展兜底：PawnExtension 派生子类由 IsInstanceOfType 命中；另外两个独立扩展按 FullName / 简单名匹配。
		prerequisitesType = AccessTools.TypeByName(GenePrerequisitesTypeName);
		Type? productionType = AccessTools.TypeByName(ProductionGeneSettingsTypeName);
		if (prerequisitesType == null)
		{
			report.Issue(FeatureExtensionFallback, ImpactExtensionFallback, $"类型 {GenePrerequisitesTypeName} 未找到");
			report.DumpType(pawnExtType);
		}
		else
		{
			report.Pass();
			// 模拟前置重算：GenePrerequisites.prerequisiteSets : List<PrerequisiteSet>。
			prereqSetsField = ProbeField(prerequisitesType, "prerequisiteSets", PublicInstance, null, FeatureSimulation, ImpactSimulation, report);
		}
		if (productionType == null)
		{
			report.Issue(FeatureExtensionFallback, ImpactExtensionFallback, $"类型 {ProductionGeneSettingsTypeName} 未找到");
			report.DumpType(pawnExtType);
		}
		else
		{
			report.Pass();
		}

		// 模拟附带 / 强制基因：PawnExtension.bundledGenes / forcedEndogenes / forcedXenogenes : List<GeneDef>。
		bundledGenesField = ProbeField(pawnExtType, "bundledGenes", PublicInstance, null, FeatureSimulation, ImpactSimulation, report);
		forcedEndogenesField = ProbeField(pawnExtType, "forcedEndogenes", PublicInstance, null, FeatureSimulation, ImpactSimulation, report);
		immutableEndogenesField = ProbeField(pawnExtType, "immutableEndogenes", PublicInstance, null, FeatureSimulation, ImpactSimulation, report);
		forcedXenogenesField = ProbeField(pawnExtType, "forcedXenogenes", PublicInstance, null, FeatureSimulation, ImpactSimulation, report);

		// PrerequisiteSet 成员：type : PrerequisiteType（枚举），prerequisites : List<string>，
		// allOfPerecntage / noneOfPercentage : float。
		prereqSetType = AccessTools.TypeByName(PrerequisiteSetTypeName);
		if (prereqSetType == null)
		{
			report.Issue(FeatureSimulation, ImpactSimulation, $"类型 {PrerequisiteSetTypeName} 未找到");
			report.DumpType(pawnExtType);
		}
		else
		{
			report.Pass();
			prereqSetTypeField = ProbeField(prereqSetType, "type", PublicInstance, null, FeatureSimulation, ImpactSimulation, report);
			prereqSetListField = ProbeField(prereqSetType, "prerequisites", PublicInstance, null, FeatureSimulation, ImpactSimulation, report);
			prereqSetAllOfField = ProbeField(prereqSetType, "allOfPerecntage", PublicInstance, typeof(float), FeatureSimulation, ImpactSimulation, report);
			prereqSetNoneOfField = ProbeField(prereqSetType, "noneOfPercentage", PublicInstance, typeof(float), FeatureSimulation, ImpactSimulation, report);
		}

		// 绘制缓存隔离：DrawGeneSection.pCache 为 static BSCache 字段（BSCache 类型不做编译期强校验）。
		drawGeneSectionType = AccessTools.TypeByName(DrawGeneSectionTypeName);
		if (drawGeneSectionType == null)
		{
			report.Issue(FeatureDrawCache, ImpactDrawCache, $"类型 {DrawGeneSectionTypeName} 未找到");
			report.DumpBsAssembly(bsAssembly);
		}
		else
		{
			report.Pass();
			pCacheField = ProbeField(drawGeneSectionType, "pCache", PublicStatic, null, FeatureDrawCache, ImpactDrawCache, report);
		}

		available = pawnExtensionType != null;
		PublishDiagnosticReport(report, bsAssembly);
	}

	private static void ResetMembers()
	{
		pawnExtensionType = null;
		hideInGenePickerField = null;
		forceGenderField = null;
		ignoreForceGenderField = null;
		drawGeneSectionType = null;
		pCacheField = null;
		prerequisitesType = null;
		prereqSetsField = null;
		bundledGenesField = null;
		forcedEndogenesField = null;
		immutableEndogenesField = null;
		forcedXenogenesField = null;
		prereqSetType = null;
		prereqSetTypeField = null;
		prereqSetListField = null;
		prereqSetAllOfField = null;
		prereqSetNoneOfField = null;
	}

	/// <summary>换局 / 读档 / 重载 Defs 时清空进程级缓存，下次调用重新探测。</summary>
	public static void ClearCaches()
	{
		lock (SyncRoot)
		{
			HidePickerCache.Clear();
			UnsupportedExtensionCache.Clear();
			BundledGenesCache.Clear();
			RaceForcedEndogenesCache.Clear();
			RaceForcedXenogenesCache.Clear();
			ResetMembers();
			resolved = false;
			available = false;
		}
	}

	/// <summary>该 GeneDef 是否就是 BS 的 DummyGene 占位基因。</summary>
	public static bool IsBsDummyGeneDef(GeneDef? def)
	{
		return def != null && def.defName == DummyGeneDefName;
	}

	/// <summary>该基因的 overriddenByGene 是否指向 BS 的 DummyGene 占位（表示前置 / 条件未满足，而非被真实基因覆盖）。</summary>
	public static bool IsBsDummyOverride(Gene? gene)
	{
		Gene? overrider = gene?.overriddenByGene;
		return IsBsDummyGeneDef(overrider?.def);
	}

	/// <summary>真实 Pawn 的生效基因列表里是否含指定 defName 的基因（匹配 BS_NoXenogerms 这类标记基因）。</summary>
	public static bool HasActiveGeneNamed(Pawn? pawn, string defName)
	{
		if (pawn?.genes == null || defName.NullOrEmpty())
		{
			return false;
		}
		try
		{
			List<Gene> genes = pawn.genes.GenesListForReading;
			for (int i = 0; i < genes.Count; i++)
			{
				Gene? gene = genes[i];
				// 与 BS GeneHelpers.GetActiveGenesByNames 口径一致：只认 Active 基因。
				if (gene?.def != null && gene.Active && gene.def.defName == defName)
				{
					return true;
				}
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 BS 标记基因失败（" + defName + "），按未携带处理：\n" + ex, 0x5B170002);
		}
		return false;
	}

	/// <summary>
	/// 复刻 BS <c>Xenogerm.PawnIdeoDisallowsImplanting</c> 补丁对 BS_NoXenogerms 的阻断前置。
	/// 返回 true=确为基因阻断；false=基因未阻断；null=判定不确定，调用方回退原版意识形态文案。
	/// </summary>
	/// <remarks>
	/// 补丁前置为 <c>pawn.needs != null && HumanoidPawnScaler.GetCache(pawn) != null && 携带 Active 的 BS_NoXenogerms</c>。
	/// 其中 GetCache 是带状态机副作用的方法：缓存缺失 / 脏时会重建 BSCache（RegenerateCache 重算体型）、
	/// 标记图形脏标并调度后续刷新。按兼容层口径不反射调用第三方方法；BSCache 又是 Prepatcher 注入到 Pawn 的字段，
	/// backing 名依赖 Prepatcher / BS 版本，且“原始字段为 null”不等价于“GetCache 返回 null”（缺失时方法会就地重建），
	/// 仅凭读字段无法等价复刻。因此 BSCache 前置条件降级为不确定：needs 为空或未携带标记基因时仍给出确定的 false，
	/// 其余情形返回 null，由调用方回退教义禁止文案（植入阻断本身由原版 <c>PawnIdeoDisallowsImplanting</c> 判定，不受影响）。
	/// </remarks>
	public static bool? HasBsNoXenogermsBlock(Pawn? pawn)
	{
		if (pawn?.genes == null)
		{
			return null;
		}
		if (pawn.needs == null)
		{
			return false;
		}
		if (!HasActiveGeneNamed(pawn, NoXenogermsGeneDefName))
		{
			return false;
		}
		// BSCache 前置条件无法在不调用 BS 状态机方法的前提下等价核验，降级为不确定（见方法注释）。
		return null;
	}

	/// <summary>
	/// 基因是否应从基因选择器（沙盒库 / 搜索索引）隐藏：
	/// BS 占位基因、BS 扩展显式 hideInGenePicker、或携带 BS 扩展但不可生成 / 权重为 0 的动态生成基因。
	/// 无 BS 扩展的基因不按可生成性过滤，保持未装 BS 时的基线行为。
	/// </summary>
	public static bool ShouldHideInPicker(GeneDef? def)
	{
		if (def == null)
		{
			return false;
		}
		lock (SyncRoot)
		{
			if (HidePickerCache.TryGetValue(def, out bool cached))
			{
				return cached;
			}
			bool failed = false;
			bool hidden = ComputeHiddenInPicker(def, ref failed);
			// 异常降级结果不写缓存，避免一次瞬时错误把该 Def 永久降级到下次 ClearCaches。
			if (!failed)
			{
				HidePickerCache[def] = hidden;
			}
			return hidden;
		}
	}

	private static bool ComputeHiddenInPicker(GeneDef def, ref bool failed)
	{
		if (IsBsDummyGeneDef(def))
		{
			return true;
		}
		// 仅对携带 BS PawnExtension 的基因应用 BS 口径；无 BS 扩展的基因保持基线行为，
		// 不按 canGenerateInGeneSet / selectionWeight 过滤，避免影响原版或其他 Mod 的既有显示。
		DefModExtension? bsExtension = FindBsExtension(def, ref failed);
		if (bsExtension == null)
		{
			// 扩展枚举异常时 failed 已置位：降级按无扩展处理，但不把结果写入缓存（下次重试）。
			return false;
		}
		try
		{
			if (hideInGenePickerField != null
				&& hideInGenePickerField.GetValue(bsExtension) is bool hidden && hidden)
			{
				return true;
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 BS hideInGenePicker 失败（" + def.defName + "），按不隐藏处理：\n" + ex, 0x5B17000C);
			return false;
		}
		// BS 动态生成的变形 / 回退基因（_Metamorphosis / _Retromorphosis）模板本身不可生成、权重为 0。
		if (!def.canGenerateInGeneSet || def.selectionWeight <= 0f)
		{
			return true;
		}
		return false;
	}

	/// <summary>找到基因上第一个 BS PawnExtension 实例（含其子类）；未安装 / 不存在返回 null。枚举异常时置 failed 并返回 null。</summary>
	private static DefModExtension? FindBsExtension(GeneDef def, ref bool failed)
	{
		EnsureResolved();
		if (pawnExtensionType == null || def.modExtensions == null)
		{
			return null;
		}
		try
		{
			List<DefModExtension> extensions = def.modExtensions;
			for (int i = 0; i < extensions.Count; i++)
			{
				DefModExtension? extension = extensions[i];
				if (extension != null && pawnExtensionType.IsInstanceOfType(extension))
				{
					return extension;
				}
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 BS 扩展失败（" + def.defName + "），按无 BS 扩展处理：\n" + ex, 0x5B170003);
		}
		return null;
	}

	/// <summary>基因是否携带我方未建模的 BS 扩展（PawnExtension 及其子类 / GenePrerequisites / ProductionGeneSettings）。结果按 Def 记忆化。</summary>
	public static bool HasUnsupportedExtension(GeneDef? def)
	{
		EnsureResolved();
		if (def == null || def.modExtensions == null)
		{
			return false;
		}
		lock (SyncRoot)
		{
			if (UnsupportedExtensionCache.TryGetValue(def, out bool cached))
			{
				return cached;
			}
			bool failed = false;
			bool result = ComputeHasUnsupportedExtension(def, ref failed);
			if (!failed)
			{
				UnsupportedExtensionCache[def] = result;
			}
			return result;
		}
	}

	private static bool ComputeHasUnsupportedExtension(GeneDef def, ref bool failed)
	{
		List<DefModExtension> extensions = def.modExtensions;
		try
		{
			for (int i = 0; i < extensions.Count; i++)
			{
				DefModExtension? extension = extensions[i];
				if (extension == null)
				{
					continue;
				}
				if (pawnExtensionType != null && pawnExtensionType.IsInstanceOfType(extension))
				{
					return true;
				}
				Type type = extension.GetType();
				for (int j = 0; j < ExtensionTypeNames.Length; j++)
				{
					// 优先 FullName 精确匹配；简单名仅作回退（避免跨 Mod 同名扩展误命中）。
					if (type.FullName == ExtensionTypeNames[j]
						|| type.Name == SimpleTypeName(ExtensionTypeNames[j]))
					{
						return true;
					}
				}
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 探测 BS 扩展类型失败（" + def.defName + "），按无扩展处理：\n" + ex, 0x5B170004);
		}
		return false;
	}

	private static string SimpleTypeName(string fullName)
	{
		int dot = fullName.LastIndexOf('.');
		return dot >= 0 ? fullName.Substring(dot + 1) : fullName;
	}

	/// <summary>
	/// 保存 BS 绘制静态缓存（DrawGeneSection.pCache）当前值。绘制我方卡片前后配合 <see cref="RestoreDrawCache"/> 使用，
	/// 避免上一次查看 BS 角色留下的机甲 / 饮血者缓存污染我方卡片底色与别名。
	/// </summary>
	public static object? SaveDrawCache()
	{
		lock (SyncRoot)
		{
			EnsureResolved();
			if (pCacheField == null)
			{
				return null;
			}
			try
			{
				return pCacheField.GetValue(null);
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 BS DrawGeneSection.pCache 失败：\n" + ex, 0x5B170005);
				return null;
			}
		}
	}

	/// <summary>把 BS 绘制静态缓存清空（置 null）；返回调用前的原值，供 <see cref="RestoreDrawCache"/> 还原。</summary>
	public static object? ClearDrawCache()
	{
		object? saved = SaveDrawCache();
		lock (SyncRoot)
		{
			EnsureResolved();
			// 原值已为空时跳过 SetValue(null)，避免每张卡多一次冗余反射写。
			if (pCacheField == null || saved == null)
			{
				return saved;
			}
			try
			{
				// 功能必需的临时写入：仅在我方卡片绘制窗口内清空，RestoreDrawCache 于 finally 还原；不调用 BS 任何方法。
				pCacheField.SetValue(null, null);
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 清空 BS DrawGeneSection.pCache 失败：\n" + ex, 0x5B170006);
			}
			return saved;
		}
	}

	/// <summary>还原 <see cref="SaveDrawCache"/> 保存的 BS 绘制静态缓存。</summary>
	public static void RestoreDrawCache(object? saved)
	{
		lock (SyncRoot)
		{
			EnsureResolved();
			if (pCacheField == null)
			{
				return;
			}
			// 进入前原值为 null 时未做清空；BS 仅在 DrawGenesInfo 前缀写 pCache，我方 DrawGeneDef 路径不写，无需回写 null。
			if (saved == null)
			{
				return;
			}
			try
			{
				pCacheField.SetValue(null, saved);
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 还原 BS DrawGeneSection.pCache 失败：\n" + ex, 0x5B170007);
			}
		}
	}

	/// <summary>
	/// pawn 上生效基因 / 种族扩展声明的强制性别（forceGender）；ignoreForceGender 命中、未声明 / 读取失败返回 null。
	/// BS 的 forceGender（BS_Female / BS_Male 基因）挂在基因扩展上，先扫基因扩展再扫种族扩展，与 BS 聚合口径一致。
	/// </summary>
	public static Gender? TryGetForcedGender(Pawn? pawn)
	{
		EnsureResolved();
		if (pawnExtensionType == null || pawn == null)
		{
			return null;
		}
		try
		{
			Gender? forced = null;
			List<Gene>? genes = pawn.genes?.GenesListForReading;
			if (genes != null)
			{
				for (int i = 0; i < genes.Count; i++)
				{
					Gene? gene = genes[i];
					if (gene?.def?.modExtensions == null)
					{
						continue;
					}
					Gender? onGene = ScanForcedGender(gene.def.modExtensions, out bool ignore);
					if (ignore)
					{
						return null;
					}
					forced ??= onGene;
				}
			}
			if (forced == null && pawn.def?.modExtensions != null)
			{
				Gender? onRace = ScanForcedGender(pawn.def.modExtensions, out bool ignoreRace);
				if (ignoreRace)
				{
					return null;
				}
				forced = onRace;
			}
			return forced;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 BS forceGender 失败：\n" + ex, 0x5B170008);
		}
		return null;
	}

	private static Gender? ScanForcedGender(List<DefModExtension> extensions, out bool ignore)
	{
		ignore = false;
		Gender? forced = null;
		for (int i = 0; i < extensions.Count; i++)
		{
			DefModExtension? extension = extensions[i];
			if (extension == null || pawnExtensionType == null || !pawnExtensionType.IsInstanceOfType(extension))
			{
				continue;
			}
			if (ignoreForceGenderField != null && ignoreForceGenderField.GetValue(extension) is bool ign && ign)
			{
				ignore = true;
				return null;
			}
			if (forced == null && forceGenderField != null && forceGenderField.GetValue(extension) is Gender gender)
			{
				forced = gender;
			}
		}
		return forced;
	}

	/// <summary>
	/// 复刻 BS <c>PrerequisiteValidator.ValidationDescription</c> 的前置校验（纯字段 / 定义数据比较，不调用 BS 方法）。
	/// 返回 true=前置满足；false=前置不满足；null=该基因未挂 BS 前置扩展（不参与前置门禁）。
	/// 口径与 BS 一致：候选基因集合 = 模拟集中未被覆盖的生效基因（按 defName 匹配）。
	/// </summary>
	public static bool? PrerequisitesSatisfied(GeneDef? def, HashSet<string> activeDefNames)
	{
		EnsureResolved();
		if (def?.modExtensions == null || activeDefNames == null || prereqSetsField == null)
		{
			return null;
		}
		try
		{
			object? prereqExt = FindPrerequisitesExtension(def);
			if (prereqExt == null)
			{
				return null;
			}
			if (prereqSetsField.GetValue(prereqExt) is not System.Collections.IEnumerable sets)
			{
				return null;
			}
			foreach (object? set in sets)
			{
				// null=无法判型（字段缺失 / 枚举越界）：保守不抑制，与 catch 降级同口径，不在此从严误判。
				if (set != null && EvaluatePrerequisiteSet(set, activeDefNames) == false)
				{
					return false;
				}
			}
			return true;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 评估 BS 前置失败（" + def.defName + "），按前置不确定处理：\n" + ex, 0x5B170009);
			return null;
		}
	}

	/// <summary>
	/// 求值单个前置集合。返回 true=满足；false=不满足（抑制）；null=无法判型 / 读取失败，保守不抑制。
	/// </summary>
	private static bool? EvaluatePrerequisiteSet(object set, HashSet<string> activeDefNames)
	{
		if (prereqSetListField?.GetValue(set) is not List<string> prereqs || prereqs.Count == 0)
		{
			return true;
		}
		int matched = 0;
		for (int i = 0; i < prereqs.Count; i++)
		{
			if (!string.IsNullOrEmpty(prereqs[i]) && activeDefNames.Contains(prereqs[i]))
			{
				matched++;
			}
		}
		// PrerequisiteType: 0=AnyOf, 1=AllOf, 2=NoneOf（与 BS PrerequisiteSet 枚举顺序一致）。
		// 枚举装箱后不是 int，需 Convert.ToInt32 拆箱，is int 会误判为 AnyOf。
		// 类型字段探测失败 / 值为空 / 枚举越界：无法判型，保守不抑制（不假装算对）；
		// 字段缺失已由 ProbeField 在诊断报告里报 Issue。
		if (prereqSetTypeField == null)
		{
			return null;
		}
		object? typeRaw = prereqSetTypeField.GetValue(set);
		if (typeRaw == null)
		{
			return null;
		}
		int type;
		try
		{
			type = Convert.ToInt32(typeRaw);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 BS 前置集合类型失败，按无法判型处理：\n" + ex, 0x5B17000A);
			return null;
		}
		switch (type)
		{
			case 0:
				return matched > 0;
			case 1:
				// 百分比字段探测失败 / 读取异常 / 类型不符：无法判值，保守不抑制（与无法判型同口径），不从严回落全命中阈值。
				if (prereqSetAllOfField == null)
				{
					return null;
				}
				object? allOfRaw;
				try
				{
					allOfRaw = prereqSetAllOfField.GetValue(set);
				}
				catch (Exception ex)
				{
					Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 BS AllOf 前置百分比失败，按无法判值处理：\n" + ex, 0x5B17000A);
					return null;
				}
				if (allOfRaw is not float allOf)
				{
					return null;
				}
				return (float)matched / prereqs.Count >= allOf;
			case 2:
				if (prereqSetNoneOfField == null)
				{
					return null;
				}
				object? noneOfRaw;
				try
				{
					noneOfRaw = prereqSetNoneOfField.GetValue(set);
				}
				catch (Exception ex)
				{
					Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 BS NoneOf 前置百分比失败，按无法判值处理：\n" + ex, 0x5B17000A);
					return null;
				}
				if (noneOfRaw is not float noneOf)
				{
					return null;
				}
				return (float)matched / prereqs.Count <= noneOf;
			default:
				return null;
		}
	}

	private static object? FindPrerequisitesExtension(GeneDef def)
	{
		if (def.modExtensions == null)
		{
			return null;
		}
		for (int i = 0; i < def.modExtensions.Count; i++)
		{
			DefModExtension? ext = def.modExtensions[i];
			if (ext == null)
			{
				continue;
			}
			if (prerequisitesType != null && prerequisitesType.IsInstanceOfType(ext))
			{
				return ext;
			}
			if (ext.GetType().FullName == GenePrerequisitesTypeName)
			{
				return ext;
			}
		}
		return null;
	}

	/// <summary>基因扩展声明的 bundledGenes：该基因加入时连带加入模拟集的附带基因（按 def 去重）。</summary>
	public static IReadOnlyList<GeneDef> GetBundledGenes(GeneDef? def)
	{
		EnsureResolved();
		if (def?.modExtensions == null || bundledGenesField == null)
		{
			return Array.Empty<GeneDef>();
		}
		lock (SyncRoot)
		{
			if (BundledGenesCache.TryGetValue(def, out List<GeneDef>? cached))
			{
				return cached;
			}
			List<GeneDef> result = new();
			bool failed = false;
			try
			{
				for (int i = 0; i < def.modExtensions.Count; i++)
				{
					DefModExtension? ext = def.modExtensions[i];
					if (ext == null || pawnExtensionType == null || !pawnExtensionType.IsInstanceOfType(ext))
					{
						continue;
					}
					AddGeneDefList(bundledGenesField, ext, result, ref failed);
				}
			}
			catch (Exception ex)
			{
				failed = true;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 BS bundledGenes 失败（" + def.defName + "），按无连带基因处理：\n" + ex, 0x5B17000B);
			}
			// 异常降级结果不写缓存，避免一次瞬时错误把该 Def 永久降级。
			if (!failed)
			{
				BundledGenesCache[def] = result;
			}
			return result;
		}
	}

	/// <summary>种族扩展声明的强制内源基因（ProcessRaceGeneRequirements 口径；含 immutableEndogenes）。</summary>
	public static IReadOnlyList<GeneDef> GetRaceForcedEndogenes(ThingDef? race)
	{
		return GetRaceForcedGenes(race, forcedEndogenesField, immutableEndogenesField, RaceForcedEndogenesCache);
	}

	/// <summary>种族扩展声明的强制异种基因（ProcessRaceGeneRequirements 口径）。</summary>
	public static IReadOnlyList<GeneDef> GetRaceForcedXenogenes(ThingDef? race)
	{
		return GetRaceForcedGenes(race, forcedXenogenesField, null, RaceForcedXenogenesCache);
	}

	private static IReadOnlyList<GeneDef> GetRaceForcedGenes(ThingDef? race, FieldInfo? field, FieldInfo? extraField, Dictionary<ThingDef, List<GeneDef>> cache)
	{
		EnsureResolved();
		if (race?.modExtensions == null || field == null)
		{
			return Array.Empty<GeneDef>();
		}
		lock (SyncRoot)
		{
			if (cache.TryGetValue(race, out List<GeneDef>? cached))
			{
				return cached;
			}
			List<GeneDef> result = new();
			bool failed = false;
			try
			{
				for (int i = 0; i < race.modExtensions.Count; i++)
				{
					DefModExtension? ext = race.modExtensions[i];
					if (ext == null || pawnExtensionType == null || !pawnExtensionType.IsInstanceOfType(ext))
					{
						continue;
					}
					AddGeneDefList(field, ext, result, ref failed);
					if (extraField != null)
					{
						AddGeneDefList(extraField, ext, result, ref failed);
					}
				}
			}
			catch (Exception ex)
			{
				failed = true;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 BS 种族强制基因失败（种族=" + race.defName + "），按无强制基因处理：\n" + ex, 0x5B17000D);
			}
			// 异常降级结果不写缓存，避免一次瞬时错误把该种族永久降级。
			if (!failed)
			{
				cache[race] = result;
			}
			return result;
		}
	}

	private static void AddGeneDefList(FieldInfo field, object instance, List<GeneDef> target, ref bool failed)
	{
		object? listValue;
		try
		{
			listValue = field.GetValue(instance);
		}
		catch (Exception ex)
		{
			// 标记部分失败：调用方跳过该清单，且不把缺项的部分结果写入缓存（下次重试）。
			failed = true;
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 BS 基因清单字段失败（" + field.Name + "），跳过该清单：\n" + ex, 0x5B17000B);
			return;
		}
		if (listValue is not List<GeneDef> list)
		{
			return;
		}
		for (int i = 0; i < list.Count; i++)
		{
			if (list[i] != null && !target.Contains(list[i]))
			{
				target.Add(list[i]);
			}
		}
	}
}
