using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Hosting.Loading;

internal class AppLoadContext(string path) : AssemblyLoadContext(path, true)
{
    // 组内程序集名(不带 .dll)
    private readonly HashSet<string> _group = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _path = path;


    protected override Assembly Load(AssemblyName name)
    {
        var n = name.Name!;

        // 本组内的继续由本 ACL 加载
        if (_group.Contains(n))
            return LoadFromAssemblyPath(Path.Combine(_path, n + ".dll"));

        try
        {
            // 交给默认 ACL 加载
            return Assembly.Load(name);
        }
        catch (Exception e)
        {
            throw new Exception($"Could not load assembly '{name.Name}'", e);
        }
    }
}
