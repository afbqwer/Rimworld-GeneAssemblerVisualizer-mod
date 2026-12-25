using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

internal static partial class HarCompat
{
	// 各探测条目在诊断日志里的功能分组与降级影响。
	private const string FeatureAppearanceChain = "外形预览（必需链）";
	private const string ImpactAppearanceChain = "HAR 兼容整体不可用，按未安装 HAR 处理";
	private const string FeatureHeadPool = "HAR 头型池";
	private const string ImpactHeadPool = "头型不做 HAR 限制（按原版放行）";
	private const string FeatureBodyPool = "HAR 体型池";
	private const string ImpactBodyPool = "体型裁剪与强制随机体型规则不生效（按原版处理）";
	private const string FeatureStyle = "HAR 样式校验";
	private const string ImpactStyle = "样式限制不生效（按原版放行）";
	private const string FeatureBodyAddon = "HAR 体饰基因";
	private const string ImpactBodyAddon = "带体饰的基因不会被识别为外观基因";
	private const string FeatureBackstory = "HAR 背景强制随机体型";
	private const string ImpactBackstory = "背景检查不生效（不强制随机体型）";
	private const string FeatureGeneGate = "HAR 种族基因限制";
	private const string ImpactGeneGate = "基因限制不生效（CanHaveGene 一律放行）";
	private const string FeatureAlienComp = "HAR 影子角色渲染状态";
	private const string ImpactAlienComp = "影子角色的 HAR 渲染状态无法完整复制 / 同步（预览外观可能与真实角色不一致）";

	private const int MaxDumpMembers = 300;

	private const int MaxDumpAssemblyTypes = 400;

	private static bool probeOkLogged;

	private static bool probeFailureLogged;

	private sealed class HarIssue
	{
		internal readonly string Feature;

		internal readonly string Impact;

		internal readonly string Detail;

		internal HarIssue(string feature, string impact, string detail)
		{
			Feature = feature;
			Impact = impact;
			Detail = detail;
		}
	}

	/// <summary>一次 ResolveMembers 的探测结果：失败条目 + 需要输出的实际成员清单。</summary>
	private sealed class HarDiagnosticReport
	{
		private readonly List<HarIssue> issues = new();

		private readonly List<Type> dumpTypes = new();

		private readonly HashSet<Type> dumpTypeSet = new();

		private bool dumpHarAssemblyTypes;

		private Assembly? harAssembly;

		internal int CheckedCount;

		internal bool HasIssues => issues.Count > 0;

		internal void Pass()
		{
			CheckedCount++;
		}

		internal void Issue(string feature, string impact, string detail)
		{
			issues.Add(new HarIssue(feature, impact, detail));
		}

		internal void DumpType(Type? type)
		{
			if (type != null && dumpTypeSet.Add(type))
			{
				dumpTypes.Add(type);
			}
		}

		internal void DumpHarAssembly(Assembly? assembly)
		{
			harAssembly = assembly;
			dumpHarAssemblyTypes = true;
		}

		internal string Build(Assembly? assembly)
		{
			StringBuilder sb = new();
			sb.Append("[AsqGeneAssemblerPreview] HAR 兼容层反射探测发现 ").Append(issues.Count)
				.Append(" 处不匹配（HAR 版本可能已变更），相关功能已降级。请按以下清单更新 Source/Compat/HarCompat.cs：");
			sb.Append("\nHAR 程序集：").Append(DescribeHarAssembly(assembly ?? harAssembly));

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
			if (dumpHarAssemblyTypes)
			{
				AppendAssemblyTypes(sb, assembly ?? harAssembly);
			}
			return sb.ToString();
		}
	}

	private static void PublishDiagnosticReport(HarDiagnosticReport report, Assembly? harAssembly)
	{
		if (report.HasIssues)
		{
			// 换局 / 读档会重置反射缓存并重新探测，这里只构建并输出一次详细报告，避免重复拼字符串与刷屏。
			if (!probeFailureLogged)
			{
				probeFailureLogged = true;
				Log.ErrorOnce(report.Build(harAssembly), 0x5A17010E);
			}
			return;
		}
		if (harAssembly != null && !probeOkLogged)
		{
			probeOkLogged = true;
			Log.Message($"[AsqGeneAssemblerPreview] HAR 兼容层反射探测通过（{report.CheckedCount} 项）：{DescribeHarAssembly(harAssembly)}");
		}
	}

