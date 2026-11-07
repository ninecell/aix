using Aix.Hosting.Configs;

namespace Aix.Hosting;

// 节点(server)信息模块

public class Node
{
    private static NodeSection? Current { get; set; }

    public static string Name()
    {
        Current ??= Configure.Get<NodeSection>();
        return Current.Name;
    }

    // 获取启动模式
    public static string Mode()
    {
        Current ??= Configure.Get<NodeSection>();
        return Current.Mode;
    }

    public static void SetMode(string mode)
    {
        Current ??= Configure.Get<NodeSection>();
        Configure.Set($"{Current.SectionName}.mode", mode);
    }
}
