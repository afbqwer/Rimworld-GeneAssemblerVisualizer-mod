using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

public static class GenePreviewTraits
{
	public enum PillKind
	{
		Normal,
		GeneColored,
		/// <summary>真实 pawn 当前已被基因/特性抑制（原版角色卡同样显示为灰色）。</summary>
		Suppressed,
		WouldBeAdded,
		/// <summary>角色原本拥有但被抑制的特性，预览后不再被抑制而恢复生效（不是由基因新赋予）。</summary>
		WouldBeUnsuppressed,
		WouldBeRemoved
	}

	public readonly struct TraitPillModel
	{
		public readonly Trait? Trait;
		public readonly TraitDef? Def;
		public readonly int Degree;
		public readonly string LabelCap;
		public readonly PillKind Kind;

		public TraitPillModel(Trait trait, PillKind kind)
		{
			Trait = trait;
			Def = trait.def;
			Degree = trait.Degree;
			LabelCap = trait.LabelCap;
			Kind = kind;
		}

		public TraitPillModel(TraitDef def, int degree, PillKind kind)
		{
			Trait = null;
			Def = def;
			Degree = degree;
			LabelCap = SafeTraitLabel(def, degree).CapitalizeFirst();
			Kind = kind;
		}
	}

	private readonly struct TraitDefDegree
	{
		public readonly TraitDef def;
		public readonly int degree;

		public TraitDefDegree(TraitDef def, int degree)
		{
			this.def = def;
			this.degree = degree;
		}
	}

	private sealed class TraitDefDegreeComparer : IEqualityComparer<TraitDefDegree>
	{
		public bool Equals(TraitDefDegree x, TraitDefDegree y)
		{
			return x.def == y.def && x.degree == y.degree;
		}

		public int GetHashCode(TraitDefDegree obj)
		{
			return Gen.HashCombine(obj.def?.GetHashCode() ?? 0, obj.degree);
		}
	}

	/// <summary>模拟后的特性状态（纯数据，不触碰真实 Pawn 的 TraitSet）。</summary>
	private sealed class SimTrait
	{
		public TraitDef def = null!;
		public int degree;
		/// <summary>模拟后仍生效的来源基因实例；来源基因被覆盖或无来源时为 null。</summary>
		public Gene? sourceGene;
		/// <summary><see cref="sourceGene"/> 是否为异种基因（供覆盖顺序规则判定）。</summary>
		public bool sourceIsXenogene;
		/// <summary>来源基因是否在模拟后被覆盖。</summary>
		public bool sourceOverridden;
		public bool suppressedByTrait;
		public Gene? suppressedByGene;
		public Trait? origin;

		public bool Suppressed
		{
			get
			{
				if (suppressedByTrait || suppressedByGene != null)
				{
					return true;
				}
				return false;
			}
		}
	}

	/// <summary>
	/// 由当前 / 模拟后两份效果画像的特性声明推导特性胶囊；不再直接读取 GeneDef.forcedTraits / suppressedTraits。
	/// 输出的模型类型、字段、颜色语义、顺序与文案 Key 与旧口径完全一致。
	/// </summary>
	internal static List<TraitPillModel> BuildPillModels(Pawn pawn, GeneEffectProfile before, GeneEffectProfile after, GeneSetResolution resolution, MockGeneTracker tracker)
	{
		if (pawn?.story?.traits is not TraitSet traitSet || traitSet.allTraits == null)
		{
			return new List<TraitPillModel>();
		}
		try
		{
			return BuildPillModelsInternal(pawn, traitSet, after, resolution, tracker);
		}
		catch (Exception ex)
		{
			// 任何模拟异常都不应影响预览面板其余内容：记录一次并回退为只读当前特性列表。
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 预览特性模拟失败，已回退为当前特性：\n" + ex, StableHash("TraitSimulation"));
			return BuildFallbackPillModels(traitSet);
		}
	}

