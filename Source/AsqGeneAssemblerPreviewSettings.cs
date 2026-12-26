using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// Mod 设置：全局模板库（仅存字符串，不持有 Def 引用）+ 持久化界面开关。
/// 设置项全部是静态字段：mod 设置在进程内天然只有一份，套一层实例（或单例）没有收益，
/// 还会让每次读取都要先经过一次「拿实例」的间接。
/// ExposeData / Write 是 ModSettings 的实例成员，所以仍需入口类通过 GetSettings 持有一个实例作为存档读写句柄，
/// 见 AsqGeneAssemblerPreviewMod.settings。它只用于存取，不承载任何状态。
/// </summary>
public sealed class AsqGeneAssemblerPreviewSettings : ModSettings
{
	public static List<ExportedTemplate> globalTemplates = new List<ExportedTemplate>();

	public static bool looseTemplateMatching;

	/// <summary>模板选择器快速选取模式：悬停切换选中项，点击模板项直接载入。</summary>
	public static bool quickTemplateSelect = true;

	/// <summary>模板选择器角色预览模式：右侧改为显示选中模板对当前预览角色的植入效果。</summary>
	public static bool templatePawnPreview;

	public static bool hideRedundant = true;

	public static bool useVanillaUI;

	/// <summary>植入流程（选异种胚芽 / 确认预览窗）是否使用原版界面；由窗口上的“原版界面 / 新版界面”按钮切换。</summary>
	public static bool useVanillaImplantUI;

	/// <summary>人物选择窗口（沙盒导入 / 植入目标）是否显示人物肖像；关闭后隐藏肖像以节省列表空间，持久化到 Mod 设置。</summary>
	public static bool showPawnPortraits = true;

	/// <summary>选择人物窗口（对比人物 / 预览人物）快速选择模式：悬停切换选中项，点击人物直接确认选择并关闭窗口。</summary>
	public static bool quickPawnSelect = true;

	public static bool miniIconBackground = true;

	public static bool miniIconName = true;

	public static bool miniIconStats;

	/// <summary>迷你基因组块是否使用与原版一致的 64×64 全尺寸图标（关闭时使用 48×48 小图标）。</summary>
	public static bool miniIconFullSize;

	/// <summary>装配器左侧基因库是否使用迷你基因图标样式（紧凑显示）；持久化到 Mod 设置。</summary>
	public static bool compactLibrary;

	/// <summary>装配器左侧基因库是否使用无分组模式（全部基因包平铺显示，不按分类 / 多基因组分区）；持久化到 Mod 设置。</summary>
	public static bool ungroupedLibrary;

	/// <summary>搜索框“仅过滤”开关：开启后不隐藏不匹配项，只用黄色高亮展示搜索结果。</summary>
	public static bool searchFilterOnly;

	/// <summary>新版基因装配器右栏预览面板占主区域宽度的默认比例。</summary>
	public const float DefaultAssemblerPreviewRatio = 0.30f;

	/// <summary>新版基因装配器右栏预览面板占主区域宽度的比例；可拖动左右分隔条调整。</summary>
	public static float assemblerPreviewRatio = DefaultAssemblerPreviewRatio;

	/// <summary>本模组滚动视图（基因库、预览面板、各类选择器等）的鼠标滚轮速度倍率默认值：1 为原版速度（每格 120 UI 单位）。</summary>
	public const float DefaultScrollSpeedMultiplier = 1f;

	public const float ScrollSpeedMultiplierMin = 0.25f;

	public const float ScrollSpeedMultiplierMax = 3f;

	/// <summary>本模组滚动视图的鼠标滚轮速度倍率；只作用于本模组的界面，不改变原版与其他模组的滚动速度。</summary>
	public static float scrollSpeedMultiplier = DefaultScrollSpeedMultiplier;

	/// <summary>新版基因装配器窗口上次关闭时的尺寸（外层窗口尺寸）；零值表示使用默认尺寸。</summary>
	public static Vector2 assemblerWindowSize = Vector2.zero;

