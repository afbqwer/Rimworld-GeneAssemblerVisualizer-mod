using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// AG / VEF 兼容层的结构化反射探测诊断报告：按功能组 / 降级影响分组列出第三方类型 / 成员的探测结果，
/// 缺失或签名不匹配时附上实际成员清单。探测在 ResolveMembers 内一次性完成，报告只输出一次；
/// 运行期 catch 的兜底日志仍由各业务方法保留（ErrorOnce 去重，避免刷屏）。
/// 结构与 <see cref="HarCompat"/> / <see cref="HarCompat.Diagnostics"/>、<see cref="BsCompat"/> / <see cref="BsCompat.Diagnostics"/> 保持一致。
/// </summary>
internal static partial class AgCompat
{
	// 各探测条目在诊断日志里的功能分组与降级影响。
	private const string FeaturePicker = "选择器隐藏标记";
	private const string ImpactPicker = "VEF hideGene 隐藏过滤不生效（AG 运行时动物召唤等被隐藏基因按基线口径显示）";
	private const string FeatureHediff = "扩展 Hediff 文字说明";
	private const string ImpactHediff = "VEF 扩展挂载的全身 / 部位 Hediff 仅作文字提示，不计入属性 / 代谢 / 复杂度等任何统计（缺失时数值口径不受影响）";
	private const string FeatureSelfReplacing = "自我替换基因识别";
	private const string ImpactSelfReplacing = "AG 自我替换基因未被识别时会被默认计入代谢 / 属性 / 统计（应保守单列、不计入生效统计）";
	private const string FeatureConditionUnconfirmed = "条件门禁基因识别";
	private const string ImpactConditionUnconfirmed = "机械师 / 潜尸者等条件门禁基因未被识别时，无 pawn 汇总会被默认按生效计入代谢 / 属性（应标注条件未确认、不计入）";

	private const int MaxDumpMembers = 300;

	private const int MaxDumpAssemblyTypes = 400;

	private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

	private static bool probeOkLogged;

	private static bool probeFailureLogged;

	private sealed class AgIssue
	{
		internal readonly string Feature;

		internal readonly string Impact;

		internal readonly string Detail;

		internal AgIssue(string feature, string impact, string detail)
		{
			Feature = feature;
			Impact = impact;
			Detail = detail;
		}
	}

	/// <summary>一次 ResolveMembers 的探测结果：失败条目 + 需要输出的实际成员清单。</summary>
	private sealed class AgDiagnosticReport
	{
		private readonly List<AgIssue> issues = new();

		private readonly List<Type> dumpTypes = new();

		private readonly HashSet<Type> dumpTypeSet = new();

		private bool dumpVefAssemblyTypes;

		private Assembly? vefAssembly;

		private bool dumpAgAssemblyTypes;

		private Assembly? agAssembly;

		internal int CheckedCount;

		internal bool HasIssues => issues.Count > 0;

		internal void Pass()
		{
			CheckedCount++;
		}

		internal void Issue(string feature, string impact, string detail)
		{
			issues.Add(new AgIssue(feature, impact, detail));
		}

		internal void DumpType(Type? type)
		{
			if (type != null && dumpTypeSet.Add(type))
			{
				dumpTypes.Add(type);
			}
		}

		internal void DumpVefAssembly(Assembly? assembly)
		{
			vefAssembly = assembly;
			dumpVefAssemblyTypes = true;
		}

		internal void DumpAgAssembly(Assembly? assembly)
		{
			agAssembly = assembly;
			dumpAgAssemblyTypes = true;
		}

		internal string Build(Assembly? vef, Assembly? ag)
		{
			StringBuilder sb = new();
			sb.Append("[AsqGeneAssemblerPreview] AG 兼容层反射探测发现 ").Append(issues.Count)
				.Append(" 处不匹配（AG / VEF 版本可能已变更），相关功能已降级。请按以下清单更新 Source/Compat/AgCompat.cs：");
			sb.Append("\nVEF 程序集：").Append(DescribeAssembly(vef ?? vefAssembly, "VEF"));
			sb.Append("\nAG 程序集：").Append(DescribeAssembly(ag ?? agAssembly, "AlphaGenes"));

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
			if (dumpVefAssemblyTypes)
			{
				AppendAssemblyTypes(sb, vef ?? vefAssembly, "VEF");
			}
			if (dumpAgAssemblyTypes)
			{
				AppendAssemblyTypes(sb, ag ?? agAssembly, "AlphaGenes");
			}
			return sb.ToString();
		}
	}

	private static void PublishDiagnosticReport(AgDiagnosticReport report, Assembly? vefAssembly, Assembly? agAssembly)
	{
		if (report.HasIssues)
		{
			// 换局 / 读档会重置反射缓存并重新探测，这里只构建并输出一次详细报告，避免重复拼字符串与刷屏。
			if (!probeFailureLogged)
			{
				probeFailureLogged = true;
				Log.ErrorOnce(report.Build(vefAssembly, agAssembly), 0x5B170401);
			}
			return;
		}
		if ((vefAssembly != null || agAssembly != null) && !probeOkLogged)
		{
			probeOkLogged = true;
			Log.Message($"[AsqGeneAssemblerPreview] AG 兼容层反射探测通过（{report.CheckedCount} 项）：{DescribeAssembly(vefAssembly, "VEF")}；{DescribeAssembly(agAssembly, "AlphaGenes")}");
		}
	}

	/// <summary>在已加载程序集里按名称找 VEF / AlphaGenes 程序集；未安装时返回 null。</summary>
	private static Assembly? FindAssembly(string wantedName)
	{
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		for (int i = 0; i < assemblies.Length; i++)
		{
			Assembly assembly = assemblies[i];
			try
			{
				string? name = assembly.GetName().Name;
				if (string.Equals(name, wantedName, StringComparison.OrdinalIgnoreCase))
				{
					return assembly;
				}
			}
			catch
			{
				// 动态程序集可能没有名称，忽略即可。
			}
		}
		return null;
	}

	private static Assembly? FindVefAssembly()
	{
		return FindAssembly("VEF");
	}

	private static Assembly? FindAgAssembly()
	{
		return FindAssembly("AlphaGenes");
	}

	private static string DescribeAssembly(Assembly? assembly, string fallbackLabel)
	{
		if (assembly == null)
		{
			return $"未找到 {fallbackLabel} 程序集";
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

	private static FieldInfo? ProbeField(Type? declaringType, string fieldName, BindingFlags flags, Type? expectedType, string feature, string impact, AgDiagnosticReport report)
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

	private static void AppendAssemblyTypes(StringBuilder sb, Assembly? assembly, string label)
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
			sb.Append("\n▸ 无法枚举 ").Append(label).Append(" 程序集类型：").Append(ex);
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
		sb.Append("\n▸ ").Append(label).Append(" 程序集中的类型（").Append(names.Count).Append("）：");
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
