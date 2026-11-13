using Aix.Core;
using Aix.Hosting.Configs;

namespace Aix.Hosting;

// 节点(server)信息模块

public static class Node
{
    private static NodeSection? Current { get; set; }

    internal static void Check()
    {
        Current ??= Configure.Get<NodeSection>();
        var ok = Current.Validate(out var messages);
        if (!ok)
            throw new Exception(
                $"""
                 Configuration error:
                 {string.Join(Environment.NewLine, messages)}
                 """
            );
    }

    public static string Name()
    {
        Current ??= Configure.Get<NodeSection>();
        return Current.Name;
    }

    public static string Type()
    {
        Current ??= Configure.Get<NodeSection>();
        return Current.Type;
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
        Current.Mode = mode;
        Configure.Set($"{Current.SectionName}.mode", mode);
    }

    // 获取本节点的 manifest 文件路径
    public static string Manifest()
    {
        Current ??= Configure.Get<NodeSection>();
        return Current.Manifest;
    }

    public static int AdminPort()
    {
        Current ??= Configure.Get<NodeSection>();
        return Current.AdminPort;
    }
}
