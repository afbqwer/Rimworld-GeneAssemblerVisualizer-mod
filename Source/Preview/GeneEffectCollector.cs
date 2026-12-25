using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// L1 效果画像收集器：全工程唯一读取 GeneDef 效果字段的地方。
/// 上下文规则：
/// <list type="bullet">
/// <item>Pawn 非空：构造 StatRequest，评估基因 Active、条件 Applies、能力上限 EvaluateSetMax；</item>
/// <item>Pawn 为空：全部按基因自身生效处理，条件标记未评估，依赖角色状态的 setMax 标注为动态；</item>
/// <item>不调用任何会修改真实游戏状态、实例化 Pawn/Gene 的方法。</item>
/// </list>
/// </summary>
internal static class GeneEffectCollector
{
	/// <summary>从带来源的基因条目收集效果画像。</summary>
	public static GeneEffectProfile Collect(IReadOnlyList<GeneSourceEntry> entries, Pawn? pawn)
	{
		GeneEffectProfile profile = new();
		if (entries == null || entries.Count == 0)
		{
			return profile;
		}

		StatRequest? req = pawn != null ? StatRequest.For(pawn) : null;
		List<GeneDef> activeGeneDefs = new(entries.Count);
		for (int i = 0; i < entries.Count; i++)
		{
			GeneSourceEntry entry = entries[i];
			GeneDef? def = entry.Gene;
			if (def == null)
			{
				continue;
			}
			// AG-02：自我替换基因结果随机不确定，不进入生效画像；条件门禁基因在无 pawn 上下文未确认，同样不计入。
			// 有 pawn 路径条件门禁基因走既有 IsActive 读取真实 Active。
			if (AgCompat.IsSelfReplacingDef(def)
				|| (pawn == null && AgCompat.IsConditionUnconfirmedDef(def)))
			{
				continue;
			}
			// Instance 为 null（汇总模式）时按基因自身生效处理；有实例时走纯数据 Active 规则。
			bool active = entry.Instance == null || PreviewGeneRules.IsActive(entry.Instance, pawn);
			if (!active)
			{
				continue;
			}
			activeGeneDefs.Add(def);

			CollectStats(profile, def, req);
			CollectCapacities(profile, def, pawn);
			CollectAptitudes(profile, def);
			CollectPassions(profile, def);
			CollectTraits(profile, def);
			CollectAbilities(profile, def);
			CollectDamageFactors(profile, def);
			CollectBiostats(profile, def);
			CollectOtherEffects(profile, def);
		}

		// F-04：情绪 / 想法依赖“整组生效基因”（requiredGenes 需全部生效、nullifyingGenes 任一命中），
		// 必须在逐基因收集完成后按生效集合统一扫描。
		GeneThoughtRules.Collect(profile, activeGeneDefs);

		return profile;
	}

	/// <summary>便捷重载：从 Gene 实例列表收集，按统一来源标记条目。</summary>
	public static GeneEffectProfile Collect(IReadOnlyList<Gene>? genes, Pawn? pawn, GeneOrigin origin)
	{
		List<GeneSourceEntry> entries = GeneSourceEntry.FromGeneInstances(genes, origin);
		return Collect(entries, pawn);
	}

	// ------------------------------------------------------------ 属性修正

	private struct GeneModifier
	{
		public float Offset;

		public float Factor;

		public bool HasAny => !GeneEffectFormatting.IsZero(Offset) || !GeneEffectFormatting.IsOne(Factor);
	}

