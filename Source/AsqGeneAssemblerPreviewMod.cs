using System;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 模组入口：仅用于挂载 ModSettings，让全局模板库与界面偏好保存到 Config 下的设置 XML 中，跨存档共享。
/// 构造时机早于 DefDatabase 加载，因此设置类里只允许出现基础类型的 Scribe，禁止解析 Def。
/// </summary>
public sealed class AsqGeneAssemblerPreviewMod : Mod
{
	/// <summary>ModSettings 实例只作为存档读写句柄，设置项本身都在 AsqGeneAssemblerPreviewSettings 的静态字段上。</summary>
	public static AsqGeneAssemblerPreviewSettings? settings;

	public AsqGeneAssemblerPreviewMod(ModContentPack content) : base(content)
	{
		// 必须在原版解析 XML 交叉引用前挂载，才能记录 XenotypeDef 中被原版丢弃的缺失 GeneDef 引用。
		XenotypeDefMissingGenes.EnsureInitialized();
		settings = GetSettings<AsqGeneAssemblerPreviewSettings>();
		// 旧全局模板在 PostLoadInit 中补齐 id / 规整重名后立即落盘一次，确保跨会话稳定。
		// 注意：PostLoadInit 时静态 settings 句柄尚未赋值，因此写盘放在 GetSettings 返回之后。
		if (AsqGeneAssemblerPreviewSettings.ConsumeStartupMigrationNeedsSave())
		{
			if (SaveSettings())
			{
				AsqGeneAssemblerPreviewSettings.MarkSaved();
			}
		}
	}

	/// <summary>
	/// 原版选项 → 模组设置 只列出 SettingsCategory 非空的模组；不覆盖会返回空串，设置页在游戏里完全不可见。
	/// 直接使用 About.xml 中的模组名，随语言与改名自动同步。
	/// </summary>
	public override string SettingsCategory()
	{
		return Content.ModMetaData.Name;
	}

	/// <summary>原版模组设置页：所有持久化界面偏好的统一入口，不打开装配器也能修改。</summary>
	public override void DoSettingsWindowContents(Rect inRect)
	{
		AsqGeneAssemblerPreviewSettingsUI.Draw(inRect);
	}

	/// <summary>设置页关闭时由原版调用；与装配器关闭共用带异常保护的写入，成功后清除脏标记。</summary>
	public override void WriteSettings()
	{
		if (SaveSettings())
		{
			AsqGeneAssemblerPreviewSettings.MarkSaved();
		}
	}

	/// <summary>写入 Mod 设置文件；写盘失败时记录一次日志并返回 false，不让异常冒泡关闭界面。</summary>
	public static bool SaveSettings()
	{
		if (settings == null)
		{
			return false;
		}

		try
		{
			settings.Write();
			return true;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 保存 Mod 设置失败：\n" + ex, 0x4A1B2C46);
			return false;
		}
	}
}