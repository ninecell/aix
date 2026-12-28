using Aix.Conf;
using Aix.Hosting.Configs;

namespace Aix.Hosting;

// 读取当前节点的配置并设置启动模式。

public static class Node
{
    // 主配置空间中的节点配置。
    private static NodeSection Current => Config.Space(ConfigSpaces.Main).Get<NodeSection>();

    // 校验当前节点配置，出错时一并报告所有问题。
    internal static void Check()
    {
        var ok = Current.Validate(out var messages);
        if (!ok)
            throw new Exception(
                $"""
                 Configuration error:
                 {string.Join(Environment.NewLine, messages)}
                 """
            );
    }

    // 返回当前节点的名称。
    public static string Name()
    {
        return Current.Name;
    }

    // 返回用于选择应用程序集和编排方法的节点类型。
    public static string Type()
    {
        return Current.Type;
    }

    // 返回当前节点的启动模式。
    public static string Mode()
    {
        return Current.Mode;
    }

    // 更新主配置空间中的节点启动模式。
    public static void SetMode(string mode)
    {
        Config.Space(ConfigSpaces.Main).Set($"{Current.SectionName}.mode", mode);
    }

    // 返回节点配置中指定的程序集清单路径。
    public static string Manifest()
    {
        return Current.Manifest;
    }

    // 返回当前节点的管理端口。
    public static int AdminPort()
    {
        return Current.AdminPort;
    }
}
