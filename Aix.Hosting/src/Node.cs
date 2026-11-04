using Aix.Hosting.Configs;

namespace Aix.Hosting;

// 节点(server)信息模块

public class Node
{
    private static NodeSection? Current { get; set; }

    public static string Name()
    {
        Current ??= Configure.Get<NodeSection>(NodeSection.ConfigName);
        return Current.Name;
    }

    // 获取启动模式
    public static string Mode()
    {
        Current ??= Configure.Get<NodeSection>(NodeSection.ConfigName);
        return Current.Mode;
    }
}
