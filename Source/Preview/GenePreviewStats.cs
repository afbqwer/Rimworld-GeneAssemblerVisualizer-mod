using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 对比模式属性 / 能力变化派生层：基于 L1 <see cref="GeneEffectProfile"/> 做“当前 → 模拟后”的差值。
/// 只统计 GeneDef 的 statOffsets / statFactors / conditionalStatAffecters / capMods，
/// 不模拟特性、能力、健康等间接链路，也绝不修改真实 Pawn。
/// 既有公开 API（嵌套类型、方法、属性名、文案输出）全部保留，内部规则委托到 L1。
/// </summary>
internal static partial class GenePreviewStats
{
	internal sealed class StatChange
	{
		public StatDef Stat = null!;

		public float OffsetBefore;

		public float OffsetAfter;

		public float FactorBefore = 1f;

		public float FactorAfter = 1f;

		public bool OffsetChanged;

		public bool FactorChanged;

		public IReadOnlyList<GeneContribution> BeforeSources = Array.Empty<GeneContribution>();

		public IReadOnlyList<GeneContribution> AfterSources = Array.Empty<GeneContribution>();
	}

	internal sealed class StatTotalChange
	{
		public StatDef Stat = null!;

		public float BeforeValue;

		public float AfterValue;

		public StatChange? DirectChange;

		public string? Tooltip;
	}

	internal sealed class CapacityChange
	{
		public PawnCapacityDef Capacity = null!;

		public float OffsetBefore;

		public float OffsetAfter;

		public float FactorBefore = 1f;

		public float FactorAfter = 1f;

		public float SetMaxBefore = 999f;

		public float SetMaxAfter = 999f;

		public bool OffsetChanged;

		public bool FactorChanged;

		public bool SetMaxChanged;

		public IReadOnlyList<CapacityContribution> BeforeSources = Array.Empty<CapacityContribution>();

		public IReadOnlyList<CapacityContribution> AfterSources = Array.Empty<CapacityContribution>();

		public string? Tooltip;
	}

	internal readonly struct GeneContribution
	{
		public readonly GeneDef Gene;

		public readonly float Offset;

		public readonly float Factor;

		public readonly string? ConditionLabel;

		public GeneContribution(GeneDef gene, float offset, float factor, string? conditionLabel)
		{
			Gene = gene;
			Offset = offset;
			Factor = factor;
			ConditionLabel = conditionLabel;
		}
	}

	internal readonly struct CapacityContribution
	{
		public readonly GeneDef Gene;

		public readonly float Offset;

		public readonly float Factor;

		public readonly float SetMax;

		public CapacityContribution(GeneDef gene, float offset, float factor, float setMax)
		{
			Gene = gene;
			Offset = offset;
			Factor = factor;
			SetMax = setMax;
		}
	}

	/// <summary>对比模式下单项伤害系数修正的来源。</summary>
	internal readonly struct DamageFactorContribution
	{
		public readonly GeneDef Gene;

		public readonly float Factor;

		public DamageFactorContribution(GeneDef gene, float factor)
		{
			Gene = gene;
			Factor = factor;
		}
	}

	/// <summary>对比模式下条件属性修正声明的增减。</summary>
	internal sealed class ConditionalChange
	{
		public GeneDef Gene = null!;

		public StatDef Stat = null!;

		public string? ConditionLabel;

		public float Offset;

		public float Factor = 1f;

		/// <summary>true：模拟后新增；false：模拟后移除。</summary>
		public bool Added;

		/// <summary>对应画像是否结合 Pawn 评估过条件。</summary>
		public bool Evaluated;

		/// <summary>对应画像中条件是否满足（新增看模拟后，移除看当前）。</summary>
		public bool Applies;
	}

	/// <summary>对比模式下单个 DamageDef 的伤害系数变化。</summary>
	internal sealed class DamageFactorChange
	{
		public DamageDef Damage = null!;

		public float FactorBefore = 1f;

		public float FactorAfter = 1f;

