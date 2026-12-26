using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// FacialAnimation 可选兼容：
/// 1. 把真实 Pawn 的 FA 控制器组件状态（脸型 / 脸型色 / 第二眼色）复制到影子 Pawn，让外观预览显示角色在 FA 中自定义的眉眼口鼻等外形；
/// 2. 影子 Pawn 切换模拟基因后通知控制器 SetGeneChanged() + SetDirty()，让 FA 按新基因重选基因脸型并在重建贴图时套用 / 解除 EyeballColorDef 眼色；
/// 3. 无法发出基因刷新通知时，退回清掉被其他模组按基因改写成外种族脸型的控制器状态（例如 Canopier 的 MembraneScar 基因会把
///    Human 影子的 faceType 写成 SAN_Canopier_FA_*，基因移除后对 Human 不会走自身重置分支）。
/// 全部通过反射访问 FA 公开成员，不编译期引用 FacialAnimation.dll；未安装 FA 或成员探测失败时相应接口退化为空操作。
/// </summary>
internal static partial class FaCompat
{
	private const string FacialAnimationNamespace = "FacialAnimation";

	private const string FaceTypePropertyName = "FaceType";

	private const string FaceColorPropertyName = "FaceColor";

	private const string FaceSecondColorPropertyName = "FaceSecondColor";

	private const string SetDirtyMethodName = "SetDirty";

	private const string SetGeneChangedMethodName = "SetGeneChanged";

	private const string RaceNameFieldName = "raceName";

	private sealed class CompAccessor
	{
		public PropertyInfo FaceType = null!;

		public PropertyInfo? FaceColor;

		public PropertyInfo? FaceSecondColor;

		public MethodInfo? SetDirty;

		public MethodInfo? SetGeneChanged;

		public FieldInfo RaceName = null!;
	}

	private static readonly Dictionary<Type, CompAccessor?> AccessorCache = new();

	/// <summary>把真实 Pawn 的 FA 控制器组件状态按组件类型一一复制到影子 Pawn（供基线影子与模拟后影子使用）。</summary>
	public static void CopyFromSource(Pawn? source, Pawn? shadow)
	{
		if (source == null || shadow == null)
		{
			return;
		}
		EnsureResolved();
		if (!available)
		{
			return;
		}
		List<ThingComp>? sourceComps = source.AllComps;
		List<ThingComp>? shadowComps = shadow.AllComps;
		if (sourceComps == null || shadowComps == null)
		{
			return;
		}
		for (int i = 0; i < sourceComps.Count; i++)
		{
			ThingComp sourceComp = sourceComps[i];
			if (sourceComp == null)
			{
				continue;
			}
			CompAccessor? accessor = GetAccessor(sourceComp.GetType());
			if (accessor == null)
			{
				continue;
			}
			ThingComp? shadowComp = FindCompOfSameType(shadowComps, sourceComp.GetType());
			if (shadowComp == null)
			{
				continue;
			}
			try
			{
				CopyProperty(accessor.FaceType, sourceComp, shadowComp);
				CopyProperty(accessor.FaceColor, sourceComp, shadowComp);
				CopyProperty(accessor.FaceSecondColor, sourceComp, shadowComp);
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 复制 FA 组件状态失败（" + sourceComp.GetType().Name + "）: " + ex.Message, 0x5A1700F4);
			}
		}
	}

	/// <summary>
	/// 通知影子 Pawn 上的 FA 控制器：模拟基因已变化并标脏贴图。与 FA 自己给 Pawn_GeneTracker.Notify_GenesChanged 挂的补丁等价，
	/// 使基因眼色（EyeballColorDef）与基因脸型（targetGeneDefs）随模拟结果重新计算。返回是否至少有一个控制器成功收到通知。
	/// </summary>
	public static bool NotifyGenesChanged(Pawn? shadow)
	{
		if (shadow == null)
		{
			return false;
		}
		EnsureResolved();
		if (!available)
		{
			return false;
		}
		List<ThingComp>? comps = shadow.AllComps;
		if (comps == null)
		{
			return false;
		}
		bool notified = false;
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
				accessor.SetGeneChanged?.Invoke(comp, null);
				accessor.SetDirty?.Invoke(comp, null);
				if (accessor.SetGeneChanged != null)
				{
					notified = true;
				}
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 通知 FA 组件基因变化失败（" + comp.GetType().Name + "）: " + ex.Message, 0x5A1700F5);
			}
		}
		return notified;
	}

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

	private static void CopyProperty(PropertyInfo? property, object source, object destination)
	{
		if (property == null)
		{
			return;
		}
		// 源值可为 null（例如尚未初始化的 FaceType），照原样写回，避免影子保留上一轮残留状态。
		property.SetValue(destination, property.GetValue(source));
	}

	private static ThingComp? FindCompOfSameType(List<ThingComp> comps, Type type)
	{
		for (int i = 0; i < comps.Count; i++)
		{
			ThingComp comp = comps[i];
			if (comp != null && comp.GetType() == type)
			{
				return comp;
			}
		}
		return null;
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
		PropertyInfo? faceType = GetPublicReadWriteProperty(type, FaceTypePropertyName);
		if (faceType == null || !typeof(Def).IsAssignableFrom(faceType.PropertyType))
		{
			return null;
		}
		FieldInfo? raceName = FindField(faceType.PropertyType, RaceNameFieldName);
		if (raceName == null || raceName.FieldType != typeof(string))
		{
			return null;
		}
		return new CompAccessor
		{
			FaceType = faceType,
			FaceColor = GetPublicReadWriteProperty(type, FaceColorPropertyName, typeof(Color)),
			FaceSecondColor = GetPublicReadWriteProperty(type, FaceSecondColorPropertyName, typeof(Color)),
			SetDirty = GetPublicVoidMethod(type, SetDirtyMethodName),
			SetGeneChanged = GetPublicVoidMethod(type, SetGeneChangedMethodName),
			RaceName = raceName
		};
	}

	private static PropertyInfo? GetPublicReadWriteProperty(Type type, string name, Type? expectedType = null)
	{
		PropertyInfo? property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
		if (property == null || !property.CanRead || !property.CanWrite || property.GetIndexParameters().Length != 0)
		{
			return null;
		}
		if (property.GetMethod?.IsPublic != true || property.SetMethod?.IsPublic != true)
		{
			return null;
		}
		if (expectedType != null && property.PropertyType != expectedType)
		{
			return null;
		}
		return property;
	}

	private static MethodInfo? GetPublicVoidMethod(Type type, string name)
	{
		MethodInfo? method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
		if (method == null || method.ReturnType != typeof(void))
		{
			return null;
		}
		return method;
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