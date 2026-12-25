using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 装配器窗口级“沙盒模式”会话：持有仅供界面使用的伪单基因基因包缓存、沙盒选择、进入前快照，
/// 以及按原版规则从沙盒选择计算的生统数值与抑制分组。
/// 会话随 <see cref="AssemblerUIState"/> 生命周期存在，不写设置、不持久化、不进入装配链路。
/// </summary>
internal sealed class SandboxSession
{
	private const int LogKeyEnterFailed = 0x4A1B5301;

	private const int LogKeyExitFailed = 0x4A1B5302;

	private const int LogKeyAutoSelectFailed = 0x4A1B5307;

	private const int LogKeyBuildPackFailed = 0x4A1B5303;

	private const int LogKeySelectionFailed = 0x4A1B5305;

	private const int LogKeyDerivedFailed = 0x4A1B5306;

	/// <summary>是否处于沙盒模式（由 Enter / Exit 切换）。</summary>
	public bool Active;

	/// <summary>
	/// 遍历当前 DefDatabase 全部 GeneDef（含 Melanin），并按原版 GeneUtility.GenesInOrder 相同规则排序
	/// （类别优先级降序 → 类别名 → 类别内顺序）后构造的伪单基因基因包，仅用于视图与选择。
	/// </summary>
	public readonly List<Genepack> AllPacks = new();

	private readonly Dictionary<Genepack, string> packLabels = new();

	private readonly Dictionary<GeneDef, Genepack> packsByGene = new();

	private readonly Dictionary<Genepack, GeneDef> genesByPack = new();

	private readonly Dictionary<Genepack, int> orderByPack = new();

	/// <summary>沙盒当前选择（每个基因至多一次，保序）。</summary>
	public readonly List<Genepack> SelectedPacks = new();

	private readonly List<GeneDef> selectedGenes = new();

	private readonly HashSet<Genepack> selectedSet = new();

	private bool packsBuilt;

	private readonly List<GeneLeftChosenGroup> leftChosenGroups = new();

	private bool derivedDirty = true;

	private int gcx;

	private int met;

	private int arc;

	/// <summary>与 SelectedPacks 同步的基因列表（只读视图，避免每帧分配）。</summary>
	public IReadOnlyList<GeneDef> SelectedGenes => selectedGenes;

	/// <summary>按原版 OnGenesChanged 规则计算的沙盒生统数值。</summary>
	public int Complexity
	{
		get
		{
			EnsureDerived();
			return gcx;
		}
	}

	public int Metabolism
	{
		get
		{
			EnsureDerived();
			return met;
		}
	}

	public int Archites
	{
		get
		{
			EnsureDerived();
			return arc;
		}
	}

	/// <summary>按原版 leftChosenGroups 规则计算的沙盒抑制分组（用于 tooltip）。</summary>
	public List<GeneLeftChosenGroup> LeftChosenGroups
	{
		get
		{
			EnsureDerived();
			return leftChosenGroups;
		}
	}

	public static SandboxSession? GetActive(Dialog_CreateXenogerm dialog)
	{
		return AssemblerUIState.Peek(dialog)?.ActiveSandbox;
	}

	public bool TryGetPack(GeneDef? gene, out Genepack pack)
	{
		if (gene != null && packsByGene.TryGetValue(gene, out Genepack? found))
		{
			pack = found;
			return true;
		}
		pack = null!;
		return false;
	}

	public bool ContainsGene(GeneDef? gene)
	{
		return gene != null && packsByGene.ContainsKey(gene);
	}

	public bool IsPseudoPack(Genepack? pack)
	{
		return pack != null && genesByPack.ContainsKey(pack);
	}

	/// <summary>取伪包构建时保存的显示标签（首字母大写），用于避开 Genepack.Label 的逐次解析开销。</summary>
	public bool TryGetPackLabel(Genepack? pack, out string label)
	{
		if (pack != null && packLabels.TryGetValue(pack, out string? found))
		{
			label = found;
			return true;
		}
		label = string.Empty;
		return false;
	}