	private static void CollectStats(GeneEffectProfile profile, GeneDef def, StatRequest? req)
	{
		Dictionary<StatDef, GeneModifier>? direct = CollectModifiers(def.statOffsets, def.statFactors);
		if (direct != null)
		{
			AddToStats(profile, def, direct, null);
		}

		// AG-03：VEF 扩展挂载的 Hediff 属于运行时连锁附带效果，其属性 / 系数不折入任何统计，仅在“其他效果”作文字提示。

		List<ConditionalStatAffecter>? affecters = def.conditionalStatAffecters;
		if (affecters == null)
		{
			return;
		}
		for (int i = 0; i < affecters.Count; i++)
		{
			ConditionalStatAffecter? affecter = affecters[i];
			if (affecter == null)
			{
				continue;
			}
			Dictionary<StatDef, GeneModifier>? conditional = CollectModifiers(affecter.statOffsets, affecter.statFactors);
			string? label = SafeConditionLabel(affecter);
			bool evaluated = req != null;
			bool applies = false;
			if (req != null)
			{
				applies = AppliesSafe(affecter, req.Value);
			}
			if (conditional == null)
			{
				continue;
			}
			foreach (KeyValuePair<StatDef, GeneModifier> pair in conditional)
			{
				profile.ConditionalStats.Add(new ConditionalStatEffect
				{
					Gene = def,
					ConditionLabel = label,
					Stat = pair.Key,
					Offset = pair.Value.Offset,
					Factor = pair.Value.Factor,
					Evaluated = evaluated,
					Applies = applies
				});
			}
			// 已评估且生效的条件修正，按现有行为折入 Stats 净修正。
			if (applies)
			{
				AddToStats(profile, def, conditional, label);
			}
		}
	}

	private static Dictionary<StatDef, GeneModifier>? CollectModifiers(List<StatModifier>? offsets, List<StatModifier>? factors)
	{
		Dictionary<StatDef, GeneModifier>? map = null;
		AddModifiers(offsets, isFactor: false, ref map);
		AddModifiers(factors, isFactor: true, ref map);
		return map;
	}

	private static void AddModifiers(List<StatModifier>? modifiers, bool isFactor, ref Dictionary<StatDef, GeneModifier>? map)
	{
		if (modifiers == null)
		{
			return;
		}
		for (int i = 0; i < modifiers.Count; i++)
		{
			StatModifier? modifier = modifiers[i];
			StatDef? stat = modifier?.stat;
			if (stat == null || !GeneEffectFormatting.ShouldShowStat(stat))
			{
				continue;
			}
			float value = modifier!.value;
			if (isFactor)
			{
				if (GeneEffectFormatting.IsOne(value))
				{
					continue;
				}
			}
			else if (GeneEffectFormatting.IsZero(value))
			{
				continue;
			}

			map ??= new Dictionary<StatDef, GeneModifier>();
			// 结构体默认值 Factor 为 0，新条目必须把乘法基准初始化为 1（否则所有系数净修正都会变成 0，显示为 0%）。
			GeneModifier entry = map.TryGetValue(stat, out GeneModifier existing) ? existing : new GeneModifier { Factor = 1f };
			if (isFactor)
			{
				entry.Factor *= value;
			}
			else
			{
				entry.Offset += value;
			}
			map[stat] = entry;
		}
	}

	private static void AddToStats(GeneEffectProfile profile, GeneDef def,
		Dictionary<StatDef, GeneModifier> modifiers, string? conditionLabel)
	{
		foreach (KeyValuePair<StatDef, GeneModifier> pair in modifiers)
		{
			GeneModifier modifier = pair.Value;
			if (!modifier.HasAny)
			{
				continue;
			}
			if (!profile.Stats.TryGetValue(pair.Key, out StatNetEffect? accumulator))
			{
				accumulator = new StatNetEffect();
				profile.Stats[pair.Key] = accumulator;
			}
			accumulator.Offset += modifier.Offset;
			accumulator.Factor *= modifier.Factor;
			accumulator.Sources.Add(new GeneEffectSource(def, modifier.Offset, modifier.Factor, conditionLabel));
		}
	}

	// ------------------------------------------------------------ 能力修正

