using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 外形推导层（纯数据、无游戏副作用）：读取真实 Pawn 的基线外形，按最终生效基因推导模拟后外形与语义变化列表。
/// 全程不调用 Rand、不调用会写回真实 Pawn 的 getter、不调用 AddGene / PostAdd / OverrideBy。
/// </summary>
internal static class PreviewAppearanceResolver
{
	private static List<HeadTypeDef>? sortedHeads;

	private static List<HairDef>? sortedHairs;

	private static List<BeardDef>? sortedBeards;

	private static readonly Dictionary<GeneDef, bool> appearanceGeneCache = new();

	private static readonly Dictionary<GeneDef, bool> renderGeneCache = new();

	private static readonly Dictionary<GeneDef, bool> appearanceRelevantCache = new();

	private static HashSet<GeneDef>? styleRequiredGenes;

	/// <summary>换局 / 读档时清掉与 Def 绑定的排序与基因分类缓存。</summary>
	public static void ClearCaches()
	{
		sortedHeads = null;
		sortedHairs = null;
		sortedBeards = null;
		appearanceGeneCache.Clear();
		renderGeneCache.Clear();
		appearanceRelevantCache.Clear();
		styleRequiredGenes = null;
	}

	/// <summary>只读提取真实 Pawn 当前生效的基因定义（未被覆盖且通过原版门禁），按追踪器原顺序去重。</summary>
	public static List<GeneDef> ExtractActiveGenes(Pawn pawn)
	{
		List<GeneDef> result = new();
		HashSet<GeneDef> seen = new();
		Pawn_GeneTracker? tracker = pawn?.genes;
		if (tracker == null)
		{
			return result;
		}
		List<Gene> genes = tracker.GenesListForReading;
		for (int i = 0; i < genes.Count; i++)
		{
			Gene? gene = genes[i];
			GeneDef? def = gene?.def;
			if (def == null || gene!.overriddenByGene != null)
			{
				continue;
			}
			if (!IsActiveReadOnly(gene, pawn!))
			{
				continue;
			}
			if (seen.Add(def))
			{
				result.Add(def);
			}
		}
		return result;
	}

	/// <summary>与 <see cref="GeneSetResolution"/> 同口径的只读门禁：ChemicalDependency 对食尸鬼不生效。</summary>
	private static bool IsActiveReadOnly(Gene gene, Pawn pawn)
	{
		if (gene is Gene_ChemicalDependency)
		{
			return !pawn.IsGhoul;
		}
		return PreviewGeneRules.IsActive(gene, pawn);
	}

	/// <summary>只读提取基线外形：禁止调用可能懒补基因的 story.SkinColorBase 等 getter。</summary>
	public static PreviewAppearanceSpec ExtractBaseline(Pawn pawn, List<GeneDef> activeGenes)
	{
		PreviewAppearanceSpec spec = new();
		Pawn_StoryTracker? story = pawn.story;
		if (story != null)
		{
			spec.BodyType = story.bodyType;
			spec.HeadType = story.headType;
			spec.HairDef = story.hairDef;
			// 读私有字段，避免走 HairColor getter 对食尸鬼/腐化再叠加一次着色。
			spec.HairColor = PreviewAppearanceReflection.GetStoryHairColor(story);
			spec.SkinColorBaseInitialized = PreviewAppearanceReflection.GetStorySkinColorBase(story).HasValue;
			spec.SkinColorBase = ExtractSkinColorBaseReadOnly(pawn, story, activeGenes);
			spec.SkinColorOverride = story.skinColorOverride;
			spec.FurDef = story.furDef;
		}
		Pawn_StyleTracker? style = pawn.style;
		if (style != null)
		{
			spec.BeardDef = style.beardDef;
			spec.FaceTattoo = PreviewAppearanceReflection.GetFaceTattoo(style);
			spec.BodyTattoo = PreviewAppearanceReflection.GetBodyTattoo(style);
		}
		spec.TattoosVisible = ComputeTattoosVisible(activeGenes);
		FillGeneSets(spec, activeGenes);
		return spec;
	}

	private static Color ExtractSkinColorBaseReadOnly(Pawn pawn, Pawn_StoryTracker story, List<GeneDef> activeGenes)
	{
		Color? cached = PreviewAppearanceReflection.GetStorySkinColorBase(story);
		if (cached.HasValue)
		{
			return cached.Value;
		}
		// 缓存尚未惰性初始化：从当前生效的黑色素系谱基因只读推导（不用会调用 AddGene 的 SkinColorBase getter）。
		for (int i = 0; i < activeGenes.Count; i++)
		{
			GeneDef def = activeGenes[i];
			if (def.skinColorBase.HasValue && def.endogeneCategory == EndogeneCategory.Melanin)
			{
				return def.skinColorBase.Value;
			}
		}
		for (int i = 0; i < activeGenes.Count; i++)
		{
			GeneDef def = activeGenes[i];
			if (def.skinColorBase.HasValue)
			{
				return def.skinColorBase.Value;
			}
		}
		// 极端兜底：没有任何可读基底时使用中性肤色（不调用会写回基因的随机方法）。
		return new Color(0.85f, 0.72f, 0.60f, 1f);
	}

	private static void FillGeneSets(PreviewAppearanceSpec spec, List<GeneDef> activeGenes)
	{
		for (int i = 0; i < activeGenes.Count; i++)
		{
			GeneDef def = activeGenes[i];
			if (def == null)
			{
				continue;
			}
			if (IsAppearanceGene(def))
			{
				spec.AppearanceGenes.Add(def);
			}
			if (IsRenderGene(def))
			{
				spec.RenderGenes.Add(def);
			}
		}
	}

	/// <summary>带渲染节点（RenderNodeProperties）或 HAR 体饰扩展（BodyAddonGene）的基因。</summary>
	public static bool IsRenderGene(GeneDef? def)
	{
		if (def == null)
		{
			return false;
		}
		if (!renderGeneCache.TryGetValue(def, out bool result))
		{
			result = def.HasDefinedGraphicProperties || HarCompat.HasBodyAddonExtension(def);
			renderGeneCache[def] = result;
		}
		return result;
	}

