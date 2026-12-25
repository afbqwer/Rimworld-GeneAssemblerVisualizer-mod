using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 对原版 Dialog_CreateXenogerm / GeneCreationDialogBase 的字段和方法做集中反射访问，
/// 供新的整窗 UI 使用。字段用 AccessTools.FieldRefAccess 生成强类型委托，避免每事件
/// 反复 FieldInfo.GetValue（值类型还会装箱）。成员缺失时整窗回退到原版绘制，避免静默半残。
/// </summary>
internal static class GeneAssemblerDialogAccess
{
	private static readonly List<string> Missing = new();

	private static readonly FieldInfo? AssemblerFieldInfo =
		ModReflection.Field(typeof(Dialog_CreateXenogerm), "geneAssembler", Missing);

	private static readonly FieldInfo? LibraryGenepacksFieldInfo =
		ModReflection.Field(typeof(Dialog_CreateXenogerm), "libraryGenepacks", Missing);

	private static readonly FieldInfo? UnpoweredGenepacksFieldInfo =
		ModReflection.Field(typeof(Dialog_CreateXenogerm), "unpoweredGenepacks", Missing);

	private static readonly FieldInfo? SelectedGenepacksFieldInfo =
		ModReflection.Field(typeof(Dialog_CreateXenogerm), "selectedGenepacks", Missing);

	private static readonly FieldInfo? MatchingGenepacksFieldInfo =
		ModReflection.Field(typeof(Dialog_CreateXenogerm), "matchingGenepacks", Missing);

	private static readonly FieldInfo? GcxFieldInfo =
		ModReflection.Field(typeof(GeneCreationDialogBase), "gcx", Missing);

	private static readonly FieldInfo? MetFieldInfo =
		ModReflection.Field(typeof(GeneCreationDialogBase), "met", Missing);

	private static readonly FieldInfo? ArcFieldInfo =
		ModReflection.Field(typeof(GeneCreationDialogBase), "arc", Missing);

	private static readonly FieldInfo? MaxGcxFieldInfo =
		ModReflection.Field(typeof(GeneCreationDialogBase), "maxGCX", Missing);

	private static readonly FieldInfo? XenotypeNameFieldInfo =
		ModReflection.Field(typeof(GeneCreationDialogBase), "xenotypeName", Missing);

	private static readonly FieldInfo? XenotypeNameLockedFieldInfo =
		ModReflection.Field(typeof(GeneCreationDialogBase), "xenotypeNameLocked", Missing);

	private static readonly FieldInfo? IconDefFieldInfo =
		ModReflection.Field(typeof(GeneCreationDialogBase), "iconDef", Missing);

	private static readonly FieldInfo? QuickSearchWidgetFieldInfo =
		ModReflection.Field(typeof(GeneCreationDialogBase), "quickSearchWidget", Missing);

	private static readonly FieldInfo? LeftChosenGroupsFieldInfo =
		ModReflection.Field(typeof(GeneCreationDialogBase), "leftChosenGroups", Missing);

	private static readonly FieldInfo? CachedOverriddenGenesFieldInfo =
		ModReflection.Field(typeof(GeneCreationDialogBase), "cachedOverriddenGenes", Missing);

	private static readonly FieldInfo? CachedUnoverriddenGenesFieldInfo =
		ModReflection.Field(typeof(GeneCreationDialogBase), "cachedUnoverriddenGenes", Missing);

	private static readonly FieldInfo? IgnoreRestrictionsFieldInfo =
		ModReflection.Field(typeof(GeneCreationDialogBase), "ignoreRestrictions", Missing);

	private static readonly MethodInfo? OnGenesChangedMethod =
		ModReflection.Method(typeof(GeneCreationDialogBase), "OnGenesChanged", Missing);

	private static readonly MethodInfo? UpdateSearchResultsMethod =
		ModReflection.Method(typeof(Dialog_CreateXenogerm), "UpdateSearchResults", Missing);

	private static readonly MethodInfo? CanAcceptMethod =
		ModReflection.Method(typeof(Dialog_CreateXenogerm), "CanAccept", Missing);

	private static readonly MethodInfo? AcceptMethod =
		ModReflection.Method(typeof(Dialog_CreateXenogerm), "Accept", Missing);

	// 强类型字段访问委托；对应字段缺失时为 null，读取侧回退安全默认值，不抛异常。
	private static readonly AccessTools.FieldRef<Dialog_CreateXenogerm, Building_GeneAssembler>? AssemblerField =
		MakeRef<Dialog_CreateXenogerm, Building_GeneAssembler>(AssemblerFieldInfo);

	private static readonly AccessTools.FieldRef<Dialog_CreateXenogerm, List<Genepack>>? LibraryGenepacksField =
		MakeRef<Dialog_CreateXenogerm, List<Genepack>>(LibraryGenepacksFieldInfo);

