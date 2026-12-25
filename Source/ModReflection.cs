using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 一次性解析反射成员；缺失时统一在静态构造里 Log.Error，并让对应特性旁路，
/// 避免跨版本改名后静默失效。
/// </summary>
internal static class ModReflection
{
	internal static FieldInfo? Field(Type type, string name, List<string> missing)
	{
		FieldInfo? field = AccessTools.Field(type, name);
		if (field == null)
		{
			missing.Add($"{type.FullName}.{name}");
		}
		return field;
	}

	internal static MethodInfo? Method(Type type, string name, List<string> missing)
	{
		MethodInfo? method = AccessTools.Method(type, name);
		if (method == null)
		{
			missing.Add($"{type.FullName}.{name}()");
		}
		return method;
	}

	internal static PropertyInfo? Property(Type type, string name, List<string> missing)
	{
		PropertyInfo? property = AccessTools.Property(type, name);
		if (property == null)
		{
			missing.Add($"{type.FullName}.{name}");
		}
		return property;
	}

	internal static void ReportMissing(string feature, List<string> missing)
	{
		if (missing.Count > 0)
		{
			Log.Error($"[AsqGeneAssemblerPreview] {feature} 所需的反射成员未找到：{string.Join(", ", missing)}。该功能已禁用。");
		}
	}
}