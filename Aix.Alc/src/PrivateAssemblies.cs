using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 记录一个环境按计划实际装入的私有程序集，供本环境和已有借用者复用。
internal sealed class PrivateAssemblies
{
    private readonly Lock _gate = new();
    // 按简单名保存已确认由本环境装入的实例。
    private readonly Dictionary<string, Assembly> _loaded = new(StringComparer.OrdinalIgnoreCase);
    // 记录各线程正在加载的程序集，识别装载回调对同一程序集的重复请求。
    private readonly HashSet<(int Thread, string Name)> _loading = [];

    // 按装载计划加载私有程序集，重复请求时复用本环境已装入的实例。
    internal Assembly Load(AssemblyLoadContext loader, AssemblyImage image)
    {
        var key = (Environment.CurrentManagedThreadId, image.Identity.Name);
        bool reentered;
        lock (_gate)
        {
            if (_loaded.TryGetValue(image.Identity.Name, out var existing)) return existing;
            reentered = !_loading.Add(key);
        }

        // 其他装载回调可能在 Record 登记前再次请求同一程序集。此时实例已在加载器中，不能等待当前线程自己返回。
        if (reentered) return loader.Assemblies.Single(a => Matches(a, image));
        try { return LoadNew(loader, image); }
        finally
        {
            lock (_gate) _loading.Remove(key);
        }
    }

    // 按程序集简单名和模块版本标识判断装入的实例是否与计划一致。
    private static bool Matches(Assembly assembly, AssemblyImage image)
    {
        return !assembly.IsDynamic && assembly.ManifestModule.ModuleVersionId == image.Mvid &&
               string.Equals(assembly.GetName().Name, image.Identity.Name, StringComparison.OrdinalIgnoreCase);
    }

    // 加载私有程序集，确认返回的实例确实由本环境按计划装入。
    // 说明：LoadFromStream 可能直接返回缓存中的同名实例，只有真正装入时才会触发装载通知。
    private Assembly LoadNew(AssemblyLoadContext loader, AssemblyImage image)
    {
        var thread = Environment.CurrentManagedThreadId;
        // 只登记本线程在指定环境中装入的目标程序集，排除并发装载和依赖装载的通知。
        void Record(object? sender, AssemblyLoadEventArgs args)
        {
            var assembly = args.LoadedAssembly;
            if (Environment.CurrentManagedThreadId != thread || AssemblyLoadContext.GetLoadContext(assembly) != loader ||
                !Matches(assembly, image)) return;
            lock (_gate) _loaded.TryAdd(image.Identity.Name, assembly);
        }

        using var stream = image.OpenStream();
        AppDomain.CurrentDomain.AssemblyLoad += Record;
        try
        {
            var assembly = loader.LoadFromStream(stream);
            Check(assembly);
            return assembly;
        }
        finally { AppDomain.CurrentDomain.AssemblyLoad -= Record; }
    }

    // 检查指定实例是否已登记，拒绝绕过装载计划预先放入加载器的同名副本。
    internal void Check(Assembly assembly)
    {
        var name = assembly.GetName().Name ?? throw new FileLoadException("Missing assembly name");
        lock (_gate)
        {
            if (!ReferenceEquals(_loaded.GetValueOrDefault(name), assembly))
                throw new FileLoadException($"Invalid assembly source: {name}");
        }
    }

    // 解除对私有程序集的引用，让已卸载的环境可以被回收。
    internal void Clear()
    {
        lock (_gate) _loaded.Clear();
    }
}