	private static readonly AccessTools.FieldRef<Dialog_CreateXenogerm, List<Genepack>>? UnpoweredGenepacksField =
		MakeRef<Dialog_CreateXenogerm, List<Genepack>>(UnpoweredGenepacksFieldInfo);

	private static readonly AccessTools.FieldRef<Dialog_CreateXenogerm, List<Genepack>>? SelectedGenepacksField =
		MakeRef<Dialog_CreateXenogerm, List<Genepack>>(SelectedGenepacksFieldInfo);

	private static readonly AccessTools.FieldRef<Dialog_CreateXenogerm, HashSet<Genepack>>? MatchingGenepacksField =
		MakeRef<Dialog_CreateXenogerm, HashSet<Genepack>>(MatchingGenepacksFieldInfo);

	private static readonly AccessTools.FieldRef<GeneCreationDialogBase, int>? GcxField =
		MakeRef<GeneCreationDialogBase, int>(GcxFieldInfo);

	private static readonly AccessTools.FieldRef<GeneCreationDialogBase, int>? MetField =
		MakeRef<GeneCreationDialogBase, int>(MetFieldInfo);

	private static readonly AccessTools.FieldRef<GeneCreationDialogBase, int>? ArcField =
		MakeRef<GeneCreationDialogBase, int>(ArcFieldInfo);

	private static readonly AccessTools.FieldRef<GeneCreationDialogBase, int>? MaxGcxField =
		MakeRef<GeneCreationDialogBase, int>(MaxGcxFieldInfo);

	private static readonly AccessTools.FieldRef<GeneCreationDialogBase, string>? XenotypeNameField =
		MakeRef<GeneCreationDialogBase, string>(XenotypeNameFieldInfo);

	private static readonly AccessTools.FieldRef<GeneCreationDialogBase, bool>? XenotypeNameLockedField =
		MakeRef<GeneCreationDialogBase, bool>(XenotypeNameLockedFieldInfo);

	private static readonly AccessTools.FieldRef<GeneCreationDialogBase, XenotypeIconDef>? IconDefField =
		MakeRef<GeneCreationDialogBase, XenotypeIconDef>(IconDefFieldInfo);

	private static readonly AccessTools.FieldRef<GeneCreationDialogBase, QuickSearchWidget>? QuickSearchWidgetField =
		MakeRef<GeneCreationDialogBase, QuickSearchWidget>(QuickSearchWidgetFieldInfo);

	private static readonly AccessTools.FieldRef<GeneCreationDialogBase, List<GeneLeftChosenGroup>>? LeftChosenGroupsField =
		MakeRef<GeneCreationDialogBase, List<GeneLeftChosenGroup>>(LeftChosenGroupsFieldInfo);

	private static readonly AccessTools.FieldRef<GeneCreationDialogBase, List<GeneDef>>? CachedOverriddenGenesField =
		MakeRef<GeneCreationDialogBase, List<GeneDef>>(CachedOverriddenGenesFieldInfo);

	private static readonly AccessTools.FieldRef<GeneCreationDialogBase, List<GeneDef>>? CachedUnoverriddenGenesField =
		MakeRef<GeneCreationDialogBase, List<GeneDef>>(CachedUnoverriddenGenesFieldInfo);

	private static readonly AccessTools.FieldRef<GeneCreationDialogBase, bool>? IgnoreRestrictionsField =
		MakeRef<GeneCreationDialogBase, bool>(IgnoreRestrictionsFieldInfo);

	private static readonly List<GeneLeftChosenGroup> EmptyGroups = new();

	private static readonly List<GeneDef> EmptyGenes = new();

	static GeneAssemblerDialogAccess()
	{
		ModReflection.ReportMissing("基因装配器界面", Missing);
	}

	private static AccessTools.FieldRef<TDeclaring, TField>? MakeRef<TDeclaring, TField>(FieldInfo? fieldInfo)
		where TDeclaring : class
	{
		if (fieldInfo == null)
		{
			return null;
		}
		try
		{
			return AccessTools.FieldRefAccess<TDeclaring, TField>(fieldInfo);
		}
		catch (Exception ex)
		{
			// 字段存在但类型不匹配（例如游戏更新后改类型）时记录为缺失、整窗回退原版，而不是让静态构造直接失败。
			Missing.Add($"{typeof(TDeclaring).Name}.{fieldInfo.Name} (FieldRefAccess 失败: {ex.GetType().Name}: {ex.Message})");
			return null;
		}
	}

	public static bool IsAvailable => Missing.Count == 0;

	public static Building_GeneAssembler? GetAssembler(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable ? AssemblerField!(dialog) : null;
	}

