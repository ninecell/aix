namespace Aix.Hosting.Orchestration;

// 清单里的一项:一个服务 kind + 条目级补充
// kind 只用字符串、不引用服务类:清单会被长期持有,一旦引用业务类型,
// 旧程序集就被钉在内存里,热更每换一版漏一版。
// 写 kind 的三种姿势:s.Add<Agent>()(类型直装,最常用)、裸串 s.Add("game.Agent")、
// Kind.Of<Agent>()(凡是要"字符串"的位置用它:depends 数组)。
// 三者在编排器里都经手即焚,清单里落下的永远是字符串,不钉业务程序集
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

    // 条目级权重(种子):覆盖 [Service(Weight)] 的声明值;null = 没写,用声明值。
    // 种子最小 1,启动排序时门口拦
    public long? Weight { get; internal set; }

    // 实例数([Service] 声明值)的复写:Expand 展开时填上,启动顺序表从这里读,
    // 不用再回登记表查。清单书写侧没有这个覆盖口(要改实例数去改 [Service] 声明)
    public int? Amount { get; internal set; }

    // 纯字符串就是一个条目:清单里 c.Add("ems") 能直接装
    public static implicit operator ServiceEntry(string kind)
    {
        return new ServiceEntry(kind);
    }
}
