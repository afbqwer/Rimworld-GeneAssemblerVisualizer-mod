using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>外形变化的语义类别（用于摘要行与 tooltip 归因）。</summary>
internal enum PreviewAppearanceChangeKind
{
	BodyType,
	HeadType,
	HairDef,
	HairColor,
	SkinColor,
	Beard,
	Fur,
	TattoosVisible,
	RenderGeneAdded,
	RenderGeneRemoved
}

/// <summary>
/// 某个外形状态（基线或模拟后）的纯数据快照：只含 Def 引用、颜色与布尔值，不持有 Pawn / Gene。
/// </summary>
internal sealed class PreviewAppearanceSpec
{
	public BodyTypeDef? BodyType;

	public HeadTypeDef? HeadType;

	public HairDef? HairDef;

	public Color HairColor = Color.white;

	public Color SkinColorBase = Color.white;

	/// <summary>提取基线时 story.skinColorBase 私有字段是否已有值；为 false 时该字段仅用于展示的兜底色，恢复真实 Pawn 时不应写回。</summary>
	public bool SkinColorBaseInitialized = true;

	public Color? SkinColorOverride;

	public FurDef? FurDef;

	public BeardDef? BeardDef;

	public TattooDef? FaceTattoo;

	public TattooDef? BodyTattoo;

	public bool TattoosVisible = true;

	/// <summary>生效且带渲染节点（RenderNodeProperties）的基因定义集合。</summary>
	public HashSet<GeneDef> RenderGenes = new();

	/// <summary>对外观产生贡献的生效基因定义集合（诊断 / 归因用）。</summary>
	public HashSet<GeneDef> AppearanceGenes = new();

	public PreviewAppearanceSpec Clone()
	{
		return new PreviewAppearanceSpec
		{
			BodyType = BodyType,
			HeadType = HeadType,
			HairDef = HairDef,
			HairColor = HairColor,
			SkinColorBase = SkinColorBase,
			SkinColorBaseInitialized = SkinColorBaseInitialized,
			SkinColorOverride = SkinColorOverride,
			FurDef = FurDef,
			BeardDef = BeardDef,
			FaceTattoo = FaceTattoo,
			BodyTattoo = BodyTattoo,
			TattoosVisible = TattoosVisible,
			RenderGenes = new HashSet<GeneDef>(RenderGenes),
			AppearanceGenes = new HashSet<GeneDef>(AppearanceGenes)
		};
	}

	public static bool ColorsEqual(Color a, Color b)
	{
		return Mathf.Abs(a.r - b.r) <= 0.002f
			&& Mathf.Abs(a.g - b.g) <= 0.002f
			&& Mathf.Abs(a.b - b.b) <= 0.002f
			&& Mathf.Abs(a.a - b.a) <= 0.002f;
	}

	/// <summary>有效肤色（覆盖优先于基底），用于摘要与比较。</summary>
	public Color EffectiveSkinColor => SkinColorOverride ?? SkinColorBase;

	/// <summary>纯内容指纹：任一渲染相关字段变化都会改变指纹。</summary>
	public int GetFingerprint()
	{
		int hash = 17;
		hash = Combine(hash, BodyType?.defName);
		hash = Combine(hash, HeadType?.defName);
		hash = Combine(hash, HairDef?.defName);
		hash = Combine(hash, QuantizeColor(HairColor));
		hash = Combine(hash, QuantizeColor(SkinColorBase));
		hash = Combine(hash, SkinColorOverride.HasValue ? QuantizeColor(SkinColorOverride.Value) : 0);
		hash = Combine(hash, FurDef?.defName);
		hash = Combine(hash, BeardDef?.defName);
		hash = Combine(hash, FaceTattoo?.defName);
		hash = Combine(hash, BodyTattoo?.defName);
		hash = Combine(hash, TattoosVisible ? 1 : 0);
		hash = CombineSet(hash, RenderGenes);
		hash = CombineSet(hash, AppearanceGenes);
		return hash;
	}

	private static int Combine(int hash, int value)
	{
		unchecked
		{
			return hash * 31 + value;
		}
	}

	private static int Combine(int hash, string? value)
	{
		return Combine(hash, string.IsNullOrEmpty(value) ? 0 : value!.GetHashCode());
	}

	private static int CombineSet(int hash, HashSet<GeneDef> set)
	{
		if (set == null || set.Count == 0)
		{
			return Combine(hash, 0);
		}
		// 集合无序，用异或聚合保证顺序无关。
		int agg = 0;
		foreach (GeneDef def in set)
		{
			if (def != null)
			{
				agg ^= def.defName?.GetHashCode() ?? 0;
			}
		}
		return Combine(hash, set.Count * 397 ^ agg);
	}

