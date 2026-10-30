using Aix.Conf;

namespace Aix.Hosting.Configs;

// manifest loader

internal class Manifest(string name, List<string> assemblies)
{
    // 节点类型
    public string Name { get; private set; } = name;

    // 本节点应该加载的程序集
    public List<string> Assemblies { get; private set; } = assemblies;

    // 从文件中读取 manifest：段名是节点类型，每段一个 assemblies 列表
    public static Dictionary<string, Manifest> Load(string file)
    {
        var config = Config.Load(file);
        // manifest.toml 中每个 section 的名字就是节点类型
        var nodesTypes = config.Sections();

        var result = new Dictionary<string, Manifest>();
        foreach (var nodeType in nodesTypes)
        {
            // [game]
            // assemblies = {...}
            var key = $"{nodeType}.assemblies";
            var assemblies = config.Get<List<string>>(key);
            if (assemblies.Count == 0)
                throw new Exception($"no assemblies configured for {nodeType} in {file}");
            result.Add(nodeType, new Manifest(nodeType, assemblies));
        }

        return result;
    }
}
