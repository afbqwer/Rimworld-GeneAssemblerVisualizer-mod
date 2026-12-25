using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

public enum PassionStepKind
{
	Added,
	RemovedXenogerm
}

/// <summary>一次原版 AddGene / RemoveGene 对某技能兴趣的实际结算记录。</summary>
public sealed class PassionStep
{
	public GeneDef Gene = null!;

	public PassionStepKind Kind;

	public Passion From;

	public Passion To;

	/// <summary>该基因在模拟结束时是否未生效（被覆盖 / 年龄门禁 / 突变体禁用等）。</summary>
	public bool GeneInactive;

	internal Gene? GeneInstance;
}

/// <summary>单个技能由本次模拟导致的兴趣结果与过程记录。</summary>
public sealed class PassionPreview
{
	public SkillDef Skill = null!;

	public Passion Before;

	public Passion After;

	public readonly List<PassionStep> Steps = new();

	public bool Changed => Before != After;

	public bool Touched => Steps.Count > 0;

	/// <summary>原版三档兴趣（无 / 小 / 大）；其余值可能来自 VSE 等扩展模组。</summary>
	public static bool IsVanillaPassion(Passion passion)
	{
		return passion == Passion.None || passion == Passion.Minor || passion == Passion.Major;
	}

	/// <summary>本次变动是否涉及任何非原版三档兴趣（包括中间步骤）。</summary>
	public bool HasNonVanillaPassion
	{
		get
		{
			if (!IsVanillaPassion(Before) || !IsVanillaPassion(After))
			{
				return true;
			}
			for (int i = 0; i < Steps.Count; i++)
			{
				PassionStep step = Steps[i];
				if (!IsVanillaPassion(step.From) || !IsVanillaPassion(step.To))
				{
					return true;
				}
			}
			return false;
		}
	}

	/// <summary>仅在全程都是原版三档兴趣时判断升降；否则返回 false，由界面用中性“已变化”样式。</summary>
	public bool TryGetComparableDirection(out bool up)
	{
		if (!Changed || HasNonVanillaPassion)
		{
			up = false;
			return false;
		}
		up = After > Before;
		return true;
	}
}

/// <summary>
/// 复刻原版 Pawn_GeneTracker.AddGene / RemoveGene 的兴趣结算顺序：
/// 基线是角色当前的 SkillRecord.passion，再按模拟中真实的移除 / 加入顺序逐个应用 passionMod。
/// 不修改真实 SkillRecord，也不依赖“最终生效基因”反推，保证与原版实际结果一致。
/// </summary>
public static class PassionSimulator
{
	public static void Simulate(Pawn? pawn, MockGeneTracker tracker, GeneSimulationResult result)
	{
		result.PassionBySkill.Clear();
		List<SkillRecord>? skills = pawn?.skills?.skills;
		if (pawn == null || skills == null || skills.Count == 0 || !ModLister.BiotechInstalled)
		{
			return;
		}

		Dictionary<SkillDef, Passion> state = new(skills.Count);
		Dictionary<SkillDef, PassionPreview> previews = new(skills.Count);
		for (int i = 0; i < skills.Count; i++)
		{
			SkillRecord? record = skills[i];
			SkillDef? def = record?.def;
			if (record == null || def == null)
			{
				continue;
			}
			state[def] = record.passion;
			previews[def] = new PassionPreview
			{
				Skill = def,
				Before = record.passion,
				After = record.passion
			};
		}

		List<GeneOperation> operations = tracker.Operations;
		for (int i = 0; i < operations.Count; i++)
		{
			GeneOperation operation = operations[i];
			Gene? gene = operation.Gene;
			GeneDef? def = gene?.def;
			PassionMod? passionMod = def?.passionMod;
			SkillDef? skillDef = passionMod?.skill;
			if (gene == null || def == null || passionMod == null || skillDef == null)
			{
				continue;
			}
			// 与代谢 / 画像口径一致：被前置抑制（BS）或被 AG 抑制（自我替换 / 条件未确认）的基因不贡献兴趣变化。
			if (result.BsSuppressedByPrerequisite.Contains(def)
				|| result.AgSuppressedSelfReplacing.Contains(def)
				|| result.AgSuppressedConditionUnconfirmed.Contains(def))
			{
				continue;
			}
			if (!state.TryGetValue(skillDef, out Passion current)
				|| !previews.TryGetValue(skillDef, out PassionPreview? preview)
				|| preview == null)
			{
				continue;
			}

			Passion next;
			PassionStepKind kind;
			if (operation.Kind == GeneOperationKind.Add)
			{
				kind = PassionStepKind.Added;
				next = PassionRules.ApplyAdd(passionMod, current);
				// 原版 AddGene 会先记录加入前的兴趣；预览内不会再把本次加入的基因移除，但保持字段语义一致。
				gene.passionPreAdd = current;
			}
			else
			{
				kind = PassionStepKind.RemovedXenogerm;
				next = PassionRules.ApplyRemove(passionMod, current, gene.passionPreAdd);
			}

			preview.Steps.Add(new PassionStep
			{
				Gene = def,
				Kind = kind,
				From = current,
				To = next,
				GeneInstance = gene
			});
			state[skillDef] = next;
			preview.After = next;
		}

		foreach (KeyValuePair<SkillDef, PassionPreview> pair in previews)
		{
			PassionPreview preview = pair.Value;
			if (!preview.Touched)
			{
				continue;
			}
			// 加入时的未生效状态要看整套基因加入完成后的最终覆盖结果，不能取中间状态。
			for (int i = 0; i < preview.Steps.Count; i++)
			{
				PassionStep step = preview.Steps[i];
				step.GeneInactive = step.GeneInstance != null && !PreviewGeneRules.IsActive(step.GeneInstance, pawn);
			}
			result.PassionBySkill[pair.Key] = preview;
		}
	}
}