using System.Reflection;
using Aix.Core.Reloading;

namespace Aix.Hosting.Loading;

// 进程级名册: name -> 现役程序集。每个 dll 住自己的可卸载 ALC, 解析依赖走创建时的名册快照
// libs 与 apps 同一机制, 差别只有一条: libs 条目永不翻新(要改就是重新部署重启进程)
// 热更的换版单位 = 被换 dll 的上行闭包(所有直接间接引用它的), 见 Upgrade
// 名册写路径不加锁: 调用方必须串行(boot 装载一次; 热更经 Reloader 协调, 也不并发)
internal static class Registry
{
    // 名册条目: 现役程序集 + 它的 ALC + 装载时的文件路径(闭包内没换的上层按原路径重装)
    private sealed record Entry(Assembly Assembly, DllLoadContext Alc, string File, bool Lib);

    private static readonly Dictionary<string, Entry> Loaded = new(StringComparer.OrdinalIgnoreCase);

    // app 侧依赖表(name -> 元数据引用表), 算上行闭包用; libs 永不换, 不进这张表
    private static readonly Dictionary<string, string[]> AppRefs = new(StringComparer.OrdinalIgnoreCase);

    // 已发卸载请求等 GC 收的 ALC(热更换下来的 + 回滚丢弃的), 泄漏巡检看这张表
    private static readonly List<DllLoadContext> RetiredAlcs = [];

    // 只读视图, 测试和巡检用
    internal static IReadOnlyDictionary<string, DllLoadContext> Running =>
        Loaded.ToDictionary(kv => kv.Key, kv => kv.Value.Alc, StringComparer.OrdinalIgnoreCase);

    internal static IReadOnlyList<DllLoadContext> Retired => [.. RetiredAlcs];

    // 装载 libs: 拓扑序(被依赖的在前)逐个装, 装一个登记一个, 装完对账
    internal static void LoadLibs(Table table)
    {
        foreach (var item in table.Ordered)
            Mount(item, table.Refs[item.Name], lib: true);
        Audit(table.Ordered.Select(i => i.Name), n => table.Refs[n]);
    }

    // 装载 apps: 同机制, 条目参与热更
    internal static void LoadApps(Table table)
    {
        foreach (var item in table.Ordered)
            Mount(item, table.Refs[item.Name], lib: false);
        Audit(table.Ordered.Select(i => i.Name), n => table.Refs[n]);
    }

    // 热更装载: 换这些文件里的程序集(名字取自元数据), 连同上行闭包一起换
    // 时序纪律(alclab PerDll 实测背书):
    //   闭包按拓扑序装新, 装一个翻一个名册条目——上层 ALC 的快照此刻自然含新底层;
    //   ReloadRequest 必须在 Upgrade 返回之后才发(prepare 阶段 JIT 解析到的才是新代码);
    //   半途失败当场回滚名册再重抛; Rollback 把名册翻回旧条目(旧 ALC 都还活着, 零成本)
    internal static ReloadHandle Upgrade(IReadOnlyList<string> files)
    {
        var news = ReadNews(files);
        var closure = Upward([.. news.Keys]);
        return MountClosure(closure, news);
    }

    public static bool TryGet(string name, out Assembly? assembly)
    {
        if (Loaded.TryGetValue(name, out var e))
        {
            assembly = e.Assembly;
            return true;
        }

        assembly = null;
        return false;
    }

    internal static bool IsLib(string name) => Loaded.TryGetValue(name, out var e) && e.Lib;

    // 名册上全部现役程序集(libs + apps), 发现 [Service] 扫全量用
    internal static List<Assembly> Assemblies() => [.. Loaded.Values.Select(e => e.Assembly)];

    // 清空进程状态, 测试用
    internal static void Clear()
    {
        Loaded.Clear();
        AppRefs.Clear();
        RetiredAlcs.Clear();
    }

    // ---- 内部 ----

    // 读新文件: 名字 + 引用。三道预检: 重名 / libs 永不参与热更 / 名字撞默认 ALC 一侧
    // (同名两份 = 同一类型两套身份, 跨界传参直接炸, 正是 DefaultAssemblies 要防的)
    private static Dictionary<string, (string File, string[] Refs)> ReadNews(IReadOnlyList<string> files)
    {
        var news = new Dictionary<string, (string File, string[] Refs)>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Prepare.FullPaths(files))
        {
            var (name, refs) = DependencyTable.Read(file);
            if (!news.TryAdd(name, (file, refs)))
                throw new Exception($"duplicate assembly name '{name}' in the reload files");
            if (IsLib(name))
                throw new Exception($"lib assembly '{name}' is not reloadable");
            if (DefaultAssemblies.Taken(name))
                throw new Exception(
                    $"assembly '{name}' is already taken by the default AssemblyLoadContext");
        }