	public static List<Genepack> GetLibrary(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable && LibraryGenepacksField!(dialog) is List<Genepack> list
			? list
			: new List<Genepack>();
	}

	public static List<Genepack> GetUnpowered(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable && UnpoweredGenepacksField!(dialog) is List<Genepack> list
			? list
			: new List<Genepack>();
	}

	public static List<Genepack> GetSelected(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable && SelectedGenepacksField!(dialog) is List<Genepack> list
			? list
			: new List<Genepack>();
	}

	public static List<GeneDef> GetSelectedGenes(Dialog_CreateXenogerm dialog)
	{
		List<GeneDef> genes = new();
		AppendSelectedGenes(dialog, genes);
		return genes;
	}

	internal static void AppendSelectedGenes(Dialog_CreateXenogerm dialog, List<GeneDef> target)
	{
		List<Genepack> selected = GetSelected(dialog);
		for (int i = 0; i < selected.Count; i++)
		{
			Genepack? pack = selected[i];
			GeneSet? set = pack?.GeneSet;
			if (set == null)
			{
				continue;
			}
			List<GeneDef> list = set.GenesListForReading;
			for (int j = 0; j < list.Count; j++)
			{
				if (list[j] != null)
				{
					target.Add(list[j]);
				}
			}
		}
	}

	public static int GetGcx(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable ? GcxField!(dialog) : 0;
	}

	public static int GetMet(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable ? MetField!(dialog) : 0;
	}

	public static int GetArc(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable ? ArcField!(dialog) : 0;
	}

	public static int GetMaxGcx(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable ? MaxGcxField!(dialog) : -1;
	}

	public static string? GetRawName(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable ? XenotypeNameField!(dialog) : null;
	}

	public static string GetName(Dialog_CreateXenogerm dialog)
	{
		return GetRawName(dialog) ?? string.Empty;
	}

	public static void SetName(Dialog_CreateXenogerm dialog, string name)
	{
		if (IsAvailable)
		{
			XenotypeNameField!(dialog) = name ?? string.Empty;
			MarkViewDirty(dialog);
		}
	}

	public static bool IsNameLocked(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable && XenotypeNameLockedField!(dialog);
	}

	public static void SetNameLocked(Dialog_CreateXenogerm dialog, bool locked)
	{
		if (IsAvailable)
		{
			XenotypeNameLockedField!(dialog) = locked;
			MarkViewDirty(dialog);
		}
	}

	public static XenotypeIconDef? GetIconDef(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable ? IconDefField!(dialog) : null;
	}

	public static void SetIconDef(Dialog_CreateXenogerm dialog, XenotypeIconDef iconDef)
	{
		if (IsAvailable)
		{
			IconDefField!(dialog) = iconDef;
			MarkViewDirty(dialog);
		}
	}

	public static QuickSearchWidget GetQuickSearch(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable && QuickSearchWidgetField!(dialog) is QuickSearchWidget widget
			? widget
			: new QuickSearchWidget();
	}

	public static List<GeneLeftChosenGroup> GetLeftChosenGroups(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable && LeftChosenGroupsField!(dialog) is List<GeneLeftChosenGroup> list
			? list
			: EmptyGroups;
	}

	public static List<GeneDef> GetOverriddenGenes(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable && CachedOverriddenGenesField!(dialog) is List<GeneDef> list
			? list
			: EmptyGenes;
	}

	public static List<GeneDef> GetUnoverriddenGenes(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable && CachedUnoverriddenGenesField!(dialog) is List<GeneDef> list
			? list
			: EmptyGenes;
	}

	public static bool IsIgnoreRestrictions(Dialog_CreateXenogerm dialog)
	{
		return IsAvailable && IgnoreRestrictionsField!(dialog);
	}

	public static void OnGenesChanged(Dialog_CreateXenogerm dialog)
	{
		InvokeVoid(OnGenesChangedMethod, dialog, "OnGenesChanged");
	}

	/// <summary>调用原版 UpdateSearchResults 重建匹配的基因包 / 基因集合。</summary>
	public static void UpdateSearchResults(Dialog_CreateXenogerm dialog)
	{
		InvokeVoid(UpdateSearchResultsMethod, dialog, "UpdateSearchResults");
	}

	public static bool CanAccept(Dialog_CreateXenogerm dialog)
	{
		if (CanAcceptMethod == null)
		{
			return false;
		}
		try
		{
			return CanAcceptMethod.Invoke(dialog, null) is bool accepted && accepted;
		}
		catch (TargetInvocationException ex)
		{
			Log.ErrorOnce($"[AsqGeneAssemblerPreview] CanAccept 调用失败：{ex.InnerException?.Message ?? ex.Message}", 0x4A1B2C41);
			return false;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce($"[AsqGeneAssemblerPreview] CanAccept 调用失败：{ex.Message}", 0x4A1B2C42);
			return false;
		}
	}

