using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Verse;

namespace AsqGeneAssemblerPreview;

internal static partial class DmssrCompat
{
	/// <summary>已加载 DMSSR 但关键成员缺失时的结构化诊断：列出缺失成员、程序集路径与文件时间，并说明功能已禁用。</summary>
	private static void LogResolutionFailure(List<string> missing)
	{
		StringBuilder sb = new();
		sb.AppendLine("[AsqGeneAssemblerPreview] DMSSR 基因农场兼容层反射探测发现 " + missing.Count + " 处缺失，已禁用基因农场预览（不影响 DMSSR 自身功能）：");
		if (dmssrAssembly != null)
		{
			sb.AppendLine("程序集：" + dmssrAssembly.GetName().Name + " " + dmssrAssembly.GetName().Version);
			string location = SafeLocation(dmssrAssembly);
			if (!location.NullOrEmpty())
			{
				sb.AppendLine("路径：" + location);
				try
				{
					if (File.Exists(location))
					{
						sb.AppendLine("文件时间：" + File.GetLastWriteTime(location).ToString("yyyy-MM-dd HH:mm:ss"));
					}
				}
				catch
				{
					// 诊断信息失败不影响游戏。
				}
			}
		}
		sb.AppendLine("功能分组：基因操作窗口预览与基因重建窗口预览（按钮不显示、不挂 Harmony 补丁）。");
		sb.AppendLine("缺失清单：");
		for (int i = 0; i < missing.Count; i++)
		{
			sb.AppendLine("  - " + missing[i]);
		}
		Type? opType = operationWindowType;
		if (opType != null)
		{
			AppendMembers(sb, opType);
		}
		Type? rbType = rebuildWindowType;
		if (rbType != null)
		{
			AppendMembers(sb, rbType);
		}
		Log.ErrorOnce(sb.ToString(), 0x4A1B2C7A);
	}

	private static string SafeLocation(Assembly assembly)
	{
		try
		{
			return assembly.Location ?? string.Empty;
		}
		catch
		{
			return string.Empty;
		}
	}

	private static void AppendMembers(StringBuilder sb, Type type)
	{
		sb.AppendLine("类型 " + type.FullName + " 实际成员：");
		const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
		try
		{
			FieldInfo[] fields = type.GetFields(Flags);
			for (int i = 0; i < fields.Length; i++)
			{
				sb.AppendLine("  field " + fields[i].FieldType.Name + " " + fields[i].Name);
			}
			PropertyInfo[] props = type.GetProperties(Flags);
			for (int i = 0; i < props.Length; i++)
			{
				sb.AppendLine("  property " + props[i].PropertyType.Name + " " + props[i].Name);
			}
			MethodInfo[] methods = type.GetMethods(Flags);
			for (int i = 0; i < methods.Length; i++)
			{
				MethodInfo method = methods[i];
				if (method.IsSpecialName)
				{
					continue;
				}
				sb.AppendLine("  method " + method.ReturnType.Name + " " + method.Name + "(" + method.GetParameters().Length + " params)");
			}
		}
		catch (Exception ex)
		{
			sb.AppendLine("  （成员枚举失败：" + ex.Message + "）");
		}
	}
}