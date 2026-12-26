using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 每个 Game 一份的 mod 级状态 / 缓存宿主：上次预览目标的 thingIDNumber（跨根窗口记忆）
/// 与按人物 / 内容指纹的单槽缓存，原先散落在各 UI 类的静态缓存字段集中到这里。
/// 跨窗口共享的预览目标人物不在这里：它随装配器根窗口的 <c>AssemblerUIState</c> 存活、随窗口关闭释放。
/// RimWorld 新游戏 / 读档时会创建全新的 Game，并由 <c>Game.FillComponents</c> 自动实例化本组件；
/// 本组件不保存任何 Pawn / Map 等游戏实例引用：人物与地图都只以 ID / 指纹等值类型标识（thingIDNumber、Map.uniqueID、内容哈希），
/// 因此不存在旧存档对象滞留或地图 Dispose 后引用悬挂的问题，也不需要静态清理器或地图移除补丁来释放引用。
/// 仅剩与进程 / Def 绑定、无法随 Game 丢弃的静态缓存（待植入上下文、基因顺序索引、失败基因类型缓存）
/// 在换局 / 读图时统一清理。
/// </summary>
internal sealed class GeneAssemblerPreviewGameComponent : GameComponent
{
	/// <summary>当前 Game 上的组件实例；主菜单等没有 Game 的阶段为 null。</summary>
	public static GeneAssemblerPreviewGameComponent? Instance
	{
		get
		{
			Game? game = Verse.Current.Game;
			return game?.GetComponent<GeneAssemblerPreviewGameComponent>();
		}
	}

	/// <summary>
	/// 上一次在装配器中选择的预览目标（同一局内跨根窗口关闭/重新打开记忆）。
	/// 只存 thingIDNumber，不存 Pawn 引用；使用时到当前地图的已生成候选里按 ID 找回并重新校验。
	/// </summary>
	public int LastOpenedPawnId = -1;

	/// <summary>基因提取器浮动菜单提示的按内容指纹 memo 与当帧文本 memo。</summary>
	public readonly ExtractorTooltipCacheState ExtractorTooltipCache = new();

	public GeneAssemblerPreviewGameComponent(Game game)
	{
	}

	public override void FinalizeInit()
	{
		ClearProcessCaches();
	}

	public override void ExposeData()
	{
		// 存档前先结束并还原可能仍在进行的外形调试直写会话，避免把测试改动写入存档。
		if (Scribe.mode == LoadSaveMode.Saving)
		{
			PreviewAppearanceDebugSession.CloseActiveOnGameReset();
		}
	}

	public override void GameComponentTick()
	{
		PreviewAppearanceDebugSession.GameTick();
	}

	public override void LoadedGame()
	{
		ClearProcessCaches();
	}

	public override void StartedNewGame()
	{
		ClearProcessCaches();
	}

	/// <summary>
	/// 清掉无法随 Game 丢弃的进程级静态缓存；本组件上的字段随新 Game 新建、随旧 Game 丢弃，不需要也不应该在这里清。
	/// </summary>
	public static void ClearProcessCaches()
	{
		PreviewAppearanceDebugSession.CloseActiveOnGameReset();
		PendingImplantContext.Clear();
		AsqGeneAssemblerPreviewSettings.InvalidateFavoriteGeneCache();
		GeneAssemblerDrawUtil.ClearCaches();
		PreviewGeneRules.ClearCaches();
		PreviewAppearanceResolver.ClearCaches();
		AssemblerSearch.ClearCaches();
		MockGeneTracker.ClearCaches();
		HarCompat.ClearCaches();
		BsCompat.ClearCaches();
		WvcCompat.ClearCaches();
		AgCompat.ClearCaches();
		FaCompat.ClearCaches();
	}

	/// <summary>
	/// 基因提取器浮动菜单提示的单槽缓存。交互只发生在当前显示的地图上，缓存不保存地图身份：
	/// 指纹里混入 <see cref="Map.uniqueID"/> 与所有基因库内容，切图 / 搬运 / 装卸基因包都会让指纹变化，缓存自然失效。
	/// </summary>
	internal sealed class ExtractorTooltipCacheState
	{
		// 基因库中存在的单基因 GeneDef 集合，按指纹校验。
		public HashSet<GeneDef>? Singles;

		public int Signature;

		// 同帧内 BuildText 与 SingleGeneDefsInGeneBanksOnly 共用一次基因库扫描。
		public int SignatureFrame = -1;

		public int SignatureValue;

		// 同帧内多个浮动菜单项 / 多次 OnGUI 命中同一 pawn 时复用已构建的提示文本（按 thingIDNumber 识别，不保存 Pawn 引用）。
		public int TextFrame = -1;

		public int TextPawnId = -1;

		public int TextSignature;

		public string? TextCache;

		public void Clear()
		{
			Singles = null;
			Signature = 0;
			SignatureFrame = -1;
			SignatureValue = 0;
			TextFrame = -1;
			TextPawnId = -1;
			TextSignature = 0;
			TextCache = null;
		}
	}
}