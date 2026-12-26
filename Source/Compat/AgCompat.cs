using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// Alpha Genes 1.7（工坊 2891845502）及其依赖 VEF（工坊 2023507013）可选兼容层：
/// 全部通过反射探测，编译期不引用 AlphaGenes.dll / VEF.dll。未安装、探测失败或读取异常时，
/// 所有接口退化为“无 AG / VEF 的原版语义”；第三方访问一律包 try-catch，不在 UI 绘制 / 提示 / 缓存
/// 构建路径抛异常。反射成员首次解析后缓存；按 geneClass Type / GeneDef 的判定结果记忆化，
/// 换局 / 读档 / Def 重载后由 <see cref="ClearCaches"/> 清空。
/// 约定：
/// 1) 只读取第三方 / 原版字段；本类不反射调用第三方方法、不构造第三方对象、不创建第三方委托、不写第三方字段。
/// 2) 类型 / 成员缺失或签名不匹配时，由 AgCompat.Diagnostics.cs 一次性汇总诊断报告（见 ResolveMembers）。
/// </summary>
internal static partial class AgCompat
{
	/// <summary>VEF GeneExtension 全类型名（位于 VEF.dll）。</summary>
	private const string VefGeneExtensionTypeName = "VEF.Genes.GeneExtension";

	/// <summary>VEF GeneExtension 上标记“不在基因选择界面显示”的布尔字段。</summary>
	private const string HideGeneFieldName = "hideGene";

	/// <summary>VEF GeneExtension 上挂载全身 HediffDef 的字段名。</summary>
	private const string HediffToWholeBodyFieldName = "hediffToWholeBody";

	/// <summary>VEF GeneExtension 上挂载部位 Hediff 列表的字段名。</summary>
	private const string HediffsToBodyPartsFieldName = "hediffsToBodyParts";

	/// <summary>VEF HediffToBodyparts 类型名（部位 Hediff 包装类）。</summary>
	private const string HediffToBodypartsTypeName = "VEF.Genes.HediffToBodyparts";

	/// <summary>VEF HediffToBodyparts 上 HediffDef 字段名。</summary>
	private const string PartHediffFieldName = "hediff";

	/// <summary>
	/// AG 标记“仅角色创建 / 开局可用”的基因排除标签（挂在 AG_BeginningSummonBase 抽象基类上，子基因继承）。
	/// 注意：VEF GeneExtension.thingSetMaker 只是“开局一次性赠送物品”的机制（赠品仅开局生成），并不代表基因本体
	/// 效果中途加入不生效（例如 AG_MetalEater 带 thingSetMaker=AG_Steel，但矿物代谢中途加入照常生效），
	/// 因此不能用 thingSetMaker 作为“仅开局生效”判据。
	/// </summary>
	private const string CharacterCreationOnlyTagName = "AG_OnlyOnCharacterCreation";

	/// <summary>
	/// Alpha Genes 中“加入后 PostAdd 立刻自我移除并替换为随机基因 / 随机异种型”的基因类。
	/// 预览模拟不调用 PostAdd，这些基因在汇总 / 对比 / 提示里需要明确标注“预览不模拟其替换行为”。
	/// </summary>
	private static readonly string[] SelfReplacingTypeNames =
	{
		"AlphaGenes.Gene_Randomizer",
		"AlphaGenes.Gene_RandomAnimalSummon",
		"AlphaGenes.Gene_RandomMajorAnimalSummon",
		"AlphaGenes.Gene_RandomMinorAnimalSummon"
	};

	/// <summary>
	/// 生效条件依赖实时角色状态、无人物基线时无法确认的基因类：Active 覆写读取 pawn 的机械师身份 / 潜尸者身份。
	/// 反编译核对：AlphaGenes.Gene_Mechanitor 判 <c>MechanitorUtility.IsMechanitor(pawn)</c>；
	/// VEF.Genes.Gene_Shambler 判 <c>pawn.IsShambler</c>。无 pawn 上下文时两者 Active 均无法确认。
	/// </summary>
	private static readonly string[] ConditionUnconfirmedTypeNames =
	{
		"AlphaGenes.Gene_Mechanitor",
		"VEF.Genes.Gene_Shambler"
	};

	private static readonly object SyncRoot = new();

	private static bool resolved;

	private static bool available;

	private static Type? geneExtensionType;

	private static FieldInfo? hideGeneField;

	private static FieldInfo? hediffToWholeBodyField;

	private static FieldInfo? hediffsToBodyPartsField;

