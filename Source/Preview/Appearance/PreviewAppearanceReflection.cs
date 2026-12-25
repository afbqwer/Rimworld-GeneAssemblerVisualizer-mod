using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 只读 / 影子副本用的反射访问器：读取或设置原版私有字段，避免触发会懒初始化并写回真实 Pawn 的公开 getter
/// （例如 story.SkinColorBase 在没有缓存时会随机补黑色素基因）。
/// </summary>
internal static class PreviewAppearanceReflection
{
	private static readonly FieldInfo? StoryHairColorField = typeof(Pawn_StoryTracker).GetField("hairColor", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo? StorySkinColorBaseField = typeof(Pawn_StoryTracker).GetField("skinColorBase", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo? StoryChildhoodField = typeof(Pawn_StoryTracker).GetField("childhood", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo? StoryAdulthoodField = typeof(Pawn_StoryTracker).GetField("adulthood", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo? StyleFaceTattooField = typeof(Pawn_StyleTracker).GetField("faceTattoo", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo? StyleBodyTattooField = typeof(Pawn_StyleTracker).GetField("bodyTattoo", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo? MutantDefField = typeof(Pawn_MutantTracker).GetField("def", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo? MutantHasTurnedField = typeof(Pawn_MutantTracker).GetField("hasTurned", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo? MutantHediffField = typeof(Pawn_MutantTracker).GetField("mutantHediff", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo? GeneTrackerXenotypeField = typeof(Pawn_GeneTracker).GetField("xenotype", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo? AgeCachedLifeStageIndexField = typeof(Pawn_AgeTracker).GetField("cachedLifeStageIndex", BindingFlags.Instance | BindingFlags.NonPublic);

	static PreviewAppearanceReflection()
	{
		List<string> missing = new();
		if (StoryHairColorField == null) missing.Add("Pawn_StoryTracker.hairColor");
		if (StorySkinColorBaseField == null) missing.Add("Pawn_StoryTracker.skinColorBase");
		if (StoryChildhoodField == null) missing.Add("Pawn_StoryTracker.childhood");
		if (StoryAdulthoodField == null) missing.Add("Pawn_StoryTracker.adulthood");
		if (StyleFaceTattooField == null) missing.Add("Pawn_StyleTracker.faceTattoo");
		if (StyleBodyTattooField == null) missing.Add("Pawn_StyleTracker.bodyTattoo");
		if (MutantDefField == null) missing.Add("Pawn_MutantTracker.def");
		if (MutantHasTurnedField == null) missing.Add("Pawn_MutantTracker.hasTurned");
		if (MutantHediffField == null) missing.Add("Pawn_MutantTracker.mutantHediff");
		if (GeneTrackerXenotypeField == null) missing.Add("Pawn_GeneTracker.xenotype");
		if (AgeCachedLifeStageIndexField == null) missing.Add("Pawn_AgeTracker.cachedLifeStageIndex");
		if (missing.Count > 0)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 外形对比反射字段缺失（影子角色外观可能失真）: " + string.Join(", ", missing), 0x5A170040);
		}
	}

	public static Color GetStoryHairColor(Pawn_StoryTracker story)
	{
		object? value = StoryHairColorField?.GetValue(story);
		return value is Color color ? color : Color.white;
	}

	public static void SetStoryHairColor(Pawn_StoryTracker story, Color color)
	{
		StoryHairColorField?.SetValue(story, color);
	}

	public static Color? GetStorySkinColorBase(Pawn_StoryTracker story)
	{
		object? value = StorySkinColorBaseField?.GetValue(story);
		return value is Color color ? color : null;
	}

	public static void SetStorySkinColorBase(Pawn_StoryTracker story, Color color)
	{
		StorySkinColorBaseField?.SetValue(story, color);
	}

	public static void ClearStorySkinColorBase(Pawn_StoryTracker story)
	{
		StorySkinColorBaseField?.SetValue(story, null);
	}

	public static BackstoryDef? GetChildhood(Pawn_StoryTracker story)
	{
		return StoryChildhoodField?.GetValue(story) as BackstoryDef;
	}

	public static BackstoryDef? GetAdulthood(Pawn_StoryTracker story)
	{
		return StoryAdulthoodField?.GetValue(story) as BackstoryDef;
	}

	public static void SetBackstories(Pawn_StoryTracker story, BackstoryDef? childhood, BackstoryDef? adulthood)
	{
		// 直接写私有字段，避免 Childhood setter 对成年 Pawn 打“给成人分配儿童背景”的警告。
		StoryChildhoodField?.SetValue(story, childhood);
		StoryAdulthoodField?.SetValue(story, adulthood);
	}

	public static TattooDef? GetFaceTattoo(Pawn_StyleTracker style)
	{
		return StyleFaceTattooField?.GetValue(style) as TattooDef;
	}

	public static TattooDef? GetBodyTattoo(Pawn_StyleTracker style)
	{
		return StyleBodyTattooField?.GetValue(style) as TattooDef;
	}

	public static void SetTattoos(Pawn_StyleTracker style, TattooDef? face, TattooDef? body)
	{
		StyleFaceTattooField?.SetValue(style, face);
		StyleBodyTattooField?.SetValue(style, body);
	}

	public static MutantDef? GetMutantDef(Pawn_MutantTracker tracker)
	{
		return MutantDefField?.GetValue(tracker) as MutantDef;
	}

	public static void SetMutantDef(Pawn_MutantTracker tracker, MutantDef? def)
	{
		MutantDefField?.SetValue(tracker, def);
	}

	public static bool GetMutantHasTurned(Pawn_MutantTracker tracker)
	{
		object? value = MutantHasTurnedField?.GetValue(tracker);
		return value is bool b && b;
	}

	public static void SetMutantHediff(Pawn_MutantTracker tracker, Hediff? hediff)
	{
		MutantHediffField?.SetValue(tracker, hediff);
	}

	public static void SetMutantHasTurned(Pawn_MutantTracker tracker, bool hasTurned)
	{
		MutantHasTurnedField?.SetValue(tracker, hasTurned);
	}

	/// <summary>只读生命阶段索引缓存，避免 CurLifeStageIndex getter 在缓存未暖时触发重算回调。</summary>
	public static int GetCachedLifeStageIndex(Pawn_AgeTracker ageTracker)
	{
		if (ageTracker == null)
		{
			return -1;
		}
		if (AgeCachedLifeStageIndexField?.GetValue(ageTracker) is int cached && cached >= 0)
		{
			return cached;
		}
		return ageTracker.lockedLifeStageIndex;
	}

	public static XenotypeDef? GetXenotype(Pawn_GeneTracker tracker)
	{
		return GeneTrackerXenotypeField?.GetValue(tracker) as XenotypeDef;
	}

	public static void SetXenotype(Pawn_GeneTracker tracker, XenotypeDef? xenotype)
	{
		GeneTrackerXenotypeField?.SetValue(tracker, xenotype);
	}
}