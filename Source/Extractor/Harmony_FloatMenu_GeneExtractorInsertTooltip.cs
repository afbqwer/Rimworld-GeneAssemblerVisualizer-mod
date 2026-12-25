// using System;
// using System.Collections.Generic;
// using System.Reflection;
// using System.Text.RegularExpressions;
// using HarmonyLib;
// using RimWorld;
// using UnityEngine;
// using Verse;

// namespace AsqGeneAssemblerPreview;

// [HarmonyPatch]
// public static class Harmony_FloatMenu_GeneExtractorInsertTooltip
// {
// 	private static readonly Regex TagStripper = new("<.*?>", RegexOptions.Compiled);

// 	private static IEnumerable<MethodBase> TargetMethods()
// 	{
// 		foreach (Type type in new[] { typeof(FloatMenu), typeof(FloatMenuMap) })
// 		{
// 			foreach (ConstructorInfo constructor in type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
// 			{
// 				ParameterInfo[] parameters = constructor.GetParameters();
// 				if (parameters.Length != 0 && parameters[0].ParameterType == typeof(List<FloatMenuOption>))
// 				{
// 					yield return constructor;
// 				}
// 			}
// 		}
// 	}

// 	private static void Postfix(List<FloatMenuOption> __0)
// 	{
// 		try
// 		{
// 			if (__0 == null || __0.Count == 0 || !ModsConfig.BiotechActive)
// 			{
// 				return;
// 			}
// 			Map? currentMap = Find.CurrentMap;
// 			if (currentMap == null || !AnyGeneExtractorSelected())
// 			{
// 				return;
// 			}
// 			foreach (FloatMenuOption option in __0)
// 			{
// 				Pawn? pawn = TryResolvePawn(option, currentMap);
// 				if (pawn == null)
// 				{
// 					continue;
// 				}
// 				// 提示文案延迟到鼠标悬停该选项时再构建，避免菜单展开时一次性预计算全部选项。
// 				// BuildText 内部按当前显示的地图（Find.CurrentMap）构建，不把菜单展开时的地图捕获进闭包。
// 				Action<Rect>? prior = option.mouseoverGuiAction;
// 				option.mouseoverGuiAction = rowRect =>
// 				{
// 					prior?.Invoke(rowRect);
// 					string text = GeneExtractorHarnessTooltip.BuildText(pawn);
// 					if (!text.NullOrEmpty())
// 					{
// 						TooltipHandler.TipRegion(rowRect, text);
// 					}
// 				};
// 			}
// 		}
// 		catch (Exception ex)
// 		{
// 			Log.ErrorOnce("[AsqGeneAssemblerPreview] 基因提取器浮动菜单提示注入失败：\n" + ex, 0x4A1B2C4A);
// 		}
// 	}

// 	private static bool AnyGeneExtractorSelected()
// 	{
// 		foreach (object selectedObject in Find.Selector.SelectedObjects)
// 		{
// 			if (selectedObject is Building_GeneExtractor)
// 			{
// 				return true;
// 			}
// 		}
// 		return false;
// 	}

// 	private static Pawn? TryResolvePawn(FloatMenuOption option, Map map)
// 	{
// 		if (option.revalidateClickTarget is Pawn revalidatedPawn)
// 		{
// 			return revalidatedPawn;
// 		}
// 		// 原版「放入小人」菜单是 new FloatMenuOption(text, action, pawn, Color.white)：pawn 传的是 iconThing，
// 		// revalidateClickTarget 为 null。这里补上 iconThing 这条路径。
// 		if (option.iconThing is Pawn iconPawn)
// 		{
// 			return iconPawn;
// 		}
// 		string text = StripTags(option.Label);
// 		if (text.NullOrEmpty())
// 		{
// 			return null;
// 		}
// 		// 原版选项文本为 "名字, 异种类型"（可能还带 " (基因复制中, …)" 后缀），完整文本与 LabelCap 未必相等。
// 		// 先取第一个 ", " 之前的部分作为名字候选，再做精确比较；不做 StartsWith / Contains 模糊猜测。
// 		string nameCandidate = text;
// 		int commaIndex = text.IndexOf(',');
// 		if (commaIndex > 0)
// 		{
// 			nameCandidate = text.Substring(0, commaIndex).TrimEnd();
// 		}
// 		Pawn? match = null;
// 		// 只遍历已生成的有基因人类，跳过动物 / 机械体 / 尸体 / 未生成对象，收窄遍历范围。
// 		foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
// 		{
// 			if (pawn == null || pawn.genes == null || pawn.Dead || !pawn.RaceProps.Humanlike)
// 			{
// 				continue;
// 			}
// 			if (text == pawn.LabelShortCap || text == pawn.LabelCap
// 				|| nameCandidate == pawn.LabelShortCap || nameCandidate == pawn.LabelCap)
// 			{
// 				// 同名小人不唯一时放弃解析，避免把提示挂到错误的 pawn 上。
// 				if (match != null && match != pawn)
// 				{
// 					return null;
// 				}
// 				match = pawn;
// 			}
// 		}
// 		return match;
// 	}

// 	private static string StripTags(string? s)
// 	{
// 		if (s.NullOrEmpty())
// 		{
// 			return string.Empty;
// 		}
// 		return TagStripper.Replace(s!, string.Empty).Trim();
// 	}
// }