using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 两个面板共用的基因包选择操作（清空选择、移除冗余、右键菜单）。
/// </summary>
internal static class AssemblerSelectionUtil
{
	internal static void ClearSelection(Dialog_CreateXenogerm dialog)
	{
		AssemblerUIState? uiState = AssemblerUIState.Peek(dialog);
		SandboxSession? sandbox = uiState?.ActiveSandbox;
		if (sandbox != null)
		{
			if (sandbox.SelectedPacks.Count == 0)
			{
				return;
			}
			SandboxSession.ClearSelection(dialog, uiState!);
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
			return;
		}
		List<Genepack> selected = GeneAssemblerDialogAccess.GetSelected(dialog);
		if (selected.Count == 0)
		{
			return;
		}
		selected.Clear();
		GeneAssemblerDialogAccess.NotifySelectionChanged(dialog);
		SoundDefOf.Tick_Low.PlayOneShotOnCamera();
	}

	/// <summary>预览面板迷你基因组块左键：沙盒下从沙盒选择移除，否则走原版已选移除。</summary>
	internal static void RemoveSelectedInPreview(Dialog_CreateXenogerm dialog, Genepack pack)
	{
		AssemblerUIState? uiState = AssemblerUIState.Peek(dialog);
		SandboxSession? sandbox = uiState?.ActiveSandbox;
		if (sandbox != null)
		{
			if (uiState != null)
			{
				SandboxSession.RemoveSelected(dialog, uiState, pack);
			}
			return;
		}
		GeneAssemblerDialogAccess.RemoveSelected(dialog, pack);
	}

	internal static void RemoveRedundantSelected(Dialog_CreateXenogerm dialog, SelectionSummary selection)
	{
		if (AssemblerUIState.Peek(dialog)?.ActiveSandbox != null)
		{
			// 沙盒选择每个基因至多一次，不存在冗余副本。
			return;
		}
		List<Genepack> selected = GeneAssemblerDialogAccess.GetSelected(dialog);
		int before = selected.Count;
		selected.RemoveAll(p => selection.RedundantPacks.Contains(p));
		if (selected.Count != before)
		{
			GeneAssemblerDialogAccess.NotifySelectionChanged(dialog);
			SoundDefOf.Tick_Low.PlayOneShotOnCamera();
		}
	}

