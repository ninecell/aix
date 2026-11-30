using System.Reflection;

namespace Aix.Alc;

// assembly facade

public static partial class Assemblies
{
    // 根据名字获取程序集对象
    public static Assembly? Get(string name)
    {
        return GetAssembly(name);
    }

    // 加载程序集，如果缓存中已存在则返回缓存的版本
    public static IReadOnlyList<Assembly> Require(params string[] files)
    {
        return [.. files.Select(RequireAndCache)];
    }

    // 加载程序集，如果缓存中已存在则返回缓存的版本
    public static Assembly Require(string file)
    {
        return RequireAndCache(file);
    }

    // 从文件中加载程序集(不管是否加载过)
    public static IReadOnlyList<Assembly> Load(params string[] files)
    {
        return [.. files.Select(Load)];
    }

    // 从文件中加载程序集(不管是否已加载过)
    public static Assembly Load(string file)
    {
        var (_, asm) = LoadFromFile(file);
        return asm;
    }
}