	public int IndexOfPack(Genepack? pack)
	{
		return pack != null && orderByPack.TryGetValue(pack, out int index) ? index : -1;
	}

	public bool IsSelected(Genepack? pack)
	{
		return pack != null && selectedSet.Contains(pack);
	}

	/// <summary>
	/// 进入沙盒：直接启用本窗口的沙盒会话；首次进入时构建伪包缓存，之后沿用上次保留的沙盒已选集合。
	/// 普通模式的 dialog.selectedGenepacks 保持原样，不继承也不清空。
	/// </summary>
	/// <returns>是否成功进入沙盒；已在沙盒中或发生异常时返回 false。</returns>
	public static bool Enter(AssemblerUIState state)
	{
		if (state.ActiveSandbox != null)
		{
			return false;
		}
		SandboxSession session = state.Sandbox ?? new SandboxSession();
		try
		{
			session.EnsureBuilt();
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 进入沙盒失败：\n" + ex, LogKeyEnterFailed);
			return false;
		}
		state.Sandbox = session;
		session.derivedDirty = true;
		session.Active = true;
		state.LibraryScroll = UnityEngine.Vector2.zero;
		state.Cache.Invalidate();
		state.MarkViewDirty();
		return true;
	}

	/// <summary>
	/// 退出沙盒：只停用会话并保留沙盒已选集合，供下次进入时还原；
	/// 普通模式已选集合在沙盒期间未被改动，这里仅刷新原版派生字段（不触发自动随机取名）。
	/// </summary>
	/// <returns>刷新是否成功；异常时返回 false（普通模式选择保持不变）。</returns>
	public static bool Exit(Dialog_CreateXenogerm dialog, AssemblerUIState? state)
	{
		SandboxSession? session = state?.Sandbox;
		if (session == null || !session.Active)
		{
			return true;
		}
		bool ok = true;
		try
		{
			GeneAssemblerDialogAccess.OnGenesChanged(dialog);
		}
		catch (Exception ex)
		{
			ok = false;
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 退出沙盒失败：\n" + ex, LogKeyExitFailed);
		}
		session.Active = false;
		if (state != null)
		{
			state.LibraryScroll = UnityEngine.Vector2.zero;
			state.Cache.Invalidate();
			state.MarkViewDirty();
		}
		return ok;
	}

	private void EnsureBuilt()
	{
		if (packsBuilt)
		{
			return;
		}
		List<GeneDef>? genes;
		try
		{
			genes = DefDatabase<GeneDef>.AllDefsListForReading;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取基因列表失败，沙盒基因库为空：\n" + ex, LogKeyBuildPackFailed);
			return;
		}
		if (genes == null)
		{
			return;
		}
		// 复制后再排序，避免修改 DefDatabase 的共享列表；排序规则与原版 GeneUtility.GenesInOrder 一致。
		List<GeneDef> sortedGenes = new List<GeneDef>(genes);
		sortedGenes.Sort(CompareGenesForSandbox);
		HashSet<GeneDef> seen = new();
		for (int i = 0; i < sortedGenes.Count; i++)
		{
			GeneDef? gene = sortedGenes[i];
			if (gene == null || !seen.Add(gene))
			{
				continue;
			}
			// BS-05：BS 占位 / 隐藏扩展基因，以及不可生成、权重为 0 的系统 / 动态生成基因不进沙盒库。
			// WVC：hideXaGGenes 开启时，WVC 主包基因同样不进沙盒库。
			// AG-01：VEF GeneExtension.hideGene 标记的隐藏基因（含 AG 运行时生成的 AnimalSummon 基因）不进沙盒库。
			if (BsCompat.ShouldHideInPicker(gene) || WvcCompat.ShouldHideInPicker(gene) || AgCompat.ShouldHideInPicker(gene))
			{
				continue;
			}
			try
			{
				// 不使用 ThingMaker.MakeThing：避免 Genepack.PostMake 触发随机基因集生成与随机数消耗。
				Genepack pack = new Genepack
				{
					def = ThingDefOf.Genepack
				};
				// BS-01：不依赖 Genepack.Initialize——BS 的 Initialize 前缀会把全 BS_DO_NOT 列表换成全库随机基因。
				// 直接按原版 Initialize 的语义（new GeneSet + AddGene）装入所选基因；反射失败时回退到 Initialize。
				if (!TryAttachSandboxGeneSet(pack, gene))
				{
					pack.Initialize(new List<GeneDef> { gene });
				}
				string geneLabel = gene.LabelCap.ToString();
				pack.GeneSet.SetNameDirect(geneLabel);
				int index = AllPacks.Count;
				AllPacks.Add(pack);
				packsByGene[gene] = pack;
				genesByPack[pack] = gene;
				packLabels[pack] = geneLabel.CapitalizeFirst();
				orderByPack[pack] = index;
			}
			catch (Exception ex)
			{
				// 个别模组 GeneDef 异常时跳过该基因，保证其余卡片可用。
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 构造沙盒基因包失败 (" + gene.defName + ")：\n" + ex, StableHash(gene.defName) ^ 0x4A1B53F0);
			}
		}
		// 全部构建成功后才标记完成；首次读取失败时保留重试机会。
		packsBuilt = true;
	}

