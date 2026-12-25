using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 原版兴趣档位推演的纯数据规则镜像：对比模式的 <see cref="PassionSimulator"/> 与汇总模式共用。
/// 规则与 <see cref="PassionMod.NewPassionFor"/> / <see cref="Gene.NewPassionForOnRemoval"/> 逐字对应，
/// 不读取或修改任何真实 SkillRecord。
/// </summary>
internal static class PassionRules
{
	/// <summary>
	/// 加入基因时的兴趣推演：AddOneLevel 升一档（None→Minor→Major），
	/// 非原版三档保持当前；DropAll→None；其余类型或空 mod 保持当前。
	/// </summary>
	public static Passion ApplyAdd(PassionMod? mod, Passion current)
	{
		switch (mod?.modType)
		{
			case PassionMod.PassionModType.AddOneLevel:
				return current switch
				{
					Passion.None => Passion.Minor,
					Passion.Minor => Passion.Major,
					_ => current
				};
			case PassionMod.PassionModType.DropAll:
				return Passion.None;
			default:
				return current;
		}
	}

	/// <summary>
	/// 移除基因时的兴趣推演：AddOneLevel 降一档（Major→Minor→None），
	/// 非原版三档保持当前；DropAll 回到加入前记录的兴趣（无记录则保持当前）；其余类型或空 mod 保持当前。
	/// </summary>
	public static Passion ApplyRemove(PassionMod? mod, Passion current, Passion? passionPreAdd)
	{
		switch (mod?.modType)
		{
			case PassionMod.PassionModType.AddOneLevel:
				return current switch
				{
					Passion.Major => Passion.Minor,
					Passion.Minor => Passion.None,
					_ => current
				};
			case PassionMod.PassionModType.DropAll:
				return passionPreAdd ?? current;
			default:
				return current;
		}
	}
}
