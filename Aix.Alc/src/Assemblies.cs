using System.Reflection;

namespace Aix.Alc;

// assembly facade

public static class Assemblies
{
    // 扫描所有给定目录下的程序集
    // 并为每个程序集创建 metadata 信息
    // 为自定义 ALC: AssemblyContext 装载程序集提供辅助
    // 有问题的文件逐个跳过, 跳过的原因返回给调用方输出, 不阻断其余文件的登记
    public static IReadOnlyList<string> Scan(params string[] dirs)
    {
        // 给定目录包含 exe 目录时, 顶层同一个问题会报两遍, 去重; 路径的大小写口径跟文件系统走
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return [.. Scanner.Scan(dirs).Distinct(comparer)];
    }

    // 根据名字获取程序集对象
    public static Assembly? Get(string name)
    {
        return Registry.GetAssembly(name);
    }

    // 加载程序集
    public static IReadOnlyList<Assembly> Require(params string[] files)
    {
        return [.. files.Select(Registry.Require)];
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

    // 以 patch 形式更新程序集
    public static void Patch(params string[] files)
    {
        throw new NotImplementedException();
    }
}
