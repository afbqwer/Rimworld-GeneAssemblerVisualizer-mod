using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 把自定义异种型存为当前存档模板的小窗口：名称输入、同名覆盖提示与建议名称、空基因/空名阻断。
/// 只写当前存档的 CustomXenogermDatabase，不写磁盘文件。
/// </summary>
internal sealed class Dialog_SaveXenotypeAsTemplate : Window
{
	private const string NameFieldControlName = "AsqSaveXenotypeTemplateNameField";

	private const int MaxTemplateNameLength = 60;

	private readonly CustomXenotype custom;

	private readonly Action<string?>? onSaved;

	private readonly int geneCount;

	private string curName;

	private bool focusedOnce;

	public override Vector2 InitialSize => new Vector2(440f, 300f);

	public Dialog_SaveXenotypeAsTemplate(CustomXenotype custom, Action<string?>? onSaved = null)
	{
		this.custom = custom;
		this.onSaved = onSaved;
		geneCount = XenogermXenotypeConversion.CollectCustomXenotypeGenes(custom).Count;
		curName = !custom.name.NullOrEmpty() ? custom.name : (!custom.fileName.NullOrEmpty() ? custom.fileName : string.Empty);
		doCloseX = true;
		forcePause = true;
		closeOnAccept = false;
		closeOnClickedOutside = false;
		absorbInputAroundWindow = true;
	}

	public override void DoWindowContents(Rect inRect)
	{
		HandleEnterKey();

		Rect inner = inRect.ContractedBy(12f);
		float width = inner.width;
		float x = inner.xMin;
		float y = inner.yMin;

		Text.Font = GameFont.Medium;
		Text.Anchor = TextAnchor.UpperLeft;
		Widgets.Label(new Rect(x, y, width, 32f), "Asq_Source_SaveAsTemplateTitle".Translate());
		y += 32f;

		Text.Font = GameFont.Tiny;
		Color oldColor = GUI.color;
		GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		Widgets.Label(new Rect(x, y, width, 18f), "Asq_Source_SaveAsTemplateSubtitle".Translate(custom.name.NullOrEmpty() ? "?" : custom.name).Truncate(width));
		GUI.color = oldColor;
		y += 20f;

		string note = "Asq_Source_SaveAsTemplateNote".Translate();
		Text.Font = GameFont.Small;
		float noteHeight = Mathf.Max(20f, Text.CalcHeight(note, width));
		oldColor = GUI.color;
		GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		Widgets.Label(new Rect(x, y, width, noteHeight), note);
		GUI.color = oldColor;
		y += noteHeight + 8f;

		Widgets.Label(new Rect(x, y, width, 20f), "Asq_Source_NameLabel".Translate());
		y += 22f;
		Rect nameRect = new Rect(x, y, width, 28f);
		GUI.SetNextControlName(NameFieldControlName);
		curName = Widgets.TextField(nameRect, curName, MaxTemplateNameLength, CharacterCardUtility.ValidNameRegex);
		if (!focusedOnce)
		{
			GUI.FocusControl(NameFieldControlName);
			focusedOnce = true;
		}
		y += 36f;

		string trimmed = (curName ?? string.Empty).Trim();
		bool nameEmpty = trimmed.Length == 0;
		bool noGenes = geneCount == 0;
		bool conflict = !nameEmpty && XenogermXenotypeConversion.TemplateNameExists(trimmed);
		string suggested = "Asq_Source_TemplateSuffix".Translate(trimmed);
		bool suggestedExists = !string.Equals(suggested, trimmed, StringComparison.Ordinal)
			&& XenogermXenotypeConversion.TemplateNameExists(suggested);
		bool canSuggest = conflict && !string.Equals(suggested, trimmed, StringComparison.Ordinal) && !suggestedExists;

		float buttonsTop = inner.yMax - 32f;
		float messageBottom = buttonsTop - 6f;
		float textWidth = width;

		Text.Font = GameFont.Small;
		if (noGenes)
		{
			DrawMessageLine(x, ref y, messageBottom, textWidth, "• " + "Asq_Source_NoGenesToSave".Translate(), GeneAssemblerDrawUtil.FailColor);
		}
		if (nameEmpty)
		{
			DrawMessageLine(x, ref y, messageBottom, textWidth, "• " + "XenotypeNameCannotBeEmpty".Translate(), GeneAssemblerDrawUtil.FailColor);
		}

		if (conflict && y < messageBottom)
		{
			string hint = "Asq_Source_TemplateConflictHint".Translate(trimmed.Named("NAME"));
			Color oldWarnColor = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			float hintHeight = Mathf.Max(20f, Text.CalcHeight(hint, textWidth));
			Widgets.Label(new Rect(x, y, textWidth, hintHeight), hint);
			GUI.color = oldWarnColor;
			y += hintHeight + 4f;

			if (canSuggest && y + 28f <= messageBottom)
			{
				Rect suggestRect = new Rect(x, y, Mathf.Min(width, Mathf.Max(120f, Text.CalcSize("Asq_Source_UseSuggestedName".Translate()).x + 24f)), 26f);
				if (Widgets.ButtonText(suggestRect, "Asq_Source_UseSuggestedName".Translate()))
				{
					curName = suggested;
					GUI.FocusControl(NameFieldControlName);
				}
				if (Mouse.IsOver(suggestRect))
				{
					TooltipHandler.TipRegion(suggestRect, suggested);
				}
			}
		}

		Rect okRect = new Rect(inner.xMax - 120f, buttonsTop, 120f, 32f);
		Rect cancelRect = new Rect(inner.xMin, buttonsTop, 120f, 32f);
		if (Widgets.ButtonText(okRect, "Asq_Source_SaveAsTemplateConfirm".Translate()))
		{
			OnConfirm();
		}
		if (Widgets.ButtonText(cancelRect, "Cancel".Translate()))
		{
			Close();
		}
	}