	private static Type? hediffToBodypartsType;

	private static FieldInfo? partHediffField;

	private static readonly HashSet<Type> selfReplacingTypes = new();

	// geneClass Type -> 是否为自我替换基因；Def 重载后由 ClearCaches 清掉。
	private static readonly Dictionary<Type, bool> SelfReplacingTypeCache = new();

	private static readonly HashSet<Type> conditionUnconfirmedTypes = new();

	// geneClass Type -> 是否为“条件依赖实时状态、无 pawn 上下文无法确认”的基因；Def 重载后清掉。
	private static readonly Dictionary<Type, bool> ConditionUnconfirmedTypeCache = new();

	// GeneDef -> 是否应从选择器（沙盒库 / 搜索索引）隐藏；Def 重载后由 ClearCaches 清掉。
	private static readonly Dictionary<GeneDef, bool> HidePickerCache = new();

	// GeneDef -> VEF 扩展挂载的 HediffDef 列表（去重）；Def 重载后由 ClearCaches 清掉。
	private static readonly Dictionary<GeneDef, List<HediffDef>> ExtensionHediffCache = new();

	/// <summary>未装 VEF / 无扩展时复用的共享空 Hediff 表；调用方只读不改。</summary>
	private static readonly List<HediffDef> EmptyHediffList = new();

	// GeneDef -> 是否为“仅角色创建 / 开局可用”基因（AG_OnlyOnCharacterCreation 标签）；Def 重载后由 ClearCaches 清掉。
	private static readonly Dictionary<GeneDef, bool> CharacterCreationOnlyCache = new();

