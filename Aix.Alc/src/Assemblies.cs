using System.Reflection;
using Aix.Logging;
using Microsoft.Extensions.Logging;

namespace Aix.Alc;

// assembly facade

// ReSharper disable once ClassNeverInstantiated.Global
public partial class Assemblies
{
    // 两条日志都按 Debug 而不是 Info: 它们记的是同一类事(装载时读的是哪个文件), 要么都写要么都不写;
    // 而 Require 执行时可能还没有 Logger.Config, 那时日志只能走出厂默认控制台(Info 及以上、写标准输出),
    // 这个阶段的标准输出可能是 aix 命令的输出, 按 Info 会混进去(同 Metadata.Scan)
    private static readonly ILogger Logger = Logging.LoggerFactory.Create<Assemblies>();

    // 按程序集名查经 Require 装进可卸载 ALC（AssemblyLoadContext）的程序集; 没装载过的、交给 Default 装载的、Load 临时装的都查不到, 给 null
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
        Logger.Debug("require assembly from {file}", file);
        return RequireAndCache(file);
    }

    // 从文件中加载程序集(不管是否加载过)
    public static IReadOnlyList<(Metadata, Assembly)> Load(params string[] files)
    {
        return [.. files.Select(Load)];
    }

    // 从文件中加载程序集(不管是否已加载过); aix 自己和 .NET 自带的程序集不能热更, 这样加载直接报错
    public static (Metadata, Assembly) Load(string file)
    {
        Logger.Debug("load assembly from {file}", file);
        return LoadFromFile(file);
    }
}
