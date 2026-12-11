using System.Collections.Concurrent;
using Aix.Core.Messaging;
using Aix.Core.Service;

namespace Aix.Core.Tests.Service;

// 优先消息的测试用的服务: 能停在一条消息上等测试放行，处理过的消息都记下来。

// 让服务的处理方法停在这里，等测试放行；不回信
internal sealed class HoldRequest(string gate) : Request
{
    public string Gate { get; } = gate;
}

// 普通消息，不回信
internal sealed class NoteRequest(string name) : Request
{
    public string Name { get; } = name;
}

// 优先消息，不回信
internal sealed class RushRequest(string name) : Request, IPriorityRequest
{
    public string Name { get; } = name;
}

// 优先消息，要回信
internal sealed class AskRequest(string name) : Request<AskResponse>, IPriorityRequest
{
    public string Name { get; } = name;
}

internal sealed class AskResponse(string name) : Response(true)
{
    public string Name { get; } = name;
}

[Service("Tests.QueueService")]
internal sealed class QueueService : ServiceBase
{
    // 处理记录: 所有实例写同一份，每条前面带着实例的 id，测试各看各的
    public static readonly ConcurrentQueue<string> Handled = new();

    // 每道闸门放行之前，发它的那条 HoldRequest 一直停在处理方法里
    private static readonly ConcurrentDictionary<string, TaskCompletionSource> Gates = new();

    public static TaskCompletionSource Gate(string gate) =>
        Gates.GetOrAdd(gate, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    public static void Open(string gate) => Gates[gate].TrySetResult();

    public async Task OnHold(HoldRequest request)
    {
        await Note("hold");
        await Gates[request.Gate].Task;
    }

    public Task OnNote(NoteRequest request) => Note(request.Name);

    public Task OnRush(RushRequest request) => Note(request.Name);

    public Task<AskResponse> OnAsk(AskRequest request)
    {
        Note(request.Name);
        return Task.FromResult(new AskResponse(request.Name));
    }

    protected internal override Task<InitResponse> Init(InitRequest req)
    {
        Note("init");
        return base.Init(req);
    }

    protected internal override Task<Response?> Start(StartRequest request)
    {
        Note("start");
        return base.Start(request);
    }

    protected internal override Task<StopResponse> Stop(StopRequest request)
    {
        Note("stop");
        return base.Stop(request);
    }

    protected internal override Task<Response?> Exit(ExitRequest request)
    {
        Note("exit");
        return base.Exit(request);
    }

    private Task Note(string name)
    {
        Handled.Enqueue($"{Identity}:{name}");
        return Task.CompletedTask;
    }
}