		public IReadOnlyList<DamageFactorContribution> BeforeSources = Array.Empty<DamageFactorContribution>();

		public IReadOnlyList<DamageFactorContribution> AfterSources = Array.Empty<DamageFactorContribution>();
	}

	/// <summary>对比模式下赋予能力的获得 / 失去。</summary>
	internal sealed class AbilityChange
	{
		public AbilityDef Ability = null!;

		/// <summary>true：模拟后获得；false：模拟后失去。</summary>
		public bool Added;

		/// <summary>对应一侧提供该能力的来源基因（已去重）。</summary>
		public IReadOnlyList<GeneDef> Sources = Array.Empty<GeneDef>();

		/// <summary>来源基因名称拼接结果（首次绘制时缓存）。</summary>
		public string? SourceLabel;
	}

	/// <summary>对比模式下情绪 / 想法（ThoughtDef 赋予或消除）的获得 / 失去。</summary>
	internal sealed class ThoughtChange
	{
		public ThoughtDef Thought = null!;

		public ThoughtStage Stage = null!;

		/// <summary>第一个非零 stage 的 baseMoodEffect。</summary>
		public float MoodEffect;

		public ThoughtEffectKind Kind;

		/// <summary>true：模拟后新增 / 开始消除；false：模拟后移除 / 不再消除。</summary>
		public bool Added;

		/// <summary>对应一侧产生该效果的来源基因。</summary>
		public IReadOnlyList<GeneDef> Sources = Array.Empty<GeneDef>();

		/// <summary>展示用想法标签（已本地化，首次构建时缓存）。</summary>
		public string Label = string.Empty;

		/// <summary>带符号心情数值文本（如 +10 / -6）。</summary>
		public string MoodText = string.Empty;

		/// <summary>P3-12：同一想法同时被提供与消除时的提供方基因（按生效集合口径仍计为消除）。</summary>
		public IReadOnlyList<GeneDef> AlsoGrantedBy = Array.Empty<GeneDef>();
	}

	/// <summary>收集“当前生效基因 → 模拟后生效基因”在 StatDef 层面的直接修正变化。</summary>
	public static List<StatChange> Build(Pawn? pawn, GeneSimulationResult? sim)
	{
		if (pawn?.genes == null || sim?.Genes == null || !ModsConfig.BiotechActive)
		{
			return new List<StatChange>();
		}

		GeneEffectProfile before = GeneEffectCollector.Collect(pawn.genes.GenesListForReading, pawn, GeneOrigin.Endogene);
		GeneEffectProfile after = GeneEffectCollector.Collect(sim.Genes.GenesListForReading, pawn, GeneOrigin.Xenogene);
		return Build(before, after);
	}

	/// <summary>基于两份已收集的效果画像做 StatDef 层面的净修正差值；输出结构 / 内容 / 排序与逐基因口径一致。</summary>
	public static List<StatChange> Build(GeneEffectProfile before, GeneEffectProfile after)
	{
		List<StatChange> changes = new();
		if (before.Stats.Count == 0 && after.Stats.Count == 0)
		{
			return changes;
		}

		HashSet<StatDef> stats = new(before.Stats.Keys);
		stats.UnionWith(after.Stats.Keys);
		foreach (StatDef stat in stats)
		{
			before.Stats.TryGetValue(stat, out StatNetEffect? beforeAcc);
			after.Stats.TryGetValue(stat, out StatNetEffect? afterAcc);
			float offsetBefore = beforeAcc?.Offset ?? 0f;
			float offsetAfter = afterAcc?.Offset ?? 0f;
			float factorBefore = beforeAcc?.Factor ?? 1f;
			float factorAfter = afterAcc?.Factor ?? 1f;
			bool offsetChanged = Math.Abs(offsetAfter - offsetBefore) > GeneEffectFormatting.Epsilon;
			bool factorChanged = Math.Abs(factorAfter - factorBefore) > GeneEffectFormatting.Epsilon;
			if (!offsetChanged && !factorChanged)
			{
				continue;
			}
			changes.Add(new StatChange
			{
				Stat = stat,
				OffsetBefore = offsetBefore,
				OffsetAfter = offsetAfter,
				FactorBefore = factorBefore,
				FactorAfter = factorAfter,
				OffsetChanged = offsetChanged,
				FactorChanged = factorChanged,
				BeforeSources = beforeAcc != null ? MapStatSources(beforeAcc.Sources) : Array.Empty<GeneContribution>(),
				AfterSources = afterAcc != null ? MapStatSources(afterAcc.Sources) : Array.Empty<GeneContribution>()
			});
		}

		changes.Sort((x, y) => GeneEffectFormatting.CompareStats(x.Stat, y.Stat));
		return changes;
	}

