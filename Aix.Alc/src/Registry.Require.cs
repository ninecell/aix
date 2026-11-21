using System.Reflection;

namespace Aix.Alc;

// 动态加载程序集

public static partial class Registry
{
    // 一次性加载多个程序集
    public static List<Assembly> Load(params string[] files)
    {
        return [.. files.Select(Require)];
    }

    // 给一个 dll 文件路径, 返回它的现役程序集：没有就加载，重复调用返回同一份, 可并发。
    // 加载时会计算出本程序集的所有下行依赖
    public static Assembly Require(string file)
    {
        var meta = GetMetaByFile(file);
        if (TryGet(meta.Name, out var assembly)) return assembly!.Assembly!;

        // 名字归 Default 侧(Default 已装/TPA/aix 同目录): 交给 Default 装载。
        if (Defaults.Taken(meta.Name)) return Defaults.LoadAssembly(file);

        lock (Gate)
        {
            // 锁里再查一遍: 排队期间别的调用可能已经把这根装进来了
            if (TryGet(meta.Name, out assembly)) return assembly!.Assembly!;
            LoadByCustomAlc(meta);
            return TryGet(meta.Name, out assembly)
                ? assembly!.Assembly
                : throw new Exception($"load assembly failed, file: '{file}'");
        }
    }

    // 使用自定义、可卸载的 AssemblyContext 加载程序集
    // 会一并将该程序集的依赖加载进来
    private static void LoadByCustomAlc(Meta meta)
    {
        // 本次新加载的部分
        var fresh = new Dictionary<string, AssemblyInfo>(NoCase);
        var metas = ExpandDependency(meta);

        foreach (var m in metas)
        {
            // 已在名册: 现役件不重装(同名装两份 = 同一类型变两套, 跨界传参直接炸);
            // Default 侧件: 过滤掉, 解析时回落 Default 拿
            if (_running.ContainsKey(m.Name) || Defaults.Taken(m.Name)) continue;

            var alc = new AssemblyContext(m);
            try
            {
                var asm = alc.LoadFromAssemblyPath(m.File);
                fresh[m.Name] = new AssemblyInfo(m, alc, asm);
            }
            catch (Exception e)
            {
                throw new Exception($"failed to load '{m.File}'", e);
            }
        }

        // 给每个新 ALC 登记它引用的依赖
        foreach (var (_, info) in fresh)
        foreach (var name in info.Meta.Refs)
        {
            if (Defaults.Taken(name)) continue;
            var dep = fresh.TryGetValue(name, out var f) ? f : _running.GetValueOrDefault(name);
            // 依赖不在自定义 ALC 也不在系统 ALC 则报错
            if (dep is null)
                throw new Exception($"assembly '{name}' depended by {info.Meta.Name} is not loaded");
            info.Alc.AddRef(name, dep.Assembly!);
        }

        // 换一份新字典而不是在旧字典上改: 引用赋值是原子的, 锁外的 TryGet 最多看到
        // 上一份完整快照, 不会踩到字典扩容的中间态(Dictionary 不保证一写并发读安全)
        var next = new Dictionary<string, AssemblyInfo>(_running);
        foreach (var (name, info) in fresh) next[name] = info;
        _running = next;
    }
}
