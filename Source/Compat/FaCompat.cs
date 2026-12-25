using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// FacialAnimation 可选兼容：复用影子 Pawn 时清掉被其他模组按基因改写成外种族脸型的控制器组件状态。
/// 例如 Canopier 的 MembraneScar 基因会把 Human 影子的 faceType 写成 SAN_Canopier_FA_*，基因移除后对 Human
/// 不会走自身重置分支；这里只通过 FA 公开的 FaceType / SetDirty 触发其按当前种族重新选脸，不改 geneChanged。
/// 未安装 FA 时没有匹配组件，调用为空操作。
/// </summary>
internal static partial class FaCompat
{
	private const string FacialAnimationNamespace = "FacialAnimation";

	private const string FaceTypePropertyName = "FaceType";

	private const string SetDirtyMethodName = "SetDirty";

	private const string RaceNameFieldName = "raceName";

	private sealed class CompAccessor
	{
		public PropertyInfo FaceType = null!;

		public MethodInfo? SetDirty;

		public FieldInfo RaceName = null!;
	}

	private static readonly Dictionary<Type, CompAccessor?> AccessorCache = new();

	/// <summary>把影子上被改成外种族脸型的 FA 控制器组件清空 faceType 并标脏，让下一次渲染重建时重新选择。</summary>
	public static void ResetForeignFaceTypes(Pawn? shadow)
	{
		if (shadow == null)
		{
			return;
		}
		EnsureResolved();
		if (!available)
		{
			return;
		}
		List<ThingComp>? comps = shadow.AllComps;
		if (comps == null)
		{
			return;
		}
		string raceDefName = shadow.def?.defName ?? string.Empty;
		for (int i = 0; i < comps.Count; i++)
		{
			ThingComp comp = comps[i];
			if (comp == null)
			{
				continue;
			}
			CompAccessor? accessor = GetAccessor(comp.GetType());
			if (accessor == null)
			{
				continue;
			}
			try
			{
				object? face = accessor.FaceType.GetValue(comp);
				if (face == null)
				{
					continue;
				}
				string? faceRaceName = accessor.RaceName.GetValue(face) as string;
				if (string.IsNullOrEmpty(faceRaceName) || string.Equals(faceRaceName, raceDefName, StringComparison.Ordinal))
				{
					continue;
				}
				accessor.FaceType.SetValue(comp, null);
				accessor.SetDirty?.Invoke(comp, null);
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 清理 FacialAnimation 组件脸型失败（" + comp.GetType().Name + "）: " + ex.Message, 0x5A1700F1);
			}
		}
	}

	private static CompAccessor? GetAccessor(Type type)
	{
		if (AccessorCache.TryGetValue(type, out CompAccessor? cached))
		{
			return cached;
		}
		CompAccessor? accessor = BuildAccessor(type);
		AccessorCache[type] = accessor;
		return accessor;
	}

	private static CompAccessor? BuildAccessor(Type type)
	{
		if (type.Namespace != FacialAnimationNamespace)
		{
			return null;
		}
		PropertyInfo? faceType = type.GetProperty(FaceTypePropertyName, BindingFlags.Public | BindingFlags.Instance);
		if (faceType == null || !faceType.CanRead || !faceType.CanWrite || !typeof(Def).IsAssignableFrom(faceType.PropertyType))
		{
			return null;
		}
		FieldInfo? raceName = FindField(faceType.PropertyType, RaceNameFieldName);
		if (raceName == null || raceName.FieldType != typeof(string))
		{
			return null;
		}
		MethodInfo? setDirty = type.GetMethod(SetDirtyMethodName, BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
		return new CompAccessor
		{
			FaceType = faceType,
			SetDirty = setDirty,
			RaceName = raceName
		};
	}

	private static FieldInfo? FindField(Type type, string name)
	{
		for (Type? current = type; current != null; current = current.BaseType)
		{
			FieldInfo? field = current.GetField(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
			if (field != null)
			{
				return field;
			}
		}
		return null;
	}
}