	/// <summary>外形调试模式首次确认已读标记：确认过一次后不再弹确认框（关闭调试后仍保留）。</summary>
	public static bool appearancePreviewDebugAcknowledged;

	/// <summary>外形调试直写开关（持久化）：仅开发者模式可见，开启后进入受支持的预览宿主会自动进入调试会话。</summary>
	public static bool appearancePreviewDebugDirectEdit;

	/// <summary>预览面板分组顺序（PreviewSection 枚举名）；空列表表示使用代码内默认顺序。</summary>
	public static List<string> previewSectionOrder = new List<string>();

	/// <summary>预览面板中处于折叠状态的分组（PreviewSection 枚举名）；空列表表示全部分组展开。</summary>
	public static List<string> collapsedPreviewSections = new List<string>();

	/// <summary>外形预览“快捷预览”开关（持久化）：开启后把鼠标指向的基因视为额外加入进行外形预览；外形调试模式下临时不可用，但不覆盖该偏好。</summary>
	public static bool appearanceQuickPreview;

	/// <summary>装配器页脚“已选基因包”面板是否展开（持久化）：仅在已选基因包数量大于 0 时生效并显示，为 0 时面板与按钮仍隐藏。</summary>
	public static bool selectionDrawerOpen;

	/// <summary>收藏基因的 defName 列表；只存字符串，读取设置时不触碰 DefDatabase。</summary>
	public static List<string> favoriteGeneDefNames = new List<string>();

	/// <summary>装配器“仅收藏”开关：开启后只显示含收藏基因的基因包。</summary>
	public static bool favoritesOnly;

	/// <summary>
	/// 基因组全名开关：开启后新生成的基因包在生成时取前 3 个基因的 LabelCap 拼接、其余以 +N 省略并写入存档（沿用原版 GenerateName 时机）；关闭时保留原版生成名。
	/// 该开关会改变原版行为（游戏中所有新生成的基因组都会受影响），不属于界面偏好，因此不随 ResetUIPreferences 重置。
	/// </summary>
	public static bool fullGenepackName;

	/// <summary>favoriteGeneDefNames 解析后的 Def 引用集合；绘制与筛选时直接按引用哈希判断，不再比较字符串。</summary>
	private static HashSet<GeneDef>? favoriteGeneDefs;

	/// <summary>缓存建立时 GeneDef 数据库的数量，用于 Def 重载后自动重建引用缓存。</summary>
	private static int favoriteGeneCacheDefCount = -1;

	/// <summary>界面开关是否有未落盘的改动；窗口关闭时统一写入，避免每次点击都写设置文件。</summary>
	private static bool dirty;

	/// <summary>读档时对旧全局模板做了身份/名称迁移，需要在 Mod 初始化完成后立即落盘一次。</summary>
	private static bool startupMigrationNeedsSave;

