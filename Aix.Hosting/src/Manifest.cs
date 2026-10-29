using Aix.Conf;

namespace Aix.Hosting;

// manifest loader

public class Manifest(string name, List<string> assemblies)
{
    public string Name { get; private set; } = name;
    public List<string> Assemblies { get; private set; } = assemblies;

    // 从文件中读取 manifest：段名是节点类型，每段一个 assemblies 列表
    public static Dictionary<string, Manifest> Load(string file)
    {
        var config = Config.Load(file);
        return config.Sections().ToDictionary(
            name => name,
            name => new Manifest(name, config.Get<List<string>>($"{name}.assemblies")));
    }
}
