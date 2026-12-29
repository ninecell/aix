using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 记录一个环境按计划实际装入的私有程序集，供本环境和已有借用者复用。
internal sealed class PrivateAssemblies
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Assembly> _loaded = new(StringComparer.OrdinalIgnoreCase);
    // 同线程的装载通知可能在登记前再次请求正在加载的文件。
    private readonly HashSet<(int Thread, string Name)> _loading = [];

    // 从确定的文件内容加载。不能拿 LoadFromStream 返回的缓存副本冒充本次装载的实例。
    internal Assembly Load(AssemblyLoadContext loader, Metadata file)
    {
        var key = (Environment.CurrentManagedThreadId, file.Identity.Name);
        bool reentered;
        lock (_gate)
        {
            if (_loaded.TryGetValue(file.Identity.Name, out var existing)) return existing;
            reentered = !_loading.Add(key);
        }

        // 只有同一线程、同一环境、同一份计划中的文件才可能重入，不能等待自己返回。
        if (reentered) return loader.Assemblies.Single(a => Matches(a, file));
        try { return LoadNew(loader, file); }
        finally
        {
            lock (_gate) _loading.Remove(key);
        }
    }

    private static bool Matches(Assembly assembly, Metadata file)
    {
        return !assembly.IsDynamic && assembly.ManifestModule.ModuleVersionId == file.Guid &&
               string.Equals(assembly.GetName().Name, file.Identity.Name, StringComparison.OrdinalIgnoreCase);
    }

    // 装载通知在装入新实例的线程同步触发。并发调用可能返回同一个实例，
    // 但只有真正装入它的调用能登记。执行装载和外部回调时不持有本库的锁。
    private Assembly LoadNew(AssemblyLoadContext loader, Metadata file)
    {
        var thread = Environment.CurrentManagedThreadId;
        void Record(object? sender, AssemblyLoadEventArgs args)
        {
            var assembly = args.LoadedAssembly;
            if (Environment.CurrentManagedThreadId != thread || AssemblyLoadContext.GetLoadContext(assembly) != loader ||
                !Matches(assembly, file)) return;
            lock (_gate) _loaded.TryAdd(file.Identity.Name, assembly);
        }

        using var stream = file.OpenStream();
        AppDomain.CurrentDomain.AssemblyLoad += Record;
        try
        {
            var assembly = loader.LoadFromStream(stream);
            Check(assembly);
            return assembly;
        }
        finally { AppDomain.CurrentDomain.AssemblyLoad -= Record; }
    }

    // 核对提供方确实装入了指定实例，不接受外部预先装入的同名副本。
    internal void Check(Assembly assembly)
    {
        var name = assembly.GetName().Name ?? throw new FileLoadException("Missing assembly name");
        lock (_gate)
        {
            if (!ReferenceEquals(_loaded.GetValueOrDefault(name), assembly))
                throw new FileLoadException($"Invalid assembly source: {name}");
        }
    }

    internal void Clear()
    {
        lock (_gate) _loaded.Clear();
    }
}