	/// <summary>
	/// 估算“当前完整属性 → 替换基因后的完整属性”。不改动真实 Pawn：用原版 StatWorker
	/// 读取当前未结算值与最终值，再按基因直接修正的差值调整未结算值后交给原版 FinalizeValue 结算。
	/// 能力值（capMods）的变化单独列出，不换算为属性总值。不预演强制特性、健康变化等基因外副作用。
	/// </summary>
	public static List<StatTotalChange>? BuildTotalChanges(Pawn pawn, GeneSimulationResult? sim, List<StatChange> directChanges)
	{
		List<StatTotalChange> result = new();
		if (pawn?.genes == null || sim?.Genes == null || !ModsConfig.BiotechActive)
		{
			return result;
		}

		StatRequest req = StatRequest.For(pawn);
		bool hadError = false;
		for (int i = 0; i < directChanges.Count; i++)
		{
			StatChange change = directChanges[i];
			if (change == null)
			{
				continue;
			}
			StatDef? stat = change.Stat;
			if (stat?.Worker == null || !GeneEffectFormatting.ShouldShowStat(stat) || stat.Worker.IsDisabledFor(pawn))
			{
				continue;
			}

			try
			{
				float before = stat.Worker.GetValue(req);
				float after = stat.Worker.GetValueUnfinalized(req);

				// 原版 StatWorker 先加 gene statOffsets 再乘 gene statFactors；
				// 当前未结算值中去除旧基因修正，换入模拟后的基因修正，再走原版 FinalizeValue。
				float oldFactor = change.FactorBefore;
				float newFactor = change.FactorAfter;
				if (Math.Abs(oldFactor) > GeneEffectFormatting.Epsilon)
				{
					after /= oldFactor;
				}
				after += change.OffsetAfter - change.OffsetBefore;
				after *= newFactor;
				stat.Worker.FinalizeValue(req, ref after, true);

				if (Math.Abs(after - before) <= GeneEffectFormatting.Epsilon)
				{
					continue;
				}
				result.Add(new StatTotalChange
				{
					Stat = stat,
					BeforeValue = before,
					AfterValue = after,
					DirectChange = change
				});
			}
			catch (Exception ex)
			{
				hadError = true;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 预览属性总值失败 (" + stat.defName + "):\n" + ex,
					GeneEffectFormatting.StableHash(stat.defName) ^ 0x4A1B2C61);
			}
		}

