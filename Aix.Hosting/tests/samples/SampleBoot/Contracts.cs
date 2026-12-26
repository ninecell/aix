namespace SampleBoot;

// 由装入独立环境的业务程序集解析这些类型，不能只检查宿主自己的引用列表。
public sealed class Contracts
{
    public Aix.Hosting.Orchestration.IOrchestrator? Orchestrator;
    public Aix.Cmd.Command? Command;
    public Aix.Conf.Section? Section;
    public Aix.Core.IService? IdentityOwner;
    public Aix.Http.HttpRequest? Request;
    public Aix.Service.Service? Service;

    public static Microsoft.Extensions.Logging.ILogger Logger() => Aix.Logging.LoggerFactory.Create("sample");
}
