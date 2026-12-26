using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// DMSSR 基因窃取 / 基因重建的只读预览窗口：
/// - 基因窃取（Theft）：对目标人物按 DMSSR 顺序移除所选基因后的增量预览；
/// - 基因重建（Rebuild）：对所选目标人物追加输入系谱基因后的增量预览（可切换预览某个已选目标）。
/// 不掷骰、不调用任何 DMSSR 操作或写入游戏状态；每帧读取来源窗口的最新选择。
/// </summary>
internal sealed class Dialog_DmssrGeneFarmPreview : Window
{
	private const float TitleHeight = 30f;

	private const float LeftMinWidth = 250f;

	private const float LeftMaxWidth = 320f;

	private const float ColumnGap = 10f;

	private const int MaxRebuildTargetButtons = 8;

	private const int LogKeyDrawFailed = 0x4A1B2C80;

	private readonly Window sourceWindow;

	private readonly bool sourceIsRebuild;

	private readonly GenePreviewState previewState = new();

	private readonly DmssrOperationInfo opInfo = new();

	private readonly DmssrRebuildInfo rbInfo = new();

	private Pawn? rebuildPreviewTarget;

	private GenePreviewContext? context;

	private int cachedContextKey;

	private bool hasContextKey;

	private string emptyTitle = string.Empty;

	private string emptyDesc = string.Empty;

	/// <summary>来源窗口的选择在首次成功读取后冻结；预览窗口是模态的，打开期间来源窗口无法再改选。</summary>
	private bool sourceFrozen;

	private bool sourceValid;

	private bool loggedDrawError;

	public override Vector2 InitialSize
	{
		get
		{
			float width = Mathf.Min(1020f, UI.screenWidth - 40f);
			float height = Mathf.Min(660f, UI.screenHeight - 40f);
			return new Vector2(Mathf.Max(width, 320f), Mathf.Max(height, 240f));
		}
	}

	private Dialog_DmssrGeneFarmPreview(Window sourceWindow)
	{
		this.sourceWindow = sourceWindow;
		sourceIsRebuild = DmssrCompat.IsRebuildWindow(sourceWindow);
		forcePause = true;
		absorbInputAroundWindow = true;
		onlyOneOfTypeAllowed = true;
		closeOnAccept = false;
		closeOnCancel = true;
		closeOnClickedOutside = false;
		doCloseX = true;
		doCloseButton = false;
		draggable = false;
		resizeable = true;
	}

	internal static void Open(Window sourceWindow)
	{
		if (sourceWindow == null || !DmssrCompat.IsAvailable)
		{
			return;
		}
		if (!DmssrCompat.IsRebuildWindow(sourceWindow) && !DmssrCompat.IsPreviewableOperationWindow(sourceWindow))
		{
			return;
		}
		WindowStack? stack = Find.WindowStack;
		if (stack == null || stack.WindowOfType<Dialog_DmssrGeneFarmPreview>() != null)
		{
			return;
		}
		stack.Add(new Dialog_DmssrGeneFarmPreview(sourceWindow));
	}