	private static void DrawMessageLine(float x, ref float y, float maxY, float width, string line, Color color)
	{
		if (y >= maxY)
		{
			return;
		}
		Color oldColor = GUI.color;
		GUI.color = color;
		float h = Mathf.Max(20f, Text.CalcHeight(line, width));
		Widgets.Label(new Rect(x, y, width, Mathf.Min(h, maxY - y)), line);
		GUI.color = oldColor;
		y += h + 2f;
	}

	private void HandleEnterKey()
	{
		Event? ev = Event.current;
		if (ev != null && ev.type == EventType.KeyDown && (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter))
		{
			ev.Use();
			OnConfirm();
		}
	}

	private void OnConfirm()
	{
		string trimmed = (curName ?? string.Empty).Trim();
		if (trimmed.Length == 0 || geneCount == 0)
		{
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
			return;
		}

		// 同名模板会被 CustomXenogermDatabase.Add 静默移除，先做破坏性覆盖确认。
		if (XenogermXenotypeConversion.TemplateNameExists(trimmed))
		{
			string confirmText = "Asq_Source_ConfirmOverwriteTemplate".Translate(trimmed.Named("NAME"));
			Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(confirmText, () => DoSave(trimmed), destructive: true));
			return;
		}
		DoSave(trimmed);
	}

	private void DoSave(string trimmed)
	{
		CustomXenogerm template = XenogermXenotypeConversion.BuildTemplateFromCustomXenotype(custom, trimmed);
		if (!XenogermXenotypeConversion.TrySaveTemplateToDatabase(template, out string error))
		{
			Messages.Message(error, MessageTypeDefOf.RejectInput, historical: false);
			return;
		}

		Messages.Message("Asq_Source_SavedAsTemplate".Translate(trimmed.Named("NAME")), MessageTypeDefOf.PositiveEvent, historical: false);
		onSaved?.Invoke(GeneSourceKeys.LocalTemplate(trimmed));
		Close();
	}
}