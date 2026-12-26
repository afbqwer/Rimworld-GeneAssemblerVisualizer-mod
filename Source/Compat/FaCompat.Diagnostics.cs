using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// FacialAnimation 兼容层的结构化反射探测诊断：校验控制器组件的 FaceType / FaceColor / FaceSecondColor 属性、
/// raceName 字段、SetDirty() 与 SetGeneChanged()。
/// 未安装 FA 时保持静默；成员缺失或签名不匹配时一次性输出详细清单并降级；全部通过时只记录一行探测通过信息。
/// 结构与 <see cref="HarCompat"/> / <see cref="BsCompat"/> 的 Diagnostics 保持一致。
/// </summary>
internal static partial class FaCompat
{
	private const string FaAssemblyName = "FacialAnimation";

	private const string ControllerInterfaceTypeName = "FacialAnimation.IFacialAnimationController";

	private const string FaceTypeDefTypeName = "FacialAnimation.FaceTypeDef";

	private const string EyeballCompTypeName = "EyeballControllerComp";

	private const string FeatureFaceReset = "FacialAnimation 脸型状态清理";

	private const string ImpactFaceReset = "复用影子 Pawn 时无法重置被改写的外种族 FA 脸型（后续外观预览可能持续显示外种族脸）";

	private const string FeatureStateCopy = "FacialAnimation 外观状态复制";

	private const string ImpactStateCopy = "影子 Pawn 无法复制角色在 FacialAnimation 中自定义的眼色 / 脸型，外观预览可能不显示角色实际外观";

	private const string FeatureGeneRefresh = "FacialAnimation 基因刷新通知";

	private const string ImpactGeneRefresh = "影子 Pawn 切换模拟基因后无法通知 FacialAnimation 重算基因眼色 / 基因脸型，外观预览可能不随基因更新";

	private const int MaxDumpMembers = 300;

	private const int MaxDumpAssemblyTypes = 400;

	private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

	private static readonly object SyncRoot = new();

	private static bool resolved;

	private static bool available;

	private static bool probeOkLogged;

	private static bool probeFailureLogged;

	private sealed class FaIssue
	{
		internal readonly string Feature;

		internal readonly string Impact;

		internal readonly string Detail;

		internal FaIssue(string feature, string impact, string detail)
		{
			Feature = feature;
			Impact = impact;
			Detail = detail;
		}
	}

	private sealed class FaDiagnosticReport
	{
		private readonly List<FaIssue> issues = new();

		private readonly List<Type> dumpTypes = new();

		private readonly HashSet<Type> dumpTypeSet = new();

		private bool dumpFaAssemblyTypes;

		private Assembly? faAssembly;

		internal int CheckedCount;

		internal bool HasIssues => issues.Count > 0;

		internal void Pass()
		{
			CheckedCount++;
		}

		internal void Issue(string feature, string impact, string detail)
		{
			issues.Add(new FaIssue(feature, impact, detail));
		}

		internal void DumpType(Type? type)
		{
			if (type != null && dumpTypeSet.Add(type))
			{
				dumpTypes.Add(type);
			}
		}

		internal void DumpFaAssembly(Assembly? assembly)
		{
			faAssembly = assembly;
			dumpFaAssemblyTypes = true;
		}

