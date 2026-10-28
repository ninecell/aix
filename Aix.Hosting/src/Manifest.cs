namespace Aix.Hosting;

// manifest loader

public class Manifest(string name, List<string> assemblies)
{
    public string Name { get; private set; } = name;
    public List<string> Assemblies { get; private set; } = assemblies;

    // 从文件中读取 manifest
    public static Dictionary<string, Manifest> Load(string file)
    {
    }
}