	/// <summary>
	/// 基因组右键菜单：可分别查看基因组信息、查看基因组内任意基因的信息，以及从基因库取出。
	/// hoveredGene 为右键命中的具体基因卡（没有命中则为 null），命中时额外提供该基因的直达入口。
	/// </summary>
	internal static void ShowEjectMenu(Dialog_CreateXenogerm dialog, Genepack pack, GeneDef? hoveredGene = null)
	{
		List<FloatMenuOption> options = new();
		List<GeneDef> packGenes = pack.GeneSet?.GenesListForReading ?? new List<GeneDef>();
		SandboxSession? sandbox = SandboxSession.GetActive(dialog);
		if (sandbox != null && sandbox.IsPseudoPack(pack))
		{
			// 沙盒伪包不是真实物品：不提供“查看基因组信息”（会构造 Thing 信息卡）与“从基因库弹出”，只保留查看基因。
			GeneDef? sandboxGene = hoveredGene ?? (packGenes.Count == 1 ? packGenes[0] : null);
			if (sandboxGene != null)
			{
				options.Add(new FloatMenuOption("Asq_ViewGeneInfo".Translate(sandboxGene.LabelCap), () => OpenInfoCard(sandboxGene)));
			}
			else
			{
				for (int i = 0; i < packGenes.Count; i++)
				{
					GeneDef? gene = packGenes[i];
					if (gene != null)
					{
						options.Add(new FloatMenuOption("Asq_ViewGeneInfo".Translate(gene.LabelCap), () => OpenInfoCard(gene)));
					}
				}
			}
			if (options.Count > 0)
			{
				AddFavoritePackOptions(options, dialog, packGenes, sandboxGene);
				AddPackSuppressSearchOptions(options, dialog, packGenes, sandboxGene);
				Find.WindowStack.Add(new FloatMenu(options));
			}
			return;
		}
		if (hoveredGene != null)
		{
			options.Add(new FloatMenuOption("Asq_ViewGeneInfo".Translate(hoveredGene.LabelCap), () => OpenInfoCard(hoveredGene)));
		}
		if (packGenes.Count == 1 && packGenes[0] != null && hoveredGene == null)
		{
			options.Add(new FloatMenuOption("Asq_ViewGeneInfo".Translate(packGenes[0].LabelCap), () => OpenInfoCard(packGenes[0])));
		}
		else if (packGenes.Count > 1)
		{
			options.Add(new FloatMenuOption("Asq_ViewGenesInPack".Translate(), () =>
			{
				List<FloatMenuOption> geneOptions = new();
				for (int i = 0; i < packGenes.Count; i++)
				{
					GeneDef? gene = packGenes[i];
					if (gene != null)
					{
						geneOptions.Add(new FloatMenuOption(gene.LabelCap.ToString(), () => OpenInfoCard(gene)));
					}
				}
				if (geneOptions.Count > 0)
				{
					Find.WindowStack.Add(new FloatMenu(geneOptions));
				}
			}));
		}
		AddFavoritePackOptions(options, dialog, packGenes, hoveredGene);
		AddPackSuppressSearchOptions(options, dialog, packGenes, hoveredGene);
		// Gene Data Center 兼容：数据库数据包不是实体基因包，不能“查看基因组信息”，也不能从基因库取出
		// （GDC 的 GetGeneBankHoldingPack 后置补丁会拒绝并弹出“Gene data cannot be turned back into a genepack.”提示）。
		// 对数据包直接跳过这两项，避免选中后右键触发无意义的拒绝消息。
		bool isGdcDataPack = GdcCompat.IsDataPack(pack);
		if (!isGdcDataPack)
		{
			options.Add(new FloatMenuOption("Asq_ViewGenepackInfo".Translate(), () => OpenInfoCard(pack)));
			Building_GeneAssembler? assembler = GeneAssemblerDialogAccess.GetAssembler(dialog);
			CompGenepackContainer? bank = assembler?.GetGeneBankHoldingPack(pack);
			if (bank?.parent != null)
			{
				options.Add(new FloatMenuOption("EjectGenepackFromGeneBank".Translate(), () =>
				{
					Thing parent = bank.parent;
					Map? map = parent.Map;
					if (map == null)
					{
						Messages.Message("Asq_EjectNoMap".Translate(), MessageTypeDefOf.RejectInput, false);
						return;
					}
					IntVec3 dropPos = parent.def.hasInteractionCell ? parent.InteractionCell : parent.Position;
					ThingOwner? directlyHeld = bank.GetDirectlyHeldThings();
					bool dropped = directlyHeld != null
						&& directlyHeld.TryDrop(pack, dropPos, map, ThingPlaceMode.Near, out Thing _, null, null, true);
					if (dropped)
					{
						GeneAssemblerDialogAccess.RefreshGenepackLists(dialog);
						SoundDefOf.Tick_High.PlayOneShotOnCamera();
					}
					else
					{
						Messages.Message("Asq_EjectFailed".Translate(), MessageTypeDefOf.RejectInput, false);
					}
				}));
			}
		}
		if (options.Count > 0)
		{
			Find.WindowStack.Add(new FloatMenu(options));
		}
	}

	/// <summary>
	/// 基因组右键菜单中的收藏项：右键命中具体基因卡或单基因包时直接切换该基因的收藏状态；
	/// 多基因组未命中具体基因卡时给“选择基因”子菜单。
	/// </summary>
	private static void AddFavoritePackOptions(List<FloatMenuOption> options, Dialog_CreateXenogerm? dialog, List<GeneDef> packGenes, GeneDef? hoveredGene)
	{
		GeneDef? direct = hoveredGene ?? (packGenes.Count == 1 ? packGenes[0] : null);
		if (direct != null)
		{
			AddFavoriteGeneOption(options, dialog, direct);
			return;
		}
		if (packGenes.Count <= 1)
		{
			return;
		}
		bool anyFavoritable = false;
		for (int i = 0; i < packGenes.Count; i++)
		{
			GeneDef? gene = packGenes[i];
			if (gene != null && !gene.defName.NullOrEmpty())
			{
				anyFavoritable = true;
				break;
			}
		}
		if (!anyFavoritable)
		{
			return;
		}
		options.Add(new FloatMenuOption("Asq_Favorite_PackGene".Translate(), () =>
		{
			List<FloatMenuOption> geneOptions = new();
			for (int i = 0; i < packGenes.Count; i++)
			{
				GeneDef? gene = packGenes[i];
				if (gene != null && !gene.defName.NullOrEmpty())
				{
					AddFavoriteGeneOption(geneOptions, dialog, gene);
				}
			}
			if (geneOptions.Count > 0)
			{
				Find.WindowStack.Add(new FloatMenu(geneOptions));
			}
		}));
	}

	private static void AddFavoriteGeneOption(List<FloatMenuOption> options, Dialog_CreateXenogerm? dialog, GeneDef gene)
	{
		if (gene.defName.NullOrEmpty())
		{
			return;
		}
		bool favorite = AsqGeneAssemblerPreviewSettings.IsGeneFavorite(gene);
		string label = (favorite ? "Asq_Favorite_Remove" : "Asq_Favorite_Add").Translate(gene.LabelCap);
		options.Add(new FloatMenuOption(label, () => ToggleFavoriteGene(dialog, gene)));
	}