	public override void ExposeData()
	{
		Scribe_Collections.Look(ref globalTemplates, "globalTemplates", LookMode.Deep);
		Scribe_Values.Look(ref looseTemplateMatching, "looseTemplateMatching", false);
		Scribe_Values.Look(ref quickTemplateSelect, "quickTemplateSelect", true);
		Scribe_Values.Look(ref templatePawnPreview, "templatePawnPreview", false);
		Scribe_Values.Look(ref hideRedundant, "hideRedundant", true);
		Scribe_Values.Look(ref useVanillaUI, "useVanillaUI", false);
		Scribe_Values.Look(ref useVanillaImplantUI, "useVanillaImplantUI", false);
		Scribe_Values.Look(ref showPawnPortraits, "showPawnPortraits", true);
		Scribe_Values.Look(ref quickPawnSelect, "quickPawnSelect", true);
		Scribe_Values.Look(ref miniIconBackground, "miniIconBackground", true);
		Scribe_Values.Look(ref miniIconName, "miniIconName", true);
		Scribe_Values.Look(ref miniIconStats, "miniIconStats", false);
		Scribe_Values.Look(ref miniIconFullSize, "miniIconFullSize", false);
		Scribe_Values.Look(ref compactLibrary, "compactLibrary", false);
		Scribe_Values.Look(ref ungroupedLibrary, "ungroupedLibrary", false);
		Scribe_Values.Look(ref searchFilterOnly, "searchFilterOnly", false);
		Scribe_Values.Look(ref assemblerPreviewRatio, "assemblerPreviewRatio", DefaultAssemblerPreviewRatio);
		Scribe_Values.Look(ref scrollSpeedMultiplier, "scrollSpeedMultiplier", DefaultScrollSpeedMultiplier);
		Scribe_Values.Look(ref assemblerWindowSize, "assemblerWindowSize", Vector2.zero);
		Scribe_Values.Look(ref appearancePreviewDebugAcknowledged, "appearancePreviewDebugAcknowledged", false);
		Scribe_Values.Look(ref appearancePreviewDebugDirectEdit, "appearancePreviewDebugDirectEdit", false);
		Scribe_Collections.Look(ref previewSectionOrder, "previewSectionOrder", LookMode.Value);
		Scribe_Collections.Look(ref collapsedPreviewSections, "collapsedPreviewSections", LookMode.Value);
		Scribe_Values.Look(ref appearanceQuickPreview, "appearanceQuickPreview", false);
		Scribe_Values.Look(ref selectionDrawerOpen, "selectionDrawerOpen", false);
		Scribe_Collections.Look(ref favoriteGeneDefNames, "favoriteGeneDefNames", LookMode.Value);
		Scribe_Values.Look(ref favoritesOnly, "favoritesOnly", false);
		Scribe_Values.Look(ref fullGenepackName, "fullGenepackName", false);

		if (Scribe.mode == LoadSaveMode.PostLoadInit)
		{
			Sanitize();
		}
	}

	/// <summary>该基因是否已收藏。运行期直接查解析后的 GeneDef 引用集合，字符串只在首次解析时使用。</summary>
	public static bool IsGeneFavorite(GeneDef? gene)
	{
		if (gene == null)
		{
			return false;
		}
		return EnsureFavoriteGeneCache() && favoriteGeneDefs!.Contains(gene);
	}

	/// <summary>切换基因的收藏状态并返回切换后的状态；调用方负责写入设置文件。</summary>
	public static bool ToggleGeneFavorite(GeneDef? gene)
	{
		if (gene == null || gene.defName.NullOrEmpty())
		{
			return false;
		}
		if (favoriteGeneDefNames == null)
		{
			favoriteGeneDefNames = new List<string>();
		}

		string defName = gene.defName;
		bool cacheReady = EnsureFavoriteGeneCache();
		bool nowFavorite;
		if (cacheReady)
		{
			if (favoriteGeneDefs!.Remove(gene))
			{
				favoriteGeneDefNames.Remove(defName);
				nowFavorite = false;
			}
			else
			{
				favoriteGeneDefs.Add(gene);
				favoriteGeneDefNames.Add(defName);
				nowFavorite = true;
			}
		}
		else
		{
			// Def 数据库尚未加载时退化为字符串列表切换（正常流程中打开界面时必已加载）；后续建立缓存时再解析。
			if (favoriteGeneDefNames.Remove(defName))
			{
				nowFavorite = false;
			}
			else
			{
				favoriteGeneDefNames.Add(defName);
				nowFavorite = true;
			}
		}
		dirty = true;
		return nowFavorite;
	}

	/// <summary>丢弃已解析的 GeneDef 引用缓存；下次查询时按当前 Def 数据库重新解析。</summary>
	public static void InvalidateFavoriteGeneCache()
	{
		favoriteGeneDefs = null;
		favoriteGeneCacheDefCount = -1;
	}

