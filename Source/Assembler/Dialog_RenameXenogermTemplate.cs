using System;
using System.Text.RegularExpressions;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 重命名模板的小对话框：沿用创建界面相同的名称长度与字符限制，确认后由调用方检查重名并保存。
/// 回调返回 false 时窗口保持打开，方便玩家直接修改名称。
/// </summary>
internal sealed class Dialog_RenameXenogermTemplate : Window
{
	private const int DefaultMaxNameLength = 40;

	private static readonly Regex ValidSymbolRegex = new("^[\\p{L}0-9 '\\-]*$");

	private readonly Regex validNameRegex;

	private readonly int maxNameLength;

	private string curName;

	private readonly Func<string, bool> onRename;

	private bool focusedRenameField;

	public override Vector2 InitialSize => new(280f, 175f);

	public Dialog_RenameXenogermTemplate(string currentName, Func<string, bool> onRename, Regex? validNameRegex = null, int maxNameLength = DefaultMaxNameLength)
	{
		curName = currentName ?? string.Empty;
		this.onRename = onRename;
		this.validNameRegex = validNameRegex ?? ValidSymbolRegex;
		this.maxNameLength = maxNameLength;
		doCloseX = true;
		forcePause = true;
		closeOnAccept = false;
		closeOnClickedOutside = true;
		absorbInputAroundWindow = true;
	}

	public override void DoWindowContents(Rect inRect)
	{
		Text.Font = GameFont.Small;
		bool enterPressed = Event.current.type == EventType.keyDown
			&& (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter);
		if (enterPressed)
		{
			Event.current.Use();
		}

		Rect titleRect = new(inRect);
		Text.Font = GameFont.Medium;
		titleRect.height = Text.LineHeight + 10f;
		Widgets.Label(titleRect, "Rename".Translate());
		Text.Font = GameFont.Small;

		GUI.SetNextControlName("RenameXenogermTemplateField");
		curName = Widgets.TextField(new Rect(0f, titleRect.height, inRect.width, 35f), curName, maxNameLength, validNameRegex);
		if (!focusedRenameField)
		{
			UI.FocusControl("RenameXenogermTemplateField", this);
			focusedRenameField = true;
		}

		if (!Widgets.ButtonText(new Rect(15f, inRect.height - 35f - 10f, inRect.width - 30f, 35f), "OK".Translate()) && !enterPressed)
		{
			return;
		}

		string newName = curName.Trim();
		if (newName.Length == 0)
		{
			Messages.Message("NameIsInvalid".Translate(), MessageTypeDefOf.RejectInput, historical: false);
			return;
		}
		curName = newName;
		if (onRename(newName))
		{
			Find.WindowStack.TryRemove(this);
		}
	}
}