using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 影子 Pawn 层：使用真实 Pawn 对象与原版渲染树，但不生成到地图、不进入存档与世界列表。
/// 常规模式全程只读真实 Pawn；所有写入都发生在影子 Pawn 上，且绝不调用 AddGene / PostMake / PostAdd / OverrideBy。
/// </summary>
internal static class PreviewAppearanceShadowPawn
{
	private const int ShadowSeed = 0x5A17C0DE;

	private static readonly Vector3 PortraitCameraOffset = new(0f, 0f, 0.15f);

	private const float PortraitCameraZoom = 1.1f;

	/// <summary>创建“当前”影子 Pawn：复制目标基线渲染状态与当前真实基因（独立 Gene 实例）。</summary>
	public static Pawn CreateBaseline(Pawn source, PreviewAppearanceSpec baseline)
	{
		Rand.PushState(ShadowSeed);
		try
		{
			Pawn shadow = CreateBaseShadow(source);
			ApplyAppearance(shadow, baseline);
			// HAR：复制真实 Pawn 的 AlienComp 渲染状态（通道 / 变体 / 体饰），再按基线外形同步通道颜色。
			HarCompat.CopyAlienState(source, shadow);
			HarCompat.SyncAlienChannels(shadow, baseline);
			Pawn_GeneTracker? tracker = source.genes;
			if (tracker != null)
			{
				ReplaceGenes(shadow, tracker, tracker.Endogenes, tracker.Xenogenes);
			}
			// FA：复制角色在捏脸窗口保存的脸型 / 眼色 / 第二眼色，基线影子才能显示角色实际眉眼。
			FaCompat.CopyFromSource(source, shadow);
			return shadow;
		}
		finally
		{
			Rand.PopState();
		}
	}

	/// <summary>创建“模拟后”影子 Pawn：同一基线复制 + 模拟结果外形字段 + 模拟基因列表（含覆盖关系）。</summary>
	public static Pawn CreateAfter(Pawn source, PreviewAppearanceSpec after, MockGeneTracker simGenes)
	{
		Rand.PushState(ShadowSeed);
		try
		{
			Pawn shadow = CreateBaseShadow(source);
			ApplyAppearance(shadow, after);
			// HAR：复制真实 Pawn 的 AlienComp 渲染状态，再按模拟后外形同步通道颜色。
			HarCompat.CopyAlienState(source, shadow);
			HarCompat.SyncAlienChannels(shadow, after);
			ReplaceGenes(shadow, source.genes, simGenes.Endogenes, simGenes.Xenogenes);
			// FA：先复制角色自定义脸型 / 眼色，再按模拟基因重算基因脸型并重建贴图（套用 / 解除 EyeballColorDef 眼色）。
			FaCompat.CopyFromSource(source, shadow);
			if (!FaCompat.NotifyGenesChanged(shadow, source))
			{
				FaCompat.ResetForeignFaceTypes(shadow);
			}
			return shadow;
		}
		finally
		{
			Rand.PopState();
		}
	}

	/// <summary>复用已有“模拟后”影子 Pawn：更新外形字段与基因后立即标脏渲染树与肖像缓存。</summary>
	public static void RefreshAfter(Pawn? source, Pawn shadow, PreviewAppearanceSpec after, MockGeneTracker simGenes)
	{
		Rand.PushState(ShadowSeed);
		try
		{
			ApplyAppearance(shadow, after);
			// HAR：复用影子时重新从真实 Pawn 复制 AlienComp 渲染状态，避免上一轮影子渲染写入的变体 / 配色残留，再同步通道。
			HarCompat.CopyAlienState(source, shadow);
			// FA 基因快判需要以影子上一轮实际基因为基准（上一轮渲染可能已改变脸型 / 眼色贴图），必须在替换基因前捕获。
			FaCompat.GeneState? previousFaState = FaCompat.CaptureGeneState(shadow);
			ReplaceGenes(shadow, source?.genes, simGenes.Endogenes, simGenes.Xenogenes);
			HarCompat.SyncAlienChannels(shadow, after);
			// FA：重同步真实角色保存的脸型 / 眼色，消除上一轮渲染或基因脸型留下的残留，再按模拟基因触发重算。
			FaCompat.CopyFromSource(source, shadow);
			if (!FaCompat.NotifyGenesChanged(shadow, previousFaState))
			{
				FaCompat.ResetForeignFaceTypes(shadow);
			}
			MarkDirty(shadow);
		}
		finally
		{
			Rand.PopState();
		}
	}