	/// <summary>
	/// 惰性建立引用缓存：设置读取早于 Def 数据库加载，因此不能在 ExposeData 中直接解析 Def。
	/// 返回 false 表示当前 Def 数据库尚未就绪，调用方应按未收藏处理。
	/// </summary>
	private static bool EnsureFavoriteGeneCache()
	{
		int defCount = DefDatabase<GeneDef>.DefCount;
		if (favoriteGeneDefs != null && favoriteGeneCacheDefCount == defCount)
		{
			return true;
		}
		if (defCount == 0)
		{
			favoriteGeneDefs = null;
			favoriteGeneCacheDefCount = -1;
			return false;
		}

		HashSet<GeneDef> resolved = new HashSet<GeneDef>(favoriteGeneDefNames?.Count ?? 0);
		if (favoriteGeneDefNames != null)
		{
			for (int i = 0; i < favoriteGeneDefNames.Count; i++)
			{
				string? defName = favoriteGeneDefNames[i];
				if (defName.NullOrEmpty())
				{
					continue;
				}
				GeneDef? def = DefDatabase<GeneDef>.GetNamedSilentFail(defName);
				if (def != null)
				{
					resolved.Add(def);
				}
			}
		}
		favoriteGeneDefs = resolved;
		favoriteGeneCacheDefCount = defCount;
		return true;
	}

	/// <summary>界面开关的统一写入入口：只在值确实变化时修改并标记待落盘。</summary>
	public static void Set(ref bool field, bool value)
	{
		if (field == value)
		{
			return;
		}

		field = value;
		dirty = true;
	}

	/// <summary>浮点型界面偏好的写入入口：只在值确实变化时修改并标记待落盘。</summary>
	public static void Set(ref float field, float value)
	{
		if (field == value)
		{
			return;
		}

		field = value;
		dirty = true;
	}

	/// <summary>
	/// 预览面板分组顺序的写入入口：先规整为合法顺序表（忽略无效 / 重复项并补全缺失分组），
	/// 与默认顺序一致时存空列表；只在结果确实变化时替换列表并标记待落盘。
	/// </summary>
	public static void SetPreviewSectionOrder(List<string> order)
	{
		List<PreviewSection> parsed = PreviewSectionOrderUtil.Parse(order);
		List<string> normalized = PreviewSectionOrderUtil.IsDefaultOrder(parsed)
			? new List<string>()
			: PreviewSectionOrderUtil.ToNames(parsed);

		if (previewSectionOrder == null)
		{
			previewSectionOrder = new List<string>();
		}

		bool same = previewSectionOrder.Count == normalized.Count;
		for (int i = 0; same && i < normalized.Count; i++)
		{
			same = string.Equals(previewSectionOrder[i], normalized[i]);
		}

		if (same)
		{
			return;
		}

		previewSectionOrder = normalized;
		dirty = true;
	}

	/// <summary>预览分组折叠集合的写入入口：规整为合法集合后比对，变化时替换列表并标记待落盘。</summary>
	internal static void SetCollapsedPreviewSections(HashSet<PreviewSection> collapsed)
	{
		List<string> normalized = PreviewSectionOrderUtil.CollapsedToNames(collapsed ?? new HashSet<PreviewSection>());
		if (collapsedPreviewSections == null)
		{
			collapsedPreviewSections = new List<string>();
		}

		bool same = collapsedPreviewSections.Count == normalized.Count;
		for (int i = 0; same && i < normalized.Count; i++)
		{
			same = string.Equals(collapsedPreviewSections[i], normalized[i]);
		}

		if (same)
		{
			return;
		}

		collapsedPreviewSections = normalized;
		dirty = true;
	}

