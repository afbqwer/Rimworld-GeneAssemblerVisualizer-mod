using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>统一的可植入性评估结果：两个植入窗口（选胚芽 / 选目标人物）共用同一份阻断与代谢计算。</summary>
internal struct ImplantabilityInfo
{
	public int GeneCount;

	public int Complexity;

	public int Metabolism;

	public int Archites;

	public int ResultMetabolism;

	public bool MetTooLow;

	public bool IdeoForbidden;

	/// <summary>BS-06：阻断来自 BS_NoXenogerms 基因（而非意识形态教义），展示独立文案。</summary>
	public bool BsGeneForbidden;

	public int ArchiteRequired;

	public int ArchiteHave;

	public bool ArchiteShort;

	public bool HasGenes;

	/// <summary>任一项评估抛异常时为 true：阻断位不可信，一律按不可植入展示，避免异常结果被当成“可植入”。</summary>
	public bool EvaluationFailed;

	public bool Implantable => HasGenes && !MetTooLow && !IdeoForbidden && !ArchiteShort && !EvaluationFailed;
}

internal static class ImplantabilityEvaluator
{
	private const int LogKeyEvaluateFailed = 0x4A1B2C5D;

	private const int LogKeyArchiteFailed = 0x4A1B2C63;

	public static bool HasAnyGene(Xenogerm? xenogerm)
	{
		List<GeneDef>? genes = xenogerm?.GeneSet?.GenesListForReading;
		if (genes == null)
		{
			return false;
		}
		for (int i = 0; i < genes.Count; i++)
		{
			if (genes[i] != null)
			{
				return true;
			}
		}
		return false;
	}

	public static ImplantabilityInfo Evaluate(Pawn? pawn, Xenogerm? xenogerm)
	{
		ImplantabilityInfo info = default;
		GeneSet? set = xenogerm?.GeneSet;
		if (xenogerm == null || set == null)
		{
			return info;
		}
		int geneCount = 0;
		int complexity = 0;
		int metabolism = 0;
		int archites = 0;
		try
		{
			PreviewGeneRules.GetGeneSetBiostats(set, out complexity, out metabolism, out archites);
			List<GeneDef>? genes = set.GenesListForReading;
			if (genes != null)
			{
				for (int i = 0; i < genes.Count; i++)
				{
					if (genes[i] != null)
					{
						geneCount++;
					}
				}
			}
			info.GeneCount = geneCount;
			info.Complexity = complexity;
			info.Metabolism = metabolism;
			info.Archites = archites;
			info.HasGenes = geneCount > 0;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 计算异种胚芽可植入性失败：\n" + ex, LogKeyEvaluateFailed);
			return info;
		}

		try
		{
			if (pawn?.genes != null)
			{
				info.ResultMetabolism = GeneUtility.MetabolismAfterImplanting(pawn, set);
				info.MetTooLow = info.ResultMetabolism < GeneTuning.BiostatRange.TrueMin;
				info.IdeoForbidden = xenogerm.PawnIdeoDisallowsImplanting(pawn);
				// BS-06：BS 补丁把 BS_NoXenogerms 基因也并入该判定；BSCache 前置条件无法不调用 BS 状态机方法等价核验，
				// HasBsNoXenogermsBlock 返回不确定时回退教义禁止口径（见 BsCompat.HasBsNoXenogermsBlock 注释）。
				bool? bsBlock = BsCompat.HasBsNoXenogermsBlock(pawn);
				info.BsGeneForbidden = info.IdeoForbidden && bsBlock == true;
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 计算异种胚芽可植入性失败：\n" + ex, LogKeyEvaluateFailed);
			info.EvaluationFailed = true;
		}

		int architeRequired = 0;
		int architeHave = 0;
		bool architeShort = false;
		try
		{
			architeShort = VctArchiteCompat.LacksArchites(pawn, set, out architeRequired, out architeHave);
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 读取 VCT 超凡植入体等级失败：\n" + ex, LogKeyArchiteFailed);
			info.EvaluationFailed = true;
		}
		info.ArchiteRequired = architeRequired;
		info.ArchiteHave = architeHave;
		info.ArchiteShort = architeShort;
		return info;
	}
}