		internal string Build(Assembly? assembly)
		{
			StringBuilder sb = new();
			sb.Append("[AsqGeneAssemblerPreview] FA 兼容层反射探测发现 ").Append(issues.Count)
				.Append(" 处不匹配（FacialAnimation 版本可能已变更），相关功能已降级。请按以下清单更新 Source/Compat/FaCompat.cs：");
			sb.Append("\nFA 程序集：").Append(DescribeFaAssembly(assembly ?? faAssembly));

			List<(string Feature, string Impact)> groups = new();
			for (int i = 0; i < issues.Count; i++)
			{
				(string Feature, string Impact) key = (issues[i].Feature, issues[i].Impact);
				if (!groups.Contains(key))
				{
					groups.Add(key);
				}
			}
			for (int g = 0; g < groups.Count; g++)
			{
				(string Feature, string Impact) group = groups[g];
				sb.Append("\n【").Append(group.Feature).Append("】").Append(group.Impact).Append("：");
				for (int i = 0; i < issues.Count; i++)
				{
					if (issues[i].Feature == group.Feature && issues[i].Impact == group.Impact)
					{
						sb.Append("\n  - ").Append(issues[i].Detail);
					}
				}
			}

			if (dumpTypes.Count > 0)
			{
				sb.Append("\n实际成员清单（供对照改名 / 改类型）：");
				for (int i = 0; i < dumpTypes.Count; i++)
				{
					AppendTypeMembers(sb, dumpTypes[i]);
				}
			}
			if (dumpFaAssemblyTypes)
			{
				AppendAssemblyTypes(sb, assembly ?? faAssembly);
			}
			return sb.ToString();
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
				resolved = true;
			}
			catch (Exception ex)
			{
				available = false;
				// 探测失败后停止重试，避免每次预览刷新都重新扫描程序集与类型（日志由 ErrorOnce 抑制但开销不会）。
				resolved = true;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] FA 兼容初始化失败，按未安装 FacialAnimation 处理：\n" + ex, 0x5A1700F3);
			}
		}
	}

	private static void ResolveMembers()
	{
		available = false;
		Assembly? faAssembly = FindFaAssembly();
		Type? controllerInterface = AccessTools.TypeByName(ControllerInterfaceTypeName);
		if (controllerInterface != null)
		{
			faAssembly ??= controllerInterface.Assembly;
		}
		resolvedFaAssembly = faAssembly;
		if (faAssembly == null)
		{
			// 未安装 FacialAnimation：保持静默，所有接口退化为空操作。
			return;
		}
		available = true;
		try
		{
			narrowDirtyVerified = faAssembly.ManifestModule.ModuleVersionId == VerifiedFaModuleVersionId;
		}
		catch
		{
			narrowDirtyVerified = false;
		}
		FaDiagnosticReport report = new();

		Type? faceTypeDef = AccessTools.TypeByName(FaceTypeDefTypeName) ?? faAssembly.GetType(FaceTypeDefTypeName);
		if (faceTypeDef == null)
		{
			report.Issue(FeatureFaceReset, ImpactFaceReset, $"类型 {FaceTypeDefTypeName} 未找到（FA 程序集已加载，可能已改名或移动命名空间）");
		}
		else
		{
			report.Pass();
			if (FindField(faceTypeDef, RaceNameFieldName) is { } raceNameField && raceNameField.FieldType == typeof(string))
			{
				report.Pass();
			}
			else
			{
				report.Issue(FeatureFaceReset, ImpactFaceReset,
					$"{faceTypeDef.FullName}.{RaceNameFieldName} 期望 public string 实例字段，实际未找到或类型不匹配");
				report.DumpType(faceTypeDef);
			}
		}

		if (controllerInterface == null)
		{
			report.Issue(FeatureFaceReset, ImpactFaceReset, $"类型 {ControllerInterfaceTypeName} 未找到");
			report.DumpFaAssembly(faAssembly);
			PublishDiagnosticReport(report, faAssembly);
			return;
		}
		report.Pass();

		Type?[] allTypes = GetAssemblyTypes(faAssembly);
		List<Type> controllers = new();
		for (int i = 0; i < allTypes.Length; i++)
		{
			Type? type = allTypes[i];
			if (type == null || !type.IsClass || type.IsAbstract || type.IsGenericTypeDefinition)
			{
				continue;
			}
			if (type.Namespace != FacialAnimationNamespace || !controllerInterface.IsAssignableFrom(type))
			{
				continue;
			}
			controllers.Add(type);
		}
		controllers.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));

		if (controllers.Count == 0)
		{
			report.Issue(FeatureFaceReset, ImpactFaceReset, "未找到任何具体的 FacialAnimation 控制器组件类型（实现 IFacialAnimationController）");
			report.DumpFaAssembly(faAssembly);
			PublishDiagnosticReport(report, faAssembly);
			return;
		}
		report.Pass();

		bool hasEyeballController = false;
		for (int i = 0; i < controllers.Count; i++)
		{
			Type controller = controllers[i];
			PropertyInfo? faceTypeProperty = ProbeFaceTypeProperty(controller, faceTypeDef, report);
			if (faceTypeProperty != null)
			{
				if (ProbeFaceColorProperty(controller, report))
				{
					report.Pass();
				}
			}
			else
			{
				report.Issue(FeatureStateCopy, ImpactStateCopy,
					$"{controller.FullName}.{FaceTypePropertyName} 探测失败，无法复制该控制器的脸型状态");
			}
			if (ProbeSetDirty(controller, report))
			{
				report.Pass();
			}
			if (ProbeSetGeneChanged(controller, report))
			{
				report.Pass();
			}
			if (controller.Name == EyeballCompTypeName)
			{
				hasEyeballController = true;
				if (ProbeFaceSecondColorProperty(controller, report))
				{
					report.Pass();
				}
			}
		}
		if (!hasEyeballController)
		{
			report.Issue(FeatureStateCopy, ImpactStateCopy,
				$"未找到 {EyeballCompTypeName}（无法复制第二眼色 {FaceSecondColorPropertyName}，异色瞳预览会缺失）");
			report.DumpFaAssembly(faAssembly);
		}

		PublishDiagnosticReport(report, faAssembly);
	}

	private static PropertyInfo? ProbeFaceTypeProperty(Type controller, Type? faceTypeDef, FaDiagnosticReport report)
	{
		PropertyInfo? property = controller.GetProperty(FaceTypePropertyName, PublicInstance);
		if (property == null)
		{
			report.Issue(FeatureFaceReset, ImpactFaceReset,
				$"{controller.FullName}.{FaceTypePropertyName} 属性未找到（期望 public 可读写实例属性，类型为 FaceTypeDef 派生）");
			report.DumpType(controller);
			return null;
		}
		if (!property.CanRead || !property.CanWrite || property.GetMethod?.IsPublic != true || property.SetMethod?.IsPublic != true)
		{
			report.Issue(FeatureFaceReset, ImpactFaceReset,
				$"{controller.FullName}.{FaceTypePropertyName} 期望 public 可读写实例属性，实际：{DescribeProperty(property)}");
			report.DumpType(controller);
			return null;
		}
		Type propertyType = property.PropertyType;
		if (!typeof(Def).IsAssignableFrom(propertyType)
			|| (faceTypeDef != null && !faceTypeDef.IsAssignableFrom(propertyType)))
		{
			report.Issue(FeatureFaceReset, ImpactFaceReset,
				$"{controller.FullName}.{FaceTypePropertyName} 类型不匹配：期望 FaceTypeDef 派生（Def），实际：{DescribeType(propertyType)}");
			report.DumpType(controller);
			if (propertyType != controller)
			{
				report.DumpType(propertyType);
			}
			return null;
		}
		report.Pass();
		return property;
	}

	private static bool ProbeSetDirty(Type controller, FaDiagnosticReport report)
	{
		MethodInfo[] methods = controller.GetMethods(PublicInstance);
		MethodInfo? method = null;
		for (int i = 0; i < methods.Length; i++)
		{
			MethodInfo candidate = methods[i];
			if (candidate.Name == SetDirtyMethodName && candidate.GetParameters().Length == 0)
			{
				method = candidate;
				break;
			}
		}
		if (method == null || method.ReturnType != typeof(void))
		{
			string actual = method != null ? DescribeMethod(method) : "未找到 public 无参实例方法";
			report.Issue(FeatureFaceReset, ImpactFaceReset,
				$"{controller.FullName}.{SetDirtyMethodName}() 期望 public void 无参实例方法，实际：{actual}");
			report.DumpType(controller);
			return false;
		}
		return true;
	}

	private static bool ProbeFaceColorProperty(Type controller, FaDiagnosticReport report)
	{
		return ProbeColorProperty(controller, FaceColorPropertyName, FeatureStateCopy, ImpactStateCopy, report);
	}

	private static bool ProbeFaceSecondColorProperty(Type controller, FaDiagnosticReport report)
	{
		return ProbeColorProperty(controller, FaceSecondColorPropertyName, FeatureStateCopy, ImpactStateCopy, report);
	}

	private static bool ProbeColorProperty(Type controller, string propertyName, string feature, string impact, FaDiagnosticReport report)
	{
		PropertyInfo? property = controller.GetProperty(propertyName, PublicInstance);
		if (property == null || !property.CanRead || !property.CanWrite
			|| property.GetMethod?.IsPublic != true || property.SetMethod?.IsPublic != true
			|| property.PropertyType != typeof(Color) || property.GetIndexParameters().Length != 0)
		{
			string actual = property != null ? DescribeProperty(property) : "未找到属性";
			report.Issue(feature, impact,
				$"{controller.FullName}.{propertyName} 期望 public 可读写 Color 实例属性，实际：{actual}");
			report.DumpType(controller);
			return false;
		}
		return true;
	}

	private static bool ProbeSetGeneChanged(Type controller, FaDiagnosticReport report)
	{
		MethodInfo? method = controller.GetMethod(SetGeneChangedMethodName, PublicInstance, null, Type.EmptyTypes, null);
		if (method == null || method.ReturnType != typeof(void))
		{
			string actual = method != null ? DescribeMethod(method) : "未找到 public 无参实例方法";
			report.Issue(FeatureGeneRefresh, ImpactGeneRefresh,
				$"{controller.FullName}.{SetGeneChangedMethodName}() 期望 public void 无参实例方法，实际：{actual}");
			report.DumpType(controller);
			return false;
		}
		return true;
	}

	private static void PublishDiagnosticReport(FaDiagnosticReport report, Assembly? faAssembly)
	{
		if (report.HasIssues)
		{
			if (!probeFailureLogged)
			{
				probeFailureLogged = true;
				Log.ErrorOnce(report.Build(faAssembly), 0x5A1700F2);
			}
			return;
		}
		if (faAssembly != null && !probeOkLogged)
		{
			probeOkLogged = true;
			Log.Message($"[AsqGeneAssemblerPreview] FA 兼容层反射探测通过（{report.CheckedCount} 项）：{DescribeFaAssembly(faAssembly)}");
		}
	}

	/// <summary>在已加载程序集里按名称找 FacialAnimation 程序集；未安装 FA 时返回 null。</summary>
	private static Assembly? FindFaAssembly()
	{
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		for (int i = 0; i < assemblies.Length; i++)
		{
			Assembly assembly = assemblies[i];
			try
			{
				if (string.Equals(assembly.GetName().Name, FaAssemblyName, StringComparison.OrdinalIgnoreCase))
				{
					return assembly;
				}
			}
			catch
			{
				// 动态程序集可能没有名称，忽略即可。
			}
		}
		return AccessTools.TypeByName(ControllerInterfaceTypeName)?.Assembly
			?? AccessTools.TypeByName(FaceTypeDefTypeName)?.Assembly
			?? AccessTools.TypeByName("FacialAnimation.FacialAnimationMod")?.Assembly;
	}

	private static string DescribeFaAssembly(Assembly? assembly)
	{
		if (assembly == null)
		{
			return "未找到 FacialAnimation 程序集";
		}
		string location = string.Empty;
		string fileTime = "未知";
		try
		{
			location = assembly.Location ?? string.Empty;
			if (location.Length > 0 && System.IO.File.Exists(location))
			{
				fileTime = System.IO.File.GetLastWriteTime(location).ToString("yyyy-MM-dd HH:mm");
			}
		}
		catch
		{
			// 仅用于诊断展示，读不到路径 / 时间不影响兼容逻辑。
		}
		return $"{assembly.FullName}；位置：{(location.Length == 0 ? "未知" : location)}；文件时间：{fileTime}";
	}

	private static Type?[] GetAssemblyTypes(Assembly assembly)
	{
		try
		{
			return assembly.GetTypes();
		}
		catch (ReflectionTypeLoadException ex)
		{
			return ex.Types;
		}
		catch
		{
			return Array.Empty<Type>();
		}
	}

	private static string DescribeType(Type? type)
	{
		if (type == null)
		{
			return "null";
		}
		if (type.IsArray)
		{
			return DescribeType(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
		}
		if (type.IsGenericType)
		{
			string name = type.Name;
			int tick = name.IndexOf('`');
			if (tick >= 0)
			{
				name = name.Substring(0, tick);
			}
			Type[] args = type.GetGenericArguments();
			StringBuilder sb = new();
			sb.Append(name).Append('<');
			for (int i = 0; i < args.Length; i++)
			{
				if (i > 0)
				{
					sb.Append(", ");
				}
				sb.Append(DescribeType(args[i]));
			}
			sb.Append('>');
			return sb.ToString();
		}
		return type.Name;
	}

	private static string DescribeProperty(PropertyInfo property)
	{
		string visibility = property.GetMethod?.IsPublic == true && property.SetMethod?.IsPublic == true ? "public" : "non-public";
		return $"{visibility} {DescribeType(property.PropertyType)} {property.Name}（get={property.GetMethod != null}, set={property.SetMethod != null}）";
	}

	private static string DescribeField(FieldInfo field)
	{
		string visibility = field.IsPublic ? "public" : field.IsPrivate ? "private" : field.IsFamily ? "protected" : "non-public";
		return $"{(field.IsStatic ? "static " : "")}{visibility} {DescribeType(field.FieldType)} {field.Name}";
	}

	private static string DescribeMethod(MethodInfo method)
	{
		string visibility = method.IsPublic ? "public" : method.IsPrivate ? "private" : method.IsFamily ? "protected" : "non-public";
		StringBuilder sb = new();
		sb.Append(method.IsStatic ? "static " : "").Append(visibility).Append(' ').Append(DescribeType(method.ReturnType)).Append(' ').Append(method.Name).Append('(');
		ParameterInfo[] parameters = method.GetParameters();
		for (int i = 0; i < parameters.Length; i++)
		{
			if (i > 0)
			{
				sb.Append(", ");
			}
			sb.Append(DescribeType(parameters[i].ParameterType));
		}
		sb.Append(')');
		return sb.ToString();
	}

	private static void AppendTypeMembers(StringBuilder sb, Type type)
	{
		sb.Append("\n▸ ").Append(type.FullName ?? type.Name).Append("：");
		FieldInfo[] fields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
		PropertyInfo[] properties = type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
		MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
		Type[] nestedTypes = type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
		sb.Append("声明字段 ").Append(fields.Length).Append("，属性 ").Append(properties.Length).Append("，方法 ").Append(methods.Length).Append("，嵌套类型 ").Append(nestedTypes.Length);

		List<string> lines = new();
		for (int i = 0; i < fields.Length; i++)
		{
			lines.Add("field " + DescribeField(fields[i]));
		}
		for (int i = 0; i < properties.Length; i++)
		{
			lines.Add("property " + DescribeProperty(properties[i]));
		}
		for (int i = 0; i < methods.Length; i++)
		{
			if (!methods[i].IsSpecialName)
			{
				lines.Add("method " + DescribeMethod(methods[i]));
			}
		}
		lines.Sort(StringComparer.Ordinal);
		int shown = 0;
		for (int i = 0; i < lines.Count; i++)
		{
			if (shown >= MaxDumpMembers)
			{
				sb.Append("\n    …（成员过多，仅显示前 ").Append(MaxDumpMembers).Append(" 个）");
				break;
			}
			sb.Append("\n    ").Append(lines[i]);
			shown++;
		}
		for (int i = 0; i < nestedTypes.Length; i++)
		{
			sb.Append("\n    nested ").Append(nestedTypes[i].FullName ?? nestedTypes[i].Name);
		}
	}

	private static void AppendAssemblyTypes(StringBuilder sb, Assembly? assembly)
	{
		if (assembly == null)
		{
			return;
		}
		Type?[] types = GetAssemblyTypes(assembly);
		List<string> names = new();
		for (int i = 0; i < types.Length; i++)
		{
			Type? type = types[i];
			if (type != null && !type.Name.StartsWith("<", StringComparison.Ordinal))
			{
				names.Add(type.FullName ?? type.Name);
			}
		}
		names.Sort(StringComparer.Ordinal);
		sb.Append("\n▸ FA 程序集中的类型（").Append(names.Count).Append("）：");
		int limit = Math.Min(names.Count, MaxDumpAssemblyTypes);
		for (int i = 0; i < limit; i++)
		{
			sb.Append("\n    ").Append(names[i]);
		}
		if (names.Count > limit)
		{
			sb.Append("\n    …（共 ").Append(names.Count).Append(" 个，仅显示前 ").Append(limit).Append(" 个）");
		}
	}
}
