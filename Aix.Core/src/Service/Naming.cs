namespace Aix.Core.Service;

// service naming factory

public class Naming
{
    // 构造一个服务的唯一名字
    public static string Make(string kind, Identity identity) => $"{kind}<{identity}>";
}
