using Aix.Conf;
using Aix.Hosting.Configs;

namespace Aix.Hosting;

// 节点(server)信息模块

public static class Node
{
    private static NodeSection Current => Config.Space(ConfigSpaces.Main).Get<NodeSection>();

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

    public static string Name()
    {
        return Current.Name;
    }

    public static string Type()
    {
        return Current.Type;
    }

    // 获取启动模式
    public static string Mode()
    {
        return Current.Mode;
    }

    public static void SetMode(string mode)
    {
        Config.Space(ConfigSpaces.Main).Set($"{Current.SectionName}.mode", mode);
    }

    // 获取本节点的 manifest 文件路径
    public static string Manifest()
    {
        return Current.Manifest;
    }

    public static int AdminPort()
    {
        return Current.AdminPort;
    }
}
