using System.Reflection;
using Aix.Logging;
using Microsoft.Extensions.Logging;

namespace Aix.Hosting.Assemblies;

// 进程级名册: name -> 现役程序集。每个 dll 住自己的可卸载 ALC, 解析依赖走创建时的名册快照
// manifest 分 [libs]/[apps] 只是清单组织, 装载侧一视同仁: 谁都能热更, 都走同一套闭包换版
// 热更的换版单位 = 被换 dll 的上行闭包(所有直接间接引用它的), 见 Upgrade
// 名册写路径不加锁: 调用方必须串行(boot 装载一次; 热更经 Reloader 协调, 也不并发)
internal class Registry
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;
    private static readonly ILogger Log = Logger.Create<Registry>();

    // 正在运行中的程序集
    private static Dictionary<string, AssemblyInfo> _running = new(NoCase);

    // 加载指定程序集并缓存对应的 ALC
    internal static void Load(IReadOnlyList<string> files)
    {
        if (_running.Count > 0) throw new Exception("'Registry.Load()' can only be called once");
        Log.Info("Loading assemblies {files}", files);

        var metas = Dependencies.Resolve(files);
        // files 对应的所有程序集的信息
        var infos = new Dictionary<string, AssemblyInfo>(NoCase);

        // 为 files 中的程序集创建基本对象
        foreach (var meta in metas)
        {
            var isDefault = Defaults.Taken(meta.Name);

            // 由系统加载的程序集，我们无法管理，所以为了简单起见，这里过滤掉
            if (isDefault)
            {
                Log.Warn("assembly '{File}' was loaded by default ALC", meta.File);
                continue;
            }

            Log.Info("create assembly info, assembly {name}, refs {refs}", meta.Name, meta.Refs);

            var alc = new AppAssemblyContext(meta);
            try
            {
                var asm = alc.LoadFromAssemblyPath(meta.File);
                infos[meta.Name] = new AssemblyInfo(meta, alc, asm);
            }
            catch (Exception e)
            {
                throw new Exception($"failed to load '{meta.File}' from manifest", e);
            }
        }

        // 补全每个自定义 ALC 的依赖
        foreach (var (_, info) in infos)
        foreach (var name in info.Meta.Refs)
        {
            if (Defaults.Taken(name)) continue;
            infos.TryGetValue(name, out var dep);
            // 依赖不在自定义 ALC 也不在系统 ALC 则报错
            if (dep == null)
                throw new Exception($"assembly '{name}' depended by {info.Meta.Name} is not loaded");
            info.Alc.AddRef(name, dep.Assembly!);
        }

        _running = infos;
    }


    public static bool TryGet(string name, out AssemblyInfo? assembly)
    {
        if (_running.TryGetValue(name, out var e))
        {
            assembly = e;
            return true;
        }

        assembly = null;
        return false;
    }

    // 名册上全部现役程序集, 发现 [Service] 扫全量用
    internal static List<Assembly> Assemblies()
    {
        return [.. _running.Values.Select(r => r.Assembly).Distinct()];
    }

    // 清空名册, 测试隔离用(清完可重新 Load; 已建 ALC 不主动卸, 丢给 GC 收)
    internal static void Clear()
    {
        _running = new Dictionary<string, AssemblyInfo>(NoCase);
    }
}
