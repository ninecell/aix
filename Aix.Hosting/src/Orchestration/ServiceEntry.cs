namespace Aix.Hosting.Orchestration;

// 清单里的一项:一个服务 kind + 条目级补充
// kind 只用字符串、不引用服务类:清单会被长期持有,一旦引用业务类型,
// 旧程序集就被钉在内存里,热更每换一版漏一版
public sealed class ServiceEntry
{
    public ServiceEntry(string kind)
    {
        if (string.IsNullOrWhiteSpace(kind))
            throw new Exception("kind is required");

        Kind = kind;
    }

    // 服务 kind(登记表里的名字)
    public string Kind { get; }

    // 条目级补依赖:替换该服务 [Service(Depends)] 里声明的依赖,极少用
    public string[]? Depends { get; internal set; }

    // 传给 New 的 args
    public object? Args { get; internal set; }

    // 纯字符串就是一个条目:清单里 c.Add("ems") 能直接装
    public static implicit operator ServiceEntry(string kind)
    {
        return new ServiceEntry(kind);
    }
}