	/// <summary>读取后规整折叠集合（忽略空项 / 非法枚举名 / 重复项，并按默认分组顺序排序）；不写日志、不改脏标记。</summary>
	private static void SanitizeCollapsedPreviewSections()
	{
		if (collapsedPreviewSections == null)
		{
			collapsedPreviewSections = new List<string>();
			return;
		}

		collapsedPreviewSections = PreviewSectionOrderUtil.CollapsedToNames(
			PreviewSectionOrderUtil.ParseCollapsed(collapsedPreviewSections));
	}

	/// <summary>读取后规整预览分组顺序（手改 / 旧数据可能缺项、重复或含非法枚举名）；不写日志、不改脏标记。</summary>
	private static void SanitizePreviewSectionOrder()
	{
		if (previewSectionOrder == null)
		{
			previewSectionOrder = new List<string>();
		}

		previewSectionOrder.RemoveAll(string.IsNullOrEmpty);
		if (previewSectionOrder.Count == 0)
		{
			return;
		}

		List<PreviewSection> parsed = PreviewSectionOrderUtil.Parse(previewSectionOrder);
		previewSectionOrder = PreviewSectionOrderUtil.IsDefaultOrder(parsed)
			? new List<string>()
			: PreviewSectionOrderUtil.ToNames(parsed);
	}

	/// <summary>向量型界面偏好的写入入口：只在值确实变化时修改并标记待落盘。</summary>
	public static void Set(ref Vector2 field, Vector2 value)
	{
		if (field == value)
		{
			return;
		}

		field = value;
		dirty = true;
	}

	/// <summary>窗口关闭时调用：只有改动过才写文件，写失败保留脏标记并提示一次。</summary>
	public static void Flush()
	{
		if (!dirty)
		{
			return;
		}

		if (AsqGeneAssemblerPreviewMod.SaveSettings())
		{
			dirty = false;
		}
		else
		{
			Messages.Message("Asq_Template_SaveSettingsFailed".Translate(), null, MessageTypeDefOf.CautionInput, historical: false);
		}
	}

	/// <summary>设置页关闭并成功写盘后调用：清除脏标记，避免后续窗口关闭时重复写文件。</summary>
	public static void MarkSaved()
	{
		dirty = false;
	}

	/// <summary>
	/// 把设置页上的全部界面偏好恢复为默认值并标记待落盘。
	/// 不触碰跨存档共享的全局模板库，也不重置外形调试的“已确认”标记（避免再次弹确认框）；
	/// 会改变原版行为的基因组全名开关同样不在此重置，需在独立分组中手动切换。
	/// </summary>
	public static void ResetUIPreferences()
	{
		Set(ref looseTemplateMatching, false);
		Set(ref quickTemplateSelect, true);
		Set(ref templatePawnPreview, false);
		Set(ref hideRedundant, true);
		Set(ref useVanillaUI, false);
		Set(ref useVanillaImplantUI, false);
		Set(ref showPawnPortraits, true);
		Set(ref quickPawnSelect, true);
		Set(ref miniIconBackground, true);
		Set(ref miniIconName, true);
		Set(ref miniIconStats, false);
		Set(ref miniIconFullSize, false);
		Set(ref compactLibrary, false);
		Set(ref ungroupedLibrary, false);
		Set(ref searchFilterOnly, false);
		Set(ref assemblerPreviewRatio, DefaultAssemblerPreviewRatio);
		Set(ref scrollSpeedMultiplier, DefaultScrollSpeedMultiplier);
		Set(ref assemblerWindowSize, Vector2.zero);
		Set(ref favoritesOnly, false);
		Set(ref appearanceQuickPreview, false);
		Set(ref selectionDrawerOpen, false);
		// 预览分组顺序与折叠状态恢复为默认（顺序默认，全部展开）。
		SetPreviewSectionOrder(new List<string>());
		SetCollapsedPreviewSections(new HashSet<PreviewSection>());
		// 调试直写默认关闭；开发者可在恢复后再手动打开。
		Set(ref appearancePreviewDebugDirectEdit, false);
	}

