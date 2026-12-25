using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using RimWorld;
using Verse;

namespace AsqGeneAssemblerPreview;

/// <summary>
/// Gene Data Center（创意工坊 3861825968，程序集 GeneDataCenter）可选兼容。
///
/// GDC 会把基因数据库里的每个已收集基因以“单基因数据基因包”的形式放进装配器的 ConnectedFacilities
/// （数据中心自身就是 CompGenepackContainer，innerContainer 指向 GameComponent_GeneData 的数据库），
/// 因此 dialog.libraryGenepacks 会混入这些数据包。原版界面下 GDC 通过补丁把它们从基因库列表中过滤掉，
/// 并在左侧提供“基因库 / 基因数据库”两个页签展示收集进度；本模组的新版界面接管了整窗绘制，
/// 不会调用原版 DrawGenes，所以由本层在新版界面里复刻同一套语义：
/// - <see cref="IsDataPack"/>：识别数据基因包，把它们从基因库列表、去重与“取出基因包”里排除；
/// - <see cref="HasDataCenter"/>：判断装配器是否接入了数据中心（与 GDC 的 GeneNet.DataCenterOf 等价）；
/// - <see cref="GetSnapshot"/>：读取收集进度与 基因 → 数据基因包 映射，供“基因数据库”页签展示与选择；
/// - <see cref="EnsureCollectableSynced"/>：每个对话框首次打开时触发一次 RefreshFromEditor 同步（与 GDC 原版界面一致）。
///
/// 只读取第三方字段与属性 getter，唯一调用的第三方方法是 GDC 公开静态的 GeneCollection.RefreshFromEditor()。
/// 未安装 GDC 时全部接口退化为无操作 / 原版语义；GDC 结构变化导致探测失败时降级为“只过滤数据包、不显示数据库页”。
/// </summary>
internal static partial class GdcCompat
{
	private const string GdcAssemblyName = "GeneDataCenter";

	private const string GameComponentTypeName = "GeneDataCenter.GameComponent_GeneData";

	private const string GeneCollectionTypeName = "GeneDataCenter.GeneCollection";

	private const string DataCenterCompTypeName = "GeneDataCenter.CompGeneDataCenter";

	private const string DataPropertyName = "Data";

	private const string DataFieldName = "data";

	private const string CollectableGenesFieldName = "collectableGenes";

	private const string SaveCollectableMethodName = "SaveCollectable";

	private const string CollectableFieldName = "Collectable";

	private const string RefreshFromEditorMethodName = "RefreshFromEditor";

	private static readonly object SyncRoot = new();

	private static volatile bool resolved;

	/// <summary>已加载 Gene Data Center（用于数据包过滤，不依赖成员探测是否全部通过）。</summary>
	private static bool installed;

	/// <summary>完整兼容能力可用（数据中心检测、数据库页签、收集进度）。</summary>
	private static bool available;

	private static Type? gameComponentType;

	private static Type? geneCollectionType;

	private static Type? dataCenterCompType;

	private static PropertyInfo? dataProperty;

	private static FieldInfo? dataField;

	private static FieldInfo? collectableGenesField;

	private static MethodInfo? saveCollectableMethod;

	private static FieldInfo? collectableField;

	private static MethodInfo? refreshFromEditorMethod;

	/// <summary>是否已加载 Gene Data Center（用于过滤数据基因包）。未安装时为 false，所有接口退化为原版语义。</summary>
	public static bool IsInstalled
	{
		get
		{
			EnsureResolved();
			return installed;
		}
	}

	/// <summary>完整的基因数据库兼容是否可用（数据中心检测 + 收集进度 + 数据包映射）。</summary>
	public static bool IsAvailable
	{
		get
		{
			EnsureResolved();
			return available;
		}
	}

