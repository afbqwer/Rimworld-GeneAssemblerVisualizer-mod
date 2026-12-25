using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 基因组全名：开启设置后，在生成时（GeneSet.GenerateName 收尾）取前 3 个基因的 LabelCap 以 " + " 拼接，
/// 超出的基因以 " +N" 省略并写入 name 字段，与名字一起随存档保存；关闭设置时保持原版取名。
/// </summary>
[HarmonyPatch]
public static class Patch_GenepackFullName
{
	/// <summary>最多直接列出的基因数量；超出的基因以 +N 概括。</summary>
	private const int MaxNamedGenes = 3;

	private const int LogKeyBuildFailed = 0x4A1B6101;

	[HarmonyPatch(typeof(GeneSet), nameof(GeneSet.GenerateName))]
	[HarmonyPostfix]
	private static void GenerateNamePostfix(GeneSet __instance)
	{
		if (!AsqGeneAssemblerPreviewSettings.fullGenepackName)
		{
			return;
		}
		try
		{
			string? fullName = BuildFullName(__instance);
			if (!fullName.NullOrEmpty())
			{
				__instance.SetNameDirect(fullName);
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 生成基因组全名失败：\n" + ex, LogKeyBuildFailed);
		}
	}

	private static string? BuildFullName(GeneSet? set)
	{
		List<GeneDef>? genes = set?.GenesListForReading;
		if (genes == null || genes.Count == 0)
		{
			return null;
		}
		StringBuilder sb = new();
		int total = 0;
		int appended = 0;
		for (int i = 0; i < genes.Count; i++)
		{
			GeneDef? gene = genes[i];
			if (gene == null)
			{
				continue;
			}
			total++;
			if (appended >= MaxNamedGenes)
			{
				continue;
			}
			if (appended > 0)
			{
				sb.Append(" + ");
			}
			sb.Append(gene.LabelCap.ToString());
			appended++;
		}
		if (total == 0)
		{
			return null;
		}
		int remaining = total - appended;
		if (remaining > 0)
		{
			sb.Append(" +").Append(remaining);
		}
		return sb.ToString();
	}
}