	/// <summary>在已加载程序集里按名称找 AlienRace 程序集；未安装 HAR 时返回 null。</summary>
	private static Assembly? FindHarAssembly()
	{
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		for (int i = 0; i < assemblies.Length; i++)
		{
			Assembly assembly = assemblies[i];
			try
			{
				if (string.Equals(assembly.GetName().Name, "AlienRace", StringComparison.OrdinalIgnoreCase))
				{
					return assembly;
				}
			}
			catch
			{
				// 动态程序集可能没有名称，忽略即可。
			}
		}
		return AccessTools.TypeByName("AlienRace.AlienRaceMod")?.Assembly;
	}

	private static string DescribeHarAssembly(Assembly? assembly)
	{
		if (assembly == null)
		{
			return "未找到 AlienRace 程序集";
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

	private static string DescribeMemberPath(MemberInfo? member)
	{
		return member == null ? "未解析" : $"{member.DeclaringType?.FullName}.{member.Name}";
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

	private static string DescribeBinding(BindingFlags flags)
	{
		bool wantsPublic = (flags & BindingFlags.Public) != 0;
		bool wantsNonPublic = (flags & BindingFlags.NonPublic) != 0;
		string visibility = wantsPublic && !wantsNonPublic ? "public" : wantsNonPublic && !wantsPublic ? "non-public" : "任意可见性";
		string scope = (flags & BindingFlags.Static) != 0 ? "static" : "instance";
		return visibility + " " + scope;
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

	private static FieldInfo? ProbeField(Type? declaringType, string fieldName, BindingFlags flags, Type? expectedType, string feature, string impact, HarDiagnosticReport report)
	{
		if (declaringType == null)
		{
			return null;
		}
		FieldInfo? field = declaringType.GetField(fieldName, flags);
		if (field == null)
		{
			FieldInfo? existing = declaringType.GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
			if (existing != null)
			{
				report.Issue(feature, impact, $"字段 {declaringType.FullName}.{fieldName} 绑定不匹配：期望 {DescribeBinding(flags)}，实际 {DescribeField(existing)}");
			}
			else
			{
				string expected = expectedType != null ? $"（期望 {DescribeType(expectedType)}）" : "";
				report.Issue(feature, impact, $"字段 {declaringType.FullName}.{fieldName} 缺失{expected}");
				report.DumpType(declaringType);
			}
			return null;
		}
		if (expectedType != null && !expectedType.IsAssignableFrom(field.FieldType))
		{
			report.Issue(feature, impact, $"字段 {declaringType.FullName}.{fieldName} 类型不匹配：期望 {DescribeType(expectedType)}，实际 {DescribeType(field.FieldType)}（{DescribeField(field)}）");
			return null;
		}
		report.Pass();
		return field;
	}

	private static PropertyInfo? ProbeProperty(Type? declaringType, string propertyName, BindingFlags flags, Type? expectedType, string feature, string impact, HarDiagnosticReport report)
	{
		if (declaringType == null)
		{
			return null;
		}
		PropertyInfo? property = declaringType.GetProperty(propertyName, flags);
		if (property == null)
		{
			PropertyInfo? existing = declaringType.GetProperty(propertyName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
			if (existing != null)
			{
				report.Issue(feature, impact, $"属性 {declaringType.FullName}.{propertyName} 绑定不匹配：期望 {DescribeBinding(flags)}，实际 {DescribeType(existing.PropertyType)} {existing.Name}");
			}
			else
			{
				string expected = expectedType != null ? $"（期望 {DescribeType(expectedType)}）" : "";
				report.Issue(feature, impact, $"属性 {declaringType.FullName}.{propertyName} 缺失{expected}");
				report.DumpType(declaringType);
			}
			return null;
		}
		if (expectedType != null && !expectedType.IsAssignableFrom(property.PropertyType))
		{
			report.Issue(feature, impact, $"属性 {declaringType.FullName}.{propertyName} 类型不匹配：期望 {DescribeType(expectedType)}，实际 {DescribeType(property.PropertyType)}");
			return null;
		}
		report.Pass();
		return property;
	}

	private static MethodInfo? ProbeMethod(Type? declaringType, string methodName, Type[] parameterTypes, Type expectedReturnType, string feature, string impact, HarDiagnosticReport report)
	{
		if (declaringType == null)
		{
			return null;
		}
		MethodInfo? method = declaringType.GetMethod(methodName, PublicInstance, null, parameterTypes, null);
		if (method == null)
		{
			StringBuilder expectedParams = new();
			for (int i = 0; i < parameterTypes.Length; i++)
			{
				if (i > 0)
				{
					expectedParams.Append(", ");
				}
				expectedParams.Append(DescribeType(parameterTypes[i]));
			}
			List<string> sameName = new();
			MethodInfo[] methods = declaringType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
			for (int i = 0; i < methods.Length; i++)
			{
				if (methods[i].Name == methodName)
				{
					sameName.Add(DescribeMethod(methods[i]));
				}
			}
			string actual = sameName.Count > 0 ? "同名方法实际签名：" + string.Join(" / ", sameName) : "该类型没有同名方法";
			report.Issue(feature, impact, $"方法 {declaringType.FullName}.{methodName}({expectedParams}) 缺失（期望返回 {DescribeType(expectedReturnType)}）；{actual}");
			report.DumpType(declaringType);
			return null;
		}
		if (method.ReturnType != expectedReturnType)
		{
			report.Issue(feature, impact, $"方法 {declaringType.FullName}.{methodName} 返回类型不匹配：期望 {DescribeType(expectedReturnType)}，实际 {DescribeType(method.ReturnType)}");
			return null;
		}
		report.Pass();
		return method;
	}

	private static bool HasParameterlessCtor(Type type)
	{
		return type.IsValueType || type.GetConstructor(Type.EmptyTypes) != null;
	}

	private static bool IsColorChannelDictionary(Type? dictType, out Type? tupleType)
	{
		tupleType = null;
		if (dictType == null || !typeof(IDictionary).IsAssignableFrom(dictType) || !dictType.IsGenericType || !HasParameterlessCtor(dictType))
		{
			return false;
		}
		Type[] args = dictType.GetGenericArguments();
		if (args.Length != 2 || args[0] != typeof(string))
		{
			return false;
		}
		Type valueType = args[1];
		FieldInfo? first = valueType.GetField("first", PublicInstance);
		FieldInfo? second = valueType.GetField("second", PublicInstance);
		if (first == null || second == null || !first.FieldType.IsAssignableFrom(typeof(Color)) || !second.FieldType.IsAssignableFrom(typeof(Color)))
		{
			return false;
		}
		if (!HasParameterlessCtor(valueType))
		{
			return false;
		}
		tupleType = valueType;
		return true;
	}

	private static FieldInfo? ProbeListField(Type declaringType, string fieldName, Type? expectedElementType, bool requireElementFields, HarDiagnosticReport report)
	{
		FieldInfo? field = ProbeField(declaringType, fieldName, PublicInstance, typeof(IList), FeatureAlienComp, ImpactAlienComp, report);
		if (field == null)
		{
			return null;
		}
		Type fieldType = field.FieldType;
		if (!HasParameterlessCtor(fieldType))
		{
			report.Issue(FeatureAlienComp, ImpactAlienComp, $"字段 {declaringType.FullName}.{fieldName} 无法实例化：{DescribeType(fieldType)} 没有无参构造函数，复制状态时会失败");
			return null;
		}
		Type? elementType = fieldType.IsGenericType && fieldType.GetGenericArguments().Length == 1 ? fieldType.GetGenericArguments()[0] : null;
		if (expectedElementType != null && elementType != expectedElementType)
		{
			report.Issue(FeatureAlienComp, ImpactAlienComp, $"字段 {declaringType.FullName}.{fieldName} 元素类型不匹配：期望 {DescribeType(expectedElementType)}，实际 {DescribeType(fieldType)}");
			return null;
		}
		if (requireElementFields && (elementType == null || elementType.GetFields(PublicInstance).Length == 0))
		{
			report.Issue(FeatureAlienComp, ImpactAlienComp, $"字段 {declaringType.FullName}.{fieldName} 的元素类型 {DescribeType(elementType)} 没有 public 实例字段，逐元素复制会丢失数据");
			return null;
		}
		return field;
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
			lines.Add("property " + DescribeType(properties[i].PropertyType) + " " + properties[i].Name);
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
		Type?[] types;
		try
		{
			types = assembly.GetTypes();
		}
		catch (ReflectionTypeLoadException ex)
		{
			types = ex.Types;
		}
		catch (Exception ex)
		{
			sb.Append("\n▸ 无法枚举 HAR 程序集类型：").Append(ex);
			return;
		}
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
		sb.Append("\n▸ HAR 程序集中的类型（").Append(names.Count).Append("）：");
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