	/// <summary>创建不含地图身份的基础影子 Pawn，并复制与渲染相关的基线状态。</summary>
	private static Pawn CreateBaseShadow(Pawn source)
	{
		Pawn? shadow = ThingMaker.MakeThing(source.def) as Pawn;
		if (shadow == null)
		{
			throw new InvalidOperationException("ThingMaker.MakeThing 未返回 Pawn: " + source.def?.defName);
		}
		shadow.kindDef = source.kindDef;
		// BS-11：基因 / 种族扩展声明了 forceGender 时影子性别按强制性别（thingDefSwap 种族切换不在影子复刻范围内）。
		Gender? forcedGender = BsCompat.TryGetForcedGender(source);
		shadow.gender = forcedGender ?? source.gender;
		if (source.Name != null)
		{
			shadow.Name = source.Name;
		}
		PawnComponentsUtility.CreateInitialComponents(shadow);

		CopyAgeAndLifeStage(source, shadow);
		CopyStoryForShadow(source, shadow);
		CopyTraits(source, shadow);
		CopyMutantState(source, shadow);
		CopyRenderRelevantHediffs(source, shadow);
		return shadow;
	}

	private static void CopyAgeAndLifeStage(Pawn source, Pawn shadow)
	{
		try
		{
			shadow.ageTracker.BirthAbsTicks = source.ageTracker.BirthAbsTicks;
			shadow.ageTracker.AgeBiologicalTicks = source.ageTracker.AgeBiologicalTicks;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 复制影子角色年龄失败: " + ex.Message, 0x5A170001);
		}
		try
		{
			int lifeStageIndex = PreviewAppearanceReflection.GetCachedLifeStageIndex(source.ageTracker);
			if (lifeStageIndex < 0)
			{
				lifeStageIndex = source.ageTracker.CurLifeStageIndex;
			}
			shadow.ageTracker.LockCurrentLifeStageIndex(lifeStageIndex);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 锁定影子角色生命阶段失败: " + ex.Message, 0x5A170009);
		}
	}

	private static void CopyStoryForShadow(Pawn source, Pawn shadow)
	{
		try
		{
			Pawn_StoryTracker src = source.story;
			Pawn_StoryTracker dst = shadow.story;
			if (src == null || dst == null)
			{
				return;
			}
			PreviewAppearanceReflection.SetBackstories(dst, PreviewAppearanceReflection.GetChildhood(src), PreviewAppearanceReflection.GetAdulthood(src));
			dst.title = src.title;
			dst.birthLastName = src.birthLastName;
			dst.favoriteColor = src.favoriteColor;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 复制影子角色背景故事失败: " + ex.Message, 0x5A170002);
		}
	}

