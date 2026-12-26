using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>DMSSR 基因农场操作类型（数值与 DMSSR.Gene.DMSGeneOperationType 对齐）。</summary>
internal enum DmssrGeneOperation
{
	None = 0,
	Theft = 1,
	Strip = 2,
	Copy = 3,
	Mutate = 4,
	Rebuild = 5
}

/// <summary>从 DMSSR 基因窃取窗口（Window_DMSGeneOperation，仅 Theft）读取的一份只读快照。</summary>
internal sealed class DmssrOperationInfo
{
	public DmssrGeneOperation Operation;

	public Pawn? TheftTarget;

	public readonly List<GeneDef> SelectedTargetGenes = new();

	public bool HasReport;

	public float SuccessChance;

	public float Expressivity;

	public float Compatibility;

	public float Tolerance;

	public int TargetEffectCount;

	public int CompatibleEffectCount;
}

/// <summary>从 DMSSR 基因重建窗口（Window_DMSGeneRebuildSetup）读取的一份只读快照。</summary>
internal sealed class DmssrRebuildInfo
{
	public readonly List<Pawn> SelectedTargets = new();

	public readonly List<GeneDef> InputGenes = new();
}

/// <summary>
/// Synthriada / DMSSR（创意工坊 3835512735，程序集 DMSSR）基因农场可选兼容层。
/// 仅兼容基因窃取（Window_DMSGeneOperation 的 Theft 操作）与基因重建（Window_DMSGeneRebuildSetup）。
///
/// 只通过反射读取 DMSSR.Gene.Window_DMSGeneOperation / Window_DMSGeneRebuildSetup 的字段与属性 getter，
/// 不编译期引用 DMSSR.dll、不调用 DMSSR 的写入方法。未安装 DMSSR 时完全静默禁用；
/// 已安装但关键成员缺失时输出一次诊断日志并禁用基因农场预览按钮。
/// </summary>
internal static partial class DmssrCompat
{
	private const string DmssrAssemblyName = "DMSSR";

	private const string OperationWindowTypeName = "DMSSR.Gene.Window_DMSGeneOperation";

	private const string RebuildWindowTypeName = "DMSSR.Gene.Window_DMSGeneRebuildSetup";

	private static readonly object SyncRoot = new();

	private static volatile bool resolved;

	private static bool installed;

	private static bool available;

	private static Assembly? dmssrAssembly;

	private static Type? operationWindowType;

	private static Type? rebuildWindowType;

	private static FieldInfo? opCompField;

	private static FieldInfo? opOperationTypeField;

	private static FieldInfo? opTheftTargetField;

	private static FieldInfo? opSelectedTargetGenesField;

	private static FieldInfo? opPreviewReportField;

	private static FieldInfo? opIsClosingField;

	private static MethodInfo? opGetAnimationProgressMethod;

	private static FieldInfo? rbCompField;

	private static FieldInfo? rbSelectedTargetsField;

	private static FieldInfo? rbInputGenesField;

	private static FieldInfo? reportSuccessChanceField;

	private static FieldInfo? reportExpressivityField;

	private static FieldInfo? reportCompatibilityField;

	private static FieldInfo? reportToleranceField;

	private static FieldInfo? reportTargetEffectCountField;

	private static FieldInfo? reportCompatibleEffectCountField;

	/// <summary>是否已加载 DMSSR 程序集。</summary>
	public static bool IsInstalled
	{
		get
		{
			EnsureResolved();
			return installed;
		}
	}

	/// <summary>基因农场预览兼容是否完整可用（窗口与关键成员探测通过）。</summary>
	public static bool IsAvailable
	{
		get
		{
			EnsureResolved();
			return available;
		}
	}

	/// <summary>Window_DMSGeneOperation 类型；不可用时为 null。</summary>
	public static Type? OperationWindowType => operationWindowType;

	/// <summary>Window_DMSGeneRebuildSetup 类型；不可用时为 null。</summary>
	public static Type? RebuildWindowType => rebuildWindowType;

	public static bool IsOperationWindow(Window? window)
	{
		return IsAvailable && window != null && operationWindowType != null && operationWindowType.IsInstanceOfType(window);
	}

	public static bool IsRebuildWindow(Window? window)
	{
		return IsAvailable && window != null && rebuildWindowType != null && rebuildWindowType.IsInstanceOfType(window);
	}

