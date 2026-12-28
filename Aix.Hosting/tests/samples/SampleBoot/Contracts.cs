namespace SampleBoot;

// 通过示例程序集引用框架类型，检查不同加载上下文是否共用相同的程序集实例。
public sealed class Contracts
{
    public Aix.Hosting.Orchestration.Orchestration? Orchestration;
    public Aix.Cmd.Command? Command;
    public Aix.Conf.Section? Section;
    public Aix.Core.IService? IdentityOwner;
    public Aix.Http.HttpRequest? Request;
    public Aix.Service.Service? Service;

    // 取得示例日志实例，以核对日志工厂和接口是否都与节点共享。
    public static Microsoft.Extensions.Logging.ILogger Logger() => Aix.Logging.LoggerFactory.Create("sample");
}