	/// <summary>
	/// 基因包是否是 GDC 基因数据库里的数据包：它的持有者是 GDC 的 GameComponent_GeneData（其 ThingOwner.Owner）。
	/// 与 GDC 自己的 IsDataPack（thing.holdingOwner == 数据库 ThingOwner）等价，但不依赖 GDC 的实例与字段。
	/// </summary>
	public static bool IsDataPack(Genepack? pack)
	{
		if (pack == null || !IsInstalled)
		{
			return false;
		}
		IThingHolder? holder = pack.ParentHolder;
		if (holder == null)
		{
			return false;
		}
		Type? resolvedComponentType = gameComponentType;
		if (resolvedComponentType != null)
		{
			// 已解析到类型时直接做类型判断：无字符串分配，且派生类型同样能识别（与 GDC 的 holdingOwner == data 等价）。
			return resolvedComponentType.IsInstanceOfType(holder);
		}
		// 类型未解析到但程序集仍在（极端降级）：退回全名比较，避免把数据包当成真实基因包。
		return string.Equals(holder.GetType().FullName, GameComponentTypeName, StringComparison.Ordinal);
	}

	/// <summary>
	/// 装配器是否接入了数据中心。GDC 的 ConnectedFacilities 后置补丁会把同一基因数据管网上的设施并入返回值
	/// （其中最多包含一个 CompGeneDataCenter），这里直接在合并后的列表里找数据中心组件，
	/// 与 GDC 的 GeneNet.DataCenterOf(assembler) != null 判定一致（不要求数据中心已供电）。
	/// </summary>
	public static bool HasDataCenter(Building_GeneAssembler? assembler)
	{
		if (assembler == null || !IsAvailable)
		{
			return false;
		}
		List<Thing>? facilities;
		try
		{
			facilities = assembler.ConnectedFacilities;
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] GDC 兼容：读取 ConnectedFacilities 失败：\n" + ex, 0x5A1D0001);
			return false;
		}
		if (facilities == null)
		{
			return false;
		}
		for (int i = 0; i < facilities.Count; i++)
		{
			Thing? facility = facilities[i];
			if (facility == null)
			{
				continue;
			}
			if (IsDataCenterComp(facility.TryGetComp<CompGenepackContainer>()))
			{
				return true;
			}
		}
		return false;
	}

	private static bool IsDataCenterComp(CompGenepackContainer? comp)
	{
		return comp != null && dataCenterCompType != null && dataCenterCompType.IsInstanceOfType(comp);
	}

	/// <summary>
	/// 与 GDC 原版界面打开对话框时的副作用一致：每个对话框首次接入数据中心时，按基因编辑器列表
	/// （GeneUtility.GenesInOrder）刷新可收集基因集合并写回存档组件的 collectableGenes 字段。
	/// 每个 AssemblerUIState 只执行一次；任何异常只记录一次日志，不影响界面。
	/// </summary>
	public static void EnsureCollectableSynced(AssemblerUIState state)
	{
		if (state == null || state.GdcCollectableSynced || !IsAvailable)
		{
			return;
		}
		if (refreshFromEditorMethod == null)
		{
			state.GdcCollectableSynced = true;
			return;
		}
		try
		{
			object? names = refreshFromEditorMethod.Invoke(null, null);
			if (names is not List<string> list)
			{
				// GDC 自身在无法读取编辑器列表时返回 null 并只记一次警告；视为已尝试，不反复触发。
				state.GdcCollectableSynced = true;
				return;
			}
			object? component = GetGameComponent();
			if (component == null)
			{
				// 存档组件暂不可用（时序问题）：不置位，等本对话框下次视图重建时再试。
				return;
			}
			if (collectableGenesField != null)
			{
				collectableGenesField.SetValue(component, list);
			}
			else
			{
				saveCollectableMethod?.Invoke(component, new object[] { list });
			}
			state.GdcCollectableSynced = true;
		}
		catch (Exception ex)
		{
			// 不置位：瞬时失败可在本对话框下次视图重建时重试；日志由 ErrorOnce 保证只记一次。
			Log.ErrorOnce("[AsqGeneAssemblerPreview] GDC 兼容：同步可收集基因集合失败：\n" + ex, 0x5A1D0002);
		}
	}

	/// <summary>
	/// 取当前存档的基因数据库快照（可收集基因分类、已收集映射、未列入进度的已收集基因）。
	/// 数据库内容或可收集列表变化时重建，否则复用 state 上的缓存；未安装 / 退化时返回 null。
	/// </summary>
	public static GdcDatabaseSnapshot? GetSnapshot(AssemblerUIState state)
	{
		if (state == null || !IsAvailable)
		{
			return null;
		}
		ThingOwner? data = null;
		List<GeneDef>? collectable = null;
		object? component = null;
		try
		{
			component = GetGameComponent();
			data = GetDataOwner(component);
			collectable = GetCollectableGenes();
		}
		catch (Exception ex)
		{
			Log.ErrorOnce("[AsqGeneAssemblerPreview] GDC 兼容：读取基因数据库失败：\n" + ex, 0x5A1D0003);
			return null;
		}
		if (collectable == null)
		{
			return null;
		}
		int fingerprint = ComputeSnapshotFingerprint(component, data, collectable);
		if (state.GdcSnapshot != null && state.GdcSnapshotFingerprint == fingerprint)
		{
			return state.GdcSnapshot;
		}
		GdcDatabaseSnapshot snapshot = BuildSnapshot(data, collectable);
		state.GdcSnapshot = snapshot;
		state.GdcSnapshotFingerprint = fingerprint;
		return snapshot;
	}

	private static object? GetGameComponent()
	{
		if (gameComponentType == null || Current.Game == null)
		{
			return null;
		}
		return Current.Game.GetComponent(gameComponentType);
	}

	private static ThingOwner? GetDataOwner(object? component)
	{
		if (component == null)
		{
			return null;
		}
		if (dataProperty != null)
		{
			return dataProperty.GetValue(component) as ThingOwner;
		}
		if (dataField != null)
		{
			return dataField.GetValue(component) as ThingOwner;
		}
		return null;
	}

	private static List<GeneDef>? GetCollectableGenes()
	{
		return collectableField?.GetValue(null) as List<GeneDef>;
	}

	private static int ComputeSnapshotFingerprint(object? component, ThingOwner? data, List<GeneDef> collectable)
	{
		unchecked
		{
			int hash = 17;
			hash = hash * 31 + (component != null ? RuntimeHelpers.GetHashCode(component) : 0);
			hash = hash * 31 + (data?.Count ?? -1);
			if (data is IList<Thing> dataList)
			{
				for (int i = 0; i < dataList.Count; i++)
				{
					Thing? thing = dataList[i];
					hash = hash * 31 + (thing?.thingIDNumber ?? 0);
				}
			}
			hash = hash * 31 + collectable.Count;
			for (int i = 0; i < collectable.Count; i++)
			{
				GeneDef? gene = collectable[i];
				hash = hash * 31 + (gene != null ? gene.shortHash : 0);
			}
			return hash;
		}
	}

	private static GdcDatabaseSnapshot BuildSnapshot(ThingOwner? data, List<GeneDef> collectable)
	{
		GdcDatabaseSnapshot snapshot = new();
		// 与 GDC 的 GameComponent_GeneData.Recache 一致：按数据库顺序遍历，每个基因取第一个包含它的数据包。
		if (data is IList<Thing> dataList)
		{
			for (int i = 0; i < dataList.Count; i++)
			{
				if (dataList[i] is not Genepack pack || pack.GeneSet == null)
				{
					continue;
				}
				List<GeneDef> genes = pack.GeneSet.GenesListForReading;
				for (int j = 0; j < genes.Count; j++)
				{
					GeneDef? gene = genes[j];
					if (gene != null && !snapshot.PackByGene.ContainsKey(gene))
					{
						snapshot.PackByGene.Add(gene, pack);
					}
				}
			}
		}
		// 与 GDC 的 GeneCollection.Set 一致：按 Collectable 顺序保留 displayCategory 非空的基因，
		// 分类按首次出现顺序排列，同一分类内的基因保持 Collectable 顺序。
		for (int i = 0; i < collectable.Count; i++)
		{
			GeneDef? gene = collectable[i];
			if (gene == null || gene.displayCategory == null || !snapshot.Listed.Add(gene))
			{
				continue;
			}
			int index = snapshot.Categories.IndexOf(gene.displayCategory);
			if (index < 0)
			{
				snapshot.Categories.Add(gene.displayCategory);
				snapshot.CategoryGenes.Add(new List<GeneDef>());
				index = snapshot.Categories.Count - 1;
			}
			snapshot.CategoryGenes[index].Add(gene);
		}
		snapshot.TotalCollectable = snapshot.Listed.Count;
		// 已收集但不在可收集列表里的基因（其他模组追加、或被编辑器列表隐藏的基因）。
		foreach (GeneDef gene in snapshot.PackByGene.Keys)
		{
			if (!snapshot.Listed.Contains(gene))
			{
				snapshot.UnlistedCollected.Add(gene);
			}
		}
		snapshot.UnlistedCollected.Sort((a, b) => string.Compare(a?.label ?? a?.defName, b?.label ?? b?.defName, StringComparison.OrdinalIgnoreCase));
		// 收集进度与 GDC 的 GeneCollection.CollectedCount 一致：只统计计入进度的可收集基因。
		snapshot.TotalCollected = 0;
		for (int i = 0; i < snapshot.CategoryGenes.Count; i++)
		{
			snapshot.TotalCollected += snapshot.CountCollected(snapshot.CategoryGenes[i]);
		}
		return snapshot;
	}

	private static void EnsureResolved()
	{
		if (resolved)
		{
			return;
		}
		lock (SyncRoot)
		{
			if (resolved)
			{
				return;
			}
			try
			{
				ResolveMembers();
				resolved = true;
			}
			catch (Exception ex)
			{
				installed = false;
				available = false;
				resolved = true;
				Log.ErrorOnce("[AsqGeneAssemblerPreview] GDC 兼容初始化失败，按未安装 Gene Data Center 处理：\n" + ex, 0x5A1D0004);
			}
		}
	}
}