	private static List<TraitPillModel> BuildPillModelsInternal(Pawn pawn, TraitSet traitSet, GeneEffectProfile after, GeneSetResolution resolution, MockGeneTracker tracker)
	{
		if (resolution == null || tracker == null)
		{
			return BuildFallbackPillModels(traitSet);
		}

		List<TraitPillModel> models = new();
		List<SimTrait> finalTraits = SimulateFinalTraits(pawn, traitSet, after, resolution, tracker);

		Dictionary<TraitDefDegree, SimTrait> finalByKey = new(new TraitDefDegreeComparer());
		for (int i = 0; i < finalTraits.Count; i++)
		{
			SimTrait st = finalTraits[i];
			TraitDefDegree key = new(st.def, st.degree);
			if (!finalByKey.TryGetValue(key, out SimTrait? existing) || (existing.origin == null && st.origin != null))
			{
				finalByKey[key] = st;
			}
		}

		foreach (Trait realTrait in traitSet.allTraits)
		{
			if (realTrait?.def == null)
			{
				continue;
			}
			TraitDefDegree key = new(realTrait.def, realTrait.Degree);
			bool currentSuppressed = realTrait.Suppressed;
			if (!finalByKey.TryGetValue(key, out SimTrait? final))
			{
				// 随旧异种基因移除。
				models.Add(new TraitPillModel(realTrait, PillKind.WouldBeRemoved));
				continue;
			}
			if (final.Suppressed)
			{
				models.Add(new TraitPillModel(realTrait, currentSuppressed ? PillKind.Suppressed : PillKind.WouldBeRemoved));
			}
			else if (currentSuppressed)
			{
				// 原先被抑制、预览后恢复生效：在下面的新增列表里以绿色 "+" 胶囊显示。
				continue;
			}
			else
			{
				PillKind kind = final.sourceGene != null ? PillKind.GeneColored : PillKind.Normal;
				models.Add(new TraitPillModel(realTrait, kind));
			}
		}

		// 新增：新异种基因强制赋予的特性，或原先被抑制而预览后恢复生效的特性。
		List<TraitDefDegree> added = new();
		HashSet<TraitDefDegree> addedSeen = new(new TraitDefDegreeComparer());
		HashSet<TraitDefDegree> unsuppressedSeen = new(new TraitDefDegreeComparer());
		for (int i = 0; i < finalTraits.Count; i++)
		{
			SimTrait st = finalTraits[i];
			if (st.Suppressed)
			{
				continue;
			}
			TraitDefDegree key = new(st.def, st.degree);
			if (addedSeen.Contains(key))
			{
				continue;
			}
			bool wasActiveOnPawn = false;
			bool wasSuppressedOnPawn = false;
			for (int j = 0; j < traitSet.allTraits.Count; j++)
			{
				Trait realTrait = traitSet.allTraits[j];
				if (realTrait?.def == st.def && realTrait.Degree == st.degree)
				{
					if (!realTrait.Suppressed)
					{
						wasActiveOnPawn = true;
						break;
					}
					wasSuppressedOnPawn = true;
				}
			}
			if (wasActiveOnPawn)
			{
				continue;
			}
			addedSeen.Add(key);
			added.Add(key);
			if (wasSuppressedOnPawn)
			{
				unsuppressedSeen.Add(key);
			}
		}
		added.Sort((a, b) => string.CompareOrdinal(SafeTraitLabel(a.def, a.degree), SafeTraitLabel(b.def, b.degree)));
		for (int i = 0; i < added.Count; i++)
		{
			TraitDefDegree item = added[i];
			PillKind kind = unsuppressedSeen.Contains(item) ? PillKind.WouldBeUnsuppressed : PillKind.WouldBeAdded;
			models.Add(new TraitPillModel(item.def, item.degree, kind));
		}
		return models;
	}