	/// <summary>读取后静默清理异常/手改/旧版本数据，不写任何日志。</summary>
	private static void Sanitize()
	{
		// 分隔条比例手改/旧数据可能越界或为 NaN，回退默认值；实际可用范围在界面按窗口宽度再夹取。
		if (float.IsNaN(assemblerPreviewRatio) || float.IsInfinity(assemblerPreviewRatio)
			|| assemblerPreviewRatio < 0.05f || assemblerPreviewRatio > 0.95f)
		{
			assemblerPreviewRatio = DefaultAssemblerPreviewRatio;
		}

		// 滚动速度倍率手改/旧数据可能为 NaN、无穷或越界，回退默认值 1。
		if (float.IsNaN(scrollSpeedMultiplier) || float.IsInfinity(scrollSpeedMultiplier)
			|| scrollSpeedMultiplier < ScrollSpeedMultiplierMin || scrollSpeedMultiplier > ScrollSpeedMultiplierMax)
		{
			scrollSpeedMultiplier = DefaultScrollSpeedMultiplier;
		}

		// 窗口尺寸只做基本合法性清理；屏幕分辨率变化时在 InitialSize 计算时再夹到当前屏幕内。
		if (float.IsNaN(assemblerWindowSize.x) || float.IsNaN(assemblerWindowSize.y)
			|| float.IsInfinity(assemblerWindowSize.x) || float.IsInfinity(assemblerWindowSize.y)
			|| assemblerWindowSize.x < 200f || assemblerWindowSize.y < 200f
			|| assemblerWindowSize.x > 10000f || assemblerWindowSize.y > 10000f)
		{
			assemblerWindowSize = Vector2.zero;
		}

		if (globalTemplates == null)
		{
			globalTemplates = new List<ExportedTemplate>();
		}

		SanitizePreviewSectionOrder();
		SanitizeCollapsedPreviewSections();

		if (favoriteGeneDefNames == null)
		{
			favoriteGeneDefNames = new List<string>();
		}
		List<string> cleanedFavorites = new List<string>();
		HashSet<string> seenFavorites = new HashSet<string>();
		for (int i = 0; i < favoriteGeneDefNames.Count; i++)
		{
			string? defName = favoriteGeneDefNames[i];
			if (!defName.NullOrEmpty() && seenFavorites.Add(defName))
			{
				cleanedFavorites.Add(defName);
			}
		}
		favoriteGeneDefNames = cleanedFavorites;
		InvalidateFavoriteGeneCache();

		globalTemplates.RemoveAll(t => t == null);

		for (int i = 0; i < globalTemplates.Count; i++)
		{
			ExportedTemplate template = globalTemplates[i];
			template.name ??= string.Empty;
			template.iconDefName ??= string.Empty;
			template.description ??= string.Empty;
			if (template.geneSets == null)
			{
				template.geneSets = new List<ExportedGeneSet>();
			}

			for (int j = template.geneSets.Count - 1; j >= 0; j--)
			{
				ExportedGeneSet geneSet = template.geneSets[j];
				if (geneSet == null)
				{
					template.geneSets.RemoveAt(j);
					continue;
				}

				geneSet.label ??= string.Empty;
				if (geneSet.genes == null)
				{
					template.geneSets.RemoveAt(j);
					continue;
				}

				geneSet.genes.RemoveAll(string.IsNullOrEmpty);

				if (geneSet.genes.Count == 0)
				{
					template.geneSets.RemoveAt(j);
				}
			}

			if (template.geneSets.Count == 0)
			{
				globalTemplates.RemoveAt(i);
				i--;
			}
		}

		SanitizeGlobalIdentities();
	}