        return news;
    }

    // 上行闭包: 起点名单 + 现役 app 里所有直接间接引用它们的(被引用的不算, 下层不用动)
    private static HashSet<string> Upward(IReadOnlyList<string> changed)
    {
        var set = new HashSet<string>(changed, StringComparer.OrdinalIgnoreCase);
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var (name, refs) in AppRefs)
                if (!set.Contains(name) && refs.Any(set.Contains))
                {
                    set.Add(name);
                    grew = true;
                }
        }

        return set;
    }

    // 闭包内拓扑序装载 + 翻名册。被换的用新文件; 闭包内没换的上层按名册里的原路径重装(重新绑到新底层)
    private static ReloadHandle MountClosure(HashSet<string> closure,
        Dictionary<string, (string File, string[] Refs)> news)
    {
        var olds = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        var oldRefs = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var added = new List<string>();
        var alcs = new List<DllLoadContext>();
        var assemblies = new List<Assembly>();
        try
        {
            foreach (var name in Topological(closure, news))
            {
                var file = news.TryGetValue(name, out var n) ? n.File : Loaded[name].File;
                var alc = new DllLoadContext(name, Snapshot());
                var asm = MountInto(alc, file, name);
                if (Loaded.TryGetValue(name, out var old))
                {
                    olds[name] = old;
                    oldRefs[name] = AppRefs[name];
                }
                else
                {
                    added.Add(name);
                }

                Loaded[name] = new Entry(asm, alc, file, Lib: false);
                AppRefs[name] = RefsOf(name, news);
                alcs.Add(alc);
                assemblies.Add(asm);
            }

            // 装完对账(与 boot 装载同一条纪律), 新版新增的引用缺了当场报
            Audit(closure, n => RefsOf(n, news));
        }
        catch
        {
            // 半途失败: 名册当场回滚, 不留"名册供新代码、服务跑旧代码"的脏状态
            Restore(olds, oldRefs, added, alcs, assemblies);
            throw;
        }

        return new ReloadHandle(assemblies,
            commit: () =>
            {
                foreach (var old in olds.Values) Retire(old);
            },
            rollback: () => Restore(olds, oldRefs, added, alcs, assemblies));
    }

    // 名册翻回旧条目、删新增条目、丢弃新 ALC(Rollback 与装载半途失败共用一套动作)
    private static void Restore(Dictionary<string, Entry> olds, Dictionary<string, string[]> oldRefs,
        List<string> added, List<DllLoadContext> alcs, List<Assembly> assemblies)
    {
        foreach (var name in added)
        {
            Loaded.Remove(name);
            AppRefs.Remove(name);
        }

        foreach (var name in olds.Keys)
        {
            Loaded[name] = olds[name];
            AppRefs[name] = oldRefs[name];
        }

        foreach (var alc in alcs)
        {
            alc.DropSnapshot();
            alc.Unload();
            RetiredAlcs.Add(alc);
        }

        foreach (var asm in assemblies) Transfer.Forget(asm);
    }

    // 装一个 dll 进自己的新 ALC 并登记; libs 装一次到进程退出, apps 同名重装按换版处理
    private static void Mount(DependencyTable.Item item, string[] refs, bool lib)
    {
        if (Loaded.TryGetValue(item.Name, out var old))
        {
            if (lib && old.Lib)
                throw new Exception($"lib assembly '{item.Name}' is already loaded");
            if (lib != old.Lib)
                throw new Exception($"assembly '{item.Name}' is in both libs and apps");
            // apps 同名重装(同一个清单装了两遍): 旧的退役, 按换版处理
            Retire(old);
        }

        var alc = new DllLoadContext(item.Name, Snapshot());
        Loaded[item.Name] = new Entry(MountInto(alc, item.File, item.Name), alc, item.File, lib);
        if (!lib) AppRefs[item.Name] = refs;
    }

    // 装载动作: 装进指定 ALC + 名字比对(防读元数据和装载之间文件被换)
    private static Assembly MountInto(DllLoadContext alc, string file, string name)
    {
        Assembly asm;
        try
        {
            asm = alc.LoadFromAssemblyPath(file);
        }
        catch (Exception e)
        {
            throw new Exception($"failed to load '{file}' from manifest", e);
        }

        if (!string.Equals(asm.GetName().Name, name, StringComparison.OrdinalIgnoreCase))
            throw new Exception($"file '{file}' no longer contains assembly '{name}'");
        return asm;
    }

    // 对账: 每个成员的引用要么名册里有, 要么默认侧收(框架与第三方包), 缺了当场报;
    // 不对账的话缺依赖要等到运行期 JIT 才以 FileNotFound 炸出, 离装载现场太远
    private static void Audit(IEnumerable<string> names, Func<string, string[]> refsOf)
    {
        foreach (var name in names)
            foreach (var r in refsOf(name))
                if (!Loaded.ContainsKey(r) && !DefaultAssemblies.Taken(r))
                    throw new Exception($"assembly '{r}' referenced by '{name}' is not in the manifest");
    }

    // 闭包内拓扑排序(被依赖的在前), 边只算闭包内的引用
    private static List<string> Topological(HashSet<string> closure,
        Dictionary<string, (string File, string[] Refs)> news)
    {
        var result = new List<string>(closure.Count);
        var remaining = new HashSet<string>(closure, StringComparer.OrdinalIgnoreCase);
        while (remaining.Count > 0)
        {
            var ready = remaining
                .Where(n => !RefsOf(n, news).Any(remaining.Contains))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (ready.Count == 0)
                throw new Exception("circular dependency among: " + string.Join(", ", remaining));
            foreach (var n in ready)
            {
                result.Add(n);
                remaining.Remove(n);
            }
        }

        return result;
    }

    // 成员的依赖视图: 新文件的新引用覆盖, 其余用现役表
    private static string[] RefsOf(string name, Dictionary<string, (string File, string[] Refs)> news) =>
        news.TryGetValue(name, out var n) ? n.Refs : AppRefs[name];

    // 名册快照: 创建 ALC 时冻结名字 -> 现役实例
    private static Dictionary<string, Assembly?> Snapshot() =>
        Loaded.ToDictionary(kv => kv.Key, kv => (Assembly?)kv.Value.Assembly, StringComparer.OrdinalIgnoreCase);

    // 旧 ALC 退役: 清快照(快照本身钉着旧下层) + 发卸载请求 + 转移计划缓存 + 挂退役表等 GC 收
    private static void Retire(Entry e)
    {
        e.Alc.DropSnapshot();
        e.Alc.Unload();
        RetiredAlcs.Add(e.Alc);
        Transfer.Forget(e.Assembly);
    }
}