	private static void CopyTraits(Pawn source, Pawn shadow)
	{
		try
		{
			Pawn_StoryTracker src = source.story;
			Pawn_StoryTracker dst = shadow.story;
			if (src?.traits?.allTraits == null || dst?.traits == null)
			{
				return;
			}
			dst.traits.allTraits.Clear();
			for (int i = 0; i < src.traits.allTraits.Count; i++)
			{
				Trait trait = src.traits.allTraits[i];
				if (trait?.def == null)
				{
					continue;
				}
				Trait clone = new(trait.def, trait.Degree, trait.ScenForced)
				{
					pawn = shadow,
					suppressedByTrait = trait.suppressedByTrait,
					sourceGene = trait.sourceGene,
					suppressedByGene = trait.suppressedByGene
				};
				dst.traits.allTraits.Add(clone);
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 复制影子角色特性失败: " + ex.Message, 0x5A170003);
		}
	}

	private static void CopyMutantState(Pawn source, Pawn shadow)
	{
		try
		{
			if (source.mutant == null)
			{
				return;
			}
			Pawn_MutantTracker tracker = new(shadow);
			PreviewAppearanceReflection.SetMutantDef(tracker, source.mutant.Def);
			tracker.rotStage = source.mutant.rotStage;
			PreviewAppearanceReflection.SetMutantHasTurned(tracker, PreviewAppearanceReflection.GetMutantHasTurned(source.mutant));
			shadow.mutant = tracker;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 复制影子角色突变体状态失败: " + ex.Message, 0x5A170004);
		}
	}

	private static void CopyRenderRelevantHediffs(Pawn source, Pawn shadow)
	{
		try
		{
			List<Hediff>? srcHediffs = source.health?.hediffSet?.hediffs;
			if (srcHediffs == null || shadow.health?.hediffSet == null)
			{
				return;
			}
			BodyDef srcBody = source.RaceProps.body;
			BodyDef dstBody = shadow.RaceProps.body;
			List<BodyPartRecord> srcParts = srcBody.AllParts;
			List<BodyPartRecord> dstParts = dstBody.AllParts;

			Hediff? srcMutantHediff = source.mutant?.Hediff;
			List<Hediff> dstHediffs = shadow.health.hediffSet.hediffs;
			// 影子 Pawn 的 Hediff 构造只影响影子自身；用固定种子隔离，避免消耗全局 Rand 流。
			Rand.PushState(ShadowSeed);
			try
			{
				// 先复制缺失部位：缺失头会驱动 HeadStump，缺失肢体影响体型相关渲染。
				for (int i = 0; i < srcHediffs.Count; i++)
				{
					Hediff h = srcHediffs[i];
					if (h is not Hediff_MissingPart || h.def == null || h.Part == null)
					{
						continue;
					}
					BodyPartRecord? part = MapPart(h.Part, srcParts, dstParts);
					if (part == null || shadow.health.hediffSet.PartIsMissing(part))
					{
						continue;
					}
					try
					{
						Hediff copy = CreateHediff(h.def, shadow, part);
						copy.Severity = h.Severity;
						if (copy is Hediff_MissingPart copyMissing && h is Hediff_MissingPart srcMissing)
						{
							copyMissing.lastInjury = srcMissing.lastInjury;
							copyMissing.IsFresh = srcMissing.IsFresh;
						}
						// 不走 AddDirect：避免触发 PostAdd（义体 PostAdd 会申请全局 Hediff ID 并改写影子部位状态），影子只镜像源人物列表。
						dstHediffs.Add(copy);
					}
					catch (Exception ex)
					{
						Log.ErrorOnce("[AsqGeneAssemblerPreview] 复制影子角色缺失部位失败（" + h.def.defName + "）: " + ex.Message, 0x5A170005);
					}
				}

				// 再复制带有渲染节点 / 肤色染色 / 义体的 Hediff；疾病等非视觉状态不复制。
				for (int i = 0; i < srcHediffs.Count; i++)
				{
					Hediff h = srcHediffs[i];
					bool isMutantHediff = srcMutantHediff != null && ReferenceEquals(h, srcMutantHediff);
					if (h is Hediff_MissingPart || (!isMutantHediff && !IsRenderRelevantHediff(h)))
					{
						continue;
					}
					BodyPartRecord? part = null;
					if (h.Part != null)
					{
						part = MapPart(h.Part, srcParts, dstParts);
						if (part == null)
						{
							continue;
						}
					}
					try
					{
						Hediff copy = CreateHediff(h.def, shadow, part);
						copy.CopyFrom(h);
						if (copy is Hediff_Shambler copyShambler && h is Hediff_Shambler srcShambler)
						{
							copyShambler.headRotation = srcShambler.headRotation;
						}
						dstHediffs.Add(copy);
						if (isMutantHediff && shadow.mutant != null)
						{
							PreviewAppearanceReflection.SetMutantHediff(shadow.mutant, copy);
						}
					}
					catch (Exception ex)
					{
						Log.ErrorOnce("[AsqGeneAssemblerPreview] 复制影子角色渲染 Hediff 失败（" + h.def.defName + "）: " + ex.Message, 0x5A170006);
					}
				}
				shadow.health.hediffSet.DirtyCache();
			}
			finally
			{
				Rand.PopState();
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 复制影子角色健康渲染状态失败: " + ex.Message, 0x5A170007);
		}
	}

	private static bool IsRenderRelevantHediff(Hediff h)
	{
		if (h?.def == null || !h.Visible)
		{
			return false;
		}
		if (h is Hediff_AddedPart || h is Hediff_Implant)
		{
			return true;
		}
		return h.def.HasDefinedGraphicProperties
			|| h.def.skinColorTint.HasValue
			|| h.def.skinColorOverride.HasValue;
	}

	private static BodyPartRecord? MapPart(BodyPartRecord sourcePart, List<BodyPartRecord> srcParts, List<BodyPartRecord> dstParts)
	{
		int index = srcParts.IndexOf(sourcePart);
		if (index < 0 || index >= dstParts.Count)
		{
			return null;
		}
		return dstParts[index];
	}

	/// <summary>不申请全局 loadID 的 Hediff 构造（不调用 HediffMaker.MakeHediff）。</summary>
	private static Hediff CreateHediff(HediffDef def, Pawn pawn, BodyPartRecord? part)
	{
		Hediff? hediff = Activator.CreateInstance(def.hediffClass) as Hediff;
		if (hediff == null)
		{
			throw new InvalidOperationException("无法实例化 Hediff 类型: " + def.hediffClass);
		}
		hediff.def = def;
		hediff.pawn = pawn;
		hediff.Part = part;
		hediff.loadID = 0;
		hediff.PostMake();
		return hediff;
	}

	/// <summary>把外形字段写入影子 Pawn 的 story / style（不使用会联动基因的公开 HairColor 等 setter）。</summary>
	public static void ApplyAppearance(Pawn shadow, PreviewAppearanceSpec spec, bool restoreRealPawn = false)
	{
		Pawn_StoryTracker? story = shadow.story;
		if (story != null)
		{
			story.bodyType = spec.BodyType;
			story.headType = spec.HeadType;
			story.hairDef = spec.HairDef;
			story.furDef = spec.FurDef;
			PreviewAppearanceReflection.SetStoryHairColor(story, spec.HairColor);
			if (restoreRealPawn && !spec.SkinColorBaseInitialized)
			{
				// 进入调试前该私有字段本就是 null（仅展示模型用了兜底色），恢复时保持未初始化而不是写入兜底色。
				PreviewAppearanceReflection.ClearStorySkinColorBase(story);
			}
			else
			{
				PreviewAppearanceReflection.SetStorySkinColorBase(story, spec.SkinColorBase);
			}
			story.skinColorOverride = spec.SkinColorOverride;
		}
		Pawn_StyleTracker? style = shadow.style;
		if (style != null)
		{
			style.beardDef = spec.BeardDef ?? BeardDefOf.NoBeard;
			PreviewAppearanceReflection.SetTattoos(style, spec.FaceTattoo, spec.BodyTattoo);
		}
	}

	/// <summary>
	/// 新建独立 Pawn_GeneTracker 并装入按原顺序克隆的 Gene 对象：不调用 Gene.PostMake / PostAdd / Remove / OverrideBy，
	/// 不申请 loadID，只恢复 def、pawn 与 overriddenByGene 关系。
	/// </summary>
	private static void ReplaceGenes(Pawn shadow, Pawn_GeneTracker? sourceTracker, List<Gene> endoSource, List<Gene> xenoSource)
	{
		Pawn_GeneTracker tracker = new(shadow);
		if (sourceTracker != null)
		{
			// 仅用于渲染节点可能读取的异种人元数据；不触发任何真实 API。
			tracker.xenotypeName = sourceTracker.xenotypeName;
			tracker.iconDef = sourceTracker.iconDef;
			tracker.hybrid = sourceTracker.hybrid;
			PreviewAppearanceReflection.SetXenotype(tracker, PreviewAppearanceReflection.GetXenotype(sourceTracker));
		}
		Dictionary<Gene, Gene> map = new();
		Dictionary<Gene, Gene?> detached = new();
		if (endoSource != null)
		{
			CopyGenesInto(shadow, endoSource, tracker.Endogenes, map);
		}
		if (xenoSource != null)
		{
			CopyGenesInto(shadow, xenoSource, tracker.Xenogenes, map);
		}
		foreach (KeyValuePair<Gene, Gene> pair in map)
		{
			Gene? overrider = pair.Key.overriddenByGene;
			if (overrider == null)
			{
				continue;
			}
			Gene? clonedOverrider;
			if (!map.TryGetValue(overrider, out clonedOverrider))
			{
				if (!detached.TryGetValue(overrider, out clonedOverrider))
				{
					clonedOverrider = overrider.def != null ? CreateDetachedGene(shadow, overrider.def) : null;
					detached[overrider] = clonedOverrider;
				}
			}
			if (clonedOverrider != null)
			{
				pair.Value.overriddenByGene = clonedOverrider;
			}
		}
		shadow.genes = tracker;
	}

	private static void CopyGenesInto(Pawn shadow, List<Gene> source, List<Gene> target, Dictionary<Gene, Gene> map)
	{
		for (int i = 0; i < source.Count; i++)
		{
			Gene gene = source[i];
			if (gene?.def == null)
			{
				continue;
			}
			Gene clone = CreateDetachedGene(shadow, gene.def);
			clone.passionPreAdd = gene.passionPreAdd;
			target.Add(clone);
			map[gene] = clone;
		}
	}

	private static Gene CreateDetachedGene(Pawn shadow, GeneDef def)
	{
		Gene? gene = null;
		Type geneType = def.geneClass ?? typeof(Gene);
		try
		{
			gene = Activator.CreateInstance(geneType) as Gene;
		}
		catch
		{
			gene = null;
		}
		gene ??= new Gene();
		gene.def = def;
		gene.pawn = shadow;
		gene.loadID = 0;
		return gene;
	}

	/// <summary>让影子 / 真实 Pawn 的渲染树立即重建并标脏肖像缓存（不使用延迟的 SetAllGraphicsDirty）。</summary>
	public static void MarkDirty(Pawn pawn)
	{
		try
		{
			pawn.Drawer?.renderer?.renderTree?.SetDirty();
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 标记渲染树失败: " + ex.Message, 0x5A170008);
		}
		PortraitsCache.SetDirty(pawn);
	}

	/// <summary>
	/// 通过原版 PortraitsCache 渲染肖像：固定隐藏头饰与服装、站立姿态、透明背景，返回可绘制的 RenderTexture。
	/// 调用方应只在 Repaint 事件中调用，并自行缓存失败标记。
	/// </summary>
	public static RenderTexture? GetPortrait(Pawn pawn, Vector2 size, Rot4 rotation)
	{
		// 渲染阶段可能触发 FA 的延迟逻辑（首次初始化或基因脸型重选时 SetRandomFaceType / 随机眼色会抽取全局 Rand），
		// 与影子创建阶段一样用固定种子隔离并还原全局 Rand 流，避免预览操作影响游戏随机序列。
		Rand.PushState(ShadowSeed);
		try
		{
			return PortraitsCache.Get(
				pawn,
				size,
				rotation,
				PortraitCameraOffset,
				PortraitCameraZoom,
				supersample: true,
				compensateForUIScale: true,
				renderHeadgear: false,
				renderClothes: false,
				overrideApparelColors: null,
				overrideHairColor: null,
				stylingStation: true,
				healthStateOverride: PawnHealthState.Mobile);
		}
		finally
		{
			Rand.PopState();
		}
	}
}