	/// <summary>
	/// 全局模板身份与名称不变式：补齐旧数据缺失的稳定 id、保证 id 唯一；
	/// 重复显示名（旧版本按内容键导出时可能产生）追加后缀，避免按名覆盖时出现歧义。
	/// </summary>
	private static void SanitizeGlobalIdentities()
	{
		bool changed = false;
		HashSet<string> usedIds = new HashSet<string>(StringComparer.Ordinal);
		HashSet<string> usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		for (int i = 0; i < globalTemplates.Count; i++)
		{
			ExportedTemplate template = globalTemplates[i];
			string id = template.id ?? string.Empty;
			if (id.Length == 0 || !usedIds.Add(id))
			{
				do
				{
					id = Guid.NewGuid().ToString("N");
				}
				while (!usedIds.Add(id));
				template.id = id;
				changed = true;
			}

			string rawName = template.name ?? string.Empty;
			string nameKey = rawName.Trim();
			if (nameKey.Length == 0)
			{
				continue;
			}
			if (!usedNames.Add(nameKey))
			{
				int suffix = 2;
				string candidate;
				do
				{
					candidate = nameKey + " (" + suffix + ")";
					suffix++;
				}
				while (!usedNames.Add(candidate));
				template.name = candidate;
				changed = true;
			}
		}

		if (changed)
		{
			startupMigrationNeedsSave = true;
		}
	}

	/// <summary>
	/// Mod 初始化完成后调用：若读档时迁移了旧全局模板数据，返回 true 并清除标记，由入口立即写盘一次，
	/// 避免生成的稳定 id / 规整后的名称在只读会话中未持久化、下次启动又变化。
	/// </summary>
	internal static bool ConsumeStartupMigrationNeedsSave()
	{
		if (!startupMigrationNeedsSave)
		{
			return false;
		}
		startupMigrationNeedsSave = false;
		return true;
	}
}

/// <summary>全局模板库中的单个模板：全部使用 defName 字符串，读设置时不触碰 DefDatabase。</summary>
public sealed class ExportedTemplate : IExposable
{
	/// <summary>跨会话稳定身份（GUID）；读档/写入设置时保持，改名与覆盖更新不改变它。</summary>
	public string id = string.Empty;

	public string name = string.Empty;

	public string iconDefName = string.Empty;

	/// <summary>Xenotype Descriptions 兼容：随全局模板保存的自定义异种简介；未安装 / 未填写时为空串。</summary>
	public string description = string.Empty;

	/// <summary>仅本次会话内有效（不持久化）：导出时读取来源简介失败，覆盖已有全局模板时应保留旧简介。</summary>
	internal bool descriptionReadFailed;

	public List<ExportedGeneSet> geneSets = new List<ExportedGeneSet>();

	public void ExposeData()
	{
		string? loadedId = id;
		Scribe_Values.Look(ref loadedId, "id");
		id = loadedId ?? string.Empty;

		string? loadedName = name;
		Scribe_Values.Look(ref loadedName, "name");
		name = loadedName ?? string.Empty;

		string? loadedIcon = iconDefName;
		Scribe_Values.Look(ref loadedIcon, "iconDef");
		iconDefName = loadedIcon ?? string.Empty;

		string? loadedDescription = description;
		Scribe_Values.Look(ref loadedDescription, "description");
		description = loadedDescription ?? string.Empty;

		List<ExportedGeneSet>? loadedSets = geneSets;
		Scribe_Collections.Look(ref loadedSets, "geneSets", LookMode.Deep);
		geneSets = loadedSets ?? new List<ExportedGeneSet>();
	}
}

/// <summary>模板内的一个基因组（原版 GeneSet 的可序列化镜像）。</summary>
public sealed class ExportedGeneSet : IExposable
{
	public string label = string.Empty;

	public List<string> genes = new List<string>();

	public void ExposeData()
	{
		string? loadedLabel = label;
		Scribe_Values.Look(ref loadedLabel, "label");
		label = loadedLabel ?? string.Empty;

		List<string>? loadedGenes = genes;
		Scribe_Collections.Look(ref loadedGenes, "genes", LookMode.Value);
		genes = loadedGenes ?? new List<string>();
		genes.RemoveAll(string.IsNullOrEmpty);
	}
}