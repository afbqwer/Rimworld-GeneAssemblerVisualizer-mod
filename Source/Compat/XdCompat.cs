using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// Xenotype Descriptions（创意工坊 3832924427，packageId lakinmanheim.xenotypedescriptions，
/// 程序集 XenotypeDescriptions，命名空间 LocalRimworld.XenotypeDescriptions）可选兼容层。
///
/// 该模组把自定义的异种简介保存在以对象实例为键的内存表 DescriptionStore（ConditionalWeakTable）中，
/// 并依赖原版方法上的补丁读写：基因装配器底部按钮、模板保存 / 加载回调、Xenogerm 植入与存档等。
/// 本模组的新版装配器整窗接管了 GeneCreationDialogBase.DoWindowContents，不会经过上述原版回调，
/// 因此通过本兼容层直接读写同一份 DescriptionStore，并把简介接入本模组的模板库、全局模板与转换流程。
///
/// 全部成员通过反射访问，不编译期引用 XenotypeDescriptions.dll；未安装时保持完全静默、
/// 所有接口退化为空操作。已安装但关键成员缺失时输出一次结构化诊断并禁用兼容。
/// </summary>
internal static partial class XdCompat
{
	private const string XdAssemblyName = "XenotypeDescriptions";

	private const string StoreTypeName = "LocalRimworld.XenotypeDescriptions.DescriptionStore";

	private const string ResolverTypeName = "LocalRimworld.XenotypeDescriptions.DescriptionResolver";

	private const string EditingTypeName = "LocalRimworld.XenotypeDescriptions.TemplateEditing";

	private static readonly object SyncRoot = new();

	private static volatile bool resolved;

	private static bool installed;

	private static bool available;

	private static Assembly? xdAssembly;

	private static Type? storeType;

	private static Type? resolverType;

	private static Type? editingType;

	private static MethodInfo? storeGetMethod;

	private static MethodInfo? storeSetMethod;

	private static MethodInfo? resolverForGenesMethod;

	private static MethodInfo? openDescriptionMethod;

	private static bool invokeErrorLogged;

	/// <summary>是否已加载 Xenotype Descriptions 程序集。</summary>
	public static bool IsInstalled
	{
		get
		{
			EnsureResolved();
			return installed;
		}
	}

