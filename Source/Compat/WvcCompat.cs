using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// WVC - Xenotypes and Genes（工坊 2886992038）可选兼容层：全部通过反射探测，编译期不引用其 DLL。
/// 未安装 WVC 或探测失败时，所有接口退化为“无 WVC 的原版语义”；第三方访问一律包 try-catch，
/// 不在 UI 绘制 / 提示 / 缓存构建路径抛异常。反射成员首次解析后缓存；基因类是否实现 WVC 接口按 Type 缓存。
/// 约定：
/// 1) 只读取第三方 / 原版字段与属性 getter；本类不反射调用第三方方法、不构造第三方对象、不创建第三方委托、不写第三方字段。
/// 2) 类型 / 成员缺失或签名不匹配时，由 WvcCompat.Diagnostics.cs 一次性汇总诊断报告（见 ResolveMembers）。
/// </summary>
internal static partial class WvcCompat
{
	private const string BiotechTypeName = "WVC_XenotypesAndGenes.WVC_Biotech";

	private const string SettingsTypeName = "WVC_XenotypesAndGenes.WVC_BiotechSettings";

	private const string UnverridableInterfaceName = "WVC_XenotypesAndGenes.IGeneUnoverridable";

	// 依附子基因接口：实现者通过 MasterClass 属性声明主控基因类型，其 Active 要求主控基因在 pawn 基因树中存在。
	private const string DisconnectableInterfaceName = "WVC_XenotypesAndGenes.IGeneDisconnectable";

	// 不可核验的纯全局状态依赖基因（保守按生效最小集合，仅此一条；附反编译证据见 IsHivemindDependantConservativeActive）。
	private const string HivemindDependantTypeName = "WVC_XenotypesAndGenes.Gene_Hivemind_Dependant";

	private const string OverOverrideMechanicSetting = "enable_OverOverridableGenesMechanic";

	private const string MechanicsTriggersSetting = "harmony_EnableGenesMechanicsTriggers";

	private const string HideGenesSetting = "hideXaGGenes";

	// 与 WVC IsXenoGenesDef() 口径一致：主包 GeneDef 的 PackageId 含此标记（不包含其 ultraexpansion 附属包）。
	private const string MainPackageIdMarker = "wvc.sergkart.races.biotech";

	private static readonly object SyncRoot = new();

	private static bool resolved;

	private static bool available;

	private static Type? biotechType;

	private static Type? settingsType;

	private static Type? unverridableInterfaceType;

	private static Type? disconnectableInterfaceType;

	private static Type? hivemindDependantType;

	private static FieldInfo? settingsStaticField;

	// WVC 设置对象实例（WVC 构造函数中 GetSettings 一次，会话内稳定）；只缓存实例引用，布尔字段仍每次实时读取。
	private static object? settingsInstance;

	private static FieldInfo? overOverrideField;

	private static FieldInfo? triggersField;

	private static FieldInfo? hideGenesField;

	// geneClass Type -> 是否实现 IGeneUnoverridable（含基类 / 接口继承）；Def 重载后由 ClearCaches 清掉。
	private static readonly Dictionary<Type, bool> UnverridableTypeCache = new();

	// geneClass Type -> 是否属于不可核验的 Hivemind 保守生效集；Def 重载后由 ClearCaches 清掉。
	private static readonly Dictionary<Type, bool> HivemindConservativeActiveCache = new();

	// geneClass Type -> 主控依附子基因的主控基因类型；缓存里 typeof(Gene) 表示“实现了接口但 MasterClass 为基类默认值”，
	// null 槽位在字典中用 typeof(Gene) 占位，避免与“尚未探测”混淆。Def 重载后由 ClearCaches 清掉。
	private static readonly Dictionary<Type, Type?> MasterGeneTypeCache = new();

