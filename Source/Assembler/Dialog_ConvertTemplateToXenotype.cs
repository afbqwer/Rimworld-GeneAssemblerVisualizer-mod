using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 把本存档/全局模板转为自定义异种型（.xtp）的确认窗口：
/// 名称输入、可遗传、忽略限制、阻断项与警告展示、覆盖/警告二次确认。
/// 只写磁盘 .xtp 文件，不修改当前存档的自定义异种型列表（与原版编辑器保存行为一致）。
/// </summary>
internal sealed class Dialog_ConvertTemplateToXenotype : Window
{
	private const string NameFieldControlName = "AsqConvertTemplateNameField";

	/// <summary>窗口标题文案 key（模板转换与“保存到文件”共用本窗口）。</summary>
	private readonly string titleKey;

	private readonly string subtitle;

	private readonly TemplateToXenotypePlan plan;

	private readonly Action<string?>? onSaved;

	private string curName;

	private bool inheritable;

	private bool ignoreRestrictions;

	private bool focusedOnce;

	private string? lastValidationKey;

	private TemplateConversionValidation validation = new TemplateConversionValidation();

	public override Vector2 InitialSize => new Vector2(520f, 540f);

	/// <summary>本存档/全局模板 → 自定义异种型文件。</summary>
	public Dialog_ConvertTemplateToXenotype(XenogermTemplateEntry entry, Action<string?>? onSaved = null)
		: this(
			XenogermXenotypeConversion.BuildTemplateToXenotypePlan(entry),
			"Asq_Source_ConvertTitle",
			"Asq_Source_ConvertSubtitle".Translate(entry.Name),
			initialInheritable: false,
			onSaved)
	{
	}

	/// <summary>任意异种型（本存档自定义异种型 / 异种型定义）→ 自定义异种型文件；只写 .xtp，不改存档列表。</summary>
	public Dialog_ConvertTemplateToXenotype(TemplateToXenotypePlan plan, string titleKey, string subtitle, bool initialInheritable, Action<string?>? onSaved = null)
	{
		this.plan = plan;
		this.titleKey = titleKey;
		this.subtitle = subtitle;
		this.onSaved = onSaved;
		curName = plan.DefaultName;
		inheritable = initialInheritable;
		doCloseX = true;
		forcePause = true;
		closeOnAccept = false;
		closeOnClickedOutside = false;
		absorbInputAroundWindow = true;
	}

	public override void DoWindowContents(Rect inRect)
	{
		HandleEnterKey();
		TemplateConversionValidation current = GetValidation();

		Rect inner = inRect.ContractedBy(12f);
		float width = inner.width;
		float x = inner.xMin;
		float y = inner.yMin;

		Text.Font = GameFont.Medium;
		Text.Anchor = TextAnchor.UpperLeft;
		Widgets.Label(new Rect(x, y, width, 32f), titleKey.Translate());
		y += 32f;

		Text.Font = GameFont.Tiny;
		Color oldColor = GUI.color;
		GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		Widgets.Label(new Rect(x, y, width, 18f), subtitle.Truncate(width));
		GUI.color = oldColor;
		y += 24f;

		Text.Font = GameFont.Small;
		Widgets.Label(new Rect(x, y, width, 20f), "Asq_Source_NameLabel".Translate());
		y += 22f;
		Rect nameRect = new Rect(x, y, width, 28f);
		GUI.SetNextControlName(NameFieldControlName);
		curName = Widgets.TextField(nameRect, curName, XenogermXenotypeConversion.MaxNameLength, CharacterCardUtility.ValidNameRegex);
		if (!focusedOnce)
		{
			GUI.FocusControl(NameFieldControlName);
			focusedOnce = true;
		}
		y += 36f;

		DrawCheckboxWithDescription(x, ref y, width, "Asq_Source_ConvertInheritable".Translate(), "Asq_Source_ConvertInheritableDesc".Translate(), ref inheritable);
		DrawCheckboxWithDescription(x, ref y, width, "Asq_Source_ConvertIgnoreRestrictions".Translate(), "Asq_Source_ConvertIgnoreRestrictionsDesc".Translate(), ref ignoreRestrictions);
		y += 4f;

		float buttonsTop = inner.yMax - 32f;
		Rect messageRect = new Rect(x, y, width, Mathf.Max(40f, buttonsTop - y - 6f));
		DrawValidationMessages(messageRect, current);

		Rect okRect = new Rect(inner.xMax - 120f, buttonsTop, 120f, 32f);
		Rect cancelRect = new Rect(inner.xMin, buttonsTop, 120f, 32f);
		if (Widgets.ButtonText(okRect, "Asq_Source_ConfirmButton".Translate()))
		{
			OnConfirm();
		}
		if (Widgets.ButtonText(cancelRect, "Cancel".Translate()))
		{
			Close();
		}
	}

	private void DrawCheckboxWithDescription(float x, ref float y, float width, string label, string desc, ref bool value)
	{
		Text.Font = GameFont.Small;
		Rect boxRect = new Rect(x, y, 24f, 24f);
		Widgets.Checkbox(boxRect.position, ref value, 24f);
		Widgets.Label(new Rect(x + 30f, y, width - 30f, 24f), label.Truncate(width - 30f));
		y += 26f;
		float descWidth = width - 30f;
		float descHeight = Mathf.Max(16f, Text.CalcHeight(desc, descWidth));
		Color oldColor = GUI.color;
		GUI.color = GeneAssemblerDrawUtil.SubtleGray;
		Widgets.Label(new Rect(x + 30f, y, descWidth, descHeight), desc);
		GUI.color = oldColor;
		y += descHeight + 8f;
	}