	private static int QuantizeColor(Color c)
	{
		unchecked
		{
			int r = Mathf.RoundToInt(Mathf.Clamp01(c.r) * 500f);
			int g = Mathf.RoundToInt(Mathf.Clamp01(c.g) * 500f);
			int b = Mathf.RoundToInt(Mathf.Clamp01(c.b) * 500f);
			int a = Mathf.RoundToInt(Mathf.Clamp01(c.a) * 500f);
			return ((r * 501 + g) * 501 + b) * 501 + a;
		}
	}
}

/// <summary>一条语义变化记录。Def 类字段按类别使用对应槽位，颜色类使用 ColorBefore/ColorAfter。</summary>
internal sealed class PreviewAppearanceChange
{
	public PreviewAppearanceChangeKind Kind;

	public BodyTypeDef? BodyBefore;
	public BodyTypeDef? BodyAfter;

	public HeadTypeDef? HeadBefore;
	public HeadTypeDef? HeadAfter;

	public HairDef? HairBefore;
	public HairDef? HairAfter;

	public BeardDef? BeardBefore;
	public BeardDef? BeardAfter;

	public FurDef? FurBefore;
	public FurDef? FurAfter;

	public Color ColorBefore;
	public Color ColorAfter;

	/// <summary>颜色类变化的前后来源基因（无对应基因时为 null，表示该侧颜色不由基因决定）。</summary>
	public GeneDef? ColorBeforeGene;
	public GeneDef? ColorAfterGene;

	/// <summary>纹身可见性变化前后值。</summary>
	public bool VisibleBefore;
	public bool VisibleAfter;

	/// <summary>附加渲染特征变化对应的基因（仅 RenderGeneAdded / RenderGeneRemoved 使用）。</summary>
	public GeneDef? Gene;

	/// <summary>导致该变化的基因定义（用于 tooltip 归因）。</summary>
	public readonly List<GeneDef> SourceGenes = new();

	/// <summary>是否属于随机冲突组代表结果。</summary>
	public bool InRandomConflictGroup;

	/// <summary>所属随机冲突组的代表基因（仅随机冲突时非空）。</summary>
	public GeneDef? RandomRepresentative;

	/// <summary>所属随机冲突组的完整候选（仅随机冲突时非空）。</summary>
	public List<GeneDef>? RandomCandidates;

	/// <summary>是否为颜色类变化（摘要需要色块与颜色名）。</summary>
	public bool IsColorChange => Kind == PreviewAppearanceChangeKind.HairColor || Kind == PreviewAppearanceChangeKind.SkinColor;
}

/// <summary>一处与外观相关的随机生效冲突提示。</summary>
internal sealed class PreviewAppearanceRandomHint
{
	/// <summary>对应的 snapshot.Resolution.RandomGroups 下标，用于记录 / 切换当前展示的候选。</summary>
	public int GroupIndex = -1;

	public GeneDef? Representative;

	public List<GeneDef> Candidates = new();
}

/// <summary>基线提取 + 模拟后推导 + 变化摘要的完整结果。</summary>
internal sealed class PreviewAppearanceModel
{
	public PreviewAppearanceSpec Baseline = new();

	public PreviewAppearanceSpec After = new();

	public readonly List<PreviewAppearanceChange> Changes = new();

	public readonly List<PreviewAppearanceRandomHint> RandomHints = new();

	/// <summary>基线时生效基因定义列表（只读提取，用于残留属性/归因）。</summary>
	public List<GeneDef> BeforeActiveGenes = new();

	public bool HasChanges => Changes.Count > 0;

	public bool HasRandomHints => RandomHints.Count > 0;

	/// <summary>摘要文本的稳定缓存键（变化列表 + 随机提示），用于避免每帧重建文案。</summary>
	public int ContentKey
	{
		get
		{
			int hash = 23;
			for (int i = 0; i < Changes.Count; i++)
			{
				PreviewAppearanceChange c = Changes[i];
				hash = hash * 31 + (int)c.Kind;
				hash = hash * 31 + (c.Gene?.defName?.GetHashCode() ?? 0);
				hash = hash * 31 + (c.BodyAfter?.defName?.GetHashCode() ?? 0);
				hash = hash * 31 + (c.HeadAfter?.defName?.GetHashCode() ?? 0);
				hash = hash * 31 + (c.HairAfter?.defName?.GetHashCode() ?? 0);
				hash = hash * 31 + (c.BeardAfter?.defName?.GetHashCode() ?? 0);
				hash = hash * 31 + (c.FurAfter?.defName?.GetHashCode() ?? 0);
				hash = hash * 31 + c.ColorBefore.GetHashCode();
				hash = hash * 31 + c.ColorAfter.GetHashCode();
			}
			for (int i = 0; i < RandomHints.Count; i++)
			{
				hash = hash * 31 + (RandomHints[i].Representative?.defName?.GetHashCode() ?? 0);
			}
			return hash;
		}
	}
}