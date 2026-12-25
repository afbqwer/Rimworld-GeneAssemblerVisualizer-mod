using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 与 Vanilla Combat Tweaks（VCT）1.7 的“超凡胶囊永久植入（Archited / ArchiteImplant）”可选兼容。
/// VCT 为可选依赖：设置开关与植入体 Hediff 全部通过反射 / Def 名探测，
/// 未加载 VCT 或未开启该开关时所有判断都退化为原版语义（超凡胶囊由装配器消耗、植入不校验等级）。
/// </summary>
internal static class VctArchiteCompat
{
	private const string VctSettingsTypeName = "VanillaCombatTweaks.VCTModSettings";

	private const string ArchiteImplantFieldName = "ArchiteImplant";

	private const string ImplantHediffDefName = "VCT_ArchiteImplant";

	private static bool resolved;

	private static FieldInfo? settingField;

	private static HediffDef? implantHediffDef;

	private static void EnsureResolved()
	{
		if (resolved)
		{
			return;
		}
		resolved = true;
		try
		{
			Type? settingsType = AccessTools.TypeByName(VctSettingsTypeName);
			settingField = settingsType?.GetField(ArchiteImplantFieldName, BindingFlags.Public | BindingFlags.Static);
			if (settingsType != null && settingField == null)
			{
				Log.WarningOnce("[AsqGeneAssemblerPreview] 检测到 VCT，但未找到 VCTModSettings." + ArchiteImplantFieldName + "，按未开启超凡植入体处理。", 0x4A1B2C61);
			}
		}
		catch (Exception ex)
		{
			settingField = null;
			Log.WarningOnce("[AsqGeneAssemblerPreview] 读取 VCT 超凡植入体设置失败，按未开启处理：\n" + ex, 0x4A1B2C62);
		}
	}

	/// <summary>VCT 的“超凡胶囊永久植入”开关是否生效（与 VCT 自身补丁一致，实时读取其静态设置字段）。</summary>
	public static bool IsEnabled
	{
		get
		{
			EnsureResolved();
			if (settingField == null || settingField.FieldType != typeof(bool))
			{
				return false;
			}
			try
			{
				return (bool)settingField.GetValue(null)!;
			}
			catch
			{
				return false;
			}
		}
	}

	/// <summary>目标人物已植入的超凡胶囊数量（VCT_ArchiteImplant 的 Hediff_Level.level）；未开启或没有该 Hediff 时为 0。</summary>
	public static int GetArchiteImplantLevel(Pawn? pawn)
	{
		if (pawn?.health?.hediffSet == null || !IsEnabled)
		{
			return 0;
		}
		HediffDef? def = implantHediffDef ??= DefDatabase<HediffDef>.GetNamedSilentFail(ImplantHediffDefName);
		if (def == null)
		{
			return 0;
		}
		Hediff? hediff = pawn.health.hediffSet.GetFirstHediffOfDef(def, false);
		return hediff is Hediff_Level level ? level.level : 0;
	}

	/// <summary>
	/// 镜像 VCT 的 ArchiteUtility.LacksArchites：开启后植入含超凡基因的异种胚芽时，
	/// 目标人物的超凡植入体等级必须不小于该基因集的 ArchitesTotal。
	/// </summary>
	public static bool LacksArchites(Pawn? pawn, GeneSet? geneSet, out int required, out int have)
	{
		required = geneSet?.ArchitesTotal ?? 0;
		have = 0;
		if (!IsEnabled || required <= 0 || pawn == null)
		{
			return false;
		}
		have = GetArchiteImplantLevel(pawn);
		return have < required;
	}

	/// <summary>按基因列表统计超凡胶囊需求（与 GeneSet.ArchitesTotal 同口径，供没有 GeneSet 的快照回退使用）。</summary>
	public static bool LacksArchites(Pawn? pawn, System.Collections.Generic.IReadOnlyList<GeneDef>? genes, out int required, out int have)
	{
		required = 0;
		if (genes != null)
		{
			for (int i = 0; i < genes.Count; i++)
			{
				required += genes[i]?.biostatArc ?? 0;
			}
		}
		have = 0;
		if (!IsEnabled || required <= 0 || pawn == null)
		{
			return false;
		}
		have = GetArchiteImplantLevel(pawn);
		return have < required;
	}
}