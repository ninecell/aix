namespace Aix.Hosting.Orchestration;

// 配置文件清单桶:编排器在这里记要额外装载的配置文件,路径原样收下。
// 纯记账不装载——装载顺序=书写顺序、后装的盖先装的、同一文件装两遍报错,
// 这些都是 Booter + Config 装载时的事,这里只保证记下的顺序就是书写的顺序
public sealed class ConfList
{
    private readonly List<string> _files = [];

    // 框架读清单的口子(只读视图,要改就自己拷一份)
    internal IReadOnlyList<string> Files => _files;

    // 纳入一个配置文件(路径按 Config.Load 的口径写)
    public void Include(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new Exception("config file path is required");
        _files.Add(path);
    }
}