	private static int CompareGenesForSandbox(GeneDef? a, GeneDef? b)
	{
		float priorityA = a?.displayCategory?.displayPriorityInXenotype ?? 0f;
		float priorityB = b?.displayCategory?.displayPriorityInXenotype ?? 0f;
		int cmp = priorityB.CompareTo(priorityA);
		if (cmp != 0)
		{
			return cmp;
		}
		cmp = Comparer<string>.Default.Compare(a?.displayCategory?.label, b?.displayCategory?.label);
		if (cmp != 0)
		{
			return cmp;
		}
		return (a?.displayOrderInCategory ?? 0).CompareTo(b?.displayOrderInCategory ?? 0);
	}

	private static FieldInfo? geneSetField;

	private static bool geneSetFieldResolved;

	/// <summary>
	/// 按原版 Genepack.Initialize 的语义直接构造 GeneSet 并装入所选基因（绕过 BS 对 Initialize 的随机化补丁）。
	/// 反射读取基类受保护字段 geneSet；失败返回 false，由调用方回退到原版 Initialize。
	/// </summary>
	private static bool TryAttachSandboxGeneSet(Genepack pack, GeneDef gene)
	{
		try
		{
			if (!geneSetFieldResolved)
			{
				geneSetField = typeof(GeneSetHolderBase).GetField("geneSet",
					BindingFlags.NonPublic | BindingFlags.Instance);
				// 仅在解析到字段后才标记 resolved；取不到时不永久缓存 null，下次 attach 重试。
				geneSetFieldResolved = geneSetField != null;
			}
			if (geneSetField == null)
			{
				return false;
			}
			GeneSet set = new GeneSet();
			set.AddGene(gene);
			geneSetField.SetValue(pack, set);
			return true;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 直接构造沙盒基因集失败（" + gene.defName + "），回退 Initialize：\n" + ex, 0x4A1B5304);
			return false;
		}
	}

	private static int StableHash(string? text)
	{
		int hash = 23;
		if (text != null)
		{
			for (int i = 0; i < text.Length; i++)
			{
				hash = hash * 31 + text[i];
			}
		}
		return hash;
	}

	private void AddSelectedInternal(Genepack pack)
	{
		if (pack != null && selectedSet.Add(pack))
		{
			SelectedPacks.Add(pack);
			if (genesByPack.TryGetValue(pack, out GeneDef? gene))
			{
				selectedGenes.Add(gene);
			}
		}
	}

	private bool RemoveSelectedInternal(Genepack pack)
	{
		if (pack != null && selectedSet.Remove(pack))
		{
			SelectedPacks.Remove(pack);
			if (genesByPack.TryGetValue(pack, out GeneDef? gene))
			{
				selectedGenes.Remove(gene);
			}
			return true;
		}
		return false;
	}

