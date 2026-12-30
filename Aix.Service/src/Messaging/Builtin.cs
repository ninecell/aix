namespace Aix.Service.Messaging;

// 定义服务生命周期和管理命令使用的内置消息。

#region requests

// 请求初始化服务。
public class InitRequest : Request<InitResponse>, ILifecycleRequest
{
    // 传给服务初始化方法的参数。
    public object?[] Args = [];
}

// 通知服务执行初始化成功后的启动工作。
public class StartRequest : Request, ILifecycleRequest;

// 请求服务做好停止准备，并确认是否可以退出。
public class StopRequest : Request<StopResponse>, ILifecycleRequest
{
    // 发起停止请求的原因。
    public string? Reason;
}

// 通知服务执行退出清理并停止对应的 Actor。
// 注意：请用 Send 发送，退出流程不会自动返回 ExitResponse。
public class ExitRequest : Request<ExitResponse>, ILifecycleRequest;

// 请求服务执行管理命令。
// TODO: 使用优先消息
public class AdminRequest : Request<AdminResponse>
{
    // 按原顺序保存命令参数，保留参数内的空格、空字符串和重复选项。
    public string[] Args { get; init; } = [];
}

#endregion

#region responses

// 指示运行时不要自动回复当前请求。
// 注意：跳过自动回复不会结束请求方的等待。若服务不自行回复，请求方可能超时。
public sealed class NoRet : Response
{
    // 用于跳过自动回复的共享标记。
    public static readonly NoRet Value = new();

    private NoRet() : base(true)
    {
    }
}

// 向请求方报告调用失败的原因。
public sealed class Error(string code, string message) : Response(false)
{
    // 用于区分失败原因的错误码。
    public string Code { get; init; } = code;
    // 说明调用失败的具体原因。
    public string Message { get; init; } = message;
}

// 报告服务是否初始化成功。
public sealed class InitResponse(bool ok) : Response(ok)
{
    // 服务拒绝初始化时可直接展示给调用者的原因。
    public string? Error { get; init; }
}

// 报告服务是否同意停止。
// 注意：成功不代表服务已经退出。
public sealed class StopResponse(bool ok) : Response(ok);

// 表示 ExitRequest 对应的退出结果。
// 注意：服务退出时不会自动发送此响应。
public sealed class ExitResponse(bool ok) : Response(ok);

// 记录管理命令的执行结果，包括退出码、标准输出和错误信息。
public sealed class AdminResponse(bool ok, string? error = null) : Response(ok)
{
    // 命令退出码，默认成功为 0、失败为 1。
    public int ExitCode { get; init; } = ok ? 0 : 1;
    // 命令的标准输出。
    public string Output { get; init; } = "";
    // 命令的错误输出或请求失败的说明。
    public string? Error { get; init; } = error;
}

#endregion