	/// <summary>简介读写兼容是否完整可用（关键类型与成员探测通过）。</summary>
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
				ResolveCore();
			}
			catch (Exception ex)
			{
				installed = false;
				available = false;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] Xenotype Descriptions 简介兼容层初始化异常，已禁用兼容：\n" + ex, 0x4A1B2C90);
			}
			finally
			{
				resolved = true;
			}
		}
	}

	private static void ResolveCore()
	{
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		for (int i = 0; i < assemblies.Length; i++)
		{
			Assembly assembly = assemblies[i];
			if (string.Equals(assembly.GetName().Name, XdAssemblyName, StringComparison.OrdinalIgnoreCase))
			{
				xdAssembly = assembly;
				break;
			}
		}

		const BindingFlags StaticAny = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
		if (xdAssembly == null)
		{
			// 兜底：程序集名变化时按稳定类型名反查所属程序集；找不到则视为未安装，保持静默。
			for (int i = 0; i < assemblies.Length; i++)
			{
				Type? probe = assemblies[i].GetType(StoreTypeName, throwOnError: false);
				if (probe != null)
				{
					xdAssembly = assemblies[i];
					break;
				}
			}
		}
		if (xdAssembly == null)
		{
			return;
		}
		installed = true;

		List<string> missing = new();
		storeType = xdAssembly.GetType(StoreTypeName, throwOnError: false);
		resolverType = xdAssembly.GetType(ResolverTypeName, throwOnError: false);
		editingType = xdAssembly.GetType(EditingTypeName, throwOnError: false);
		if (storeType == null)
		{
			missing.Add("类型缺失：" + StoreTypeName);
		}
		if (resolverType == null)
		{
			missing.Add("类型缺失：" + ResolverTypeName);
		}
		if (editingType == null)
		{
			missing.Add("类型缺失：" + EditingTypeName);
		}

		storeGetMethod = RequireMethod(missing, storeType, "Get", StaticAny, typeof(string), typeof(object));
		storeSetMethod = RequireMethod(missing, storeType, "Set", StaticAny, typeof(void), typeof(object), typeof(string));
		resolverForGenesMethod = RequireMethod(missing, resolverType, "ForGenes", StaticAny, typeof(string), typeof(IEnumerable<GeneDef>));
		openDescriptionMethod = RequireMethod(missing, editingType, "OpenDescription", StaticAny, typeof(void), typeof(GeneCreationDialogBase), typeof(string));

		if (missing.Count > 0)
		{
			available = false;
			LogResolutionFailure(missing);
			return;
		}
		available = true;
	}

	private static MethodInfo? RequireMethod(List<string> missing, Type? declaringType, string name, BindingFlags flags, Type expectedReturn, params Type[] parameterTypes)
	{
		if (declaringType == null)
		{
			return null;
		}
		MethodInfo? method = declaringType.GetMethod(name, flags, binder: null, types: parameterTypes, modifiers: null);
		if (method == null)
		{
			missing.Add("方法缺失：" + declaringType.FullName + "." + name + "(" + FormatParameterTypes(parameterTypes) + ")");
			return null;
		}
		if (method.ReturnType != expectedReturn)
		{
			missing.Add("方法签名不匹配：" + declaringType.FullName + "." + name + " 返回 " + method.ReturnType.Name + "，期望 " + expectedReturn.Name);
			return null;
		}
		return method;
	}

	private static string FormatParameterTypes(Type[] parameterTypes)
	{
		StringBuilder sb = new();
		for (int i = 0; i < parameterTypes.Length; i++)
		{
			if (i > 0)
			{
				sb.Append(", ");
			}
			sb.Append(parameterTypes[i].Name);
		}
		return sb.ToString();
	}

	private static void LogInvokeErrorOnce(string member, Exception ex)
	{
		if (invokeErrorLogged)
		{
			return;
		}
		invokeErrorLogged = true;
		Exception root = ex is TargetInvocationException { InnerException: not null } tie ? tie.InnerException! : ex;
		Log.ErrorOnce("[AsqGeneAssemblerPreview] 调用 Xenotype Descriptions 的 " + member + " 失败，相关简介功能已跳过：\n" + root, 0x4A1B2C91);
	}

	/// <summary>与 Xenotype Descriptions 的 DescriptionStore.Normalize 同口径的纯文本规整（不依赖其是否加载）。</summary>
	public static string Normalize(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return string.Empty;
		}
		return text!.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
	}

	/// <summary>
	/// 尝试读取对象上的自定义简介：成功返回 true（没有自定义简介时 description 为 null）；
	/// 兼容不可用或运行期反射调用失败返回 false，调用方据此区分“没有简介”与“读取失败”。
	/// </summary>
	public static bool TryGetDescription(object? owner, out string? description)
	{
		description = null;
		if (owner == null || !IsAvailable)
		{
			return false;
		}
		try
		{
			description = storeGetMethod!.Invoke(null, new object?[] { owner }) as string;
			return true;
		}
		catch (Exception ex)
		{
			LogInvokeErrorOnce("DescriptionStore.Get", ex);
			return false;
		}
	}

	/// <summary>读取对象上的自定义简介；没有自定义简介、兼容不可用或读取失败时返回 null。</summary>
	public static string? GetDescription(object? owner)
	{
		return TryGetDescription(owner, out string? description) ? description : null;
	}

	/// <summary>写入 / 清除对象上的自定义简介（null 或空白表示清除）。</summary>
	public static void SetDescription(object? owner, string? text)
	{
		if (owner == null || !IsAvailable)
		{
			return;
		}
		try
		{
			storeSetMethod!.Invoke(null, new object?[] { owner, text });
		}
		catch (Exception ex)
		{
			LogInvokeErrorOnce("DescriptionStore.Set", ex);
		}
	}

	/// <summary>把来源对象的自定义简介复制到目标对象（等价于 Xenotype Descriptions 的 DescriptionStore.Copy）。</summary>
	public static void CopyDescription(object? source, object? target)
	{
		if (source == null || target == null || !IsAvailable)
		{
			return;
		}
		SetDescription(target, GetDescription(source));
	}

	/// <summary>按基因列表生成 Xenotype Descriptions 的自动简介占位文本；无自动简介时返回 null。</summary>
	public static string? ResolveAutoDescription(IEnumerable<GeneDef>? genes)
	{
		if (genes == null || !IsAvailable)
		{
			return null;
		}
		try
		{
			return resolverForGenesMethod!.Invoke(null, new object?[] { genes }) as string;
		}
		catch (Exception ex)
		{
			LogInvokeErrorOnce("DescriptionResolver.ForGenes", ex);
			return null;
		}
	}

	/// <summary>打开 Xenotype Descriptions 自带的简介编辑窗口（确认后直接写回 dialog 的简介）。</summary>
	public static bool OpenDescriptionEditor(GeneCreationDialogBase? dialog, string? name)
	{
		if (dialog == null || !IsAvailable)
		{
			return false;
		}
		try
		{
			openDescriptionMethod!.Invoke(null, new object?[] { dialog, name ?? string.Empty });
			return true;
		}
		catch (Exception ex)
		{
			LogInvokeErrorOnce("TemplateEditing.OpenDescription", ex);
			return false;
		}
	}

	/// <summary>
	/// 读取模板来源条目上保存的自定义简介（不含自动简介）：
	/// 本存档模板 / 自定义异种型取 DescriptionStore，全局模板取 ExportedTemplate.description。
	/// 兼容不可用时一律返回空串。
	/// </summary>
	public static string GetStoredDescription(IGeneSource? source)
	{
		if (source == null || !IsAvailable)
		{
			return string.Empty;
		}
		string? raw = null;
		if (source.Template != null)
		{
			raw = GetDescription(source.Template);
		}
		else if (source.Exported != null)
		{
			raw = source.Exported.description;
		}
		else if (source.CustomXenotype != null)
		{
			raw = GetDescription(source.CustomXenotype);
		}
		return Normalize(raw);
	}

	/// <summary>把模板来源的自定义简介同步到装配器对话框；来源没有自定义简介时清掉对话框上的旧简介，避免残留。</summary>
	public static void ApplySourceDescriptionToDialog(GeneCreationDialogBase? dialog, IGeneSource? source)
	{
		if (dialog == null || !IsAvailable)
		{
			return;
		}
		string desc = GetStoredDescription(source);
		SetDescription(dialog, desc.Length > 0 ? desc : null);
	}

	/// <summary>
	/// 模板选择器预览用的简介文本：优先自定义简介，没有时按已解析基因回退到自动简介。
	/// 异种型定义沿用原版说明，不在此处返回。
	/// </summary>
	public static string GetEntryDisplayDescription(XenogermTemplateEntry? entry)
	{
		if (entry == null || !IsAvailable || entry.Kind == GeneSourceKind.XenotypeDef)
		{
			return string.Empty;
		}
		string stored = GetStoredDescription(entry.Source);
		if (stored.Length > 0)
		{
			return stored;
		}
		List<GeneDef> genes = new();
		HashSet<GeneDef> seen = new();
		for (int p = 0; p < entry.Packs.Count; p++)
		{
			GeneSet? resolved = entry.Packs[p].Resolved;
			if (resolved == null)
			{
				continue;
			}
			List<GeneDef> packGenes = resolved.GenesListForReading;
			for (int i = 0; i < packGenes.Count; i++)
			{
				GeneDef? gene = packGenes[i];
				if (gene != null && seen.Add(gene))
				{
					genes.Add(gene);
				}
			}
		}
		return Normalize(ResolveAutoDescription(genes));
	}

	/// <summary>读取小人当前展示的异种简介（Xenotype Descriptions 的 getter 补丁已覆盖自定义 / 自动简介）。</summary>
	public static string? GetPawnDescription(Pawn? pawn)
	{
		if (pawn?.genes == null || !IsAvailable)
		{
			return null;
		}
		try
		{
			return pawn.genes.XenotypeDescShort;
		}
		catch
		{
			return null;
		}
	}
}