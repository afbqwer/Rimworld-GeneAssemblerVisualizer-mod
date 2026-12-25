using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 系谱基因相关纯逻辑：判断基因是否会覆盖系谱基因，以及汇总会被选中基因覆盖的系谱基因。
/// </summary>
public static class GermlineUtil
{
	/// <summary>该基因是否覆盖（同类内源基因或被其冲突抑制）指定的系谱基因。</summary>
	public static bool WouldOverrideGermline(GeneDef? gene, GeneDef endogene)
	{
		if (gene == null)
		{
			return false;
		}
		return (gene.endogeneCategory != EndogeneCategory.None && gene.endogeneCategory == endogene.endogeneCategory)
			|| PreviewGeneRules.ConflictsWith(endogene, gene);
	}

	public static bool WouldOverrideGermline(GeneDef? gene, List<GeneDef> pawnEndogenes)
	{
		if (gene == null)
		{
			return false;
		}
		for (int i = 0; i < pawnEndogenes.Count; i++)
		{
			if (WouldOverrideGermline(gene, pawnEndogenes[i]))
			{
				return true;
			}
		}
		return false;
	}
}