	/// <summary>对外观任何一项（基础字段 / 渲染节点 / 胡须资格 / 纹身可见性）可能有贡献的基因。</summary>
	public static bool IsAppearanceGene(GeneDef? def)
	{
		if (def == null)
		{
			return false;
		}
		if (!appearanceGeneCache.TryGetValue(def, out bool result))
		{
			result = IsRenderGene(def)
				|| def.bodyType.HasValue
				|| !def.forcedHeadTypes.NullOrEmpty()
				|| def.forcedHair != null
				|| def.hairTagFilter != null
				|| def.beardTagFilter != null
				|| def.womenCanHaveBeards
				|| def.fur != null
				|| def.hairColorOverride.HasValue
				|| def.skinColorBase.HasValue
				|| def.skinColorOverride.HasValue
				|| def.skinIsHairColor
				|| !def.tattoosVisible;
			appearanceGeneCache[def] = result;
		}
		return result;
	}

	/// <summary>
	/// 是否影响外形推导：外形基因本身，或是原版头型 / 发型 / 胡须门槛（requiredGenes / requiredGene）引用的基因。
	/// 后者本身不改外观，但会影响对应候选的合法性。
	/// </summary>
	public static bool IsAppearanceRelevantGene(GeneDef? def)
	{
		if (def == null)
		{
			return false;
		}
		if (!appearanceRelevantCache.TryGetValue(def, out bool result))
		{
			result = IsAppearanceGene(def) || IsStyleRequiredGene(def);
			appearanceRelevantCache[def] = result;
		}
		return result;
	}

	private static bool IsStyleRequiredGene(GeneDef def)
	{
		if (styleRequiredGenes == null)
		{
			styleRequiredGenes = new HashSet<GeneDef>();
			List<HeadTypeDef> heads = DefDatabase<HeadTypeDef>.AllDefsListForReading;
			for (int i = 0; i < heads.Count; i++)
			{
				List<GeneDef>? required = heads[i]?.requiredGenes;
				if (required == null)
				{
					continue;
				}
				for (int j = 0; j < required.Count; j++)
				{
					if (required[j] != null)
					{
						styleRequiredGenes.Add(required[j]);
					}
				}
			}
			AddStyleRequiredGenes(DefDatabase<HairDef>.AllDefsListForReading);
			AddStyleRequiredGenes(DefDatabase<BeardDef>.AllDefsListForReading);
		}
		return styleRequiredGenes.Contains(def);
	}

	private static void AddStyleRequiredGenes<T>(List<T> items) where T : StyleItemDef
	{
		for (int i = 0; i < items.Count; i++)
		{
			GeneDef? required = items[i]?.requiredGene;
			if (required != null)
			{
				styleRequiredGenes!.Add(required);
			}
		}
	}

	/// <summary>
	/// 外形模型缓存键：只由外形相关生效基因（保持相对顺序）、随机冲突组（含组下标）与手动随机选择决定。
	/// 生效基因里与外形无关的变化（属性 / 能力 / 代谢等）不会改变该键，可直接复用已推导的外形模型。
	/// </summary>
	public static int ComputeModelKey(IReadOnlyList<GeneDef>? effectiveGenes, GeneSetResolution? resolution,
		IReadOnlyDictionary<int, GeneDef>? overrides)
	{
		unchecked
		{
			int hash = 17;
			if (effectiveGenes != null)
			{
				for (int i = 0; i < effectiveGenes.Count; i++)
				{
					GeneDef def = effectiveGenes[i];
					if (def != null && IsAppearanceRelevantGene(def))
					{
						hash = hash * 31 + def.GetHashCode();
					}
				}
			}
			hash = hash * 31 + 0x2F1;
			List<RandomResolutionGroup>? groups = resolution?.RandomGroups;
			if (groups != null)
			{
				for (int g = 0; g < groups.Count; g++)
				{
					RandomResolutionGroup group = groups[g];
					hash = hash * 31 + (group.Representative?.GetHashCode() ?? 0);
					List<GeneDef> candidates = group.Candidates;
					if (candidates != null)
					{
						for (int c = 0; c < candidates.Count; c++)
						{
							hash = hash * 31 + (candidates[c]?.GetHashCode() ?? 0);
						}
					}
					hash = hash * 31 + 0x3F1;
				}
			}
			hash = hash * 31 + 0x4F1;
			if (overrides != null)
			{
				// 字典枚举顺序不应影响缓存键：按键值对异或聚合。
				int overrideHash = 0;
				foreach (KeyValuePair<int, GeneDef> pair in overrides)
				{
					overrideHash ^= (pair.Key * 397) ^ (pair.Value?.GetHashCode() ?? 0);
				}
				hash = hash * 31 + overrideHash;
			}
			return hash;
		}
	}

	/// <summary>仅通过基础外观字段影响外形的基因（用于把摘要里与基础字段重复的渲染节点归并）。</summary>
	public static bool IsBaseFieldGene(GeneDef? def)
	{
		if (def == null)
		{
			return false;
		}
		return def.bodyType.HasValue
			|| !def.forcedHeadTypes.NullOrEmpty()
			|| def.forcedHair != null
			|| def.hairTagFilter != null
			|| def.beardTagFilter != null
			|| def.fur != null
			|| def.hairColorOverride.HasValue
			|| def.skinColorBase.HasValue
			|| def.skinColorOverride.HasValue
			|| def.skinIsHairColor
			|| !def.tattoosVisible;
	}

