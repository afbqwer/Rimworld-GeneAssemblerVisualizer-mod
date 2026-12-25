using System;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 本次待植入的上下文：由 <see cref="Xenogerm.SetTargetPawn"/> 前缀记录，
/// 确认框后缀消费，终结器兜底清理，避免异常时静态引用残留。
/// </summary>
internal sealed class PendingImplantContext
{
	public Xenogerm Xenogerm = null!;

	public Pawn TargetPawn = null!;

	/// <summary>记录创建时的帧号；跨帧残留（例如被其他 Mod 前缀跳过原方法）不再消费。</summary>
	public int Frame;

	/// <summary>选择窗口里已看过预览并点过“确认植入”：随后的原版确认框直接执行确认回调，不再显示。</summary>
	public bool Confirmed;

	private static PendingImplantContext? pending;

	// Xenogerm.SetTargetPawn 调用栈深度：确认框只有在该调用栈内创建才归本次植入所有，
	// 避免同帧内其它无关的 Dialog_MessageBox.CreateConfirmation 误消费待处理上下文。
	private static int setTargetPawnDepth;

	public static void EnterSetTargetPawn()
	{
		setTargetPawnDepth++;
	}

	public static void ExitSetTargetPawn()
	{
		if (setTargetPawnDepth > 0)
		{
			setTargetPawnDepth--;
		}
	}

	/// <summary>取出待处理上下文并清空；仅当当前处于 Xenogerm.SetTargetPawn 调用栈内时才消费，否则保留给终结器清理。</summary>
	public static PendingImplantContext? TakeOwned()
	{
		return setTargetPawnDepth > 0 ? Take() : null;
	}

	public static void Set(Xenogerm? xenogerm, Pawn? pawn)
	{
		if (xenogerm == null || pawn == null)
		{
			pending = null;
			return;
		}
		pending = new PendingImplantContext
		{
			Xenogerm = xenogerm,
			TargetPawn = pawn,
			Frame = Time.frameCount
		};
	}

	/// <summary>
	/// <see cref="Xenogerm.SetTargetPawn"/> 前缀调用：若本帧内已由选择窗口标记为“已确认”且对象一致，则保留标记；
	/// 否则按普通确认流程记录新的待处理上下文。
	/// </summary>
	public static void EnsureFor(Xenogerm xenogerm, Pawn pawn)
	{
		if (pending != null && pending.Confirmed && pending.Frame == Time.frameCount
			&& ReferenceEquals(pending.Xenogerm, xenogerm) && ReferenceEquals(pending.TargetPawn, pawn))
		{
			return;
		}
		Set(xenogerm, pawn);
	}

	/// <summary>选择窗口确认后调用：标记“已确认”，让随后的原版确认框不重复弹出。</summary>
	public static void MarkConfirmed(Xenogerm? xenogerm, Pawn? pawn)
	{
		if (xenogerm == null || pawn == null)
		{
			return;
		}
		pending = new PendingImplantContext
		{
			Xenogerm = xenogerm,
			TargetPawn = pawn,
			Frame = Time.frameCount,
			Confirmed = true
		};
	}

	/// <summary>取出本帧的待处理上下文并清空；没有待处理项或仅为过期残留时返回 null。</summary>
	public static PendingImplantContext? Take()
	{
		PendingImplantContext? result = pending;
		pending = null;
		if (result == null || result.Frame != Time.frameCount)
		{
			return null;
		}
		return result;
	}

	/// <summary>只清理属于指定胚芽的上下文，避免终结器误清嵌套调用留下的上下文。</summary>
	public static void ClearFor(Xenogerm? xenogerm)
	{
		if (pending != null && (xenogerm == null || ReferenceEquals(pending.Xenogerm, xenogerm)))
		{
			pending = null;
		}
	}

	public static void Clear()
	{
		pending = null;
	}
}

/// <summary>
/// 记录本次植入的胚芽与目标人物；终结器确保即使原方法抛异常也会清理上下文。
/// </summary>
[HarmonyPatch(typeof(Xenogerm), nameof(Xenogerm.SetTargetPawn))]
internal static class Patch_Xenogerm_SetTargetPawn
{
	private static void Prefix(Xenogerm __instance, Pawn newTarget)
	{
		PendingImplantContext.EnterSetTargetPawn();
		PendingImplantContext.EnsureFor(__instance, newTarget);
	}

	private static void Finalizer(Xenogerm __instance)
	{
		PendingImplantContext.ExitSetTargetPawn();
		PendingImplantContext.ClearFor(__instance);
	}
}

/// <summary>
/// 拦截原版确认框构造：存在待处理上下文且条件满足时，把返回的 <see cref="Dialog_MessageBox"/>
/// 替换为植入预览窗口；条件不满足或窗口构造失败时保留原版确认框，回调语义不变。
/// </summary>
[HarmonyPatch(typeof(Dialog_MessageBox), nameof(Dialog_MessageBox.CreateConfirmation),
	new[] { typeof(TaggedString), typeof(Action), typeof(bool), typeof(string), typeof(WindowLayer) })]
internal static class Patch_DialogMessageBox_CreateConfirmation
{
	private static void Postfix(ref Dialog_MessageBox __result)
	{
		PendingImplantContext? pending = PendingImplantContext.TakeOwned();
		if (pending == null || __result == null)
		{
			return;
		}

		if (pending.Confirmed)
		{
			// 选择窗口已经展示过完整预览并让用户确认过：直接执行原版确认回调，不再显示第二个确认框。
			try
			{
				__result = new Dialog_ImplantAutoConfirm(__result.buttonAAction ?? __result.acceptAction);
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 自动执行植入确认失败，已保留原版确认框：\n" + ex, 0x4A1B2C5A);
			}
			return;
		}

		try
		{
			if (!Dialog_XenogermImplantPreview.CanShow(pending))
			{
				return;
			}
			if (AsqGeneAssemblerPreviewSettings.useVanillaImplantUI)
			{
				// 用户选择“原版界面”：保留原版确认框主体，仅加一个“新版界面”切回按钮。
				__result = new Dialog_XenogermImplantVanillaConfirm(pending, __result);
				return;
			}
			__result = new Dialog_XenogermImplantPreview(pending, __result);
		}
		catch (Exception ex)
		{
			// 构造失败时保留原版确认框；原确认/取消回调仍由原版按钮执行。
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 植入预览窗口构造失败，已保留原版确认框：\n" + ex, 0x4A1B2C51);
		}
	}
}

/// <summary>
/// 选择窗口已确认后的占位确认框：加入窗口栈时立即执行原版确认回调并关闭自身。
/// 因为 <see cref="WindowStack.Add"/> 不接受 null，用它承接原版 <c>CreateConfirmation</c> 的返回值。
/// </summary>
internal sealed class Dialog_ImplantAutoConfirm : Dialog_MessageBox
{
	private readonly Action? confirmedAction;

	private bool executed;

	public Dialog_ImplantAutoConfirm(Action? confirmedAction)
		: base(TaggedString.Empty)
	{
		this.confirmedAction = confirmedAction;
		// 保留基类 Dialog_MessageBox 的 forcePause / absorbInputAroundWindow 默认值，与原版确认框行为一致。
		onlyOneOfTypeAllowed = false;
		closeOnAccept = true;
		closeOnCancel = true;
		acceptAction = null;
		cancelAction = null;
	}

	public override void PostOpen()
	{
		if (executed)
		{
			return;
		}
		executed = true;
		try
		{
			confirmedAction?.Invoke();
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 植入确认回调执行失败：\n" + ex, 0x4A1B2C5B);
		}
		Close(doCloseSound: false);
	}
}