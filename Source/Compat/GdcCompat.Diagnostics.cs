using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// Gene Data Center 兼容层的结构化反射探测诊断：校验 GameComponent_GeneData、GeneCollection 与 CompGeneDataCenter
/// 的类型与成员形状。未安装 GDC 时保持静默；成员缺失或签名不匹配时一次性输出详细清单并降级为“只过滤数据包”；
/// 全部通过时只记录一行探测通过信息。结构与其它 Compat 的 Diagnostics 保持一致。
/// </summary>
internal static partial class GdcCompat
{
	private const string FeatureDataPackFilter = "数据基因包过滤";

	private const string ImpactDataPackFilter = "数据中心的数据包会被当作真实基因包显示 / 参与去重";

	private const string FeatureDatabasePage = "基因数据库页签";

	private const string ImpactDatabasePage = "新版装配器界面无法显示基因数据库页签与收集进度";

	private const string FeatureCollectableSync = "可收集基因集合同步";

	private const string ImpactCollectableSync = "打开新版装配器时不会同步 GDC 的可收集基因列表";

	private const int MaxDumpMembers = 300;

	private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

	private const BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;

	private static readonly object DiagnosticsLock = new();

	private static bool probeOkLogged;

	private static bool probeFailureLogged;

	private sealed class GdcIssue
	{
		internal readonly string Feature;

		internal readonly string Impact;

		internal readonly string Detail;

		internal GdcIssue(string feature, string impact, string detail)
		{
			Feature = feature;
			Impact = impact;
			Detail = detail;
		}
	}

	private sealed class GdcDiagnosticReport
	{
		private readonly List<GdcIssue> issues = new();

		private readonly List<Type> dumpTypes = new();

		private readonly HashSet<Type> dumpTypeSet = new();

		private bool dumpGdcAssemblyTypes;

		private Assembly? gdcAssembly;

		internal int CheckedCount;

		internal bool HasIssues => issues.Count > 0;

		internal void Pass()
		{
			CheckedCount++;
		}

		internal void Issue(string feature, string impact, string detail)
		{
			issues.Add(new GdcIssue(feature, impact, detail));
		}

		internal void DumpType(Type? type)
		{
			if (type != null && dumpTypeSet.Add(type))
			{
				dumpTypes.Add(type);
			}
		}

		internal void DumpGdcAssembly(Assembly? assembly)
		{
			gdcAssembly = assembly;
			dumpGdcAssemblyTypes = true;
		}

		internal string Build(Assembly? assembly)
		{
			StringBuilder sb = new();
			sb.Append("[AsqGeneAssemblerPreview] GDC 兼容层反射探测发现 ").Append(issues.Count)
				.Append(" 处不匹配（Gene Data Center 版本可能已变更），相关功能已降级。请按以下清单更新 Source/Compat/GdcCompat.cs：");
			sb.Append("\nGDC 程序集：").Append(DescribeGdcAssembly(assembly ?? gdcAssembly));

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
			if (dumpGdcAssemblyTypes)
			{
				AppendAssemblyTypes(sb, assembly ?? gdcAssembly);
			}
			return sb.ToString();
		}
	}