	public override void DoWindowContents(Rect inRect)
	{
		WindowResizeUtil.ApplyMinSize(this, 760f, 560f);
		GameFont oldFont = Text.Font;
		TextAnchor oldAnchor = Text.Anchor;
		Color oldColor = GUI.color;
		try
		{
			DrawCustom(inRect);
		}
		catch (Exception ex)
		{
			if (!loggedDrawError)
			{
				loggedDrawError = true;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] DMSSR 基因农场预览窗口绘制失败，已关闭窗口：\n" + ex, LogKeyDrawFailed);
			}
			Close(false);
		}
		finally
		{
			Text.Font = oldFont;
			Text.Anchor = oldAnchor;
			GUI.color = oldColor;
		}
	}

	public override void PostClose()
	{
		previewState.Cache.Invalidate();
		previewState.QuickCache.Invalidate();
		base.PostClose();
	}

	private void DrawCustom(Rect inRect)
	{
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;
		GUI.color = Color.white;
		previewState.HoveredGene = previewState.HoveredGeneNext;
		previewState.HoveredGeneNext = null;

		Rect titleRect = new(inRect.xMin, inRect.yMin, inRect.width - 34f, TitleHeight);
		WindowResizeUtil.HandleTitleDrag(this, titleRect);
		Text.Font = GameFont.Medium;
		Widgets.Label(titleRect, "Asq_GeneFarm_PreviewTitle".Translate().Truncate(titleRect.width));
		Text.Font = GameFont.Small;

		float top = inRect.yMin + TitleHeight + 4f;
		RefreshSource();
		if (!sourceValid)
		{
			Rect msgRect = new(inRect.xMin, top, inRect.width, inRect.yMax - top);
			Widgets.DrawMenuSection(msgRect);
			GeneAssemblerDrawUtil.DrawCenteredMessage(msgRect, "Asq_GeneFarm_SourceClosedTitle".Translate(), "Asq_GeneFarm_SourceClosedDesc".Translate());
			return;
		}

		float leftWidth = Mathf.Clamp(inRect.width * 0.3f, LeftMinWidth, LeftMaxWidth);
		Rect leftRect = new(inRect.xMin, top, leftWidth, inRect.yMax - top);
		Rect rightRect = new(inRect.xMin + leftWidth + ColumnGap, top, inRect.width - leftWidth - ColumnGap, inRect.yMax - top);
		DrawLeftPanel(leftRect);
		EnsureContext();
		if (context != null)
		{
			GenePreviewPanel.Draw(rightRect, context, previewState);
		}
		else
		{
			Widgets.DrawMenuSection(rightRect);
			GeneAssemblerDrawUtil.DrawCenteredMessage(rightRect, emptyTitle, emptyDesc);
		}
	}

	// ------------------------------------------------------------ 来源窗口数据同步

	private void RefreshSource()
	{
		WindowStack? stack = Find.WindowStack;
		if (stack == null || !stack.IsOpen(sourceWindow))
		{
			sourceValid = false;
			return;
		}
		if (sourceFrozen)
		{
			// 打开时已冻结来源选择：不再每帧反射读取，只在窗口被外部关闭时兜底提示。
			return;
		}
		bool ok = sourceIsRebuild
			? DmssrCompat.TryReadRebuild(sourceWindow, rbInfo)
			: DmssrCompat.TryReadOperation(sourceWindow, opInfo);
		sourceValid = ok;
		if (!ok)
		{
			return;
		}
		sourceFrozen = true;
		if (sourceIsRebuild)
		{
			ValidateRebuildTarget();
		}
	}

	private void ValidateRebuildTarget()
	{
		List<Pawn> targets = rbInfo.SelectedTargets;
		if (rebuildPreviewTarget != null && targets.Contains(rebuildPreviewTarget) && GenePreviewCache.IsValidFarmPawn(rebuildPreviewTarget))
		{
			return;
		}
		rebuildPreviewTarget = null;
		for (int i = 0; i < targets.Count; i++)
		{
			if (GenePreviewCache.IsValidFarmPawn(targets[i]))
			{
				rebuildPreviewTarget = targets[i];
				break;
			}
		}
	}

	// ------------------------------------------------------------ 预览上下文

	private int ComputeContextKey()
	{
		int key = 17;
		if (sourceIsRebuild)
		{
			key = Gen.HashCombine(key, 101);
			key = Gen.HashCombine(key, rebuildPreviewTarget?.thingIDNumber ?? -1);
			key = Gen.HashCombine(key, HashGenes(rbInfo.InputGenes));
			key = Gen.HashCombine(key, rbInfo.SelectedTargets.Count);
			return key;
		}
		key = Gen.HashCombine(key, (int)opInfo.Operation);
		key = Gen.HashCombine(key, opInfo.TheftTarget?.thingIDNumber ?? -1);
		key = Gen.HashCombine(key, HashGenes(opInfo.SelectedTargetGenes));
		return key;
	}

	private static int HashGenes(List<GeneDef> genes)
	{
		int hash = genes.Count;
		for (int i = 0; i < genes.Count; i++)
		{
			hash = Gen.HashCombine(hash, genes[i]?.GetHashCode() ?? 0);
		}
		return hash;
	}

	private static List<GeneDef> CopyGenes(List<GeneDef> genes)
	{
		List<GeneDef> copy = new(genes.Count);
		for (int i = 0; i < genes.Count; i++)
		{
			if (genes[i] != null)
			{
				copy.Add(genes[i]);
			}
		}
		return copy;
	}

	private void EnsureContext()
	{
		int key = ComputeContextKey();
		if (context != null && hasContextKey && key == cachedContextKey)
		{
			return;
		}
		cachedContextKey = key;
		hasContextKey = true;
		context = BuildContext();
	}

	private GenePreviewContext? BuildContext()
	{
		emptyTitle = string.Empty;
		emptyDesc = string.Empty;
		if (sourceIsRebuild)
		{
			if (rebuildPreviewTarget == null || !GenePreviewCache.IsValidFarmPawn(rebuildPreviewTarget))
			{
				emptyTitle = "Asq_GeneFarm_NoTarget".Translate();
				emptyDesc = "Asq_GeneFarm_NoTargetDesc".Translate();
				return null;
			}
			List<GeneDef> added = CopyGenes(rbInfo.InputGenes);
			Pawn target = rebuildPreviewTarget;
			return GenePreviewContext.CreateGeneFarmDelta(target, null, added, pawn => previewState.Cache.GetFarmDeltaSnapshot(pawn, null, added));
		}

		if (opInfo.Operation != DmssrGeneOperation.Theft)
		{
			emptyTitle = "Asq_GeneFarm_UnknownOpTitle".Translate();
			emptyDesc = "Asq_GeneFarm_UnknownOpDesc".Translate();
			return null;
		}
		if (opInfo.TheftTarget == null || !GenePreviewCache.IsValidFarmPawn(opInfo.TheftTarget) || opInfo.SelectedTargetGenes.Count == 0)
		{
			emptyTitle = "Asq_GeneFarm_NoTheftTarget".Translate();
			emptyDesc = "Asq_GeneFarm_NoTheftTargetDesc".Translate();
			return null;
		}
		List<GeneDef> removed = CopyGenes(opInfo.SelectedTargetGenes);
		Pawn theftTarget = opInfo.TheftTarget;
		return GenePreviewContext.CreateGeneFarmDelta(theftTarget, removed, null, pawn => previewState.Cache.GetFarmDeltaSnapshot(pawn, removed, null));
	}

	// ------------------------------------------------------------ 左栏

	private void DrawLeftPanel(Rect rect)
	{
		Widgets.DrawMenuSection(rect);
		Rect inner = rect.ContractedBy(8f);
		float width = inner.width;
		float y = inner.yMin;
		DmssrGeneOperation op = sourceIsRebuild ? DmssrGeneOperation.Rebuild : opInfo.Operation;

		Text.Font = GameFont.Medium;
		Widgets.Label(new Rect(inner.xMin, y, width, 26f), OperationLabel(op).Truncate(width));
		Text.Font = GameFont.Small;
		y += 28f;
		y = DrawWrappedNote(inner.xMin, y, width, OperationDesc(op), GeneAssemblerDrawUtil.SubtleGray, 6f);

		if (sourceIsRebuild)
		{
			y = DrawSectionTitle(inner.xMin, y, width, "Asq_GeneFarm_TargetListTitle".Translate());
			if (rbInfo.SelectedTargets.Count == 0)
			{
				Text.Font = GameFont.Tiny;
				y = DrawWrappedNote(inner.xMin, y, width, "Asq_GeneFarm_NoTarget".Translate(), GeneAssemblerDrawUtil.SubtleGray, 6f);
				Text.Font = GameFont.Small;
			}
			else
			{
				int shown = 0;
				for (int i = 0; i < rbInfo.SelectedTargets.Count; i++)
				{
					Pawn pawn = rbInfo.SelectedTargets[i];
					if (!GenePreviewCache.IsValidFarmPawn(pawn))
					{
						continue;
					}
					if (shown >= MaxRebuildTargetButtons)
					{
						Text.Font = GameFont.Tiny;
						y = DrawWrappedNote(inner.xMin, y, width,
							"Asq_GeneFarm_MoreTargets".Translate(rbInfo.SelectedTargets.Count - shown),
							GeneAssemblerDrawUtil.SubtleGray, 4f);
						Text.Font = GameFont.Small;
						break;
					}
					bool selected = ReferenceEquals(pawn, rebuildPreviewTarget);
					string label = (selected ? "▶ " : string.Empty) + pawn.LabelShortCap.ToString();
					if (Widgets.ButtonText(new Rect(inner.xMin, y, width, 26f), label.Truncate(width - 12f)))
					{
						rebuildPreviewTarget = pawn;
					}
					y += 29f;
					shown++;
				}
			}
			y += 2f;
			y = DrawSectionTitle(inner.xMin, y, width, "Asq_GeneFarm_Section_Input".Translate());
			y = DrawWrappedNote(inner.xMin, y, width,
				"Asq_GeneFarm_Summary_Rebuild".Translate(rbInfo.InputGenes.Count, rbInfo.SelectedTargets.Count),
				Color.white, 6f);
		}
		else if (opInfo.Operation == DmssrGeneOperation.Theft)
		{
			Pawn? target = opInfo.TheftTarget;
			y = DrawSectionTitle(inner.xMin, y, width, "Asq_GeneFarm_Section_Target".Translate());
			if (target != null)
			{
				string xenotype = target.genes?.XenotypeLabelCap ?? Translator.Translate("Unknown").CapitalizeFirst();
				y = DrawWrappedNote(inner.xMin, y, width,
					"Asq_GeneFarm_TargetLine".Translate(target.LabelShortCap, xenotype),
					Color.white, 4f);
			}
			else
			{
				y = DrawWrappedNote(inner.xMin, y, width, "Asq_GeneFarm_NoTarget".Translate(), GeneAssemblerDrawUtil.SubtleGray, 4f);
			}
			y = DrawWrappedNote(inner.xMin, y, width,
				"Asq_GeneFarm_Summary_Theft".Translate(opInfo.SelectedTargetGenes.Count),
				Color.white, 6f);
			if (opInfo.HasReport)
			{
				y = DrawIndicators(inner.xMin, y, width);
			}
		}

		// 底部运行时说明：放在剩余区域顶部，不遮挡上方控件；空间不足时按现有区域截断。
		float noteTop = y + 4f;
		if (noteTop < inner.yMax - 24f)
		{
			Rect noteRect = new(inner.xMin, noteTop, width, inner.yMax - noteTop);
			Text.Font = GameFont.Tiny;
			Color oldColor = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.SubtleGray;
			Widgets.Label(noteRect, "Asq_GeneFarm_RuntimeNote".Translate());
			GUI.color = oldColor;
			Text.Font = GameFont.Small;
		}
	}

	private float DrawIndicators(float x, float y, float width)
	{
		y = DrawSectionTitle(x, y, width, "Asq_GeneFarm_Section_Indicators".Translate());
		string line = "Asq_GeneFarm_IndicatorLine".Translate(
			Mathf.Clamp01(opInfo.SuccessChance).ToStringPercent("F0"),
			Mathf.Clamp01(opInfo.Expressivity).ToStringPercent("F0"),
			Mathf.Clamp01(opInfo.Compatibility).ToStringPercent("F0"));
		y = DrawWrappedNote(x, y, width, line, Color.white, 4f);
		if (opInfo.TargetEffectCount > 0)
		{
			y = DrawWrappedNote(x, y, width,
				"Asq_GeneFarm_IndicatorEffects".Translate(opInfo.CompatibleEffectCount, opInfo.TargetEffectCount),
				GeneAssemblerDrawUtil.SubtleGray, 4f);
		}
		return y;
	}

	private static float DrawSectionTitle(float x, float y, float width, string title)
	{
		Color oldColor = GUI.color;
		GameFont oldFont = Text.Font;
		Text.Font = GameFont.Small;
		GUI.color = new Color(0.82f, 0.86f, 0.95f, 1f);
		Widgets.Label(new Rect(x, y, width, 20f), title.Truncate(width));
		GUI.color = oldColor;
		Text.Font = oldFont;
		return y + 22f;
	}

	private static float DrawWrappedNote(float x, float y, float width, string text, Color color, float gapAfter)
	{
		if (text.NullOrEmpty())
		{
			return y + gapAfter;
		}
		GameFont oldFont = Text.Font;
		Color oldColor = GUI.color;
		GUI.color = color;
		float height = Mathf.Max(18f, Text.CalcHeight(text, width));
		Widgets.Label(new Rect(x, y, width, height), text);
		GUI.color = oldColor;
		Text.Font = oldFont;
		return y + height + gapAfter;
	}

	private static string OperationLabel(DmssrGeneOperation op)
	{
		return op switch
		{
			DmssrGeneOperation.Theft => "Asq_GeneFarm_Op_Theft".Translate(),
			DmssrGeneOperation.Rebuild => "Asq_GeneFarm_Op_Rebuild".Translate(),
			_ => "Asq_GeneFarm_Op_None".Translate()
		};
	}

	private static string OperationDesc(DmssrGeneOperation op)
	{
		return op switch
		{
			DmssrGeneOperation.Theft => "Asq_GeneFarm_OpDesc_Theft".Translate(),
			DmssrGeneOperation.Rebuild => "Asq_GeneFarm_OpDesc_Rebuild".Translate(),
			_ => string.Empty
		};
	}
}