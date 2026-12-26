using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace AsqGeneAssemblerPreview;

[StaticConstructorOnStartup]
public static class HarmonyInit
{
	static HarmonyInit()
	{
		Harmony harmony = new("asq.geneassemblerpreview");
		Assembly assembly = Assembly.GetExecutingAssembly();
		// 逐补丁类独立挂载：单个补丁类失败时只记录该类型并继续，避免一次 PatchAll 中途失败后无法定位失败类。
		foreach (Type type in AccessTools.GetTypesFromAssembly(assembly))
		{
			if (type == null || !IsPatchType(type))
			{
				continue;
			}
			try
			{
				harmony.CreateClassProcessor(type).Patch();
			}
			catch (Exception ex)
			{
				string? name = type.FullName;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] Harmony 补丁类挂载失败 " + name + "：\n" + ex,
					(name ?? string.Empty).GetHashCode() ^ 0x4A1B2C58);
			}
		}
		// 可选兼容层的手动补丁：DMSSR 未安装或成员探测不通过时内部直接跳过，不影响其他功能。
		try
		{
			Patch_DmssrGeneFarmPreview.Install(harmony);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] DMSSR 基因农场预览补丁挂载失败：\n" + ex, 0x4A1B2C7F);
		}
	}

	/// <summary>类上有 [HarmonyPatch] 特性，或声明了带 [Harmony*] 方法特性的补丁方法。</summary>
	private static bool IsPatchType(Type type)
	{
		if (type.GetCustomAttributes(typeof(HarmonyPatch), inherit: false).Length > 0)
		{
			return true;
		}
		return type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
			.Any(m => m.GetCustomAttributes(typeof(HarmonyAttribute), inherit: true).Length > 0);
	}
}