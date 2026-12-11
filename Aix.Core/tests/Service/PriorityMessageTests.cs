using Aix.Core.Service;
using Xunit;

namespace Aix.Core.Tests.Service;

// 服务的邮箱用的是带优先的队列: 优先消息越过积压的普通消息，生命周期请求也走优先。
// 测试用的服务是 QueueService.cs 里的 QueueService。
// 起服务要拿 logger, 进 Services 集合用它配好的 Logger
[Collection(ServicesCollection.Name)]
public sealed class PriorityMessageTests
{
    private const string Kind = "Tests.QueueService";

    public PriorityMessageTests()
    {
        if (!Meta.Get<QueueService>(out _)) Meta.Add(Meta.Resolve<QueueService>());
    }

    [Fact]
    public async Task 普通消息积压时来的优先消息_下一个就处理它_正在处理的那条不被打断()
    {
        var id = "backlog";
        var service = Services.New<QueueService>(Identity.Of(id));
        QueueService.Gate(id);

        service.Send(new HoldRequest(id));
        await WaitHandled(id, 1);
        for (var i = 0; i < 50; i++) service.Send(new NoteRequest($"n{i}"));
        var reply = service.Request(new AskRequest("rush"));

        // 闸门没开: Hold 还在处理中，优先消息已经进了邮箱，也只能排在它后面等。
        // 等一会儿再看，处理记录里还是只有 Hold，回信也还没发出
        await Task.Delay(50);
        Assert.False(reply.IsCompleted);
        Assert.Equal([$"{id}:hold"], Handled(id));
        QueueService.Open(id);

        Assert.Equal("rush", (await reply).Name);
        var handled = await WaitHandled(id, 52);
        Assert.Equal([$"{id}:hold", $"{id}:rush", .. Enumerable.Range(0, 50).Select(i => $"{id}:n{i}")], handled);
    }

    [Fact]
    public async Task 优先消息接连不断_普通消息每33条里仍轮到1条()
    {
        var id = "flood";
        var service = Services.New<QueueService>(Identity.Of(id));
        QueueService.Gate(id);

        service.Send(new HoldRequest(id));
        await WaitHandled(id, 1);
        const int notes = 3000, rushes = 3000;
        for (var i = 0; i < notes; i++) service.Send(new NoteRequest($"n{i}"));
        for (var i = 0; i < rushes; i++) service.Send(new RushRequest($"r{i}"));
        QueueService.Open(id);

        var handled = await WaitHandled(id, 1 + notes + rushes);
        var lastRush = Array.FindLastIndex(handled, x => x.Contains(":r"));
        // 3000 条优先 = 93 轮"32 条优先 + 1 条普通"再多 24 条:
        // 最后一条优先处理之前，普通消息已经处理了 93 条
        Assert.Equal(93, handled[..lastRush].Count(x => x.Contains(":n")));
    }

    [Fact]
    public async Task Init是优先消息_排在已积压的普通消息前面()
    {
        var id = "init";
        var service = Services.New<QueueService>(Identity.Of(id));
        QueueService.Gate(id);

        service.Send(new HoldRequest(id));
        await WaitHandled(id, 1);
        for (var i = 0; i < 20; i++) service.Send(new NoteRequest($"n{i}"));

        // 先发 Init 再开闸门: InitRequest 排在邮箱里，位置在 20 条普通消息前面
        var init = service.Init();
        QueueService.Open(id);

        Assert.True((await init).Ok);
        var handled = await WaitHandled(id, 23);
        Assert.Equal([$"{id}:hold", $"{id}:init", $"{id}:start", .. Enumerable.Range(0, 20).Select(i => $"{id}:n{i}")], handled);
    }

    [Fact]
    public async Task Stop是优先消息_排到之后_后面积压的普通消息不再处理()
    {
        var id = "stop";
        var service = Services.New<QueueService>(Identity.Of(id));
        QueueService.Gate(id);

        service.Send(new HoldRequest(id));
        await WaitHandled(id, 1);
        for (var i = 0; i < 20; i++) service.Send(new NoteRequest($"n{i}"));

        var stop = service.Stop("test");
        QueueService.Open(id);

        Assert.True((await stop).Ok);
        // stop 成功之后服务开始退出，积压的 20 条普通消息一条都不处理
        Assert.Equal([$"{id}:hold", $"{id}:stop", $"{id}:exit"], await WaitHandled(id, 3));
        for (var i = 0; i < 2_000 && Reference.Exists(Kind, Identity.Of(id)); i++) await Task.Delay(5);
        Assert.False(Reference.Exists(Kind, Identity.Of(id)));

        // 退出去之后再等一会儿回头看，处理记录没有多出来
        await Task.Delay(100);
        Assert.Equal([$"{id}:hold", $"{id}:stop", $"{id}:exit"], Handled(id));
    }

