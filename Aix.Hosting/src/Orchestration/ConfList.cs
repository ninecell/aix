namespace Aix.Hosting.Orchestration;

// 按添加顺序记录节点要额外加载的配置文件。
// 说明：编排方法返回后才按顺序加载文件，后加载的配置覆盖先前的同名项。
// 注意：不能重复加载同一文件，合并后的节点设置必须与编排前一致。
public sealed class ConfList
{
    private readonly List<string> _files = [];

    // 按添加顺序排列的配置文件路径。
    internal IReadOnlyList<string> Files => _files;

    // 添加一个配置文件路径，相对路径以节点基准目录为准。
    public void Include(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new Exception("config file path is required");
        _files.Add(path);
    }
}