	public static void Accept(Dialog_CreateXenogerm dialog)
	{
		InvokeVoid(AcceptMethod, dialog, "Accept");
	}

	private static void InvokeVoid(MethodInfo? method, Dialog_CreateXenogerm dialog, string methodName)
	{
		if (method == null)
		{
			return;
		}
		try
		{
			method.Invoke(dialog, null);
		}
		catch (TargetInvocationException ex)
		{
			Log.ErrorOnce($"[AsqGeneAssemblerPreview] {methodName} 调用失败：{ex.InnerException?.Message ?? ex.Message}", 0x4A1B2C43);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce($"[AsqGeneAssemblerPreview] {methodName} 调用失败：{ex.Message}", 0x4A1B2C44);
		}
	}

	public static void AddSelected(Dialog_CreateXenogerm dialog, Genepack pack)
	{
		List<Genepack> selected = GetSelected(dialog);
		if (selected.Contains(pack))
		{
			return;
		}
		selected.Add(pack);
		NotifySelectionChanged(dialog);
	}

	public static void RemoveSelected(Dialog_CreateXenogerm dialog, Genepack pack)
	{
		List<Genepack> selected = GetSelected(dialog);
		if (selected.Remove(pack))
		{
			NotifySelectionChanged(dialog);
		}
	}

	public static void RemoveSelected(Dialog_CreateXenogerm dialog, IEnumerable<Genepack> packs)
	{
		List<Genepack> selected = GetSelected(dialog);
		bool changed = false;
		foreach (Genepack pack in packs)
		{
			if (selected.Remove(pack))
			{
				changed = true;
			}
		}
		if (changed)
		{
			NotifySelectionChanged(dialog);
		}
	}

	public static void NotifySelectionChanged(Dialog_CreateXenogerm dialog)
	{
		if (!IsAvailable)
		{
			return;
		}
		if (!IsNameLocked(dialog))
		{
			SetName(dialog, GeneUtility.GenerateXenotypeNameFromGenes(GetSelectedGenes(dialog)));
		}
		OnGenesChanged(dialog);
		AssemblerUIState.Peek(dialog)?.Cache.Invalidate();
		MarkViewDirty(dialog);
	}

	/// <summary>
	/// 重新同步原版对话框的基因包列表（库、无电、匹配集合、选中项），并触发原版的搜索/基因变更回调。
	/// 同时是外部状态世界快照的失效点（<see cref="AssemblerUIState.NotifyWorldMutated"/>）：凡是弹出 / 去重等改变基因库内容的入口，
	/// 完成后都必须调用本方法，否则装配器暂停期间底部校验与列表会停留在旧快照。
	/// </summary>
	public static void RefreshGenepackLists(Dialog_CreateXenogerm dialog)
	{
		if (dialog == null || !IsAvailable)
		{
			return;
		}
		if (LibraryGenepacksField!(dialog) is not List<Genepack> library
			|| UnpoweredGenepacksField!(dialog) is not List<Genepack> unpowered
			|| SelectedGenepacksField!(dialog) is not List<Genepack> selected)
		{
			return;
		}
		Building_GeneAssembler? assembler = GetAssembler(dialog);
		if (assembler == null)
		{
			return;
		}
		library.Clear();
		unpowered.Clear();
		library.AddRange(assembler.GetGenepacks(true, true));
		unpowered.AddRange(assembler.GetGenepacks(false, true));
		library.SortGenepacks();
		unpowered.SortGenepacks();
		// 库以 HashSet 判定归属，选中项里已不在库中的包一并剔除。
		HashSet<Genepack> librarySet = new(library);
		selected.RemoveAll(p => p == null || p.Destroyed || !librarySet.Contains(p));
		if (MatchingGenepacksField!(dialog) is HashSet<Genepack> matching)
		{
			matching.Clear();
		}
		UpdateSearchResults(dialog);
		OnGenesChanged(dialog);
		AssemblerUIState.Peek(dialog)?.NotifyWorldMutated();
		AssemblerUIState.Peek(dialog)?.Cache.Invalidate();
		// 库内容变化时，同步清掉打开中的模板选择器行高 / 合计 / 匹配包缓存。
		foreach (Window window in Find.WindowStack.Windows)
		{
			if (window is Dialog_XenogermTemplatePicker picker)
			{
				picker.InvalidateCaches(libraryChanged: true);
			}
		}
		MarkViewDirty(dialog);
	}

	private static void MarkViewDirty(Dialog_CreateXenogerm dialog)
	{
		AssemblerUIState.Peek(dialog)?.MarkViewDirty();
	}
}