	private static void CollectCapacities(GeneEffectProfile profile, GeneDef def, Pawn? pawn)
	{
		List<PawnCapacityModifier>? capMods = def.capMods;
		if (capMods == null)
		{
			return;
		}
		for (int i = 0; i < capMods.Count; i++)
		{
			PawnCapacityModifier? modifier = capMods[i];
			if (modifier?.capacity == null)
			{
				continue;
			}
			PawnCapacityDef capacity = modifier.capacity;
			float setMax = 999f;
			bool dynamic = false;
			if (modifier.SetMaxDefined)
			{
				if (pawn != null)
				{
					setMax = EvaluateSetMaxSafe(modifier, pawn, def);
				}
				else if (modifier.setMaxCurveOverride == null || modifier.setMaxCurveEvaluateStat == null)
				{
					// F-15：与 EvaluateSetMax 一致，只有曲线与求值属性都非空才依赖角色状态；
					// 仅设曲线但缺少求值属性时 EvaluateSetMax 直接返回静态 setMax，这里也必须按静态上限处理。
					setMax = modifier.setMax;
				}
				else
				{
					dynamic = true;
				}
			}
			bool hasAny = !GeneEffectFormatting.IsZero(modifier.offset)
				|| !GeneEffectFormatting.IsOne(modifier.postFactor)
				|| Math.Abs(setMax - 999f) > GeneEffectFormatting.Epsilon
				|| dynamic;
			if (!hasAny)
			{
				continue;
			}

			if (!profile.Capacities.TryGetValue(capacity, out CapacityNetEffect? accumulator))
			{
				accumulator = new CapacityNetEffect();
				profile.Capacities[capacity] = accumulator;
			}
			accumulator.Offset += modifier.offset;
			accumulator.Factor *= modifier.postFactor;
			if (setMax < accumulator.SetMax)
			{
				accumulator.SetMax = setMax;
			}
			accumulator.SetMaxDynamic |= dynamic;
			accumulator.Sources.Add(new CapacityEffectSource(def, modifier.offset, modifier.postFactor, setMax, dynamic));
		}
	}