	private static void ToggleFavoriteGene(Dialog_CreateXenogerm? dialog, GeneDef gene)
	{
		bool nowFavorite = AsqGeneAssemblerPreviewSettings.ToggleGeneFavorite(gene);
		// 收藏属于跨存档数据，立即落盘，避免在非装配器预览窗口关闭后仍未写入。
		AsqGeneAssemblerPreviewSettings.Flush();
		(nowFavorite ? SoundDefOf.Checkbox_TurnedOn : SoundDefOf.Checkbox_TurnedOff).PlayOneShotOnCamera();
		if (dialog == null)
		{
			return;
		}
		AssemblerUIState? state = AssemblerUIState.Peek(dialog);
		if (state == null)
		{
			return;
		}
		state.MarkViewDirty();
		if (state.FavoritesOnly)
		{
			state.LibraryScroll = Vector2.zero;
		}
	}

	/// <summary>
	/// 基因组右键菜单中的抑制模式搜索项：右键命中具体基因卡或单基因包时直接给该基因的入口；
	/// 多基因组未命中具体基因卡时给“选择基因”子菜单。
	/// </summary>
	private static void AddPackSuppressSearchOptions(List<FloatMenuOption> options, Dialog_CreateXenogerm dialog, List<GeneDef> packGenes, GeneDef? hoveredGene)
	{
		GeneDef? direct = hoveredGene ?? (packGenes.Count == 1 ? packGenes[0] : null);
		if (direct != null)
		{
			if (!direct.label.NullOrEmpty())
			{
				GeneDef gene = direct;
				options.Add(new FloatMenuOption("Asq_SearchSuppressorsOfGene".Translate(gene.LabelCap), () => FillSuppressionSearch(dialog, gene)));
			}
			return;
		}
		if (packGenes.Count <= 1)
		{
			return;
		}
		bool anySearchable = false;
		for (int i = 0; i < packGenes.Count; i++)
		{
			if (packGenes[i] != null && !packGenes[i].label.NullOrEmpty())
			{
				anySearchable = true;
				break;
			}
		}
		if (!anySearchable)
		{
			return;
		}
		options.Add(new FloatMenuOption("Asq_SearchSuppressorsInPack".Translate(), () =>
		{
			List<FloatMenuOption> geneOptions = new();
			for (int i = 0; i < packGenes.Count; i++)
			{
				GeneDef? gene = packGenes[i];
				if (gene != null && !gene.label.NullOrEmpty())
				{
					GeneDef target = gene;
					geneOptions.Add(new FloatMenuOption(target.LabelCap.ToString(), () => FillSuppressionSearch(dialog, target)));
				}
			}
			if (geneOptions.Count > 0)
			{
				Find.WindowStack.Add(new FloatMenu(geneOptions));
			}
		}));
	}

	/// <summary>
	/// 迷你基因块右键菜单：查看该基因信息，以及在装配器里以抑制模式（!基因名）填入搜索框。
	/// dialog 为 null 时（植入 / 模板等预览窗口）只保留查看基因信息。
	/// </summary>
	internal static void ShowMiniGeneMenu(Dialog_CreateXenogerm? dialog, GeneDef gene)
	{
		List<FloatMenuOption> options = new()
		{
			new FloatMenuOption("Asq_ViewGeneInfo".Translate(gene.LabelCap), () => OpenInfoCard(gene))
		};
		AddFavoriteGeneOption(options, dialog, gene);
		if (dialog != null && !gene.label.NullOrEmpty())
		{
			options.Add(new FloatMenuOption("Asq_SearchSuppressorsOfGene".Translate(gene.LabelCap), () => FillSuppressionSearch(dialog, gene)));
		}
		Find.WindowStack.Add(new FloatMenu(options));
	}

	private static void OpenInfoCard(Def def)
	{
		Find.WindowStack.Add(new Dialog_InfoCard(def));
	}

	private static void OpenInfoCard(Thing thing)
	{
		Find.WindowStack.Add(new Dialog_InfoCard(thing));
	}

	/// <summary>把搜索框设为抑制模式（!基因名），像手动输入一样重建视图并回到列表顶部。</summary>
	internal static void FillSuppressionSearch(Dialog_CreateXenogerm dialog, GeneDef gene)
	{
		if (gene == null || gene.label.NullOrEmpty())
		{
			return;
		}
		QuickSearchWidget quickSearch = GeneAssemblerDialogAccess.GetQuickSearch(dialog);
		quickSearch.filter.Text = "!" + gene.label;
		quickSearch.noResultsMatched = false;
		quickSearch.Focus();
		AssemblerUIState? state = AssemblerUIState.Peek(dialog);
		if (state != null)
		{
			state.MarkViewDirty();
			state.LibraryScroll = Vector2.zero;
		}
	}
}