	private void ClearSelectedInternal()
	{
		SelectedPacks.Clear();
		selectedGenes.Clear();
		selectedSet.Clear();
	}

	private void NotifySelectionChanged(Dialog_CreateXenogerm dialog, AssemblerUIState state)
	{
		derivedDirty = true;
		state.Cache.Invalidate();
		state.MarkViewDirty();
	}

	/// <summary>切换沙盒选择（左键点击卡片）。不自动随机取名。</summary>
	public static void ToggleSelected(Dialog_CreateXenogerm dialog, AssemblerUIState state, Genepack pack)
	{
		try
		{
			SandboxSession? session = state.ActiveSandbox;
			if (session == null || pack == null)
			{
				return;
			}
			if (!session.RemoveSelectedInternal(pack))
			{
				session.AddSelectedInternal(pack);
			}
			session.NotifySelectionChanged(dialog, state);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 沙盒切换选择失败：\n" + ex, LogKeySelectionFailed);
		}
	}

	public static void RemoveSelected(Dialog_CreateXenogerm dialog, AssemblerUIState state, Genepack? pack)
	{
		try
		{
			SandboxSession? session = state.ActiveSandbox;
			if (session != null && session.RemoveSelectedInternal(pack!))
			{
				session.NotifySelectionChanged(dialog, state);
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 沙盒移除选择失败：\n" + ex, LogKeySelectionFailed + 1);
		}
	}

	public static void ClearSelection(Dialog_CreateXenogerm dialog, AssemblerUIState state)
	{
		try
		{
			SandboxSession? session = state.ActiveSandbox;
			if (session == null || session.SelectedPacks.Count == 0)
			{
				return;
			}
			session.ClearSelectedInternal();
			session.NotifySelectionChanged(dialog, state);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 沙盒清空选择失败：\n" + ex, LogKeySelectionFailed + 2);
		}
	}

	/// <summary>用给定基因序列替换沙盒选择（模板载入使用），无法在沙盒基因库中找到的基因跳过。</summary>
	public static void ReplaceSelection(Dialog_CreateXenogerm dialog, AssemblerUIState state, IReadOnlyList<GeneDef>? genes)
	{
		try
		{
			SandboxSession? session = state.ActiveSandbox;
			if (session == null)
			{
				return;
			}
			session.ClearSelectedInternal();
			if (genes != null)
			{
				HashSet<GeneDef> seen = new();
				for (int i = 0; i < genes.Count; i++)
				{
					GeneDef? gene = genes[i];
					if (gene != null && seen.Add(gene) && session.TryGetPack(gene, out Genepack pack))
					{
						session.AddSelectedInternal(pack);
					}
				}
			}
			session.NotifySelectionChanged(dialog, state);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 沙盒载入模板选择失败：\n" + ex, LogKeySelectionFailed + 3);
		}
	}

	/// <summary>把给定基因追加到沙盒选择（已选或沙盒基因库中不存在的基因跳过），返回实际新增数量。</summary>
	public static int AppendSelection(Dialog_CreateXenogerm dialog, AssemblerUIState state, IReadOnlyList<GeneDef>? genes)
	{
		int added = 0;
		try
		{
			SandboxSession? session = state.ActiveSandbox;
			if (session == null || genes == null)
			{
				return 0;
			}
			for (int i = 0; i < genes.Count; i++)
			{
				GeneDef? gene = genes[i];
				if (gene != null && session.TryGetPack(gene, out Genepack pack) && !session.IsSelected(pack))
				{
					session.AddSelectedInternal(pack);
					added++;
				}
			}
			if (added > 0)
			{
				session.NotifySelectionChanged(dialog, state);
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 沙盒追加选择失败：\n" + ex, LogKeySelectionFailed + 4);
		}
		return added;
	}

	/// <summary>沙盒保存模板：按沙盒选中项构造基因组列表（每个选中伪包一个基因组，名称取首个基因名；空包跳过）。</summary>
	public static List<GeneSet> BuildTemplateGeneSets(SandboxSession session)
	{
		List<GeneSet> result = new List<GeneSet>();
		for (int i = 0; i < session.SelectedPacks.Count; i++)
		{
			Genepack? pack = session.SelectedPacks[i];
			List<GeneDef>? genes = pack?.GeneSet?.GenesListForReading;
			if (genes == null || genes.Count == 0)
			{
				continue;
			}
			GeneSet set = new GeneSet();
			GeneDef? firstGene = null;
			for (int j = 0; j < genes.Count; j++)
			{
				GeneDef? gene = genes[j];
				if (gene != null)
				{
					set.AddGene(gene);
					firstGene ??= gene;
				}
			}
			if (set.Empty || firstGene == null)
			{
				continue;
			}
			set.SetNameDirect(firstGene.LabelCap.ToString());
			result.Add(set);
		}
		return result;
	}

	private void EnsureDerived()
	{
		if (!derivedDirty)
		{
			return;
		}
		try
		{
			RecomputeLeftChosenGroups();
			PreviewGeneRules.GetGeneListBiostats(selectedGenes, out int complexity, out int metabolism, out int archites);
			// 全部计算成功后才一次性写回，避免把新旧口径混在一起。
			gcx = complexity;
			met = metabolism;
			arc = archites;
			derivedDirty = false;
		}
		catch (Exception ex)
		{
			// 计算失败时不保留与当前选择不一致的陈旧衍生数据：清空分组并归零生统，停止重试直到选择再次变化。
			leftChosenGroups.Clear();
			gcx = 0;
			met = 0;
			arc = 0;
			derivedDirty = false;
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 沙盒派生数值计算失败，本次按零值展示：\n" + ex, LogKeyDerivedFailed);
		}
	}

	/// <summary>按原版 GeneCreationDialogBase.OnGenesChanged 的冲突分组规则计算 leftChosenGroups（跳过随机冲突组）。</summary>
	private void RecomputeLeftChosenGroups()
	{
		leftChosenGroups.Clear();
		for (int k = 0; k < selectedGenes.Count; k++)
		{
			GeneDef left = selectedGenes[k];
			if (PreviewGeneRules.IsRandomChosen(left))
			{
				continue;
			}
			for (int l = k + 1; l < selectedGenes.Count; l++)
			{
				GeneDef right = selectedGenes[l];
				if (PreviewGeneRules.IsRandomChosen(right) || !PreviewGeneRules.ConflictsWith(left, right))
				{
					continue;
				}
				// 胜者口径与 FillNonOverriddenGenes 一致：走 PreviewGeneRules.Overrides（含 WVC 反向覆盖翻转），
				// 不再按沙盒本地加载顺序裸比 OrderIndex；沙盒基因组按异种基因处理（与原版 OnGenesChanged 一致）。
				bool leftWins = PreviewGeneRules.Overrides(left, right, isXenogene: true, otherIsXenogene: true);
				GeneDef leftMost = leftWins ? left : right;
				GeneDef rightMost = leftWins ? right : left;
				GeneLeftChosenGroup? leftGroup = FindGroup(leftMost);
				GeneLeftChosenGroup? rightGroup = FindGroup(rightMost);
				if (leftGroup == null)
				{
					leftGroup = new GeneLeftChosenGroup(leftMost);
					leftChosenGroups.Add(leftGroup);
				}
				if (rightGroup != null)
				{
					for (int i = 0; i < rightGroup.overriddenGenes.Count; i++)
					{
						GeneDef overridden = rightGroup.overriddenGenes[i];
						if (!leftGroup.overriddenGenes.Contains(overridden))
						{
							leftGroup.overriddenGenes.Add(overridden);
						}
					}
					leftChosenGroups.Remove(rightGroup);
				}
				if (!leftGroup.overriddenGenes.Contains(rightMost))
				{
					leftGroup.overriddenGenes.Add(rightMost);
				}
			}
		}
		for (int i = 0; i < leftChosenGroups.Count; i++)
		{
			GeneLeftChosenGroup group = leftChosenGroups[i];
			group.overriddenGenes.SortBy(x => selectedGenes.IndexOf(x));
		}
	}

	private GeneLeftChosenGroup? FindGroup(GeneDef leftChosen)
	{
		for (int i = 0; i < leftChosenGroups.Count; i++)
		{
			if (leftChosenGroups[i].leftChosen == leftChosen)
			{
				return leftChosenGroups[i];
			}
		}
		return null;
	}

	/// <summary>
	/// 沙盒“自动选择”：按当前真实基因库对沙盒基因执行贪心覆盖，结果写回普通模式已选并退出沙盒。
	/// 不触发自动随机取名；沙盒已选保留，供再次进入沙盒时还原。
	/// </summary>
	/// <returns>是否完成转换并退出沙盒；沙盒未激活、沙盒选择为空或转换异常时返回 false（保持当前状态）。</returns>
	public static bool AutoSelectAndExit(Dialog_CreateXenogerm dialog, AssemblerUIState? state)
	{
		SandboxSession? session = state?.Sandbox;
		if (session == null || !session.Active || session.selectedGenes.Count == 0)
		{
			return false;
		}
		try
		{
			HashSet<string> required = new(StringComparer.Ordinal);
			for (int i = 0; i < session.selectedGenes.Count; i++)
			{
				GeneDef? gene = session.selectedGenes[i];
				if (gene != null)
				{
					required.Add(gene.defName);
				}
			}
			List<CachedPackGenes> libraryPacks = TemplateMatching.BuildPackGeneSets(GeneAssemblerDialogAccess.GetLibrary(dialog));
			TemplateCoverage coverage = TemplateMatching.MatchLooseCore(required, libraryPacks);
			List<Genepack> picked = new();
			for (int i = 0; i < coverage.SelectedPacks.Count; i++)
			{
				Genepack? pack = coverage.SelectedPacks[i];
				if (pack != null && !pack.Destroyed)
				{
					picked.Add(pack);
				}
			}
			List<Genepack> selected = GeneAssemblerDialogAccess.GetSelected(dialog);
			selected.Clear();
			selected.AddRange(picked);
			// 只刷新原版派生字段（gcx/met/arc、leftChosenGroups、覆盖列表），不触发随机取名。
			GeneAssemblerDialogAccess.OnGenesChanged(dialog);
			session.Active = false;
			if (state != null)
			{
				state.LibraryScroll = UnityEngine.Vector2.zero;
				state.Cache.Invalidate();
				state.MarkViewDirty();
			}
			ReportAutoSelectResult(coverage, picked.Count);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 沙盒自动选择失败：\n" + ex, LogKeyAutoSelectFailed);
			return false;
		}
		return true;
	}

	private static void ReportAutoSelectResult(TemplateCoverage coverage, int selectedCount)
	{
		List<string> missingLabels = new();
		foreach (string defName in coverage.Required)
		{
			if (!coverage.Covered.Contains(defName))
			{
				missingLabels.Add(TemplateLibrary.FormatGeneName(defName));
			}
		}
		if (missingLabels.Count > 0)
		{
			missingLabels.Sort(StringComparer.OrdinalIgnoreCase);
			string text = "Asq_Sandbox_AutoSelectMissingGenes".Translate(selectedCount, missingLabels.ToCommaList()).ToString();
			Messages.Message(text, MessageTypeDefOf.CautionInput, historical: false);
		}
		else
		{
			Messages.Message("Asq_Sandbox_AutoSelectSelected".Translate(selectedCount), MessageTypeDefOf.NeutralEvent, historical: false);
		}
	}

	/// <summary>窗口关闭时丢弃会话与沙盒草稿。</summary>
	public void DeactivateForClose()
	{
		Deactivate();
	}

	private void Deactivate()
	{
		Active = false;
		packsBuilt = false;
		AllPacks.Clear();
		packLabels.Clear();
		packsByGene.Clear();
		genesByPack.Clear();
		orderByPack.Clear();
		SelectedPacks.Clear();
		selectedGenes.Clear();
		selectedSet.Clear();
		leftChosenGroups.Clear();
		derivedDirty = true;
	}
}