	/// <summary>VEF GeneExtension 类型是否解析成功（即 VEF 已加载）。</summary>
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
				// 仅探测正常返回后置位 resolved：异常路径保持 false，下次调用重试（与 HarCompat 标杆一致）。
				resolved = true;
			}
			catch (Exception ex)
			{
				// 半初始化成员清空，避免残留探测结果；available 置 false，本次按未安装 AG/VEF 退化。
				ResetMembers();
				available = false;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] AG/VEF 兼容初始化失败，按未安装处理：\n" + ex, 0x5B170021);
			}
		}
	}

	private static void ResolveMembers()
	{
		ResetMembers();
		available = false;

		Assembly? vefAssembly = FindVefAssembly();
		Assembly? agAssembly = FindAgAssembly();

		geneExtensionType = AccessTools.TypeByName(VefGeneExtensionTypeName);
		if (geneExtensionType != null)
		{
			vefAssembly ??= geneExtensionType.Assembly;
		}
		hediffToBodypartsType = AccessTools.TypeByName(HediffToBodypartsTypeName);
		if (hediffToBodypartsType != null)
		{
			vefAssembly ??= hediffToBodypartsType.Assembly;
		}
		foreach (string typeName in SelfReplacingTypeNames)
		{
			Type? type = AccessTools.TypeByName(typeName);
			if (type != null)
			{
				selfReplacingTypes.Add(type);
				// 这批类型全部位于 AlphaGenes 命名空间，命中即说明 AG 已加载。
				agAssembly ??= type.Assembly;
			}
		}
		foreach (string typeName in ConditionUnconfirmedTypeNames)
		{
			Type? type = AccessTools.TypeByName(typeName);
			if (type != null)
			{
				conditionUnconfirmedTypes.Add(type);
				// 按命名空间归属登记程序集：VEF.Genes.Gene_Shambler 属于 VEF，不能把 VEF 程序集登记成 AG 程序集
				// （否则仅装 VEF、未装 AG 时 agAssembly 非空，会把 4 个 AlphaGenes 自我替换类型误报为缺失）。
				if (IsAgTypeName(typeName))
				{
					agAssembly ??= type.Assembly;
				}
				else
				{
					vefAssembly ??= type.Assembly;
				}
			}
		}

		if (vefAssembly == null && agAssembly == null)
		{
			// 未安装 AG / VEF：保持静默，所有接口按原版语义退化。
			return;
		}

		AgDiagnosticReport report = new();

		// 选择器隐藏标记与扩展 Hediff 文字说明都挂在 VEF GeneExtension 上。
		if (geneExtensionType == null)
		{
			if (vefAssembly != null)
			{
				report.Issue(FeaturePicker, ImpactPicker, $"类型 {VefGeneExtensionTypeName} 未找到（VEF 程序集已加载，可能已改名或移动命名空间）");
				report.Issue(FeatureHediff, ImpactHediff, $"类型 {VefGeneExtensionTypeName} 未找到，扩展 Hediff 字段无法探测");
				report.DumpVefAssembly(vefAssembly);
			}
		}
		else
		{
			hideGeneField = ProbeField(geneExtensionType, HideGeneFieldName, PublicInstance, typeof(bool), FeaturePicker, ImpactPicker, report);
			hediffToWholeBodyField = ProbeField(geneExtensionType, HediffToWholeBodyFieldName, PublicInstance, typeof(HediffDef), FeatureHediff, ImpactHediff, report);
			hediffsToBodyPartsField = ProbeField(geneExtensionType, HediffsToBodyPartsFieldName, PublicInstance, typeof(IEnumerable), FeatureHediff, ImpactHediff, report);
		}

		// 部位 Hediff 包装类：VEF.Genes.HediffToBodyparts。
		if (hediffToBodypartsType == null)
		{
			if (vefAssembly != null)
			{
				report.Issue(FeatureHediff, ImpactHediff, $"类型 {HediffToBodypartsTypeName} 未找到（部位 Hediff 包装类缺失）");
				report.DumpType(geneExtensionType);
			}
		}
		else
		{
			partHediffField = ProbeField(hediffToBodypartsType, PartHediffFieldName, PublicInstance, typeof(HediffDef), FeatureHediff, ImpactHediff, report);
		}

		// 自我替换基因：4 个 AG geneClass 类型，逐个探测存在性；任一改名 / 缺失单独报 Issue。
		if (agAssembly != null)
		{
			foreach (string typeName in SelfReplacingTypeNames)
			{
				if (HasProbedType(selfReplacingTypes, typeName))
				{
					report.Pass();
				}
				else
				{
					report.Issue(FeatureSelfReplacing, ImpactSelfReplacing,
						$"自我替换基因类型未找到（{typeName}）");
					report.DumpAgAssembly(agAssembly);
				}
			}
		}

		// 条件门禁基因：机械师（AG）/ 潜尸者（VEF）Active 覆写类型，逐个探测存在性。
		// 所属 Mod 未安装（对应程序集未加载）时跳过该类型，不按缺失报错。
		foreach (string typeName in ConditionUnconfirmedTypeNames)
		{
			bool isAgType = IsAgTypeName(typeName);
			Assembly? ownerAssembly = isAgType ? agAssembly : vefAssembly;
			if (ownerAssembly == null)
			{
				continue;
			}
			if (HasProbedType(conditionUnconfirmedTypes, typeName))
			{
				report.Pass();
			}
			else
			{
				report.Issue(FeatureConditionUnconfirmed, ImpactConditionUnconfirmed,
					$"条件门禁基因类型未找到（{typeName}）");
				if (isAgType)
				{
					report.DumpAgAssembly(ownerAssembly);
				}
				else
				{
					report.DumpVefAssembly(ownerAssembly);
				}
			}
		}

		available = geneExtensionType != null;
		PublishDiagnosticReport(report, vefAssembly, agAssembly);
	}

	private static void ResetMembers()
	{
		geneExtensionType = null;
		hideGeneField = null;
		hediffToWholeBodyField = null;
		hediffsToBodyPartsField = null;
		hediffToBodypartsType = null;
		partHediffField = null;
		selfReplacingTypes.Clear();
		conditionUnconfirmedTypes.Clear();
	}

	/// <summary>类型全名是否属于 AlphaGenes 程序集（区别于同层兼容探测的 VEF 类型）。</summary>
	private static bool IsAgTypeName(string typeName)
	{
		return typeName.StartsWith("AlphaGenes.", StringComparison.Ordinal);
	}

	/// <summary>已探测类型集合中是否含指定全限定名（按 Ordinal 比较 FullName）。</summary>
	private static bool HasProbedType(IReadOnlyCollection<Type> probed, string fullName)
	{
		foreach (Type type in probed)
		{
			if (string.Equals(type.FullName, fullName, StringComparison.Ordinal))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>按 geneClass 基类链匹配：类型派生自任一已登记基类即命中（兼容后续新增子类）。</summary>
	private static bool IsAssignableToAny(Type type, IReadOnlyCollection<Type> bases)
	{
		foreach (Type baseType in bases)
		{
			if (baseType.IsAssignableFrom(type))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>换局 / 读档 / 重载 Defs 时清空进程级缓存，下次调用重新探测。</summary>
	public static void ClearCaches()
	{
		lock (SyncRoot)
		{
			HidePickerCache.Clear();
			SelfReplacingTypeCache.Clear();
			ConditionUnconfirmedTypeCache.Clear();
			ExtensionHediffCache.Clear();
			CharacterCreationOnlyCache.Clear();
			ResetMembers();
			resolved = false;
			available = false;
		}
	}

	/// <summary>
	/// 基因是否应从基因选择器（沙盒库 / 搜索索引）隐藏：
	/// 携带 VEF <see cref="VefGeneExtensionTypeName"/> 且 hideGene = true 的基因（含 AG 运行时按动物模板
	/// 生成的上百个 AnimalSummon 基因）不进沙盒。口径与 VEF 自身 hidden_genes 一致：只匹配可赋值到
	/// VEF GeneExtension 的扩展；不带该扩展的原版 / 其他 Mod 基因一律不按此规则过滤。
	/// </summary>
	public static bool ShouldHideInPicker(GeneDef? def)
	{
		EnsureResolved();
		if (!available || def == null)
		{
			return false;
		}
		lock (SyncRoot)
		{
			if (HidePickerCache.TryGetValue(def, out bool cached))
			{
				return cached;
			}
			bool hidden = ComputeHideGene(def, out bool failed);
			// 异常结果不写缓存，避免一次瞬时错误把该基因永久降级到下次 ClearCaches。
			if (!failed)
			{
				HidePickerCache[def] = hidden;
			}
			return hidden;
		}
	}

	private static bool ComputeHideGene(GeneDef def, out bool failed)
	{
		failed = false;
		if (hideGeneField == null || def.modExtensions == null)
		{
			return false;
		}
		try
		{
			List<DefModExtension> extensions = def.modExtensions;
			for (int i = 0; i < extensions.Count; i++)
			{
				DefModExtension? extension = extensions[i];
				if (extension == null || geneExtensionType == null || !geneExtensionType.IsInstanceOfType(extension))
				{
					continue;
				}
				if (hideGeneField.GetValue(extension) is bool hide && hide)
				{
					return true;
				}
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 VEF hideGene 失败（" + def.defName + "），按不隐藏处理：\n" + ex, 0x5B170022);
		}
		return false;
	}

	/// <summary>
	/// 取 VEF GeneExtension 挂载到该基因的全身 / 部位 HediffDef（去重，不含 null）。
	/// 仅供“其他效果”文字提示使用：Hediff 属运行时连锁附带效果，其阶段属性 / 系数不进入任何统计；
	/// 未装 VEF、无扩展或读取异常时返回空列表。结果按 GeneDef 缓存，换局 / 重载由 <see cref="ClearCaches"/> 清掉。
	/// </summary>
	public static List<HediffDef> GetExtensionHediffDefs(GeneDef? def)
	{
		EnsureResolved();
		if (!available || def == null)
		{
			return EmptyHediffList;
		}
		lock (SyncRoot)
		{
			if (ExtensionHediffCache.TryGetValue(def, out List<HediffDef>? cached))
			{
				return cached ?? EmptyHediffList;
			}
			List<HediffDef> result = CollectExtensionHediffDefs(def, out bool failed);
			// 异常结果不写缓存，避免一次瞬时错误把该基因永久降级到下次 ClearCaches。
			if (!failed)
			{
				ExtensionHediffCache[def] = result;
			}
			return result;
		}
	}

	private static List<HediffDef> CollectExtensionHediffDefs(GeneDef def, out bool failed)
	{
		failed = false;
		List<HediffDef> result = new();
		if (def.modExtensions == null || geneExtensionType == null)
		{
			return result;
		}
		HashSet<HediffDef> seen = new();
		try
		{
			List<DefModExtension> extensions = def.modExtensions;
			for (int i = 0; i < extensions.Count; i++)
			{
				DefModExtension? extension = extensions[i];
				if (extension == null || !geneExtensionType.IsInstanceOfType(extension))
				{
					continue;
				}
				if (hediffToWholeBodyField?.GetValue(extension) is HediffDef wholeBody && seen.Add(wholeBody))
				{
					result.Add(wholeBody);
				}
				if (hediffsToBodyPartsField?.GetValue(extension) is IEnumerable partList)
				{
					foreach (object? part in partList)
					{
						if (part == null)
						{
							continue;
						}
						if (hediffToBodypartsType != null && !hediffToBodypartsType.IsInstanceOfType(part))
						{
							continue;
						}
						if (partHediffField?.GetValue(part) is HediffDef partHediff && seen.Add(partHediff))
						{
							result.Add(partHediff);
						}
					}
				}
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 VEF 扩展 Hediff 失败（" + def.defName + "），按无扩展 Hediff 处理：\n" + ex, 0x5B170024);
		}
		return result;
	}

	/// <summary>
	/// 该基因是否为“仅角色创建 / 开局可用”基因：AG 把这类基因挂在携带 <see cref="CharacterCreationOnlyTagName"/>
	/// 排除标签的抽象基类上（如 AG_BeginningSummonBase）。结果按 GeneDef 缓存。
	/// 注意：不以 VEF thingSetMaker 作为判据——thingSetMaker 只是开局一次性赠品机制，赠品中途不附带，
	/// 但基因本体效果中途加入仍可能照常生效（AG_MetalEater 即如此）。
	/// </summary>
	public static bool IsCharacterCreationOnly(GeneDef? def)
	{
		EnsureResolved();
		if (def == null)
		{
			return false;
		}
		lock (SyncRoot)
		{
			if (CharacterCreationOnlyCache.TryGetValue(def, out bool cached))
			{
				return cached;
			}
			bool result = ComputeCharacterCreationOnly(def, out bool failed);
			// 异常结果不写缓存，避免一次瞬时错误把该基因永久降级到下次 ClearCaches。
			if (!failed)
			{
				CharacterCreationOnlyCache[def] = result;
			}
			return result;
		}
	}

	private static bool ComputeCharacterCreationOnly(GeneDef def, out bool failed)
	{
		failed = false;
		try
		{
			List<string>? tags = def.exclusionTags;
			if (tags == null)
			{
				return false;
			}
			for (int i = 0; i < tags.Count; i++)
			{
				if (string.Equals(tags[i], CharacterCreationOnlyTagName, StringComparison.Ordinal))
				{
					return true;
				}
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 判定 AG 仅开局生效基因失败（" + def.defName + "），按否处理：\n" + ex, 0x5B170025);
		}
		return false;
	}

	/// <summary>该 GeneDef 的 geneClass 是否为 AG“加入即自我替换”基因。</summary>
	public static bool IsSelfReplacingDef(GeneDef? def)
	{
		return IsSelfReplacingType(def?.geneClass);
	}

	/// <summary>该基因类型（geneClass）是否为 AG“加入即自我替换”基因；结果按 Type 缓存。</summary>
	public static bool IsSelfReplacingType(Type? type)
	{
		if (type == null)
		{
			return false;
		}
		EnsureResolved();
		if (selfReplacingTypes.Count == 0)
		{
			return false;
		}
		lock (SyncRoot)
		{
			if (SelfReplacingTypeCache.TryGetValue(type, out bool cached))
			{
				return cached;
			}
			bool result = false;
			bool failed = false;
			try
			{
				result = IsAssignableToAny(type, selfReplacingTypes);
			}
			catch (Exception ex)
			{
				failed = true;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 判定 AG 自我替换基因失败（" + type.FullName + "），按否处理：\n" + ex, 0x5B170023);
			}
			// 异常结果不写缓存，避免一次瞬时错误把该类型永久降级到下次 ClearCaches。
			if (!failed)
			{
				SelfReplacingTypeCache[type] = result;
			}
			return result;
		}
	}

	/// <summary>该 GeneDef 的 geneClass 是否为“生效条件依赖实时角色状态、无 pawn 上下文无法确认”的基因。</summary>
	public static bool IsConditionUnconfirmedDef(GeneDef? def)
	{
		return IsConditionUnconfirmedType(def?.geneClass);
	}

	/// <summary>该基因类型（geneClass）是否为条件依赖实时状态的基因；结果按 Type 缓存。</summary>
	public static bool IsConditionUnconfirmedType(Type? type)
	{
		if (type == null)
		{
			return false;
		}
		EnsureResolved();
		if (conditionUnconfirmedTypes.Count == 0)
		{
			return false;
		}
		lock (SyncRoot)
		{
			if (ConditionUnconfirmedTypeCache.TryGetValue(type, out bool cached))
			{
				return cached;
			}
			bool result = false;
			bool failed = false;
			try
			{
				result = IsAssignableToAny(type, conditionUnconfirmedTypes);
			}
			catch (Exception ex)
			{
				failed = true;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 判定条件门禁基因失败（" + type.FullName + "），按否处理：\n" + ex, 0x5B170026);
			}
			// 异常结果不写缓存，避免一次瞬时错误把该类型永久降级到下次 ClearCaches。
			if (!failed)
			{
				ConditionUnconfirmedTypeCache[type] = result;
			}
			return result;
		}
	}
}