/// <summary>GDC 基因数据库的一次性只读快照（按数据库内容指纹缓存，缓存跨帧复用）。</summary>
internal sealed class GdcDatabaseSnapshot
{
	/// <summary>可收集基因的分类顺序（与 GDC GeneCollection.Categories 一致）。</summary>
	public readonly List<GeneCategoryDef> Categories = new();

	/// <summary>与 Categories 一一对应的分类内基因列表（顺序与 GDC GeneCollection.ByCategory 一致）。</summary>
	public readonly List<List<GeneDef>> CategoryGenes = new();

	/// <summary>计入收集进度的全部可收集基因。</summary>
	public readonly HashSet<GeneDef> Listed = new();

	/// <summary>已收集但不计入进度的基因（按名称排序）。</summary>
	public readonly List<GeneDef> UnlistedCollected = new();

	/// <summary>基因 → 数据库中保存它的数据基因包。</summary>
	public readonly Dictionary<GeneDef, Genepack> PackByGene = new();

	public int TotalCollectable;

	/// <summary>计入收集进度的可收集基因里已收集的数量。</summary>
	public int TotalCollected;

	/// <summary>基因是否已收集（只看数据库内容，与 GDC 的 Contains 一致）。</summary>
	public bool IsCollected(GeneDef? gene)
	{
		return gene != null && PackByGene.ContainsKey(gene);
	}

	/// <summary>统计一组基因里已收集（在数据库中）的数量。</summary>
	public int CountCollected(List<GeneDef> genes)
	{
		int count = 0;
		for (int i = 0; i < genes.Count; i++)
		{
			if (IsCollected(genes[i]))
			{
				count++;
			}
		}
		return count;
	}
}