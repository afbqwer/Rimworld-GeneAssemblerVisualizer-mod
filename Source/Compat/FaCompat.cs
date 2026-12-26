using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// FacialAnimation 可选兼容：
/// 1. 把真实 Pawn 的 FA 控制器组件状态（脸型 / 脸型色 / 第二眼色）复制到影子 Pawn，让外观预览显示角色在 FA 中自定义的眉眼口鼻等外形；
/// 2. 影子 Pawn 切换模拟基因后通知控制器 SetGeneChanged()，并仅对眼球控制器额外 SetDirty()，让 FA 按新基因重选基因脸型并在重建贴图时套用 / 解除 EyeballColorDef 眼色；
///    通知前先在本地按 FA Def 声明的相关基因做粗判：无关基因增删直接跳过，只有眼色相关 Active 基因变化才触发眼球贴图重载；
/// 3. 无法发出基因刷新通知时，退回清掉被其他模组按基因改写成外种族脸型的控制器状态（例如 Canopier 的 MembraneScar 基因会把
///    Human 影子的 faceType 写成 SAN_Canopier_FA_*，基因移除后对 Human 不会走自身重置分支）。
/// 全部通过反射访问 FA 公开成员，不编译期引用 FacialAnimation.dll；未安装 FA 或成员探测失败时相应接口退化为空操作。
/// </summary>
internal static partial class FaCompat
{
	private const string FacialAnimationNamespace = "FacialAnimation";

	private const string EyeballColorDefTypeName = "FacialAnimation.EyeballColorDef";

	// 已按反编译核对过的 FacialAnimation 1.7 程序集 MVID（FacialAnimation.dll，1.7/Assemblies）。
	// 仅当运行中的 FA 程序集与它一致时才启用“基因快判”和“仅眼球 SetDirty”的收窄路径；不一致时退回全量通知 + 全量标脏。
	private static readonly Guid VerifiedFaModuleVersionId = new("bac52dbf-6824-413b-9b97-7d898faae3fd");

	private static Assembly? resolvedFaAssembly;

	private static bool narrowDirtyVerified;

	private static readonly HashSet<string> FaceTypeRelevantGeneDefs = new(StringComparer.Ordinal);

	private static readonly HashSet<string> EyeColorRelevantGeneDefs = new(StringComparer.Ordinal);

	private static bool geneFilterComputed;

	private static bool geneFilterReady;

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

	/// <summary>影子 Pawn 当前 / 上一轮基因状态中与 FA 相关的基因 defName 集合快照。</summary>
	internal readonly struct GeneState
	{
		public readonly HashSet<string> FaceGenes;

		public readonly HashSet<string> EyeGenes;

		public GeneState(HashSet<string> faceGenes, HashSet<string> eyeGenes)
		{
			FaceGenes = faceGenes;
			EyeGenes = eyeGenes;
		}
	}

	private static readonly ConcurrentDictionary<Type, CompAccessor?> AccessorCache = new();

	/// <summary>清掉与 FA Def / 组件类型绑定的静态缓存；换局 / 读图时由 ClearProcessCaches 调用，不重置已探测的 FA 类型信息。</summary>
	public static void ClearCaches()
	{
		AccessorCache.Clear();
		lock (SyncRoot)
		{
			FaceTypeRelevantGeneDefs.Clear();
			EyeColorRelevantGeneDefs.Clear();
			geneFilterComputed = false;
			geneFilterReady = false;
		}
	}