	/// <summary>WVC 是否安装（探测到其设置类型即视为已安装）。</summary>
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
				available = false;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] WVC 兼容初始化失败，按未安装 WVC 处理：\n" + ex, 0x5B170011);
			}
		}
	}

	private static void ResolveMembers()
	{
		ResetMembers();
		available = false;

		Assembly? wvcAssembly = FindWvcAssembly();
		Type? settingsProbe = AccessTools.TypeByName(SettingsTypeName);
		if (settingsProbe != null)
		{
			wvcAssembly ??= settingsProbe.Assembly;
		}
		else if (wvcAssembly == null)
		{
			// 未安装 WVC：保持静默，所有接口按原版语义退化。
			return;
		}

		WvcDiagnosticReport report = new();
		if (settingsProbe == null)
		{
			report.Issue(FeaturePicker, ImpactPicker,
				$"类型 {SettingsTypeName} 未找到（WVC 程序集已加载，可能已改名或移动命名空间）");
			report.DumpWvcAssembly(wvcAssembly);
			PublishDiagnosticReport(report, wvcAssembly);
			return;
		}
		report.Pass();
		settingsType = settingsProbe;

		// 反向覆盖判定：WVC_Biotech 静态 settings 字段、IGeneUnoverridable 接口、两个机制开关 bool。
		biotechType = AccessTools.TypeByName(BiotechTypeName);
		if (biotechType == null)
		{
			report.Issue(FeatureReverse, ImpactReverse, $"类型 {BiotechTypeName} 未找到");
			report.DumpWvcAssembly(wvcAssembly);
		}
		else
		{
			report.Pass();
			settingsStaticField = ProbeField(biotechType, "settings", PublicStatic, settingsType, FeatureReverse, ImpactReverse, report);
		}

		unverridableInterfaceType = AccessTools.TypeByName(UnverridableInterfaceName);
		if (unverridableInterfaceType == null)
		{
			report.Issue(FeatureReverse, ImpactReverse, $"类型 {UnverridableInterfaceName} 未找到");
			report.DumpType(settingsType);
		}
		else
		{
			report.Pass();
		}

		overOverrideField = ProbeField(settingsType, OverOverrideMechanicSetting, PublicInstance, typeof(bool), FeatureReverse, ImpactReverse, report);
		triggersField = ProbeField(settingsType, MechanicsTriggersSetting, PublicInstance, typeof(bool), FeatureReverse, ImpactReverse, report);

		// 选择器隐藏标记：hideXaGGenes bool。
		hideGenesField = ProbeField(settingsType, HideGenesSetting, PublicInstance, typeof(bool), FeaturePicker, ImpactPicker, report);

		// 主控依附子基因 Active：探测 IGeneDisconnectable 接口（MasterClass 主控类型声明所在）。
		disconnectableInterfaceType = AccessTools.TypeByName(DisconnectableInterfaceName);
		if (disconnectableInterfaceType == null)
		{
			report.Issue(FeatureBypass, ImpactBypass, $"类型 {DisconnectableInterfaceName} 未找到");
			report.DumpWvcAssembly(wvcAssembly);
		}
		else
		{
			report.Pass();
		}

		// 不可核验的纯全局状态依赖基因（Hivemind 归属）：探测保守生效旁路目标类型。
		hivemindDependantType = AccessTools.TypeByName(HivemindDependantTypeName);
		if (hivemindDependantType == null)
		{
			report.Issue(FeatureBypass, ImpactBypass, $"类型 {HivemindDependantTypeName} 未找到");
			report.DumpWvcAssembly(wvcAssembly);
		}
		else
		{
			report.Pass();
		}

		available = settingsType != null;
		PublishDiagnosticReport(report, wvcAssembly);
	}

	private static void ResetMembers()
	{
		biotechType = null;
		settingsType = null;
		unverridableInterfaceType = null;
		disconnectableInterfaceType = null;
		hivemindDependantType = null;
		settingsStaticField = null;
		settingsInstance = null;
		overOverrideField = null;
		triggersField = null;
		hideGenesField = null;
	}

	/// <summary>取 WVC 设置单例并缓存引用；反射取值异常向上抛给调用方统一兜底。布尔字段不缓存。</summary>
	private static object? GetCachedSettingsInstance()
	{
		EnsureResolved();
		if (settingsInstance != null)
		{
			return settingsInstance;
		}
		settingsInstance = settingsStaticField != null ? settingsStaticField.GetValue(null) : null;
		return settingsInstance;
	}

	/// <summary>换局 / 读档 / 重载 Defs 时清空进程级缓存，下次调用重新探测。</summary>
	public static void ClearCaches()
	{
		lock (SyncRoot)
		{
			UnverridableTypeCache.Clear();
			MasterGeneTypeCache.Clear();
			HivemindConservativeActiveCache.Clear();
			ResetMembers();
			resolved = false;
			available = false;
		}
	}

	/// <summary>
	/// WVC 的 OverOverridable 反向覆盖机制在运行时是否生效。
	/// 未装 WVC、设置读取失败、机制关闭或触发器补丁未注册时均返回 false（回退原版覆盖规则）。
	/// 布尔字段每次调用实时读取，避免设置界面改动后滞留旧值；只缓存反射成员、设置单例引用与设置对象类型。
	/// </summary>
	public static bool ReverseOverrideActive()
	{
		EnsureResolved();
		if (!available)
		{
			return false;
		}
		try
		{
			object? settings = GetCachedSettingsInstance();
			if (settings == null)
			{
				return false;
			}
			// Gene.OverrideBy 后置补丁（Notify_OverriddenBy 触发点）只在触发器开关打开时注册；
			// 未注册时反向覆盖在真实游戏中不会发生。字段缺失时不设此门禁。
			if (triggersField != null && triggersField.GetValue(settings) is bool triggers && !triggers)
			{
				return false;
			}
			if (overOverrideField != null && overOverrideField.GetValue(settings) is bool mechanic)
			{
				return mechanic;
			}
			return false;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 WVC 反向覆盖设置失败，按未启用处理：\n" + ex, 0x5B170012);
			return false;
		}
	}

	/// <summary>该基因类型（geneClass）是否实现 WVC IGeneUnoverridable（含基类 / 接口继承）。</summary>
	public static bool IsUnverridableType(Type? type)
	{
		EnsureResolved();
		if (type == null)
		{
			return false;
		}
		lock (SyncRoot)
		{
			if (UnverridableTypeCache.TryGetValue(type, out bool cached))
			{
				return cached;
			}
			bool result = false;
			bool failed = false;
			try
			{
				result = unverridableInterfaceType != null && unverridableInterfaceType.IsAssignableFrom(type);
			}
			catch (Exception ex)
			{
				failed = true;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 探测 WVC IGeneUnoverridable 失败（" + type.FullName + "），按非不可覆盖处理：\n" + ex, 0x5B170013);
			}
			// 异常结果不写缓存，避免一次瞬时错误把该类型永久降级到下次 ClearCaches。
			if (!failed)
			{
				UnverridableTypeCache[type] = result;
			}
			return result;
		}
	}

	/// <summary>该 GeneDef 的 geneClass 是否实现 WVC IGeneUnoverridable。</summary>
	public static bool IsUnverridableDef(GeneDef? def)
	{
		return IsUnverridableType(def?.geneClass);
	}

	/// <summary>
	/// 该类型是否属于「不可核验的纯全局状态依赖 → 保守按生效」最小集合（当前仅 <c>Gene_Hivemind_Dependant</c>）。
	/// 反编译证据（WVC DLL）：
	/// <list type="bullet">
	/// <li><c>Gene_Hivemind_Dependant.Active = InHivemind && base.Active</c>，<c>InHivemind => HivemindUtility.InHivemind_Safe(pawn)</c>；</li>
	/// <li><c>InHivemind_Safe(pawn)</c>：私有静态缓存 <c>cachedPawns == null</c> 时返回 false，否则 <c>cachedPawns.Contains(pawn)</c>；</li>
	/// <li><c>cachedPawns</c> 由 <c>GameComponent.HivemindCache</c> 殖民者 + <c>PawnsFinder</c> 活人殖民者构建，预览 detached / shadow pawn 从未注册进该列表，getter 会静默返回 false，造成该基因被抑制、漏算代谢与效果。</li>
	/// </list>
	/// 该蜂巢归属状态无法从 detached 基因字段或模拟集推导；保守方向选「按生效」而非「按不生效」：
	/// 与 BS / AG 阶段 4 同一口径——不可核验的状态依赖不主动抑制（避免漏算）；只有确定性失败（覆盖、年龄 / 种族门禁、主控依附不在场）才判不生效。
	/// </summary>
	public static bool IsHivemindDependantConservativeActive(Type? type)
	{
		EnsureResolved();
		if (!available || type == null || hivemindDependantType == null)
		{
			return false;
		}
		lock (SyncRoot)
		{
			if (HivemindConservativeActiveCache.TryGetValue(type, out bool cached))
			{
				return cached;
			}
			bool result = false;
			bool failed = false;
			try
			{
				result = hivemindDependantType.IsAssignableFrom(type);
			}
			catch (Exception ex)
			{
				failed = true;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 探测 WVC Hivemind 依附基因类型失败（" + type.FullName + "），按非保守旁路处理：\n" + ex, 0x5B170017);
			}
			// 异常结果不写缓存，避免一次瞬时错误把该类型永久降级。
			if (!failed)
			{
				HivemindConservativeActiveCache[type] = result;
			}
			return result;
		}
	}

	/// <summary>
	/// 判断该基因是否为 WVC “主控依附子基因”：实现 <c>IGeneDisconnectable</c> 且其 <c>MasterClass</c>
	/// 属性声明了非默认主控基因类型。命中时 <paramref name="masterType"/> 输出主控基因类型（按 geneClass 基类链匹配）。
	/// 预览按“主控是否在模拟集内”自行复刻其 Active 判定，不调用 WVC 自定义 Active getter；结果按 Type 缓存。
	/// 未装 WVC / 接口缺失 / 非主控依附时返回 false。
	/// </summary>
	public static bool TryGetMasterGeneType(Gene? gene, out Type? masterType)
	{
		masterType = null;
		EnsureResolved();
		if (!available || gene == null || disconnectableInterfaceType == null)
		{
			return false;
		}
		Type type = gene.GetType();
		lock (SyncRoot)
		{
			if (MasterGeneTypeCache.TryGetValue(type, out Type? cached))
			{
				if (cached == typeof(Gene))
				{
					return false;
				}
				masterType = cached;
				return true;
			}
			Type? result = null;
			bool failed = false;
			try
			{
				if (disconnectableInterfaceType.IsAssignableFrom(type))
				{
					PropertyInfo? masterProperty = type.GetProperty("MasterClass", PublicInstance);
					if (masterProperty?.GetGetMethod() != null)
					{
						// MasterClass 为只读属性 getter（口径允许）；WVC 实现仅返回一个 typeof 常量，无副作用。
						if (masterProperty.GetValue(gene) is Type master && master != typeof(Gene))
						{
							result = master;
						}
					}
				}
			}
			catch (Exception ex)
			{
				failed = true;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 WVC 主控依附基因类型失败（" + type.FullName + "），按非依附处理：\n" + ex, 0x5B170016);
			}
			// 异常结果不写缓存，避免一次瞬时错误把该类型永久降级。
			if (!failed)
			{
				MasterGeneTypeCache[type] = result ?? typeof(Gene);
			}
			if (result == null)
			{
				return false;
			}
			masterType = result;
			return true;
		}
	}

	/// <summary>
	/// 基因是否应从我方基因选择器（沙盒库 / 搜索索引）隐藏。
	/// 反编译核对：WVC 的 hideXaGGenes 给 <see cref="GeneUtility.GenesInOrder"/> 挂后置补丁过滤
	/// <c>IsXenoGenesDef()</c> 主包基因（PackageId 含 wvc.sergkart.races.biotech）；该过滤后的列表
	/// 同时被原版 <c>Overrides</c> / <c>NonOverriddenGenes</c> 用于 IndexOf 覆盖比较，因此开关开启时
	/// 不仅影响选择器展示，也影响游戏内覆盖胜负与代谢复刻（见预览顺序索引的隐藏口径）。
	/// 开关运行时可变，这里每次实时读取设置，不缓存布尔值；读取失败按“不隐藏”处理。
	/// </summary>
	public static bool ShouldHideInPicker(GeneDef? def)
	{
		return IsHiddenMainPackGene(def);
	}

	/// <summary>hideXaGGenes 原始开关（不区分主包）；读取失败按 false。供顺序索引快照判断开关是否发生变化。</summary>
	public static bool HideGenesSettingActive()
	{
		EnsureResolved();
		if (!available)
		{
			return false;
		}
		try
		{
			object? settings = GetCachedSettingsInstance();
			if (settings == null)
			{
				return false;
			}
			return hideGenesField != null && hideGenesField.GetValue(settings) is bool hide && hide;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 WVC 隐藏基因设置失败，按不隐藏处理：\n" + ex, 0x5B170015);
			return false;
		}
	}

	/// <summary>该基因是否在 hideXaGGenes=true 时被 WVC 从 GenesInOrder 过滤（主包基因且开关开启）。</summary>
	public static bool IsHiddenMainPackGene(GeneDef? def)
	{
		if (def == null || !IsMainPackGene(def))
		{
			return false;
		}
		return HideGenesSettingActive();
	}

	/// <summary>该 GeneDef 是否属于 WVC 主包（PackageId 含主包标记，不含 ultraexpansion 附属包）。</summary>
	public static bool IsMainPackGene(GeneDef? def)
	{
		if (def == null)
		{
			return false;
		}
		ModContentPack? pack = def.modContentPack;
		return pack != null && !pack.PackageId.NullOrEmpty() && pack.PackageId.Contains(MainPackageIdMarker);
	}
}