		result.Sort((x, y) => GeneEffectFormatting.CompareStats(x.Stat, y.Stat));
		return hadError && result.Count == 0 ? null : result;
	}

	/// <summary>收集基因 capMods 的净变化，作为独立于属性总值的“能力变化”列出。</summary>
	public static List<CapacityChange> BuildCapacityChanges(Pawn? pawn, GeneSimulationResult? sim)
	{
		if (pawn?.genes == null || sim?.Genes == null || !ModsConfig.BiotechActive)
		{
			return new List<CapacityChange>();
		}

		GeneEffectProfile before = GeneEffectCollector.Collect(pawn.genes.GenesListForReading, pawn, GeneOrigin.Endogene);
		GeneEffectProfile after = GeneEffectCollector.Collect(sim.Genes.GenesListForReading, pawn, GeneOrigin.Xenogene);
		return BuildCapacityChanges(before, after);
	}

	/// <summary>基于两份已收集的效果画像做能力净变化差值；输出结构 / 内容 / 排序与逐基因口径一致。</summary>
	public static List<CapacityChange> BuildCapacityChanges(GeneEffectProfile before, GeneEffectProfile after)
	{
		List<CapacityChange> changes = new();
		if (before.Capacities.Count == 0 && after.Capacities.Count == 0)
		{
			return changes;
		}

		HashSet<PawnCapacityDef> capacities = new(before.Capacities.Keys);
		capacities.UnionWith(after.Capacities.Keys);
		foreach (PawnCapacityDef capacity in capacities)
		{
			before.Capacities.TryGetValue(capacity, out CapacityNetEffect? beforeAcc);
			after.Capacities.TryGetValue(capacity, out CapacityNetEffect? afterAcc);
			float offsetBefore = beforeAcc?.Offset ?? 0f;
			float offsetAfter = afterAcc?.Offset ?? 0f;
			float factorBefore = beforeAcc?.Factor ?? 1f;
			float factorAfter = afterAcc?.Factor ?? 1f;
			float setMaxBefore = beforeAcc?.SetMax ?? 999f;
			float setMaxAfter = afterAcc?.SetMax ?? 999f;
			bool offsetChanged = Math.Abs(offsetAfter - offsetBefore) > GeneEffectFormatting.Epsilon;
			bool factorChanged = Math.Abs(factorAfter - factorBefore) > GeneEffectFormatting.Epsilon;
			bool setMaxChanged = Math.Abs(setMaxAfter - setMaxBefore) > GeneEffectFormatting.Epsilon;
			if (!offsetChanged && !factorChanged && !setMaxChanged)
			{
				continue;
			}
			changes.Add(new CapacityChange
			{
				Capacity = capacity,
				OffsetBefore = offsetBefore,
				OffsetAfter = offsetAfter,
				FactorBefore = factorBefore,
				FactorAfter = factorAfter,
				SetMaxBefore = setMaxBefore,
				SetMaxAfter = setMaxAfter,
				OffsetChanged = offsetChanged,
				FactorChanged = factorChanged,
				SetMaxChanged = setMaxChanged,
				BeforeSources = beforeAcc != null ? MapCapacitySources(beforeAcc.Sources) : Array.Empty<CapacityContribution>(),
				AfterSources = afterAcc != null ? MapCapacitySources(afterAcc.Sources) : Array.Empty<CapacityContribution>()
			});
		}

		changes.Sort((x, y) => GeneEffectFormatting.CompareCapacities(x.Capacity, y.Capacity));
		return changes;
	}

	/// <summary>收集“当前生效基因 → 模拟后生效基因”的条件属性修正声明增减。</summary>
	public static List<ConditionalChange> BuildConditionalChanges(GeneEffectProfile before, GeneEffectProfile after)
	{
		List<ConditionalChange> changes = new();
		if (before.ConditionalStats.Count == 0 && after.ConditionalStats.Count == 0)
		{
			return changes;
		}

		Dictionary<ConditionalKey, Queue<ConditionalStatEffect>> beforePool = new();
		for (int i = 0; i < before.ConditionalStats.Count; i++)
		{
			ConditionalStatEffect effect = before.ConditionalStats[i];
			if (effect?.Stat == null || effect.Gene == null)
			{
				continue;
			}
			ConditionalKey key = new(effect);
			if (!beforePool.TryGetValue(key, out Queue<ConditionalStatEffect>? queue))
			{
				queue = new Queue<ConditionalStatEffect>();
				beforePool[key] = queue;
			}
			queue.Enqueue(effect);
		}

		for (int i = 0; i < after.ConditionalStats.Count; i++)
		{
			ConditionalStatEffect effect = after.ConditionalStats[i];
			if (effect?.Stat == null || effect.Gene == null)
			{
				continue;
			}
			ConditionalKey key = new(effect);
			if (beforePool.TryGetValue(key, out Queue<ConditionalStatEffect>? queue) && queue.Count > 0)
			{
				queue.Dequeue();
				continue;
			}
			changes.Add(CreateConditionalChange(effect, added: true));
		}

		foreach (KeyValuePair<ConditionalKey, Queue<ConditionalStatEffect>> pair in beforePool)
		{
			while (pair.Value.Count > 0)
			{
				ConditionalStatEffect effect = pair.Value.Dequeue();
				changes.Add(CreateConditionalChange(effect, added: false));
			}
		}

		changes.Sort(CompareConditionalChanges);
		return changes;
	}

	private static ConditionalChange CreateConditionalChange(ConditionalStatEffect effect, bool added)
	{
		return new ConditionalChange
		{
			Gene = effect.Gene,
			Stat = effect.Stat,
			ConditionLabel = effect.ConditionLabel,
			Offset = effect.Offset,
			Factor = effect.Factor,
			Added = added,
			Evaluated = effect.Evaluated,
			Applies = effect.Applies
		};
	}

	private static int CompareConditionalChanges(ConditionalChange x, ConditionalChange y)
	{
		int compare = GeneEffectFormatting.CompareStats(x.Stat, y.Stat);
		if (compare != 0)
		{
			return compare;
		}
		compare = string.Compare(x.ConditionLabel ?? string.Empty, y.ConditionLabel ?? string.Empty, StringComparison.OrdinalIgnoreCase);
		if (compare != 0)
		{
			return compare;
		}
		compare = string.Compare(x.Gene?.label, y.Gene?.label, StringComparison.OrdinalIgnoreCase);
		if (compare != 0)
		{
			return compare;
		}
		return x.Added == y.Added ? 0 : (x.Added ? -1 : 1);
	}

	private readonly struct ConditionalKey : IEquatable<ConditionalKey>
	{
		private readonly GeneDef gene;
		private readonly StatDef stat;
		private readonly string? conditionLabel;
		private readonly float offset;
		private readonly float factor;

		public ConditionalKey(ConditionalStatEffect effect)
		{
			gene = effect.Gene;
			stat = effect.Stat;
			conditionLabel = effect.ConditionLabel;
			offset = effect.Offset;
			factor = effect.Factor;
		}

		public bool Equals(ConditionalKey other)
		{
			return ReferenceEquals(gene, other.gene)
				&& ReferenceEquals(stat, other.stat)
				&& string.Equals(conditionLabel, other.conditionLabel, StringComparison.Ordinal)
				&& offset.Equals(other.offset)
				&& factor.Equals(other.factor);
		}

		public override bool Equals(object? obj)
		{
			return obj is ConditionalKey other && Equals(other);
		}

		public override int GetHashCode()
		{
			unchecked
			{
				int hash = gene?.GetHashCode() ?? 0;
				hash = (hash * 397) ^ (stat?.GetHashCode() ?? 0);
				hash = (hash * 397) ^ (conditionLabel != null ? StringComparer.Ordinal.GetHashCode(conditionLabel) : 0);
				hash = (hash * 397) ^ offset.GetHashCode();
				hash = (hash * 397) ^ factor.GetHashCode();
				return hash;
			}
		}
	}

	/// <summary>收集“当前生效基因 → 模拟后生效基因”的伤害系数变化。</summary>
	public static List<DamageFactorChange> BuildDamageFactorChanges(GeneEffectProfile before, GeneEffectProfile after)
	{
		List<DamageFactorChange> changes = new();
		if (before.DamageFactors.Count == 0 && after.DamageFactors.Count == 0)
		{
			return changes;
		}

		HashSet<DamageDef> damages = new(before.DamageFactors.Keys);
		damages.UnionWith(after.DamageFactors.Keys);
		foreach (DamageDef damage in damages)
		{
			if (damage == null)
			{
				continue;
			}
			before.DamageFactors.TryGetValue(damage, out DamageFactorNetEffect? beforeNet);
			after.DamageFactors.TryGetValue(damage, out DamageFactorNetEffect? afterNet);
			float factorBefore = beforeNet?.Factor ?? 1f;
			float factorAfter = afterNet?.Factor ?? 1f;
			if (Math.Abs(factorAfter - factorBefore) <= GeneEffectFormatting.Epsilon)
			{
				continue;
			}
			changes.Add(new DamageFactorChange
			{
				Damage = damage,
				FactorBefore = factorBefore,
				FactorAfter = factorAfter,
				BeforeSources = beforeNet != null ? MapDamageFactorSources(beforeNet.Sources) : Array.Empty<DamageFactorContribution>(),
				AfterSources = afterNet != null ? MapDamageFactorSources(afterNet.Sources) : Array.Empty<DamageFactorContribution>()
			});
		}

		changes.Sort((x, y) =>
		{
			int compare = string.Compare(x.Damage?.label, y.Damage?.label, StringComparison.OrdinalIgnoreCase);
			if (compare != 0)
			{
				return compare;
			}
			return string.Compare(x.Damage?.defName, y.Damage?.defName, StringComparison.Ordinal);
		});
		return changes;
	}

	private static List<DamageFactorContribution> MapDamageFactorSources(IReadOnlyList<DamageFactorSource> sources)
	{
		List<DamageFactorContribution> result = new(sources.Count);
		for (int i = 0; i < sources.Count; i++)
		{
			DamageFactorSource source = sources[i];
			result.Add(new DamageFactorContribution(source.Gene, source.Factor));
		}
		return result;
	}

	/// <summary>收集“当前生效基因 → 模拟后生效基因”的赋予能力获得 / 失去。</summary>
	public static List<AbilityChange> BuildAbilityChanges(GeneEffectProfile before, GeneEffectProfile after)
	{
		List<AbilityChange> changes = new();
		if (before.Abilities.Count == 0 && after.Abilities.Count == 0)
		{
			return changes;
		}

		Dictionary<AbilityDef, List<GeneDef>> beforeMap = CollectAbilitySources(before.Abilities);
		Dictionary<AbilityDef, List<GeneDef>> afterMap = CollectAbilitySources(after.Abilities);
		HashSet<AbilityDef> abilities = new(beforeMap.Keys);
		abilities.UnionWith(afterMap.Keys);
		foreach (AbilityDef ability in abilities)
		{
			if (ability == null)
			{
				continue;
			}
			bool hasBefore = beforeMap.ContainsKey(ability);
			bool hasAfter = afterMap.ContainsKey(ability);
			if (hasAfter && !hasBefore)
			{
				changes.Add(new AbilityChange { Ability = ability, Added = true, Sources = afterMap[ability] });
			}
			else if (hasBefore && !hasAfter)
			{
				changes.Add(new AbilityChange { Ability = ability, Added = false, Sources = beforeMap[ability] });
			}
		}

		changes.Sort((x, y) =>
		{
			int compare = string.Compare(x.Ability?.label, y.Ability?.label, StringComparison.OrdinalIgnoreCase);
			if (compare != 0)
			{
				return compare;
			}
			return string.Compare(x.Ability?.defName, y.Ability?.defName, StringComparison.Ordinal);
		});
		return changes;
	}

	/// <summary>
	/// F-04：对比 BeforeProfile / AfterProfile 的情绪 / 想法效果差异。
	/// 键为 (ThoughtDef, Kind)：同一想法在两侧都产生相同类型的效果时不入表（来源基因变化不改变心情结果）。
	/// </summary>
	public static List<ThoughtChange> BuildThoughtChanges(GeneEffectProfile before, GeneEffectProfile after)
	{
		List<ThoughtChange> changes = new();
		if (before.Thoughts.Count == 0 && after.Thoughts.Count == 0)
		{
			return changes;
		}
		Dictionary<(ThoughtDef Thought, ThoughtEffectKind Kind), ThoughtEffect> beforeMap = new();
		for (int i = 0; i < before.Thoughts.Count; i++)
		{
			ThoughtEffect effect = before.Thoughts[i];
			if (effect?.Thought != null && !beforeMap.ContainsKey((effect.Thought, effect.Kind)))
			{
				beforeMap[(effect.Thought, effect.Kind)] = effect;
			}
		}
		Dictionary<(ThoughtDef Thought, ThoughtEffectKind Kind), ThoughtEffect> afterMap = new();
		for (int i = 0; i < after.Thoughts.Count; i++)
		{
			ThoughtEffect effect = after.Thoughts[i];
			if (effect?.Thought != null && !afterMap.ContainsKey((effect.Thought, effect.Kind)))
			{
				afterMap[(effect.Thought, effect.Kind)] = effect;
			}
		}

		HashSet<(ThoughtDef Thought, ThoughtEffectKind Kind)> emitted = new();
		for (int i = 0; i < before.Thoughts.Count; i++)
		{
			ThoughtEffect effect = before.Thoughts[i];
			if (effect?.Thought == null || effect.Thought.stages == null)
			{
				continue;
			}
			var key = (effect.Thought, effect.Kind);
			if (!afterMap.ContainsKey(key) && emitted.Add(key))
			{
				changes.Add(CreateThoughtChange(effect, added: false));
			}
		}
		for (int i = 0; i < after.Thoughts.Count; i++)
		{
			ThoughtEffect effect = after.Thoughts[i];
			if (effect?.Thought == null)
			{
				continue;
			}
			var key = (effect.Thought, effect.Kind);
			if (!beforeMap.ContainsKey(key) && emitted.Add(key))
			{
				changes.Add(CreateThoughtChange(effect, added: true));
			}
		}

		changes.Sort((x, y) =>
		{
			int compare = string.Compare(x.Label, y.Label, StringComparison.OrdinalIgnoreCase);
			if (compare != 0)
			{
				return compare;
			}
			compare = string.Compare(x.Thought?.defName, y.Thought?.defName, StringComparison.Ordinal);
			if (compare != 0)
			{
				return compare;
			}
			compare = x.Kind.CompareTo(y.Kind);
			if (compare != 0)
			{
				return compare;
			}
			return y.Added.CompareTo(x.Added);
		});
		return changes;
	}

	private static ThoughtChange CreateThoughtChange(ThoughtEffect effect, bool added)
	{
		return new ThoughtChange
		{
			Thought = effect.Thought,
			Stage = effect.Stage,
			MoodEffect = effect.MoodEffect,
			Kind = effect.Kind,
			Added = added,
			Sources = effect.SourceGenes.ToArray(),
			Label = GeneEffectFormatting.ThoughtLabel(effect),
			MoodText = GeneEffectFormatting.FormatMoodEffect(effect.MoodEffect),
			AlsoGrantedBy = effect.AlsoGrantedBy.ToArray()
		};
	}

	private static Dictionary<AbilityDef, List<GeneDef>> CollectAbilitySources(IReadOnlyList<AbilityEffect> effects)
	{
		Dictionary<AbilityDef, List<GeneDef>> map = new();
		for (int i = 0; i < effects.Count; i++)
		{
			AbilityEffect effect = effects[i];
			if (effect?.Ability == null)
			{
				continue;
			}
			if (!map.TryGetValue(effect.Ability, out List<GeneDef>? genes))
			{
				genes = new List<GeneDef>();
				map[effect.Ability] = genes;
			}
			if (effect.Gene != null && !genes.Contains(effect.Gene))
			{
				genes.Add(effect.Gene);
			}
		}
		return map;
	}

	/// <summary>把条件修正的 offset / factor 组合成展示文案（任一分量缺省时不显示）。</summary>
	public static string FormatConditionalEffect(StatDef stat, float offset, float factor)
	{
		string? off = GeneEffectFormatting.IsZero(offset) ? null : GeneEffectFormatting.FormatOffset(stat, offset);
		string? fac = GeneEffectFormatting.IsOne(factor) ? null : GeneEffectFormatting.FormatFactor(stat, factor);
		if (off == null && fac == null)
		{
			return "Asq_Preview_StatNone".Translate();
		}
		if (off == null)
		{
			return fac!;
		}
		if (fac == null)
		{
			return off;
		}
		return off + " · " + fac;
	}

	/// <summary>条件修正自身的净方向：偏移量优先，其次系数。</summary>
	public static int ConditionalNetDirection(float offset, float factor)
	{
		if (!GeneEffectFormatting.IsZero(offset))
		{
			return offset > 0f ? 1 : -1;
		}
		if (!GeneEffectFormatting.IsOne(factor))
		{
			return factor > 1f ? 1 : -1;
		}
		return 0;
	}

	private static List<GeneContribution> MapStatSources(IReadOnlyList<GeneEffectSource> sources)
	{
		List<GeneContribution> result = new(sources.Count);
		for (int i = 0; i < sources.Count; i++)
		{
			GeneEffectSource source = sources[i];
			result.Add(new GeneContribution(source.Gene, source.Offset, source.Factor, source.ConditionLabel));
		}
		return result;
	}

	private static List<CapacityContribution> MapCapacitySources(IReadOnlyList<CapacityEffectSource> sources)
	{
		List<CapacityContribution> result = new(sources.Count);
		for (int i = 0; i < sources.Count; i++)
		{
			CapacityEffectSource source = sources[i];
			result.Add(new CapacityContribution(source.Gene, source.Offset, source.Factor, source.SetMax));
		}
		return result;
	}

	// ------------------------------------------------------------ 格式化（委托 L1，输出逐字一致）

	public static string FormatStatValue(StatDef stat, float value)
	{
		return GeneEffectFormatting.FormatStatValue(stat, value);
	}

	public static string FormatOffset(StatDef stat, float value)
	{
		return GeneEffectFormatting.FormatOffset(stat, value);
	}

	public static string FormatFactor(StatDef stat, float value)
	{
		return GeneEffectFormatting.FormatFactor(stat, value);
	}

	public static string FormatContribution(StatDef stat, GeneContribution contribution)
	{
		bool hasOffset = !GeneEffectFormatting.IsZero(contribution.Offset);
		bool hasFactor = !GeneEffectFormatting.IsOne(contribution.Factor);
		if (hasOffset && hasFactor)
		{
			return FormatOffset(stat, contribution.Offset) + " / " + FormatFactor(stat, contribution.Factor);
		}
		if (hasOffset)
		{
			return FormatOffset(stat, contribution.Offset);
		}
		if (hasFactor)
		{
			return FormatFactor(stat, contribution.Factor);
		}
		return "Asq_Preview_StatNone".Translate();
	}

	public static int Direction(float before, float after)
	{
		return GeneEffectFormatting.Direction(before, after);
	}

	public static string FormatCapacityOffset(float value)
	{
		return GeneEffectFormatting.FormatCapacityOffset(value);
	}

	public static string FormatCapacityFactor(float value)
	{
		return GeneEffectFormatting.FormatCapacityFactor(value);
	}

	public static string FormatCapacitySetMax(float value)
	{
		return GeneEffectFormatting.FormatCapacitySetMax(value);
	}

	public static string FormatCapacityContribution(CapacityContribution contribution)
	{
		bool hasOffset = !GeneEffectFormatting.IsZero(contribution.Offset);
		bool hasFactor = !GeneEffectFormatting.IsOne(contribution.Factor);
		bool hasSetMax = Math.Abs(contribution.SetMax - 999f) > GeneEffectFormatting.Epsilon;
		List<string> parts = new();
		if (hasOffset)
		{
			parts.Add(FormatCapacityOffset(contribution.Offset));
		}
		if (hasFactor)
		{
			parts.Add(FormatCapacityFactor(contribution.Factor));
		}
		if (hasSetMax)
		{
			parts.Add("Asq_Preview_CapSetMax".Translate() + " " + FormatCapacitySetMax(contribution.SetMax));
		}
		return parts.Count > 0 ? string.Join(" / ", parts) : "Asq_Preview_StatNone".Translate();
	}
}
