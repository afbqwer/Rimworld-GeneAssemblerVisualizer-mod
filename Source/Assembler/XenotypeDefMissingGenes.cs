using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// 记录原版 XML 交叉引用解析阶段解析失败的 <see cref="GeneDef"/> 引用，按持有这些引用的
/// <c>List&lt;GeneDef&gt;</c> 实例归档。原版在解析失败后会直接把条目从列表里丢弃（不保留 null），
/// 查看器与转换层无法再从 <see cref="XenotypeDef.genes"/> 得知原本有哪些基因。
/// 本类在 <see cref="DirectXmlCrossRefLoader.Clear"/> 前读取仍未解析的列表引用，补回缺失的 defName。
/// 补丁必须在 Mod 构造阶段挂载（早于 def 加载），因此不走 <see cref="HarmonyInit"/>。
/// </summary>
internal static class XenotypeDefMissingGenes
{
	private const int LogKeyPatchFailed = 0x4A1B6201;

	private const int LogKeyCaptureFailed = 0x4A1B6202;

	private sealed class MissingGeneSet
	{
		public readonly List<string> Names = new List<string>();

		public readonly HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal);
	}

	private static readonly ConditionalWeakTable<List<GeneDef>, MissingGeneSet> MissingByList = new ConditionalWeakTable<List<GeneDef>, MissingGeneSet>();

	private static readonly FieldInfo? WantedRefsField = AccessTools.Field(typeof(DirectXmlCrossRefLoader), "wantedRefs");

	private static bool initialized;

	/// <summary>在 Mod 构造阶段调用一次，挂载 XML 加载阶段的缺失引用捕获补丁。</summary>
	public static void EnsureInitialized()
	{
		if (initialized)
		{
			return;
		}
		initialized = true;
		try
		{
			MethodInfo? clear = AccessTools.Method(typeof(DirectXmlCrossRefLoader), nameof(DirectXmlCrossRefLoader.Clear));
			MethodInfo? prefix = AccessTools.Method(typeof(XenotypeDefMissingGenes), nameof(CaptureUnresolvedPrefix));
			if (clear == null || prefix == null || WantedRefsField == null)
			{
				Log.ErrorOnce("[AsqGeneAssemblerPreview] 缺失基因引用追踪补丁无法定位原版方法，已跳过。", LogKeyPatchFailed);
				return;
			}
			Harmony harmony = new("asq.geneassemblerpreview.defrefs");
			harmony.Patch(clear, prefix: new HarmonyMethod(prefix));
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 缺失基因引用追踪补丁挂载失败：\n" + ex, LogKeyPatchFailed);
		}
	}

	/// <summary>原版清空交叉引用队列前，把仍未解析的 GeneDef 列表引用名称收录下来。</summary>
	private static void CaptureUnresolvedPrefix()
	{
		try
		{
			if (WantedRefsField?.GetValue(null) is not IEnumerable wantedRefs)
			{
				return;
			}
			foreach (object? wantedRef in wantedRefs)
			{
				if (wantedRef == null)
				{
					continue;
				}
				Type type = wantedRef.GetType();
				FieldInfo? wanterField = type.GetField("wanter", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				if (wanterField?.GetValue(wantedRef) is not List<GeneDef> genes)
				{
					continue;
				}
				FieldInfo? defNamesField = type.GetField("defNames", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				if (defNamesField?.GetValue(wantedRef) is not List<string> defNames || defNames.Count == 0)
				{
					continue;
				}
				MissingGeneSet set = MissingByList.GetOrCreateValue(genes);
				for (int i = 0; i < defNames.Count; i++)
				{
					string defName = defNames[i];
					if (!defName.NullOrEmpty() && set.Seen.Add(defName))
					{
						set.Names.Add(defName);
					}
				}
			}
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] 捕获缺失基因引用失败：\n" + ex, LogKeyCaptureFailed);
		}
	}

	public static bool HasMissing(List<GeneDef>? genes)
	{
		return genes != null && MissingByList.TryGetValue(genes, out MissingGeneSet? set) && set.Names.Count > 0;
	}

	public static List<string> GetMissing(List<GeneDef>? genes)
	{
		List<string> result = new List<string>();
		if (genes != null && MissingByList.TryGetValue(genes, out MissingGeneSet? set) && set.Names.Count > 0)
		{
			result.AddRange(set.Names);
		}
		return result;
	}
}