	private static bool ComputeTattoosVisible(List<GeneDef> activeGenes)
	{
		for (int i = 0; i < activeGenes.Count; i++)
		{
			if (!activeGenes[i].tattoosVisible)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// 推导模拟后外形与变化列表。baseline 是基线外形快照，beforeActiveGenes 是基线生效基因列表，
	/// activeGenes 是最终生效基因定义（通常为 snapshot.Resolution.EffectiveGenes）。
	/// </summary>
	public static PreviewAppearanceModel Resolve(Pawn pawn, PreviewAppearanceSpec baseline, List<GeneDef> beforeActiveGenes,
		IReadOnlyList<GeneDef>? activeGenes, GenePreviewSnapshot? snapshot, IReadOnlyDictionary<int, GeneDef>? randomChoiceOverrides = null)
	{
		baseline ??= new PreviewAppearanceSpec();
		beforeActiveGenes ??= new List<GeneDef>();
		PreviewAppearanceModel model = new();
		// 基线同样把基因来源的颜色换算成标称代表色：同一颜色基因在模拟前后都生效时，两侧画面与摘要保持一致（不因随机亮度误报变化）。
		PreviewAppearanceSpec baselineView = baseline.Clone();
		bool baselineSkinOverrideFromGene = FindFirst(beforeActiveGenes, d => d.skinIsHairColor || d.skinColorOverride.HasValue) != null;
		NormalizeGeneColors(baselineView, beforeActiveGenes);
		baselineView.TattoosVisible = ComputeTattoosVisible(beforeActiveGenes);
		model.Baseline = baselineView;
		model.BeforeActiveGenes = new List<GeneDef>(beforeActiveGenes);
		List<GeneDef> afterDefs = new();
		HashSet<GeneDef> seen = new();
		if (activeGenes != null)
		{
			for (int i = 0; i < activeGenes.Count; i++)
			{
				GeneDef def = activeGenes[i];
				if (def != null && seen.Add(def))
				{
					afterDefs.Add(def);
				}
			}
		}
		PreviewAppearanceSpec after = baselineView.Clone();
		FillGeneSetsAfter(after, afterDefs);

		ResolveBodyType(pawn, model, baselineView, beforeActiveGenes, afterDefs, after);
		ResolveHeadType(pawn, model, baselineView, beforeActiveGenes, afterDefs, after);
		ResolveHairColor(baselineView, afterDefs, after);
		ResolveSkinColors(baselineView, afterDefs, after, baselineSkinOverrideFromGene);
		ResolveHairDef(pawn, baselineView, afterDefs, after);
		ResolveBeard(pawn, baselineView, afterDefs, after);
		ResolveFur(baselineView, afterDefs, after);
		after.TattoosVisible = ComputeTattoosVisible(afterDefs);
		after.FaceTattoo = baselineView.FaceTattoo;
		after.BodyTattoo = baselineView.BodyTattoo;
		if (after.BodyType == null)
		{
			after.BodyType = pawn.gender == Gender.Female ? BodyTypeDefOf.Female : BodyTypeDefOf.Male;
		}
		if (after.HeadType == null)
		{
			after.HeadType = PickStableDefaultHead(pawn, afterDefs, baselineView.HeadType);
		}
		model.After = after;

		BuildChanges(pawn, model, beforeActiveGenes, afterDefs, snapshot);
		AttachRandomConflictInfo(model, snapshot, randomChoiceOverrides);
		return model;
	}

	private static void FillGeneSetsAfter(PreviewAppearanceSpec after, List<GeneDef> afterDefs)
	{
		after.RenderGenes.Clear();
		after.AppearanceGenes.Clear();
		for (int i = 0; i < afterDefs.Count; i++)
		{
			GeneDef def = afterDefs[i];
			if (IsAppearanceGene(def))
			{
				after.AppearanceGenes.Add(def);
			}
			if (IsRenderGene(def))
			{
				after.RenderGenes.Add(def);
			}
		}
	}

	private static void ResolveBodyType(Pawn pawn, PreviewAppearanceModel model, PreviewAppearanceSpec baseline,
		List<GeneDef> beforeActiveGenes, List<GeneDef> afterDefs, PreviewAppearanceSpec after)
	{
		if (ModsConfig.BiotechActive && pawn.DevelopmentalStage.Juvenile())
		{
			// 幼年阶段固定体型，不看基因（复刻 PawnGenerator.GetBodyTypeFor 的门禁）。
			after.BodyType = pawn.DevelopmentalStage == DevelopmentalStage.Baby ? BodyTypeDefOf.Baby : BodyTypeDefOf.Child;
			return;
		}
		GeneDef? bodyGeneAfter = FindFirst(afterDefs, d => d.bodyType.HasValue);
		if (bodyGeneAfter != null)
		{
			// BS-07（已知限制）：BS 的 ToBodyType 前缀读 BSCache 里按性别缓存的体型覆盖；
			// 模拟后基因改变体型时这里不重算 BS 缓存，Hulk 体型的性别变体可能与 BS 实际结果不一致。
			after.BodyType = bodyGeneAfter.bodyType!.Value.ToBodyType(pawn);
			if (after.BodyType == null)
			{
				after.BodyType = baseline.BodyType ?? (pawn.gender == Gender.Female ? BodyTypeDefOf.Female : BodyTypeDefOf.Male);
			}
			return;
		}
		bool hadBodyGeneBefore = FindFirst(beforeActiveGenes, d => d.bodyType.HasValue) != null;
		if (!hadBodyGeneBefore)
		{
			// 基线本来就没有体型基因：保持当前（就是天然体型，避免无关基因触发变化）。
			after.BodyType = baseline.BodyType;
			return;
		}
		// 体型基因被移除：按成年背景 / 性别推导天然体型，不调用含 Rand 的 PawnGenerator.GetBodyTypeFor。
		BodyTypeDef fallback;
		if (pawn.story?.Adulthood != null)
		{
			fallback = pawn.story.Adulthood.BodyTypeFor(pawn.gender);
		}
		else
		{
			fallback = pawn.gender == Gender.Female ? BodyTypeDefOf.Female : BodyTypeDefOf.Male;
		}
		// HAR：GetBodyTypeFor 的后缀 CheckBodyType 会按种族体型池裁剪候选（受限种族上结果可能与原版不同）。
		HarCompat.HarRaceProfile? profile = HarCompat.GetProfile(pawn.def);
		if (profile != null)
		{
			bool forceRandom = HarCompat.ForcesRandomBodyType(pawn);
			BodyTypeDef? checkedType = profile.CheckBodyType(pawn, fallback, forceRandom);
			if (checkedType != null)
			{
				after.BodyType = checkedType;
				return;
			}
		}
		after.BodyType = fallback;
	}

	private static void ResolveHeadType(Pawn pawn, PreviewAppearanceModel model, PreviewAppearanceSpec baseline,
		List<GeneDef> beforeActiveGenes, List<GeneDef> afterDefs, PreviewAppearanceSpec after)
	{
		GeneDef? forcedAfter = FindFirst(afterDefs, d => !d.forcedHeadTypes.NullOrEmpty());
		if (forcedAfter != null)
		{
			// 当前头型仍在允许集合内则保留，否则按稳定顺序从集合中取第一个合法头型。
			if (baseline.HeadType != null && forcedAfter.forcedHeadTypes.Contains(baseline.HeadType) && CanUseHead(forcedAfter.forcedHeadTypes, baseline.HeadType, pawn, afterDefs))
			{
				after.HeadType = baseline.HeadType;
				return;
			}
			for (int i = 0; i < forcedAfter.forcedHeadTypes.Count; i++)
			{
				HeadTypeDef candidate = forcedAfter.forcedHeadTypes[i];
				if (candidate != null && CanUseHead(candidate, pawn, afterDefs))
				{
					after.HeadType = candidate;
					return;
				}
			}
			// 集合内没有合法头型：回退到默认随机头候选集合。
			after.HeadType = PickStableDefaultHead(pawn, afterDefs, baseline.HeadType);
			return;
		}
		bool hadForcedBefore = FindFirst(beforeActiveGenes, d => !d.forcedHeadTypes.NullOrEmpty()) != null;
		if (!hadForcedBefore)
		{
			after.HeadType = baseline.HeadType;
			return;
		}
		// 强制头型基因被移除：当前头型仍是默认合法头型则保留，否则稳定重选。
		if (baseline.HeadType != null && IsDefaultLegalHead(baseline.HeadType, pawn, afterDefs))
		{
			after.HeadType = baseline.HeadType;
			return;
		}
		after.HeadType = PickStableDefaultHead(pawn, afterDefs, baseline.HeadType);
	}

	private static HeadTypeDef? PickStableDefaultHead(Pawn pawn, List<GeneDef> afterDefs, HeadTypeDef? fallback)
	{
		List<HeadTypeDef> heads = GetSortedHeads();
		for (int i = 0; i < heads.Count; i++)
		{
			if (IsDefaultLegalHead(heads[i], pawn, afterDefs))
			{
				return heads[i];
			}
		}
		return fallback;
	}

	private static bool IsDefaultLegalHead(HeadTypeDef head, Pawn pawn, List<GeneDef> afterDefs)
	{
		// HAR：Notify_GenesChanged 里的 DefDatabase<HeadTypeDef>.AllDefs 被 HeadTypeFilter 换成种族头部池交集。
		HarCompat.HarRaceProfile? profile = HarCompat.GetProfile(pawn.def);
		if (profile != null && !profile.IsHeadAllowed(head))
		{
			return false;
		}
		return head.randomChosen && CanUseHead(head, pawn, afterDefs);
	}

	private static bool CanUseHead(HeadTypeDef head, Pawn pawn, List<GeneDef> afterDefs)
	{
		if (!head.requiredGenes.NullOrEmpty())
		{
			for (int i = 0; i < head.requiredGenes.Count; i++)
			{
				GeneDef req = head.requiredGenes[i];
				if (req != null && !ContainsDef(afterDefs, req))
				{
					return false;
				}
			}
		}
		return head.gender == Gender.None || head.gender == pawn.gender;
	}

	private static bool CanUseHead(List<HeadTypeDef> set, HeadTypeDef head, Pawn pawn, List<GeneDef> afterDefs)
	{
		return CanUseHead(head, pawn, afterDefs);
	}

	private static void ResolveHairColor(PreviewAppearanceSpec baseline, List<GeneDef> afterDefs, PreviewAppearanceSpec after)
	{
		GeneDef? colorGene = FindFirst(afterDefs, d => d.hairColorOverride.HasValue);
		if (colorGene != null)
		{
			after.HairColor = colorGene.hairColorOverride!.Value.ClampToValueRange(GeneTuning.HairColorValueRange);
		}
		else
		{
			// 与原版移除基因时的残留行为一致：不擅自还原自然发色。
			after.HairColor = baseline.HairColor;
		}
	}

	private static void ResolveSkinColors(PreviewAppearanceSpec baseline, List<GeneDef> afterDefs, PreviewAppearanceSpec after, bool baselineOverrideFromGene)
	{
		GeneDef? baseGene = FindFirst(afterDefs, d => d.skinColorBase.HasValue);
		after.SkinColorBase = baseGene != null ? baseGene.skinColorBase!.Value : baseline.SkinColorBase;

		bool skinIsHair = FindFirst(afterDefs, d => d.skinIsHairColor) != null;
		if (skinIsHair)
		{
			after.SkinColorOverride = after.HairColor;
			return;
		}
		// 多个 skinColorOverride 时按原版 EnsureCorrectSkinColorOverride 的口径取最后一个生效项。
		Color? overrideColor = null;
		for (int i = 0; i < afterDefs.Count; i++)
		{
			if (afterDefs[i].skinColorOverride.HasValue)
			{
				overrideColor = afterDefs[i].skinColorOverride!.Value.ClampToValueRange(GeneTuning.SkinColorValueRange);
			}
		}
		if (overrideColor.HasValue)
		{
			after.SkinColorOverride = overrideColor;
		}
		else
		{
			// 原版移除肤色覆盖基因会把 override 清空；非基因来源的基线覆盖则保留，避免选无关基因也报告肤色变化。
			after.SkinColorOverride = baselineOverrideFromGene ? null : baseline.SkinColorOverride;
		}
	}

	private static void ResolveHairDef(Pawn pawn, PreviewAppearanceSpec baseline, List<GeneDef> afterDefs, PreviewAppearanceSpec after)
	{
		GeneDef? forced = FindFirst(afterDefs, d => d.forcedHair != null);
		if (forced != null)
		{
			HairDef candidate = forced.forcedHair;
			// 原版：当前发型若已是强制发型且仍通过生命阶段 / 变异体 / 要求门槛则保留；否则走 RandomHairFor 口径重选。
			bool candidateAllowed = HairAllowedAfter(pawn, candidate, afterDefs) && StyleItemRequirementsMet(candidate, pawn, afterDefs);
			if (candidateAllowed && baseline.HairDef == candidate)
			{
				after.HairDef = baseline.HairDef;
				return;
			}
			if (candidateAllowed)
			{
				after.HairDef = candidate;
				return;
			}
			if (pawn.kindDef?.forcedHair != null)
			{
				after.HairDef = pawn.kindDef.forcedHair;
				return;
			}
			HairDef? forcedFallback = PickStableHair(pawn, afterDefs);
			if (forcedFallback != null)
			{
				after.HairDef = forcedFallback;
				return;
			}
			after.HairDef = baseline.HairDef;
			return;
		}
		bool hasTagFilter = FindFirst(afterDefs, d => d.hairTagFilter != null) != null;
		if (hasTagFilter && !HairAllowedAfter(pawn, baseline.HairDef, afterDefs))
		{
			HairDef? picked = PickStableHair(pawn, afterDefs);
			if (picked != null)
			{
				after.HairDef = picked;
				return;
			}
		}
		after.HairDef = baseline.HairDef;
	}

	private static HairDef? PickStableHair(Pawn pawn, List<GeneDef> afterDefs)
	{
		// 原版 PawnStyleItemChooser.RandomHairFor：KindDef 指定了强制发型时直接采用。
		if (pawn.kindDef?.forcedHair != null)
		{
			return pawn.kindDef.forcedHair;
		}
		List<HairDef> hairs = GetSortedHairs();
		HairDef? genderFallback = null;
		for (int i = 0; i < hairs.Count; i++)
		{
			HairDef hair = hairs[i];
			if (!HairAllowedAfter(pawn, hair, afterDefs) || !StyleItemRequirementsMet(hair, pawn, afterDefs) || !StyleAllowedByCreepJoiner(pawn, hair))
			{
				continue;
			}
			if (GenderPrefersStyle(hair, pawn.gender))
			{
				return hair;
			}
			genderFallback ??= hair;
		}
		return genderFallback ?? HairDefOf.Bald;
	}

	/// <summary>原版 WantsToUseStyle 对 CreepJoiner 形态的 StyleItemAllowed 过滤（Ideo Never 在基因强制/标签筛选重选路径会被原版短路放行）。</summary>
	private static bool StyleAllowedByCreepJoiner(Pawn pawn, StyleItemDef item)
	{
		if (!ModsConfig.AnomalyActive || pawn == null || !pawn.IsCreepJoiner)
		{
			return true;
		}
		var form = pawn.creepjoiner?.form;
		return form == null || form.StyleItemAllowed(item);
	}

	/// <summary>StyleItemDef 的 requiredGene / requiredMutant 门槛（原版随机挑选时按 0 权重过滤，稳定挑选也需遵守）。</summary>
	private static bool StyleItemRequirementsMet(StyleItemDef item, Pawn pawn, List<GeneDef> afterDefs)
	{
		if (item == null)
		{
			return false;
		}
		if (item.requiredGene != null && !ContainsDef(afterDefs, item.requiredGene))
		{
			return false;
		}
		if (item.requiredMutant != null && pawn.mutant?.Def != item.requiredMutant)
		{
			return false;
		}
		return true;
	}

	/// <summary>稳定挑选时优先选择与角色性别相符（或任意）的发型 / 胡须，避免按 defName 排序总落到异性样式。</summary>
	private static bool GenderPrefersStyle(StyleItemDef item, Gender gender)
	{
		if (item == null || gender == Gender.None)
		{
			return true;
		}
		StyleGender styleGender = item.styleGender;
		if (styleGender == StyleGender.Any)
		{
			return true;
		}
		if (gender == Gender.Female)
		{
			return styleGender == StyleGender.Female || styleGender == StyleGender.FemaleUsually;
		}
		return styleGender == StyleGender.Male || styleGender == StyleGender.MaleUsually;
	}

	private static bool HairAllowedAfter(Pawn pawn, HairDef? hair, List<GeneDef> afterDefs)
	{
		if (hair == null)
		{
			return false;
		}
		for (int i = 0; i < afterDefs.Count; i++)
		{
			GeneDef def = afterDefs[i];
			if (def.forcedHair != null && def.forcedHair != hair)
			{
				return false;
			}
			TagFilter? filter = def.hairTagFilter;
			if (filter != null && !filter.Allows(hair.styleTags))
			{
				return false;
			}
		}
		if (ModsConfig.AnomalyActive && pawn.IsMutant && pawn.mutant?.Def != null && !pawn.mutant.Def.StyleItemAllowed(hair))
		{
			return false;
		}
		LifeStageDef? stage = pawn.ageTracker?.CurLifeStage;
		if (stage?.hairStyleFilter != null && !stage.hairStyleFilter.Allows(hair.styleTags))
		{
			return false;
		}
		// HAR：WantsToUseStyle 前后缀的种族样式限制（hasStyle / styleTags / bannedTags / genderRespected）。
		HarCompat.HarRaceProfile? profile = HarCompat.GetProfile(pawn.def);
		if (profile != null && !profile.IsStyleAllowed(hair, pawn))
		{
			return false;
		}
		return true;
	}

	private static void ResolveBeard(Pawn pawn, PreviewAppearanceSpec baseline, List<GeneDef> afterDefs, PreviewAppearanceSpec after)
	{
		BeardDef? baselineBeard = baseline.BeardDef;
		bool canWantBeard = CanWantBeardAfter(pawn, afterDefs);
		bool hasTagFilter = FindFirst(afterDefs, d => d.beardTagFilter != null) != null;
		if (!canWantBeard)
		{
			after.BeardDef = baselineBeard == null || baselineBeard == BeardDefOf.NoBeard ? baselineBeard ?? BeardDefOf.NoBeard : BeardDefOf.NoBeard;
			return;
		}
		if (hasTagFilter && !BeardAllowedAfter(pawn, baselineBeard, afterDefs))
		{
			BeardDef? picked = PickStableBeard(pawn, afterDefs);
			after.BeardDef = picked ?? baselineBeard ?? BeardDefOf.NoBeard;
			return;
		}
		after.BeardDef = baselineBeard;
	}

	private static bool CanWantBeardAfter(Pawn pawn, List<GeneDef> afterDefs)
	{
		if (!DevelopmentalStageExtensions.Adult(pawn.DevelopmentalStage))
		{
			return false;
		}
		if (pawn.gender == Gender.Female)
		{
			if (!ModsConfig.BiotechActive)
			{
				return false;
			}
			for (int i = 0; i < afterDefs.Count; i++)
			{
				if (afterDefs[i].womenCanHaveBeards)
				{
					return true;
				}
			}
			return false;
		}
		return true;
	}

	private static BeardDef? PickStableBeard(Pawn pawn, List<GeneDef> afterDefs)
	{
		List<BeardDef> beards = GetSortedBeards();
		BeardDef? fallback = null;
		BeardDef? genderFallback = null;
		for (int i = 0; i < beards.Count; i++)
		{
			BeardDef beard = beards[i];
			if (!BeardAllowedAfter(pawn, beard, afterDefs) || !StyleItemRequirementsMet(beard, pawn, afterDefs) || !StyleAllowedByCreepJoiner(pawn, beard))
			{
				continue;
			}
			if (beard == BeardDefOf.NoBeard)
			{
				fallback ??= beard;
				continue;
			}
			if (GenderPrefersStyle(beard, pawn.gender))
			{
				return beard;
			}
			if (genderFallback == null || genderFallback == BeardDefOf.NoBeard)
			{
				genderFallback = beard;
			}
		}
		return genderFallback ?? fallback;
	}

	private static bool BeardAllowedAfter(Pawn pawn, BeardDef? beard, List<GeneDef> afterDefs)
	{
		if (beard == null)
		{
			return false;
		}
		if (beard == BeardDefOf.NoBeard)
		{
			return true;
		}
		for (int i = 0; i < afterDefs.Count; i++)
		{
			TagFilter? filter = afterDefs[i].beardTagFilter;
			if (filter != null && !filter.Allows(beard.styleTags))
			{
				return false;
			}
		}
		if (ModsConfig.AnomalyActive && pawn.IsMutant && pawn.mutant?.Def != null && !pawn.mutant.Def.StyleItemAllowed(beard))
		{
			return false;
		}
		HarCompat.HarRaceProfile? profile = HarCompat.GetProfile(pawn.def);
		if (profile != null && !profile.IsStyleAllowed(beard, pawn))
		{
			return false;
		}
		return true;
	}

	private static void ResolveFur(PreviewAppearanceSpec baseline, List<GeneDef> afterDefs, PreviewAppearanceSpec after)
	{
		GeneDef? furGene = FindFirst(afterDefs, d => d.fur != null);
		// 原版移除 fur 基因会清除毛皮；没有 fur 生效基因时置空。
		after.FurDef = furGene?.fur;
	}

	/// <summary>把基线中由生效基因决定的发色 / 肤色字段换算为标称代表色（忽略 randomBrightnessFactor 随机亮度）。</summary>
	private static void NormalizeGeneColors(PreviewAppearanceSpec baseline, List<GeneDef> defs)
	{
		Color nominalHair = ResolveHairColorFromDefs(defs, baseline.HairColor);
		if (FindFirst(defs, d => d.hairColorOverride.HasValue) != null)
		{
			baseline.HairColor = nominalHair;
		}
		GeneDef? baseGene = FindFirst(defs, d => d.skinColorBase.HasValue);
		if (baseGene != null)
		{
			baseline.SkinColorBase = baseGene.skinColorBase!.Value;
		}
		if (FindFirst(defs, d => d.skinIsHairColor) != null)
		{
			baseline.SkinColorOverride = nominalHair;
			return;
		}
		Color? overrideColor = null;
		for (int i = 0; i < defs.Count; i++)
		{
			GeneDef def = defs[i];
			if (def != null && def.skinColorOverride.HasValue)
			{
				overrideColor = def.skinColorOverride!.Value.ClampToValueRange(GeneTuning.SkinColorValueRange);
			}
		}
		if (overrideColor.HasValue)
		{
			baseline.SkinColorOverride = overrideColor.Value;
		}
	}

	/// <summary>按生效基因推导发色（标称色，忽略原版 randomBrightnessFactor 随机亮度）；无发色基因时沿用 fallback。</summary>
	private static Color ResolveHairColorFromDefs(List<GeneDef> defs, Color fallback)
	{
		GeneDef? colorGene = FindFirst(defs, d => d.hairColorOverride.HasValue);
		return colorGene != null ? colorGene.hairColorOverride!.Value.ClampToValueRange(GeneTuning.HairColorValueRange) : fallback;
	}

	/// <summary>
	/// 找出决定最终肤色的基因，口径与 <see cref="ResolveSkinColors"/> / <see cref="NormalizeGeneColors"/> 一致：
	/// skinIsHairColor 优先（由发色基因决定），其次最后一个 skinColorOverride，最后第一个 skinColorBase。
	/// </summary>
	private static GeneDef? FindSkinColorSourceGene(List<GeneDef> defs)
	{
		if (defs == null)
		{
			return null;
		}
		GeneDef? overrideGene = null;
		GeneDef? baseGene = null;
		for (int i = 0; i < defs.Count; i++)
		{
			GeneDef? def = defs[i];
			if (def == null)
			{
				continue;
			}
			if (def.skinIsHairColor)
			{
				return FindFirst(defs, d => d.hairColorOverride.HasValue) ?? def;
			}
			if (def.skinColorOverride.HasValue)
			{
				// 多个 skinColorOverride 时原版取最后一个生效项。
				overrideGene = def;
			}
			if (baseGene == null && def.skinColorBase.HasValue)
			{
				baseGene = def;
			}
		}
		return overrideGene ?? baseGene;
	}

	private static GeneDef? FindFirst(List<GeneDef> defs, Func<GeneDef, bool> predicate)
	{
		for (int i = 0; i < defs.Count; i++)
		{
			GeneDef def = defs[i];
			if (def != null && predicate(def))
			{
				return def;
			}
		}
		return null;
	}

	private static bool ContainsDef(List<GeneDef> defs, GeneDef target)
	{
		for (int i = 0; i < defs.Count; i++)
		{
			if (defs[i] == target)
			{
				return true;
			}
		}
		return false;
	}

	private static List<HeadTypeDef> GetSortedHeads()
	{
		if (sortedHeads == null)
		{
			sortedHeads = new List<HeadTypeDef>(DefDatabase<HeadTypeDef>.AllDefsListForReading);
			sortedHeads.Sort((a, b) => string.CompareOrdinal(a.defName, b.defName));
		}
		return sortedHeads;
	}

	private static List<HairDef> GetSortedHairs()
	{
		if (sortedHairs == null)
		{
			sortedHairs = new List<HairDef>(DefDatabase<HairDef>.AllDefsListForReading);
			sortedHairs.Sort((a, b) => string.CompareOrdinal(a.defName, b.defName));
		}
		return sortedHairs;
	}

	private static List<BeardDef> GetSortedBeards()
	{
		if (sortedBeards == null)
		{
			sortedBeards = new List<BeardDef>(DefDatabase<BeardDef>.AllDefsListForReading);
			sortedBeards.Sort((a, b) => string.CompareOrdinal(a.defName, b.defName));
		}
		return sortedBeards;
	}

	// ---------------------------------------------------------------------
	// 变化摘要
	// ---------------------------------------------------------------------

	private static void BuildChanges(Pawn pawn, PreviewAppearanceModel model, List<GeneDef> beforeDefs, List<GeneDef> afterDefs, GenePreviewSnapshot? snapshot)
	{
		PreviewAppearanceSpec before = model.Baseline;
		PreviewAppearanceSpec after = model.After;
		HashSet<GeneDef> attributed = new();

		if (before.BodyType != after.BodyType)
		{
			PreviewAppearanceChange change = new()
			{
				Kind = PreviewAppearanceChangeKind.BodyType,
				BodyBefore = before.BodyType,
				BodyAfter = after.BodyType
			};
			AddSources(change, attributed, afterDefs, d => d.bodyType.HasValue);
			if (change.SourceGenes.Count == 0)
			{
				AddSources(change, attributed, beforeDefs, d => d.bodyType.HasValue);
			}
			model.Changes.Add(change);
		}
		if (before.HeadType != after.HeadType)
		{
			PreviewAppearanceChange change = new()
			{
				Kind = PreviewAppearanceChangeKind.HeadType,
				HeadBefore = before.HeadType,
				HeadAfter = after.HeadType
			};
			AddSources(change, attributed, afterDefs, d => !d.forcedHeadTypes.NullOrEmpty());
			if (change.SourceGenes.Count == 0)
			{
				AddSources(change, attributed, beforeDefs, d => !d.forcedHeadTypes.NullOrEmpty());
			}
			model.Changes.Add(change);
		}
		if (before.HairDef != after.HairDef)
		{
			PreviewAppearanceChange change = new()
			{
				Kind = PreviewAppearanceChangeKind.HairDef,
				HairBefore = before.HairDef,
				HairAfter = after.HairDef
			};
			AddSources(change, attributed, afterDefs, d => d.forcedHair != null || d.hairTagFilter != null);
			if (change.SourceGenes.Count == 0)
			{
				AddSources(change, attributed, beforeDefs, d => d.forcedHair != null || d.hairTagFilter != null);
			}
			model.Changes.Add(change);
		}
		if (!PreviewAppearanceSpec.ColorsEqual(before.HairColor, after.HairColor))
		{
			PreviewAppearanceChange change = new()
			{
				Kind = PreviewAppearanceChangeKind.HairColor,
				ColorBefore = before.HairColor,
				ColorAfter = after.HairColor,
				ColorBeforeGene = FindFirst(beforeDefs, d => d.hairColorOverride.HasValue),
				ColorAfterGene = FindFirst(afterDefs, d => d.hairColorOverride.HasValue)
			};
			AddSources(change, attributed, afterDefs, d => d.hairColorOverride.HasValue);
			if (change.SourceGenes.Count == 0)
			{
				AddSources(change, attributed, beforeDefs, d => d.hairColorOverride.HasValue);
			}
			model.Changes.Add(change);
		}
		Color beforeSkin = before.EffectiveSkinColor;
		Color afterSkin = after.EffectiveSkinColor;
		if (!PreviewAppearanceSpec.ColorsEqual(beforeSkin, afterSkin))
		{
			PreviewAppearanceChange change = new()
			{
				Kind = PreviewAppearanceChangeKind.SkinColor,
				ColorBefore = beforeSkin,
				ColorAfter = afterSkin,
				ColorBeforeGene = FindSkinColorSourceGene(beforeDefs),
				ColorAfterGene = FindSkinColorSourceGene(afterDefs)
			};
			AddSources(change, attributed, afterDefs, d => d.skinColorBase.HasValue || d.skinColorOverride.HasValue || d.skinIsHairColor);
			if (change.SourceGenes.Count == 0)
			{
				AddSources(change, attributed, beforeDefs, d => d.skinColorBase.HasValue || d.skinColorOverride.HasValue || d.skinIsHairColor);
			}
			model.Changes.Add(change);
		}
		BeardDef? beforeBeard = before.BeardDef ?? BeardDefOf.NoBeard;
		BeardDef? afterBeard = after.BeardDef ?? BeardDefOf.NoBeard;
		if (beforeBeard != afterBeard)
		{
			PreviewAppearanceChange change = new()
			{
				Kind = PreviewAppearanceChangeKind.Beard,
				BeardBefore = beforeBeard,
				BeardAfter = afterBeard
			};
			AddSources(change, attributed, afterDefs, d => d.beardTagFilter != null || d.womenCanHaveBeards);
			if (change.SourceGenes.Count == 0)
			{
				AddSources(change, attributed, beforeDefs, d => d.beardTagFilter != null || d.womenCanHaveBeards);
			}
			model.Changes.Add(change);
		}
		if (before.FurDef != after.FurDef)
		{
			PreviewAppearanceChange change = new()
			{
				Kind = PreviewAppearanceChangeKind.Fur,
				FurBefore = before.FurDef,
				FurAfter = after.FurDef
			};
			AddSources(change, attributed, afterDefs, d => d.fur != null);
			if (change.SourceGenes.Count == 0)
			{
				AddSources(change, attributed, beforeDefs, d => d.fur != null);
			}
			model.Changes.Add(change);
		}
		if (before.TattoosVisible != after.TattoosVisible)
		{
			PreviewAppearanceChange change = new()
			{
				Kind = PreviewAppearanceChangeKind.TattoosVisible,
				VisibleBefore = before.TattoosVisible,
				VisibleAfter = after.TattoosVisible
			};
			AddSources(change, attributed, afterDefs, d => !d.tattoosVisible);
			if (change.SourceGenes.Count == 0)
			{
				AddSources(change, attributed, beforeDefs, d => !d.tattoosVisible);
			}
			model.Changes.Add(change);
		}

		// 附加渲染特征：集合差；与基础字段变化已归因的基因不重复出现。
		List<GeneDef> added = new();
		foreach (GeneDef def in after.RenderGenes)
		{
			if (!before.RenderGenes.Contains(def) && !attributed.Contains(def))
			{
				added.Add(def);
			}
		}
		SortGeneDefs(added);
		for (int i = 0; i < added.Count; i++)
		{
			PreviewAppearanceChange change = new()
			{
				Kind = PreviewAppearanceChangeKind.RenderGeneAdded,
				Gene = added[i]
			};
			change.SourceGenes.Add(added[i]);
			attributed.Add(added[i]);
			model.Changes.Add(change);
		}
		List<GeneDef> removed = new();
		foreach (GeneDef def in before.RenderGenes)
		{
			if (!after.RenderGenes.Contains(def) && !attributed.Contains(def))
			{
				removed.Add(def);
			}
		}
		SortGeneDefs(removed);
		for (int i = 0; i < removed.Count; i++)
		{
			PreviewAppearanceChange change = new()
			{
				Kind = PreviewAppearanceChangeKind.RenderGeneRemoved,
				Gene = removed[i]
			};
			change.SourceGenes.Add(removed[i]);
			attributed.Add(removed[i]);
			model.Changes.Add(change);
		}
	}

	private static void AddSources(PreviewAppearanceChange change, HashSet<GeneDef> attributed, List<GeneDef> defs, Func<GeneDef, bool> predicate)
	{
		for (int i = 0; i < defs.Count; i++)
		{
			GeneDef def = defs[i];
			if (def != null && predicate(def))
			{
				change.SourceGenes.Add(def);
				attributed.Add(def);
			}
		}
	}

	private static void SortGeneDefs(List<GeneDef> defs)
	{
		defs.Sort((a, b) => string.CompareOrdinal(a?.label, b?.label));
	}

	private static void AttachRandomConflictInfo(PreviewAppearanceModel model, GenePreviewSnapshot? snapshot, IReadOnlyDictionary<int, GeneDef>? randomChoiceOverrides = null)
	{
		List<RandomResolutionGroup>? groups = snapshot?.Resolution?.RandomGroups;
		if (groups == null || groups.Count == 0)
		{
			return;
		}
		for (int i = 0; i < groups.Count; i++)
		{
			RandomResolutionGroup group = groups[i];
			bool appearanceRelated = IsAppearanceGene(group.Representative);
			if (!appearanceRelated)
			{
				for (int j = 0; j < group.Candidates.Count; j++)
				{
					if (IsAppearanceGene(group.Candidates[j]))
					{
						appearanceRelated = true;
						break;
					}
				}
			}
			if (!appearanceRelated)
			{
				continue;
			}
			GeneDef? representative = null;
			// 外形预览里用户手动切换的随机生效基因优先于模拟默认代表。
			if (randomChoiceOverrides != null && randomChoiceOverrides.TryGetValue(i, out GeneDef? chosenOverride) && chosenOverride != null)
			{
				representative = chosenOverride;
			}
			if (representative == null)
			{
				representative = group.Representative ?? (group.Candidates.Count > 0 ? group.Candidates[0] : null);
			}
			PreviewAppearanceRandomHint hint = new()
			{
				GroupIndex = i,
				Representative = representative,
				Candidates = new List<GeneDef>(group.Candidates)
			};
			model.RandomHints.Add(hint);
			for (int c = 0; c < model.Changes.Count; c++)
			{
				PreviewAppearanceChange change = model.Changes[c];
				bool inGroup = false;
				for (int s = 0; s < change.SourceGenes.Count; s++)
				{
					if (group.Candidates.Contains(change.SourceGenes[s]))
					{
						inGroup = true;
						break;
					}
				}
				if (change.Gene != null && group.Candidates.Contains(change.Gene))
				{
					inGroup = true;
				}
				if (inGroup)
				{
					change.InRandomConflictGroup = true;
					change.RandomRepresentative = hint.Representative;
					change.RandomCandidates = hint.Candidates;
				}
			}
		}
	}

	// ---------------------------------------------------------------------
	// 展示辅助
	// ---------------------------------------------------------------------

	/// <summary>变化条目定位用的来源基因摘要（用于 tooltip）。</summary>
	public static string DescribeChangeSources(PreviewAppearanceChange change)
	{
		if (change == null || change.SourceGenes.Count == 0)
		{
			return "Asq_Appearance_SourceGeneric".Translate();
		}
		StringBuilder sb = new();
		string separator = "Asq_Appearance_ListSeparator".Translate();
		for (int i = 0; i < change.SourceGenes.Count; i++)
		{
			if (i > 0)
			{
				sb.Append(separator);
			}
			sb.Append(change.SourceGenes[i]?.LabelCap.ToString() ?? string.Empty);
		}
		return "Asq_Appearance_SourceGenes".Translate(sb.ToString());
	}

	/// <summary>兼容入口：解析快照的 EffectiveGenes 并返回模型。</summary>
	public static PreviewAppearanceModel ResolveFromSnapshot(Pawn pawn, PreviewAppearanceSpec baseline, List<GeneDef> beforeActiveGenes, GenePreviewSnapshot snapshot)
	{
		return Resolve(pawn, baseline, beforeActiveGenes, snapshot.Resolution.EffectiveGenes, snapshot);
	}
}