	private static float EvaluateSetMaxSafe(PawnCapacityModifier modifier, Pawn pawn, GeneDef def)
	{
		try
		{
			return modifier.EvaluateSetMax(pawn);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 预览能力上限求值失败 (" + def.defName + "):\n" + ex,
				GeneEffectFormatting.StableHash("SetMax:" + def.defName));
			return 999f;
		}
	}

	// ------------------------------------------------------------ 适配 / 兴趣 / 特性 / 能力

	private static void CollectAptitudes(GeneEffectProfile profile, GeneDef def)
	{
		List<Aptitude>? aptitudes = def.aptitudes;
		if (aptitudes == null)
		{
			return;
		}
		for (int i = 0; i < aptitudes.Count; i++)
		{
			Aptitude? aptitude = aptitudes[i];
			SkillDef? skill = aptitude?.skill;
			if (skill == null)
			{
				continue;
			}
			if (!profile.Aptitudes.TryGetValue(skill, out AptitudeNetEffect? accumulator))
			{
				accumulator = new AptitudeNetEffect();
				profile.Aptitudes[skill] = accumulator;
			}
			accumulator.Level += aptitude!.level;
			accumulator.Sources.Add(def);
		}
	}

	private static void CollectPassions(GeneEffectProfile profile, GeneDef def)
	{
		PassionMod? passionMod = def.passionMod;
		if (passionMod == null)
		{
			return;
		}
		profile.Passions.Add(new PassionEffect
		{
			Gene = def,
			Skill = passionMod.skill,
			ModType = passionMod.modType,
			Mod = passionMod
		});
	}

	private static void CollectTraits(GeneEffectProfile profile, GeneDef def)
	{
		AddTraitList(profile, def, def.forcedTraits, forced: true);
		AddTraitList(profile, def, def.suppressedTraits, forced: false);
	}

	private static void AddTraitList(GeneEffectProfile profile, GeneDef def, List<GeneticTraitData>? traits, bool forced)
	{
		if (traits == null)
		{
			return;
		}
		for (int i = 0; i < traits.Count; i++)
		{
			GeneticTraitData? data = traits[i];
			if (data?.def == null)
			{
				continue;
			}
			profile.Traits.Add(new TraitEffect
			{
				Trait = data.def,
				Gene = def,
				Degree = data.degree,
				Forced = forced,
				Suppressed = !forced
			});
		}
	}

	private static void CollectAbilities(GeneEffectProfile profile, GeneDef def)
	{
		List<AbilityDef>? abilities = def.abilities;
		if (abilities == null)
		{
			return;
		}
		for (int i = 0; i < abilities.Count; i++)
		{
			AbilityDef? ability = abilities[i];
			if (ability == null)
			{
				continue;
			}
			profile.Abilities.Add(new AbilityEffect
			{
				Ability = ability,
				Gene = def
			});
		}
	}

	// ------------------------------------------------------------ 伤害系数 / 生物统计

	private static void CollectDamageFactors(GeneEffectProfile profile, GeneDef def)
	{
		List<DamageFactor>? damageFactors = def.damageFactors;
		if (damageFactors == null)
		{
			return;
		}
		for (int i = 0; i < damageFactors.Count; i++)
		{
			DamageFactor? factor = damageFactors[i];
			DamageDef? damageDef = factor?.damageDef;
			if (damageDef == null || GeneEffectFormatting.IsOne(factor!.factor))
			{
				continue;
			}
			if (!profile.DamageFactors.TryGetValue(damageDef, out DamageFactorNetEffect? accumulator))
			{
				accumulator = new DamageFactorNetEffect();
				profile.DamageFactors[damageDef] = accumulator;
			}
			accumulator.Factor *= factor.factor;
			accumulator.Sources.Add(new DamageFactorSource(def, factor.factor));
		}
	}

	private static void CollectBiostats(GeneEffectProfile profile, GeneDef def)
	{
		profile.Biostats.Complexity += def.biostatCpx;
		profile.Biostats.Metabolism += def.biostatMet;
		profile.Biostats.Archites += def.biostatArc;
	}

	// ------------------------------------------------------------ 其余效果

	private static void CollectOtherEffects(GeneEffectProfile profile, GeneDef def)
	{
		if (!GeneEffectFormatting.IsZero(def.painOffset))
		{
			AddNumber(profile, def, OtherEffectKind.PainOffset, def.painOffset);
		}
		if (!GeneEffectFormatting.IsOne(def.painFactor))
		{
			AddNumber(profile, def, OtherEffectKind.PainFactor, def.painFactor);
		}
		if (!GeneEffectFormatting.IsOne(def.foodPoisoningChanceFactor))
		{
			AddNumber(profile, def, OtherEffectKind.FoodPoisoningChanceFactor, def.foodPoisoningChanceFactor);
		}
		if (!GeneEffectFormatting.IsOne(def.lovinMTBFactor))
		{
			AddNumber(profile, def, OtherEffectKind.LovinMTBFactor, def.lovinMTBFactor);
		}
		if (!GeneEffectFormatting.IsOne(def.socialFightChanceFactor))
		{
			AddNumber(profile, def, OtherEffectKind.SocialFightChanceFactor, def.socialFightChanceFactor);
		}
		if (!GeneEffectFormatting.IsOne(def.aggroMentalBreakSelectionChanceFactor))
		{
			AddNumber(profile, def, OtherEffectKind.AggroMentalBreakSelectionChanceFactor, def.aggroMentalBreakSelectionChanceFactor);
		}
		if (def.mentalBreakMtbDays > 0f)
		{
			AddNumber(profile, def, OtherEffectKind.MentalBreakMtbDays, def.mentalBreakMtbDays);
		}
		if (def.mentalBreakDef != null)
		{
			AddRef(profile, def, OtherEffectKind.MentalBreakDef, def.mentalBreakDef);
		}
		if (!GeneEffectFormatting.IsOne(def.prisonBreakMTBFactor))
		{
			AddNumber(profile, def, OtherEffectKind.PrisonBreakMTBFactor, def.prisonBreakMTBFactor);
		}
		if (!GeneEffectFormatting.IsOne(def.missingGeneRomanceChanceFactor))
		{
			AddNumber(profile, def, OtherEffectKind.MissingGeneRomanceChanceFactor, def.missingGeneRomanceChanceFactor);
		}
		if (def.ignoreDarkness)
		{
			AddFlag(profile, def, OtherEffectKind.IgnoreDarkness);
		}
		if (def.dislikesSunlight)
		{
			AddFlag(profile, def, OtherEffectKind.DislikesSunlight);
		}
		if (def.immuneToToxGasExposure)
		{
			AddFlag(profile, def, OtherEffectKind.ImmuneToToxGasExposure);
		}
		if (def.immuneToVacuumBurns)
		{
			AddFlag(profile, def, OtherEffectKind.ImmuneToVacuumBurns);
		}
		if (def.preventPermanentWounds)
		{
			AddFlag(profile, def, OtherEffectKind.PreventPermanentWounds);
		}
		if (def.dontMindRawFood)
		{
			AddFlag(profile, def, OtherEffectKind.DontMindRawFood);
		}
		if (def.sterilize)
		{
			AddFlag(profile, def, OtherEffectKind.Sterilize);
		}

		AddDefList(profile, def, def.enablesNeeds, OtherEffectKind.EnablesNeed);
		AddDefList(profile, def, def.disablesNeeds, OtherEffectKind.DisablesNeed);

		if (def.disabledWorkTags != WorkTags.None)
		{
			profile.OtherEffects.Add(new OtherEffect
			{
				Gene = def,
				Kind = OtherEffectKind.DisabledWorkTags,
				WorkTags = def.disabledWorkTags
			});
		}

		if (!GeneEffectFormatting.IsZero(def.resourceLossPerDay) && !def.resourceLabel.NullOrEmpty())
		{
			profile.OtherEffects.Add(new OtherEffect
			{
				Gene = def,
				Kind = OtherEffectKind.ResourceLossPerDay,
				HasNumber = true,
				Number = def.resourceLossPerDay,
				Text = def.resourceLabel
			});
		}

		if (def.chemical != null)
		{
			AddRef(profile, def, OtherEffectKind.Chemical, def.chemical);
			// 系数类效果携带 chemical 引用，供汇总在成瘾免疫等场景显示具体化学物质名称。
			if (!GeneEffectFormatting.IsOne(def.addictionChanceFactor))
			{
				AddNumber(profile, def, OtherEffectKind.AddictionChanceFactor, def.addictionChanceFactor, def.chemical);
			}
			if (!GeneEffectFormatting.IsOne(def.overdoseChanceFactor))
			{
				AddNumber(profile, def, OtherEffectKind.OverdoseChanceFactor, def.overdoseChanceFactor, def.chemical);
			}
			if (!GeneEffectFormatting.IsOne(def.toleranceBuildupFactor))
			{
				AddNumber(profile, def, OtherEffectKind.ToleranceBuildupFactor, def.toleranceBuildupFactor, def.chemical);
			}
		}

		List<string>? customDescriptions = def.customEffectDescriptions;
		if (customDescriptions != null)
		{
			for (int i = 0; i < customDescriptions.Count; i++)
			{
				string? text = customDescriptions[i];
				if (!text.NullOrEmpty())
				{
					profile.OtherEffects.Add(new OtherEffect
					{
						Gene = def,
						Kind = OtherEffectKind.CustomEffectDescription,
						Text = text
					});
				}
			}
		}

		// BS-04：我方未建模的第三方扩展兜底一行，提示详见基因提示，不在汇总里重复整段描述。
		if (BsCompat.HasUnsupportedExtension(def))
		{
			profile.OtherEffects.Add(new OtherEffect
			{
				Gene = def,
				Kind = OtherEffectKind.UnsupportedExtension,
				Text = "Asq_Summary_Other_UnsupportedExtension_Note".Translate()
			});
		}

		if (def.hairColorOverride.HasValue)
		{
			profile.OtherEffects.Add(new OtherEffect
			{
				Gene = def,
				Kind = OtherEffectKind.HairColorOverride,
				Color = def.hairColorOverride.Value
			});
		}
		if (def.skinColorBase.HasValue)
		{
			profile.OtherEffects.Add(new OtherEffect
			{
				Gene = def,
				Kind = OtherEffectKind.SkinColorBase,
				Color = def.skinColorBase.Value
			});
		}
		if (def.skinColorOverride.HasValue)
		{
			profile.OtherEffects.Add(new OtherEffect
			{
				Gene = def,
				Kind = OtherEffectKind.SkinColorOverride,
				Color = def.skinColorOverride.Value
			});
		}
		if (def.bodyType.HasValue)
		{
			profile.OtherEffects.Add(new OtherEffect
			{
				Gene = def,
				Kind = OtherEffectKind.BodyType,
				HasNumber = true,
				Number = (float)def.bodyType.Value
			});
		}
		AddDefList(profile, def, def.forcedHeadTypes, OtherEffectKind.ForcedHeadTypes);
		if (def.fur != null)
		{
			AddRef(profile, def, OtherEffectKind.Fur, def.fur);
		}
		if (def.skinIsHairColor)
		{
			AddFlag(profile, def, OtherEffectKind.SkinIsHairColor);
		}
		if (!def.renderNodeProperties.NullOrEmpty())
		{
			AddFlag(profile, def, OtherEffectKind.RenderNodeProperties);
		}
		if (def.hairTagFilter != null)
		{
			AddFlag(profile, def, OtherEffectKind.HairTagFilter);
		}
		if (def.beardTagFilter != null)
		{
			AddFlag(profile, def, OtherEffectKind.BeardTagFilter);
		}
		if (def.forcedHair != null)
		{
			AddRef(profile, def, OtherEffectKind.ForcedHair, def.forcedHair);
		}
		if (def.womenCanHaveBeards)
		{
			AddFlag(profile, def, OtherEffectKind.WomenCanHaveBeards);
		}
		AddDefList(profile, def, def.makeImmuneTo, OtherEffectKind.MakeImmuneTo);
		AddDefList(profile, def, def.hediffGiversCannotGive, OtherEffectKind.HediffGiversCannotGive);
		// AG-03：VEF 扩展挂载的附带 Hediff 仅作文字提示，其阶段属性 / 系数不进入属性区 / 数值差 / 代谢 / 复杂度任何统计。
		AddDefList(profile, def, AgCompat.GetExtensionHediffDefs(def), OtherEffectKind.AttachedHediff);
		if (def.biologicalAgeTickFactorFromAgeCurve != null)
		{
			// P3-04：保存曲线点（拷贝，避免后续被原版排序 / 修改影响），展示期逐点输出。
			profile.OtherEffects.Add(new OtherEffect
			{
				Gene = def,
				Kind = OtherEffectKind.BiologicalAgeCurve,
				CurvePoints = new List<CurvePoint>(def.biologicalAgeTickFactorFromAgeCurve.Points)
			});
		}
		if (def.neverGrayHair)
		{
			AddFlag(profile, def, OtherEffectKind.NeverGrayHair);
		}
		// tattoosVisible 默认 true，仅显式隐藏时记录。
		if (!def.tattoosVisible)
		{
			AddFlag(profile, def, OtherEffectKind.TattoosHidden);
		}
		// P3-05：minAgeActive 不再作为独立“其他效果”行采集，改为展示期附加到来源基因 tooltip 与瓦片状态。
	}

	private static void AddNumber(GeneEffectProfile profile, GeneDef def, OtherEffectKind kind, float number, Def? refDef = null)
	{
		profile.OtherEffects.Add(new OtherEffect
		{
			Gene = def,
			Kind = kind,
			HasNumber = true,
			Number = number,
			RefDef = refDef
		});
	}

	private static void AddRef(GeneEffectProfile profile, GeneDef def, OtherEffectKind kind, Def? refDef)
	{
		profile.OtherEffects.Add(new OtherEffect
		{
			Gene = def,
			Kind = kind,
			RefDef = refDef
		});
	}

	private static void AddFlag(GeneEffectProfile profile, GeneDef def, OtherEffectKind kind)
	{
		profile.OtherEffects.Add(new OtherEffect
		{
			Gene = def,
			Kind = kind
		});
	}

	private static void AddDefList<TDef>(GeneEffectProfile profile, GeneDef def, List<TDef>? defs, OtherEffectKind kind)
		where TDef : Def
	{
		if (defs == null)
		{
			return;
		}
		for (int i = 0; i < defs.Count; i++)
		{
			TDef? item = defs[i];
			if (item == null)
			{
				continue;
			}
			AddRef(profile, def, kind, item);
		}
	}

	// ------------------------------------------------------------ 异常安全辅助

	private static bool AppliesSafe(ConditionalStatAffecter affecter, StatRequest req)
	{
		try
		{
			return affecter.Applies(req);
		}
		catch (Exception ex)
		{
			Type type = affecter.GetType();
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 预览条件属性修正失败 (" + type.FullName + "):\n" + ex,
				GeneEffectFormatting.StableHash(type.FullName));
			return false;
		}
	}

	private static string? SafeConditionLabel(ConditionalStatAffecter affecter)
	{
		try
		{
			return affecter.Label;
		}
		catch
		{
			return null;
		}
	}
}