	private static void EnsureResolved()
	{
		if (resolved)
		{
			return;
		}
		lock (SyncRoot)
		{
			if (resolved)
			{
				return;
			}
			try
			{
				ResolveCore();
			}
			catch (Exception ex)
			{
				available = false;
				installed = false;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] DMSSR 基因农场兼容层初始化异常：\n" + ex, 0x4A1B2C79);
			}
			finally
			{
				resolved = true;
			}
		}
	}

	private static void ResolveCore()
	{
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		for (int i = 0; i < assemblies.Length; i++)
		{
			Assembly assembly = assemblies[i];
			if (string.Equals(assembly.GetName().Name, DmssrAssemblyName, StringComparison.OrdinalIgnoreCase))
			{
				dmssrAssembly = assembly;
				break;
			}
		}
		if (dmssrAssembly == null)
		{
			// 未安装 DMSSR：保持完全静默。
			return;
		}
		installed = true;

		List<string> missing = new();
		operationWindowType = dmssrAssembly.GetType(OperationWindowTypeName, throwOnError: false);
		rebuildWindowType = dmssrAssembly.GetType(RebuildWindowTypeName, throwOnError: false);
		if (operationWindowType == null)
		{
			missing.Add("类型缺失：" + OperationWindowTypeName);
		}
		if (rebuildWindowType == null)
		{
			missing.Add("类型缺失：" + RebuildWindowTypeName);
		}

		const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		if (operationWindowType != null)
		{
			opCompField = operationWindowType.GetField("comp", InstanceAny);
			opOperationTypeField = operationWindowType.GetField("operationType", InstanceAny);
			opTheftTargetField = operationWindowType.GetField("theftTarget", InstanceAny);
			opSelectedTargetGenesField = operationWindowType.GetField("selectedTargetGenes", InstanceAny);
			opPreviewReportField = operationWindowType.GetField("previewReport", InstanceAny);
			opIsClosingField = operationWindowType.GetField("isClosing", InstanceAny);
			opGetAnimationProgressMethod = operationWindowType.GetMethod("GetAnimationProgress", InstanceAny, null, Type.EmptyTypes, null);
			Require(missing, opCompField, OperationWindowTypeName + ".comp");
			Require(missing, opOperationTypeField, OperationWindowTypeName + ".operationType");
			Require(missing, opTheftTargetField, OperationWindowTypeName + ".theftTarget");
			Require(missing, opSelectedTargetGenesField, OperationWindowTypeName + ".selectedTargetGenes");
		}
		if (rebuildWindowType != null)
		{
			rbCompField = rebuildWindowType.GetField("comp", InstanceAny);
			rbSelectedTargetsField = rebuildWindowType.GetField("selectedTargets", InstanceAny);
			rbInputGenesField = rebuildWindowType.GetField("inputGenes", InstanceAny);
			Require(missing, rbCompField, RebuildWindowTypeName + ".comp");
			Require(missing, rbSelectedTargetsField, RebuildWindowTypeName + ".selectedTargets");
			Require(missing, rbInputGenesField, RebuildWindowTypeName + ".inputGenes");
		}

		Type? reportType = opPreviewReportField?.FieldType;
		if (reportType != null)
		{
			reportSuccessChanceField = reportType.GetField("successChance", InstanceAny);
			reportExpressivityField = reportType.GetField("expressivity", InstanceAny);
			reportCompatibilityField = reportType.GetField("compatibility", InstanceAny);
			reportToleranceField = reportType.GetField("tolerance", InstanceAny);
			reportTargetEffectCountField = reportType.GetField("targetEffectCount", InstanceAny);
			reportCompatibleEffectCountField = reportType.GetField("compatibleEffectCount", InstanceAny);
		}

		if (missing.Count > 0)
		{
			available = false;
			LogResolutionFailure(missing);
			return;
		}
		available = true;
	}

	private static void Require(List<string> missing, MemberInfo? member, string displayName)
	{
		if (member == null)
		{
			missing.Add("成员缺失：" + displayName);
		}
	}

	private static bool IsCompUsable(object? compObj)
	{
		if (compObj is ThingComp thingComp)
		{
			Thing? parent = thingComp.parent;
			return parent != null && !parent.Destroyed && parent.Map != null;
		}
		return false;
	}

	/// <summary>Window_DMSGeneOperation 的打开 / 关闭动画是否已结束、可接收输入（未结束时 DMSSR 自身也会禁用整窗控件）。</summary>
	public static bool IsOperationWindowInteractive(Window window)
	{
		if (!IsOperationWindow(window))
		{
			return false;
		}
		try
		{
			if (opIsClosingField != null && opIsClosingField.GetValue(window) is bool closing && closing)
			{
				return false;
			}
			if (opGetAnimationProgressMethod != null
				&& opGetAnimationProgressMethod.Invoke(window, null) is float progress
				&& progress < 0.999f)
			{
				return false;
			}
		}
		catch
		{
			return false;
		}
		return true;
	}

	/// <summary>当前 Window_DMSGeneOperation 是否仅处于受支持的基因窃取（Theft）操作。</summary>
	public static bool IsPreviewableOperationWindow(Window window)
	{
		return IsOperationWindow(window) && GetOperation(window) == DmssrGeneOperation.Theft;
	}

	/// <summary>读取 Window_DMSGeneOperation 的当前操作类型；读取失败按 None。</summary>
	private static DmssrGeneOperation GetOperation(Window window)
	{
		try
		{
			return ParseOperation(opOperationTypeField?.GetValue(window));
		}
		catch
		{
			return DmssrGeneOperation.None;
		}
	}

	/// <summary>读取 Window_DMSGeneOperation 的当前选择与预览指标；窗口已失效或数据不可读时返回 false。</summary>
	public static bool TryReadOperation(Window window, DmssrOperationInfo info)
	{
		if (!IsOperationWindow(window) || info == null)
		{
			return false;
		}
		try
		{
			if (opCompField == null || !IsCompUsable(opCompField.GetValue(window)))
			{
				return false;
			}
			info.Operation = GetOperation(window);
			info.TheftTarget = opTheftTargetField?.GetValue(window) as Pawn;
			// CopyGenes 会先清空目标列表；否则每帧都会把同一批所选基因追加一次，导致窃取预览的基因列表逐帧增长。
			CopyGenes(opSelectedTargetGenesField?.GetValue(window), info.SelectedTargetGenes, distinct: true);
			ReadReport(window, info);
			return true;
		}
		catch
		{
			// DMSSR 窗口正在关闭 / 数据处于半更新状态时，本帧视为无效，下一帧重试。
			return false;
		}
	}

	/// <summary>读取 Window_DMSGeneRebuildSetup 的当前目标与输入基因；窗口已失效或数据不可读时返回 false。</summary>
	public static bool TryReadRebuild(Window window, DmssrRebuildInfo info)
	{
		if (!IsRebuildWindow(window) || info == null)
		{
			return false;
		}
		try
		{
			if (rbCompField == null || !IsCompUsable(rbCompField.GetValue(window)))
			{
				return false;
			}
			CopyPawns(rbSelectedTargetsField?.GetValue(window), info.SelectedTargets);
			CopyGenes(rbInputGenesField?.GetValue(window), info.InputGenes, distinct: true);
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static DmssrGeneOperation ParseOperation(object? raw)
	{
		if (raw == null)
		{
			return DmssrGeneOperation.None;
		}
		string name = raw.ToString() ?? string.Empty;
		if (Enum.TryParse<DmssrGeneOperation>(name, ignoreCase: true, out DmssrGeneOperation op)
			&& Enum.IsDefined(typeof(DmssrGeneOperation), op))
		{
			return op;
		}
		try
		{
			int value = Convert.ToInt32(raw);
			if (value >= 0 && value <= (int)DmssrGeneOperation.Rebuild)
			{
				return (DmssrGeneOperation)value;
			}
		}
		catch
		{
			// 忽略并按 None 处理。
		}
		return DmssrGeneOperation.None;
	}

	private static void ReadReport(Window window, DmssrOperationInfo info)
	{
		info.HasReport = false;
		object? report = opPreviewReportField?.GetValue(window);
		if (report == null)
		{
			return;
		}
		// 必需的报告字段缺失（DMSSR 结构变化）时不显示 0 值指标，避免把“读不到”误报成 0%。
		if (reportSuccessChanceField == null || reportExpressivityField == null || reportCompatibilityField == null)
		{
			return;
		}
		try
		{
			info.SuccessChance = ReadFloat(reportSuccessChanceField, report);
			info.Expressivity = ReadFloat(reportExpressivityField, report);
			info.Compatibility = ReadFloat(reportCompatibilityField, report);
			info.Tolerance = ReadFloat(reportToleranceField, report);
			info.TargetEffectCount = ReadInt(reportTargetEffectCountField, report);
			info.CompatibleEffectCount = ReadInt(reportCompatibleEffectCountField, report);
			info.HasReport = true;
		}
		catch
		{
			info.HasReport = false;
		}
	}

	private static float ReadFloat(FieldInfo? field, object target)
	{
		if (field == null)
		{
			return 0f;
		}
		object? value = field.GetValue(target);
		return value is float f ? f : Convert.ToSingle(value ?? 0f);
	}

	private static int ReadInt(FieldInfo? field, object target)
	{
		if (field == null)
		{
			return 0;
		}
		object? value = field.GetValue(target);
		try
		{
			return Convert.ToInt32(value ?? 0);
		}
		catch
		{
			return 0;
		}
	}

	private static void CopyGenes(object? source, List<GeneDef> into, bool distinct)
	{
		into.Clear();
		if (source is not IEnumerable enumerable)
		{
			return;
		}
		HashSet<GeneDef>? seen = distinct ? new HashSet<GeneDef>() : null;
		foreach (object? item in enumerable)
		{
			if (item is GeneDef gene && (seen == null || seen.Add(gene)))
			{
				into.Add(gene);
			}
		}
	}

	private static void CopyPawns(object? source, List<Pawn> into)
	{
		into.Clear();
		if (source is not IEnumerable enumerable)
		{
			return;
		}
		HashSet<Pawn> seen = new();
		foreach (object? item in enumerable)
		{
			if (item is Pawn pawn && !pawn.Destroyed && seen.Add(pawn))
			{
				into.Add(pawn);
			}
		}
		// DMSSR 的 selectedTargets 是 HashSet，枚举顺序不稳定；冻结时按 ThingID 排序，保证预览目标列表顺序固定。
		into.Sort((a, b) => a.thingIDNumber.CompareTo(b.thingIDNumber));
	}
}