	private void DrawValidationMessages(Rect rect, TemplateConversionValidation current)
	{
		float x = rect.xMin;
		float y = rect.yMin;
		float width = rect.width;
		Text.Font = GameFont.Small;
		Text.Anchor = TextAnchor.UpperLeft;

		// 缺失定义提示固定画在最上方，避免被后续阻断项/警告挤出可见区域。
		if (plan.MissingDefNames.Count > 0)
		{
			string missingText = "Asq_Source_ConvertMissingDefsCount".Translate(plan.MissingDefNames.Count);
			Color oldColor = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			float h = Mathf.Max(20f, Text.CalcHeight(missingText, width));
			Widgets.Label(new Rect(x, y, width, Mathf.Min(h, Mathf.Max(0f, rect.yMax - y))), missingText);
			GUI.color = oldColor;
			y += h + 4f;
		}

		if (current.Blockers.Count > 0)
		{
			Color oldColor = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.FailColor;
			for (int i = 0; i < current.Blockers.Count; i++)
			{
				if (y >= rect.yMax)
				{
					break;
				}
				string line = "• " + current.Blockers[i];
				float h = Mathf.Max(20f, Text.CalcHeight(line, width));
				Widgets.Label(new Rect(x, y, width, h), line);
				y += h + 2f;
			}
			GUI.color = oldColor;
			y += 4f;
		}

		if (current.Warnings.Count > 0 && y < rect.yMax)
		{
			Color oldColor = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.WarnColor;
			string header = "Asq_Source_ConvertWarningsHeader".Translate();
			float headerH = Mathf.Max(20f, Text.CalcHeight(header, width));
			Widgets.Label(new Rect(x, y, width, headerH), header);
			y += headerH + 2f;
			for (int i = 0; i < current.Warnings.Count; i++)
			{
				if (y >= rect.yMax)
				{
					break;
				}
				string line = "  - " + current.Warnings[i];
				float h = Mathf.Max(20f, Text.CalcHeight(line, width));
				Widgets.Label(new Rect(x, y, width, h), line);
				y += h + 2f;
			}
			GUI.color = oldColor;
			y += 4f;
		}

		if (current.Blockers.Count == 0 && current.Warnings.Count == 0 && plan.MissingDefNames.Count == 0 && y < rect.yMax)
		{
			Color oldColor = GUI.color;
			GUI.color = GeneAssemblerDrawUtil.OkColor;
			Widgets.Label(new Rect(x, y, width, 20f), "Asq_Source_ConvertReady".Translate());
			GUI.color = oldColor;
		}
	}

	private TemplateConversionValidation GetValidation()
	{
		string key = (curName ?? string.Empty) + "\u001F" + (inheritable ? "1" : "0") + (ignoreRestrictions ? "1" : "0");
		if (key != lastValidationKey)
		{
			lastValidationKey = key;
			validation = XenogermXenotypeConversion.ValidateTemplateToXenotype(plan, curName, inheritable, ignoreRestrictions);
		}
		return validation;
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
		lastValidationKey = null;
		TemplateConversionValidation current = GetValidation();
		if (!current.CanConfirm)
		{
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
			return;
		}

		string trimmedName = (curName ?? string.Empty).Trim();
		if (plan.MissingDefNames.Count > 0)
		{
			List<string> names = new List<string>(plan.MissingDefNames.Count);
			for (int i = 0; i < plan.MissingDefNames.Count; i++)
			{
				names.Add(TemplateLibrary.FormatGeneName(plan.MissingDefNames[i]));
			}
			string missingText = "Asq_Source_ConvertMissingDefs".Translate(string.Join(", ", names))
				+ "\n\n" + "Asq_Source_ConfirmMissingDefs".Translate();
			Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(missingText, () => ContinueAfterMissingDefs(current), destructive: true));
			return;
		}
		ContinueAfterMissingDefs(current);
	}

	private void ContinueAfterMissingDefs(TemplateConversionValidation current)
	{
		string trimmedName = (curName ?? string.Empty).Trim();
		if (current.WillOverwriteFile)
		{
			string text = "Asq_Source_ConfirmOverwriteXenotype".Translate(trimmedName.Named("NAME"));
			Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(text, () => ConfirmWarningsOrSave(current), destructive: true));
			return;
		}
		ConfirmWarningsOrSave(current);
	}

	private void ConfirmWarningsOrSave(TemplateConversionValidation current)
	{
		if (current.Warnings.Count > 0)
		{
			string text = "XenotypeBreaksLimits".Translate() + ":\n" + current.Warnings.ToLineList("  - ", capitalizeItems: true) + "\n\n" + "SaveAnyway".Translate();
			Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(text, SaveNow));
			return;
		}
		SaveNow();
	}

	private void SaveNow()
	{
		string trimmedName = (curName ?? string.Empty).Trim();
		CustomXenotype custom = XenogermXenotypeConversion.BuildTemplateToXenotype(plan, trimmedName, inheritable);
		if (!XenogermXenotypeConversion.TrySaveXenotype(custom, out string error))
		{
			Messages.Message(error, MessageTypeDefOf.RejectInput, historical: false);
			return;
		}

		Messages.Message("Asq_Source_ConvertedToXenotype".Translate((custom.name ?? string.Empty).Named("NAME")), MessageTypeDefOf.PositiveEvent, historical: false);
		onSaved?.Invoke(GeneSourceKeys.CustomXenotype(custom));
		Close();
	}
}