	/// <summary>把真实 Pawn 的 FA 控制器组件状态按组件类型一一复制到影子 Pawn（供基线影子与模拟后影子使用）。</summary>
	public static void CopyFromSource(Pawn? source, Pawn? shadow)
	{
		if (source == null || shadow == null || ReferenceEquals(source, shadow))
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
	/// 通知影子 Pawn 上的 FA 控制器：模拟基因已变化，并按需标脏贴图。
	/// 先在本地做“快速粗判”：只有模拟基因与原角色相比确实增删了 FA Def 中声明的相关基因时才调用 FA 的 SetGeneChanged()；
	/// 只有眼色相关（Active 基因）变化时才调用眼球控制器的 SetDirty()。FA 1.7 中其他控制器的重载由 CheckLoadTextures 的
	/// prevFaceType / prevColor / prevSecondColor 比较自行触发（眼色基因覆盖只在 EyeballControllerComp.LoadTextures 内计算，
	/// 必须靠 SetDirty 强制重载）。
	/// 返回 true 表示已处理（含“本地判断无需通知”），false 表示 FA 关键成员缺失 / 调用失败，调用方可退回 ResetForeignFaceTypes 兜底。
	/// 运行中的 FA 程序集与已核对版本不一致，或基因元数据不可用时，退回保守路径：所有控制器 SetGeneChanged + SetDirty。
	/// </summary>
	public static bool NotifyGenesChanged(Pawn? shadow, Pawn? source)
	{
		if (shadow == null || ReferenceEquals(shadow, source))
		{
			return false;
		}
		// 全新影子：FA 控制器状态是从 source 复制来的，以 source 的基因集合作为“上一轮”基准。
		return NotifyGenesChangedCore(shadow, CaptureGeneState(source));
	}

	/// <summary>
	/// 复用影子时使用：传入替换基因之前的影子基因快照（CaptureGeneState(shadow) 必须在 ReplaceGenes 之前调用）。
	/// 不能拿 source 当基准：上一轮预览可能改过影子的基因脸型 / 眼色贴图，从修改状态回到原状态时与 source 相同，
	/// 但渲染仍停留在上一轮结果，必须与影子上一轮实际基因比较才能触发重算。
	/// </summary>
	public static bool NotifyGenesChanged(Pawn? shadow, GeneState? previousState)
	{
		return NotifyGenesChangedCore(shadow, previousState);
	}

	private static bool NotifyGenesChangedCore(Pawn? shadow, GeneState? previousState)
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
		bool forceDirtyAll = true;
		bool faceTouched = true;
		bool eyeTouched = true;
		// 只有“已核对版本 + 基因元数据可用 + 拿到上一轮影子状态”时才走收窄路径；
		// 缺少任一条件都退回保守路径：所有控制器 SetGeneChanged + SetDirty。
		if (narrowDirtyVerified && EnsureGeneFilter() && previousState.HasValue && TryCaptureGeneState(shadow, out GeneState current))
		{
			forceDirtyAll = false;
			faceTouched = !current.FaceGenes.SetEquals(previousState.Value.FaceGenes);
			eyeTouched = !current.EyeGenes.SetEquals(previousState.Value.EyeGenes);
			if (!faceTouched && !eyeTouched)
			{
				return true;
			}
		}
		List<ThingComp>? comps = shadow.AllComps;
		if (comps == null)
		{
			return false;
		}
		bool ok = true;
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
				if (faceTouched || forceDirtyAll)
				{
					if (accessor.SetGeneChanged == null)
					{
						ok = false;
					}
					else
					{
						accessor.SetGeneChanged.Invoke(comp, null);
					}
				}
				bool needDirty = forceDirtyAll || (eyeTouched && accessor.FaceSecondColor != null);
				if (needDirty)
				{
					if (accessor.SetDirty == null)
					{
						ok = false;
					}
					else
					{
						accessor.SetDirty.Invoke(comp, null);
					}
				}
			}
			catch (Exception ex)
			{
				ok = false;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 通知 FA 组件基因变化失败（" + comp.GetType().Name + "）: " + ex.Message, 0x5A1700F5);
			}
		}
		return ok;
	}

	/// <summary>构建 / 读取本地基因快判元数据：只收集 FA Def 中声明的相关基因名（字符串），不持有 Def 引用。</summary>
	private static bool EnsureGeneFilter()
	{
		if (geneFilterComputed)
		{
			return geneFilterReady;
		}
		lock (SyncRoot)
		{
			if (geneFilterComputed)
			{
				return geneFilterReady;
			}
			bool ready = false;
			try
			{
				ready = TryBuildGeneFilter();
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 构建 FA 基因快判元数据失败，退回保守通知路径: " + ex.Message, 0x5A1700F7);
			}
			geneFilterReady = ready;
			geneFilterComputed = true;
			return ready;
		}
	}

	private static bool TryBuildGeneFilter()
	{
		Assembly? faAssembly = resolvedFaAssembly;
		if (faAssembly == null)
		{
			return false;
		}
		Type? faceTypeDef = AccessTools.TypeByName(FaceTypeDefTypeName) ?? faAssembly.GetType(FaceTypeDefTypeName);
		if (faceTypeDef == null)
		{
			return false;
		}
		FieldInfo? targetGeneDefsField = FindField(faceTypeDef, "targetGeneDefs");
		if (targetGeneDefsField == null)
		{
			return false;
		}
		HashSet<string> faceGenes = new(StringComparer.Ordinal);
		int totalFaceDefs = 0;
		// 用 GenTypes.AllTypes 而不是只扫 FA 程序集：第三方模组可能在自身程序集里定义 FaceTypeDef 子类并声明 targetGeneDefs。
		List<Type> allTypes = GenTypes.AllTypes;
		for (int i = 0; i < allTypes.Count; i++)
		{
			Type? type = allTypes[i];
			if (type == null || !type.IsClass || type.IsAbstract || type.IsGenericTypeDefinition)
			{
				continue;
			}
			if (!faceTypeDef.IsAssignableFrom(type) || !typeof(Def).IsAssignableFrom(type))
			{
				continue;
			}
			if (!TryGetAllDefs(type, out IEnumerable? defs))
			{
				return false;
			}
			foreach (object defObj in defs!)
			{
				if (defObj == null)
				{
					continue;
				}
				totalFaceDefs++;
				if (targetGeneDefsField.GetValue(defObj) is IEnumerable geneList)
				{
					foreach (object geneObj in geneList)
					{
						if (geneObj is string gene && !string.IsNullOrEmpty(gene))
						{
							faceGenes.Add(gene);
						}
					}
				}
			}
		}
		// FA 已加载但一条脸型 def 都没读到：视为 Def 尚未加载完成，退回保守路径，避免把“空集合”当成“全部无关基因”。
		if (totalFaceDefs == 0)
		{
			return false;
		}
		Type? eyeballColorDef = AccessTools.TypeByName(EyeballColorDefTypeName) ?? faAssembly.GetType(EyeballColorDefTypeName) ?? resolvedFaAssembly?.GetType(EyeballColorDefTypeName);
		if (eyeballColorDef != null && eyeballColorDef.Namespace != FacialAnimationNamespace)
		{
			eyeballColorDef = null;
		}
		if (eyeballColorDef == null)
		{
			return false;
		}
		FieldInfo? geneDefField = FindField(eyeballColorDef, "geneDef");
		if (geneDefField == null)
		{
			return false;
		}
		if (!TryGetAllDefs(eyeballColorDef, out IEnumerable? eyeColorDefs))
		{
			return false;
		}
		HashSet<string> eyeGenes = new(StringComparer.Ordinal);
		foreach (object defObj in eyeColorDefs!)
		{
			if (defObj != null && geneDefField.GetValue(defObj) is string gene && !string.IsNullOrEmpty(gene))
			{
				eyeGenes.Add(gene);
			}
		}
		FaceTypeRelevantGeneDefs.Clear();
		FaceTypeRelevantGeneDefs.UnionWith(faceGenes);
		EyeColorRelevantGeneDefs.Clear();
		EyeColorRelevantGeneDefs.UnionWith(eyeGenes);
		return true;
	}

	private static bool TryGetAllDefs(Type defType, out IEnumerable? defs)
	{
		defs = null;
		try
		{
			Type databaseType = typeof(DefDatabase<>).MakeGenericType(defType);
			PropertyInfo? property = databaseType.GetProperty("AllDefsListForReading", BindingFlags.Public | BindingFlags.Static);
			defs = property?.GetValue(null) as IEnumerable;
			return defs != null;
		}
		catch
		{
			return false;
		}
	}

	/// <summary>捕获 Pawn 当前基因中“FA 相关基因”的 defName 集合；快判未启用或基因追踪器不可用时返回 null（调用方将走保守路径）。</summary>
	internal static GeneState? CaptureGeneState(Pawn? pawn)
	{
		if (pawn == null)
		{
			return null;
		}
		EnsureResolved();
		if (!available || !narrowDirtyVerified || !EnsureGeneFilter())
		{
			return null;
		}
		if (!TryCaptureGeneState(pawn, out GeneState state))
		{
			return null;
		}
		return state;
	}

	private static bool TryCaptureGeneState(Pawn pawn, out GeneState state)
	{
		state = default;
		Pawn_GeneTracker? tracker = pawn.genes;
		if (tracker == null || tracker.GenesListForReading == null)
		{
			return false;
		}
		HashSet<string> faceGenes = CollectRelevantGeneDefNames(tracker, FaceTypeRelevantGeneDefs, activeOnly: false);
		HashSet<string> eyeGenes = CollectRelevantGeneDefNames(tracker, EyeColorRelevantGeneDefs, activeOnly: true);
		state = new GeneState(faceGenes, eyeGenes);
		return true;
	}

	private static HashSet<string> CollectRelevantGeneDefNames(Pawn_GeneTracker tracker, HashSet<string> relevant, bool activeOnly)
	{
		HashSet<string> result = new(StringComparer.Ordinal);
		List<Gene> genes = tracker.GenesListForReading;
		if (genes == null)
		{
			return result;
		}
		for (int i = 0; i < genes.Count; i++)
		{
			Gene gene = genes[i];
			if (gene?.def == null)
			{
				continue;
			}
			string? defName = gene.def.defName;
			if (string.IsNullOrEmpty(defName) || !relevant.Contains(defName))
			{
				continue;
			}
			if (activeOnly && !gene.Active)
			{
				continue;
			}
			result.Add(defName);
		}
		return result;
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
		CompAccessor? accessor;
		try
		{
			accessor = BuildAccessor(type);
		}
		catch (Exception ex)
		{
			// 例如第三方类型用 new 隐藏同名异型属性时 GetProperty 会抛 AmbiguousMatchException；单个类型探测失败按空操作降级。
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 解析 FacialAnimation 组件成员失败（" + type.Name + "）: " + ex.Message, 0x5A1700F6);
			accessor = null;
		}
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