    [Fact]
    public async Task 两个服务各有各的队列_一个堵着不影响另一个()
    {
        var busy = Services.New<QueueService>(Identity.Of("busy"));
        var free = Services.New<QueueService>(Identity.Of("free"));
        QueueService.Gate("busy");
        busy.Send(new HoldRequest("busy"));
        await WaitHandled("busy", 1);

        // busy 的闸门一直不开，它后面还压着 20 条普通消息。
        // 两个服务要是共用一条队列，空闲的 free 会把这些消息取走处理
        for (var i = 0; i < 20; i++) busy.Send(new NoteRequest($"n{i}"));
        Assert.Equal("rush", (await free.Request(new AskRequest("rush"))).Name);

        await Task.Delay(50);
        Assert.Equal(["free:rush"], Handled("free"));
        Assert.Equal(["busy:hold"], Handled("busy"));
        QueueService.Open("busy");
    }

    [Fact]
    public async Task 多个发送方同时往一个服务发_不丢不重_同一个发送方发的先后不变()
    {
        var id = "threads";
        var service = Services.New<QueueService>(Identity.Of(id));
        const int producers = 4, perProducer = 1_000;
        var sent = new string[producers][];
        await Task.WhenAll(Enumerable.Range(0, producers).Select(p => Task.Run(() =>
        {
            sent[p] = new string[perProducer];
            for (var i = 0; i < perProducer; i++)
            {
                // 偶数号发送方发优先消息，奇数号发送方发普通消息
                var rush = p % 2 == 0;
                sent[p][i] = $"{(rush ? "r" : "n")}{p}-{i}";
                service.Send(rush ? new RushRequest(sent[p][i]) : new NoteRequest(sent[p][i]));
            }
        })));

        var names = (await WaitHandled(id, producers * perProducer)).Select(Name).ToArray();
        Assert.Equal(producers * perProducer, names.Length);
        Assert.Equal(names.Length, names.Distinct().Count());
        for (var p = 0; p < producers; p++)
        {
            var fromOne = new HashSet<string>(sent[p]);
            Assert.Equal(sent[p], names.Where(fromOne.Contains));
        }
    }

    [Fact]
    public async Task 一轮一轮往服务发_服务忙着收和空闲着收_每轮的消息都处理到()
    {
        var id = "rounds";
        var service = Services.New<QueueService>(Identity.Of(id));
        const int perRound = 1_000;
        var seen = 0;
        for (var round = 0; round < 20; round++)
        {
            // 单数轮先让服务停在一条消息上，塞完再放行(服务忙着的时候收); 双数轮服务空闲着收
            var gate = $"{id}-{round}";
            var held = round % 2 == 1;
            if (held)
            {
                QueueService.Gate(gate);
                service.Send(new HoldRequest(gate));
                await WaitHandled(id, ++seen);
            }

            await Task.WhenAll(Enumerable.Range(0, 4).Select(p => Task.Run(() =>
            {
                for (var i = 0; i < perRound / 4; i++)
                {
                    var rush = p % 2 == 0;
                    var name = $"{(rush ? "r" : "n")}{round}-{p}-{i}";
                    service.Send(rush ? new RushRequest(name) : new NoteRequest(name));
                }
            })));
            if (held) QueueService.Open(gate);

            seen += perRound;
            Assert.Equal(seen, (await WaitHandled(id, seen)).Length);
        }
    }

    // 这个实例的处理记录
    private static string[] Handled(string id) => [.. QueueService.Handled.Where(x => x.StartsWith($"{id}:"))];

    // 处理记录去掉前面的"id:"
    private static string Name(string handled) => handled[(handled.IndexOf(':') + 1)..];

    // 等这个实例的处理记录到 count 条(最多等 10 秒)，返回这些记录
    private static async Task<string[]> WaitHandled(string id, int count)
    {
        for (var i = 0; i < 2_000; i++)
        {
            var handled = Handled(id);
            if (handled.Length >= count) return handled;
            await Task.Delay(5);
        }

        throw new TimeoutException($"service {id} handled {Handled(id).Length} of {count}");
    }
}
