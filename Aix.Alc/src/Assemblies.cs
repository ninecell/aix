using System.Reflection;

namespace Aix.Alc;

// assembly facade

public static class Assemblies
{
    // 扫描给定目录下所有的程序集，并收集每个程序集的 meta 信息
    // 一般是在进程启动时完成，实际上也是在 Aix.Cli 中被调用
    public static Dictionary<string, Meta> Scan(params string[] dirs)
    {
        var metas = Scanner.Scan(dirs);
        Registry.AddMeta([.. metas.Values]);
        return metas;
    }

    public static IReadOnlyList<string> Files()
    {
        return Registry.Files();
    }

    // 根据名字获取程序集对象
    public static Assembly? Get(string name)
    {
        return Registry.GetAssembly(name);
    }

    // 获取某个程序集的完整依赖集(按依赖排序)
    public static List<Meta> Depends(Meta meta)
    {
        return Dependency.Expand(meta, Registry.Metas());
    }


    // 加载程序集
    public static IReadOnlyList<Assembly> Require(params string[] files)
    {
        return [.. files.Select(file => Registry.Require(file))];
    }

    public static Assembly Require(string file)
    {
        return Registry.Require(file);
    }

    // 升级程序集(使用新的替换旧的, 热更接口)
    public static IReadOnlyList<Assembly> Upgrade(params string[] files)
    {
        throw new NotImplementedException();
    }
}