	/// <summary>模拟失败时的降级列表：只读取真实性，不做任何基因/特性推演。</summary>
	private static List<TraitPillModel> BuildFallbackPillModels(TraitSet traitSet)
	{
		List<TraitPillModel> models = new();
		if (traitSet?.allTraits == null)
		{
			return models;
		}
		for (int i = 0; i < traitSet.allTraits.Count; i++)
		{
			Trait trait = traitSet.allTraits[i];
			if (trait?.def == null)
			{
				continue;
			}
			try
			{
				PillKind kind = trait.Suppressed ? PillKind.Suppressed : PillKind.Normal;
				models.Add(new TraitPillModel(trait, kind));
			}
			catch (Exception ex)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取特性失败 (" + trait.def.defName + "):\n" + ex,
					StableHash("TraitPill:" + trait.def.defName));
			}
		}
		return models;
	}

	private static string SafeTraitLabel(TraitDef def, int degree)
	{
		if (def == null)
		{
			return "?";
		}
		try
		{
			if (def.degreeDatas != null && def.degreeDatas.Count > 0)
			{
				string? label = def.DataAtDegree(degree)?.label;
				if (!string.IsNullOrEmpty(label))
				{
					return label!;
				}
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取特性名称失败 (" + def.defName + ", degree=" + degree + "):\n" + ex,
				StableHash("TraitLabel:" + def.defName + ":" + degree));
		}
		if (!string.IsNullOrEmpty(def.label))
		{
			return def.label;
		}
		return string.IsNullOrEmpty(def.defName) ? "?" : def.defName;
	}

	private static int StableHash(string? text)
	{
		if (text == null)
		{
			return 0;
		}
		int hash = 23;
		for (int i = 0; i < text.Length; i++)
		{
			hash = hash * 31 + text[i];
		}
		return hash;
	}

	/// <summary>
	/// 复刻植入新异种胚芽后的特性结算：
	/// 旧异种基因整体移除（其强制特性一并移除并解除相关冲突抑制），再结算新异种基因的强制特性与基因抑制。
	/// 特性声明取自 <paramref name="after"/> 画像，生效 / 抑制归属取自 <paramref name="resolution"/>。
	/// </summary>
	private static List<SimTrait> SimulateFinalTraits(Pawn pawn, TraitSet traitSet, GeneEffectProfile after, GeneSetResolution resolution, MockGeneTracker tracker)
	{
		List<SimTrait> traits = new();

		// 模拟后生效基因按 def 索引（供来源基因映射 / 抑制来源定位）。
		Dictionary<GeneDef, Gene> activeByDef = new();
		for (int i = 0; i < resolution.ActiveGenes.Count; i++)
		{
			Gene gene = resolution.ActiveGenes[i];
			if (gene?.def != null)
			{
				activeByDef.TryAdd(gene.def, gene);
			}
		}
		// 被覆盖（带 Overrider）的基因 def 集合：来源基因被覆盖时，其强制特性视为被基因抑制。
		HashSet<GeneDef> overriddenDefs = new();
		for (int i = 0; i < resolution.SuppressedGenes.Count; i++)
		{
			SuppressedGene suppressed = resolution.SuppressedGenes[i];
			if (suppressed?.Gene != null && suppressed.Overrider != null)
			{
				overriddenDefs.Add(suppressed.Gene);
			}
		}

		for (int i = 0; i < traitSet.allTraits.Count; i++)
		{
			Trait realTrait = traitSet.allTraits[i];
			if (realTrait?.def == null)
			{
				continue;
			}
			SimTrait st = new()
			{
				def = realTrait.def,
				degree = realTrait.Degree,
				suppressedByTrait = realTrait.suppressedByTrait,
				origin = realTrait
			};
			if (realTrait.sourceGene != null)
			{
				bool sourceIsXenogene = pawn.genes != null && pawn.genes.IsXenogene(realTrait.sourceGene);
				if (sourceIsXenogene)
				{
					// 旧异种基因将被新异种胚芽整体替换，其强制特性随之移除；
					// 若新异种基因再次强制赋予同一特性，会在后面重新加入。
					continue;
				}
				GeneDef? sourceGeneDef = realTrait.sourceGene.def;
				if (sourceGeneDef != null)
				{
					if (activeByDef.TryGetValue(sourceGeneDef, out Gene? mapped))
					{
						st.sourceGene = mapped;
						st.sourceIsXenogene = false;
					}
					else if (overriddenDefs.Contains(sourceGeneDef))
					{
						// 来源基因在模拟后被覆盖：特性视为被该基因抑制。
						st.sourceOverridden = true;
						st.suppressedByGene = realTrait.sourceGene;
					}
				}
			}
			traits.Add(st);
		}

		UnsuppressOrphanedTraitConflicts(traits);
		RecalculateGeneSuppression(traits, after, activeByDef);

		// 模拟后生效基因强制赋予的特性（声明来自 AfterProfile.Traits 的 Forced 条目）。
		for (int i = 0; i < after.Traits.Count; i++)
		{
			TraitEffect effect = after.Traits[i];
			if (!effect.Forced || effect.Trait == null)
			{
				continue;
			}
			activeByDef.TryGetValue(effect.Gene, out Gene? sourceGene);
			SimTrait added = new()
			{
				def = effect.Trait,
				degree = effect.Degree,
				sourceGene = sourceGene,
				sourceIsXenogene = sourceGene != null && tracker.IsXenogene(sourceGene)
			};
			if (HasNonSuppressedTrait(traits, added))
			{
				continue;
			}
			traits.Add(added);
			bool addedSuppressed = false;
			for (int k = 0; k < traits.Count; k++)
			{
				SimTrait other = traits[k];
				if (other != added && CanSuppress(added.def, other.def) && !other.def.canBeSuppressed)
				{
					added.suppressedByTrait = true;
					addedSuppressed = true;
					break;
				}
			}
			if (!addedSuppressed)
			{
				for (int k = 0; k < traits.Count; k++)
				{
					SimTrait other = traits[k];
					if (other != added && CanSuppress(added.def, other.def))
					{
						other.suppressedByTrait = true;
					}
				}
			}
			RecalculateGeneSuppression(traits, after, activeByDef);
		}
		return traits;
	}

	/// <summary>复刻 TraitSet.RemoveTrait(unsuppressConflicts: true) 中解除冲突抑制的循环。</summary>
	private static void UnsuppressOrphanedTraitConflicts(List<SimTrait> traits)
	{
		for (int j = 0; j < traits.Count; j++)
		{
			SimTrait traitJ = traits[j];
			if (!traitJ.Suppressed)
			{
				continue;
			}
			bool stillSuppressed = false;
			for (int k = 0; k < traits.Count; k++)
			{
				SimTrait traitK = traits[k];
				if (traitJ == traitK)
				{
					continue;
				}
				if (traitK.sourceOverridden)
				{
					continue;
				}
				if (CanSuppress(traitJ.def, traitK.def))
				{
					stillSuppressed = true;
					break;
				}
			}
			if (!stillSuppressed)
			{
				traitJ.suppressedByTrait = false;
			}
		}
	}

	/// <summary>复刻 TraitSet.HasNonSuppressedTrait。</summary>
	private static bool HasNonSuppressedTrait(List<SimTrait> traits, SimTrait candidate)
	{
		for (int i = 0; i < traits.Count; i++)
		{
			SimTrait existing = traits[i];
			if (existing.def != candidate.def || existing.degree != candidate.degree || existing.Suppressed)
			{
				continue;
			}
			if (candidate.sourceGene == null || existing.sourceGene == null)
			{
				return true;
			}
			if (!PreviewGeneRules.Overrides(candidate.sourceGene.def, existing.sourceGene.def, candidate.sourceIsXenogene, existing.sourceIsXenogene))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>复刻 TraitSet.RecalculateSuppression。</summary>
	private static void RecalculateGeneSuppression(List<SimTrait> traits, GeneEffectProfile after, Dictionary<GeneDef, Gene> activeByDef)
	{
		for (int i = 0; i < traits.Count; i++)
		{
			SimTrait trait = traits[i];
			bool flag = false;
			if (trait.sourceOverridden)
			{
				// BS-02：覆盖者为 BS DummyGene 占位时不把占位基因写进 suppressedByGene，回退为来源基因。
				Gene? source = trait.sourceGene;
				Gene? overrider = source?.overriddenByGene;
				if (source != null && overrider != null)
				{
					trait.suppressedByGene = BsCompat.IsBsDummyOverride(source) ? source : overrider;
				}
				else
				{
					trait.suppressedByGene = source ?? trait.suppressedByGene;
				}
				flag = true;
			}
			else
			{
				for (int j = 0; j < after.Traits.Count; j++)
				{
					TraitEffect effect = after.Traits[j];
					if (!effect.Suppressed || effect.Trait != trait.def || effect.Degree != trait.degree)
					{
						continue;
					}
					activeByDef.TryGetValue(effect.Gene, out Gene? suppressor);
					trait.suppressedByGene = suppressor;
					flag = true;
					break;
				}
			}
			if (!flag)
			{
				trait.suppressedByGene = null;
			}
		}
	}

	/// <summary>复刻 TraitDef.ConflictsWith。</summary>
	private static bool TraitDefsConflict(TraitDef a, TraitDef b)
	{
		if (a == null || b == null)
		{
			return false;
		}
		if ((b.conflictingTraits != null && b.conflictingTraits.Contains(a))
			|| (a.conflictingTraits != null && a.conflictingTraits.Contains(b)))
		{
			return true;
		}
		if (a.exclusionTags != null && b.exclusionTags != null)
		{
			for (int i = 0; i < a.exclusionTags.Count; i++)
			{
				if (b.exclusionTags.Contains(a.exclusionTags[i]))
				{
					return true;
				}
			}
		}
		return false;
	}

	/// <summary>复刻 TraitDef.CanSuppress。</summary>
	private static bool CanSuppress(TraitDef suppressor, TraitDef other)
	{
		if (!TraitDefsConflict(suppressor, other))
		{
			return other == suppressor;
		}
		return true;
	}
}