	private static void ResolveMembers()
	{
		installed = false;
		available = false;
		Assembly? gdcAssembly = FindGdcAssembly();
		gameComponentType = AccessTools.TypeByName(GameComponentTypeName) ?? gdcAssembly?.GetType(GameComponentTypeName);
		geneCollectionType = AccessTools.TypeByName(GeneCollectionTypeName) ?? gdcAssembly?.GetType(GeneCollectionTypeName);
		dataCenterCompType = AccessTools.TypeByName(DataCenterCompTypeName) ?? gdcAssembly?.GetType(DataCenterCompTypeName);
		if (gdcAssembly == null && gameComponentType == null && geneCollectionType == null && dataCenterCompType == null)
		{
			// 未安装 Gene Data Center：保持静默，所有接口退化为原版语义。
			return;
		}
		gdcAssembly ??= gameComponentType?.Assembly ?? geneCollectionType?.Assembly ?? dataCenterCompType?.Assembly;
		installed = true;
		GdcDiagnosticReport report = new();

		if (gameComponentType == null)
		{
			report.Issue(FeatureDataPackFilter, ImpactDataPackFilter, $"类型 {GameComponentTypeName} 未找到（GDC 程序集已加载，可能已改名或移动命名空间）");
			report.DumpGdcAssembly(gdcAssembly);
			PublishDiagnosticReport(report, gdcAssembly);
			return;
		}
		report.Pass();
		if (typeof(GameComponent).IsAssignableFrom(gameComponentType) && typeof(IThingHolder).IsAssignableFrom(gameComponentType))
		{
			report.Pass();
		}
		else
		{
			report.Issue(FeatureDatabasePage, ImpactDatabasePage,
				$"{gameComponentType.FullName} 期望派生自 GameComponent 并实现 IThingHolder，实际基类 / 接口不匹配");
			report.DumpType(gameComponentType);
		}

		dataProperty = gameComponentType.GetProperty(DataPropertyName, PublicInstance);
		if (dataProperty != null && dataProperty.CanRead && typeof(ThingOwner).IsAssignableFrom(dataProperty.PropertyType))
		{
			report.Pass();
			dataField = null;
		}
		else
		{
			dataProperty = null;
			dataField = FindField(gameComponentType, DataFieldName, NonPublicInstance | BindingFlags.Public);
			if (dataField != null && typeof(ThingOwner).IsAssignableFrom(dataField.FieldType))
			{
				report.Pass();
			}
			else
			{
				report.Issue(FeatureDatabasePage, ImpactDatabasePage,
					$"{gameComponentType.FullName}.{DataPropertyName} 期望 public ThingOwner 实例属性（或可读的 {DataFieldName} 字段），实际未找到或类型不匹配");
				report.DumpType(gameComponentType);
				dataField = null;
			}
		}

		collectableGenesField = FindField(gameComponentType, CollectableGenesFieldName, NonPublicInstance | BindingFlags.Public);
		if (collectableGenesField != null && typeof(List<string>).IsAssignableFrom(collectableGenesField.FieldType))
		{
			report.Pass();
		}
		else
		{
			collectableGenesField = null;
			saveCollectableMethod = gameComponentType.GetMethod(SaveCollectableMethodName, PublicInstance, null, new[] { typeof(List<string>) }, null);
			if (saveCollectableMethod != null && saveCollectableMethod.ReturnType == typeof(void))
			{
				report.Pass();
			}
			else
			{
				saveCollectableMethod = null;
				report.Issue(FeatureCollectableSync, ImpactCollectableSync,
					$"{gameComponentType.FullName}.{CollectableGenesFieldName} 字段与 {SaveCollectableMethodName}(List<string>) 方法均未找到（期望其一存在）");
				report.DumpType(gameComponentType);
			}
		}

		if (geneCollectionType == null)
		{
			report.Issue(FeatureDatabasePage, ImpactDatabasePage, $"类型 {GeneCollectionTypeName} 未找到");
			report.DumpGdcAssembly(gdcAssembly);
		}
		else
		{
			report.Pass();
			collectableField = geneCollectionType.GetField(CollectableFieldName, BindingFlags.Public | BindingFlags.Static);
			if (collectableField != null && typeof(List<GeneDef>).IsAssignableFrom(collectableField.FieldType))
			{
				report.Pass();
			}
			else
			{
				report.Issue(FeatureDatabasePage, ImpactDatabasePage,
					$"{geneCollectionType.FullName}.{CollectableFieldName} 期望 public static List<GeneDef> 字段，实际未找到或类型不匹配");
				report.DumpType(geneCollectionType);
				collectableField = null;
			}
			refreshFromEditorMethod = geneCollectionType.GetMethod(RefreshFromEditorMethodName, BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
			if (refreshFromEditorMethod != null && refreshFromEditorMethod.ReturnType == typeof(List<string>))
			{
				report.Pass();
			}
			else
			{
				report.Issue(FeatureCollectableSync, ImpactCollectableSync,
					$"{geneCollectionType.FullName}.{RefreshFromEditorMethodName}() 期望 public static List<string> 无参方法，实际未找到或返回类型不匹配");
				report.DumpType(geneCollectionType);
				refreshFromEditorMethod = null;
			}
		}

		if (dataCenterCompType == null)
		{
			report.Issue(FeatureDatabasePage, ImpactDatabasePage, $"类型 {DataCenterCompTypeName} 未找到（无法识别装配器管网上的数据中心）");
			report.DumpGdcAssembly(gdcAssembly);
		}
		else if (!typeof(CompGenepackContainer).IsAssignableFrom(dataCenterCompType))
		{
			report.Issue(FeatureDatabasePage, ImpactDatabasePage,
				$"{dataCenterCompType.FullName} 期望派生自 CompGenepackContainer，实际基类不匹配");
			report.DumpType(dataCenterCompType);
			dataCenterCompType = null;
		}
		else
		{
			report.Pass();
		}

		PublishDiagnosticReport(report, gdcAssembly);
		available = !report.HasIssues;
	}

	private static void PublishDiagnosticReport(GdcDiagnosticReport report, Assembly? gdcAssembly)
	{
		lock (DiagnosticsLock)
		{
			if (report.HasIssues)
			{
				if (!probeFailureLogged)
				{
					probeFailureLogged = true;
					Log.ErrorOnce(report.Build(gdcAssembly), 0x5A1D0010);
				}
				return;
			}
			if (gdcAssembly != null && !probeOkLogged)
			{
				probeOkLogged = true;
				Log.Message($"[AsqGeneAssemblerPreview] GDC 兼容层反射探测通过（{report.CheckedCount} 项）：{DescribeGdcAssembly(gdcAssembly)}");
			}
		}
	}

	private static Assembly? FindGdcAssembly()
	{
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		for (int i = 0; i < assemblies.Length; i++)
		{
			Assembly assembly = assemblies[i];
			try
			{
				if (string.Equals(assembly.GetName().Name, GdcAssemblyName, StringComparison.OrdinalIgnoreCase))
				{
					return assembly;
				}
			}
			catch
			{
				// 动态程序集可能没有名称，忽略即可。
			}
		}
		return AccessTools.TypeByName(GameComponentTypeName)?.Assembly
			?? AccessTools.TypeByName(GeneCollectionTypeName)?.Assembly
			?? AccessTools.TypeByName(DataCenterCompTypeName)?.Assembly;
	}

	private static FieldInfo? FindField(Type type, string name, BindingFlags flags)
	{
		for (Type? current = type; current != null; current = current.BaseType)
		{
			FieldInfo? field = current.GetField(name, flags | BindingFlags.DeclaredOnly);
			if (field != null)
			{
				return field;
			}
		}
		return null;
	}

	private static string DescribeGdcAssembly(Assembly? assembly)
	{
		if (assembly == null)
		{
			return "未找到 GeneDataCenter 程序集";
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

	private static string DescribeField(FieldInfo field)
	{
		string visibility = field.IsPublic ? "public" : field.IsPrivate ? "private" : field.IsFamily ? "protected" : "non-public";
		return $"{(field.IsStatic ? "static " : "")}{visibility} {DescribeType(field.FieldType)} {field.Name}";
	}

	private static string DescribeProperty(PropertyInfo property)
	{
		string visibility = property.GetMethod?.IsPublic == true ? "public" : "non-public";
		return $"{visibility} {DescribeType(property.PropertyType)} {property.Name}（get={property.GetMethod != null}, set={property.SetMethod != null}）";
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
		sb.Append("声明字段 ").Append(fields.Length).Append("，属性 ").Append(properties.Length).Append("，方法 ").Append(methods.Length);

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
		sb.Append("\n▸ GDC 程序集中的类型（").Append(names.Count).Append("）：");
		for (int i = 0; i < names.Count; i++)
		{
			sb.Append("\n    ").Append(names[i]);
		}
	}
}