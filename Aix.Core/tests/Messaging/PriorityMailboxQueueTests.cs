using System.Collections.Concurrent;
using System.Text;
using Aix.Core.Mailbox;
using Aix.Core.Messaging;
using Proto;
using Xunit;

namespace Aix.Core.Tests.Messaging;

internal sealed class UrgentMessage : Request, IPriorityRequest;

internal sealed class PlainMessage : Request;

// 记着是哪个发送方塞的第几条，用来核对多个发送方同时塞进来的消息没丢、没重、先后没乱
internal abstract class Tagged(int producer, int sequence) : Request
{
    public int Producer { get; } = producer;

    public int Sequence { get; } = sequence;
}

internal sealed class UrgentTagged(int producer, int sequence) : Tagged(producer, sequence), IPriorityRequest;

internal sealed class PlainTagged(int producer, int sequence) : Tagged(producer, sequence);

// 直接调队列(不经 proto 的邮箱): 取的顺序、对外报告的条数、多个发送方同时塞
public sealed partial class PriorityMailboxQueueTests
{
    [Fact]
    public void 优先消息越过先到的普通消息_两条队列内部各自先来先处理()
    {
        var queue = new PriorityMailboxQueue();
        var sent = new object[]
        {
            new PlainMessage(), new UrgentMessage(), new PlainMessage(), new UrgentMessage(), new PlainMessage(),
            new UrgentMessage()
        };
        foreach (var message in sent) queue.Push(message);

        Assert.Equal([sent[1], sent[3], sent[5], sent[0], sent[2], sent[4]], Drain(queue));
    }

    [Fact]
    public void 普通队列一直有消息_每连续32条优先之后让出1条()
    {
        var queue = new PriorityMailboxQueue();
        Push(queue, priority: true, 70);
        Push(queue, priority: false, 5);

        // 32 条优先 + 1 条普通，两轮之后优先的还剩 6 条; 优先的取完，剩下 3 条普通
        Assert.Equal(new string('U', 32) + "N" + new string('U', 32) + "N" + new string('U', 6) + "NNN", Take(queue));
    }

    [Fact]
    public void 普通队列空着_优先消息连着取不受限制()
    {
        var queue = new PriorityMailboxQueue();
        Push(queue, priority: true, 100);

        Assert.Equal(new string('U', 100), Take(queue));
    }

    [Fact]
    public void 队列空过一轮之后_连续数从头数()
    {
        var queue = new PriorityMailboxQueue();
        Push(queue, priority: true, 32);
        Assert.Equal(new string('U', 32), Take(queue));

        // 刚才连着取了 32 条优先。这个数不清零的话，现在来的这条普通消息会插到优先消息前面
        queue.Push(new UrgentMessage());
        queue.Push(new PlainMessage());
        Assert.Equal("UN", Take(queue));
    }

    [Fact]
    public void 有没有消息和条数_按两条队列合计()
    {
        var queue = new PriorityMailboxQueue();
        var urgent = new UrgentMessage();
        var plain = new PlainMessage();

        Assert.False(queue.HasMessages);
        Assert.Equal(0, queue.Length);
        Assert.Null(queue.Pop());

        // 两条队列里都有消息
        queue.Push(plain);
        queue.Push(urgent);
        Assert.True(queue.HasMessages);
        Assert.Equal(2, queue.Length);

        // 只剩普通队列里有消息
        Assert.Same(urgent, queue.Pop());
        Assert.True(queue.HasMessages);
        Assert.Equal(1, queue.Length);

        // 都空了
        Assert.Same(plain, queue.Pop());
        Assert.False(queue.HasMessages);
        Assert.Equal(0, queue.Length);
        Assert.Null(queue.Pop());
    }

    [Fact]
    public void 外面套着发送方那一层_按里面的消息分_取出来还是原对象()
    {
        var queue = new PriorityMailboxQueue();
        // proto 发消息时套的那层: 消息 + 发送方(回信寄给它) + 消息头
        var sender = new PID("test", "sender");
        var header = new MessageHeader(new Dictionary<string, string> { ["k"] = "v" });
        var wrappedUrgent = new MessageEnvelope(new UrgentMessage(), sender, header);
        var wrappedPlain = new MessageEnvelope(new PlainMessage(), sender, header);
        var plain = new PlainMessage();

        // 套了一层不是优先的理由: 里面是普通消息就得进普通队列，按塞进来的先后取
        queue.Push(plain);
        queue.Push(wrappedPlain);
        queue.Push(wrappedUrgent);

        Assert.Same(wrappedUrgent, queue.Pop());
        Assert.Same(plain, queue.Pop());
        Assert.Same(wrappedPlain, queue.Pop());
    }

    [Fact]
    public void 计数_两条队列各自的长度和累计取走的条数()
    {
        var queue = new PriorityMailboxQueue();
        queue.Push(new UrgentMessage());
        queue.Push(new PlainMessage());
        Assert.Equal(new MailboxStats(1, 1, 0, 0), queue.Stats);

        queue.Pop();
        Assert.Equal(new MailboxStats(0, 1, 1, 0), queue.Stats);

        queue.Pop();
        Assert.Equal(new MailboxStats(0, 0, 1, 1), queue.Stats);
    }

    [Fact]
    public void 多个发送方同时塞_不丢不重_同一个发送方塞的先后不变()
    {
        const int producers = 4, perProducer = 25_000;
        var queue = new PriorityMailboxQueue();
        var sent = new Tagged[producers][];

        Parallel.For(0, producers, p =>
        {
            sent[p] = new Tagged[perProducer];
            for (var i = 0; i < perProducer; i++)
            {
                // 偶数号发送方塞优先消息，奇数号发送方塞普通消息
                sent[p][i] = p % 2 == 0 ? new UrgentTagged(p, i) : new PlainTagged(p, i);
                queue.Push(sent[p][i]);
            }
        });

        var taken = Drain(queue).Cast<Tagged>().ToArray();
        Assert.Equal(producers * perProducer, taken.Length);
        Assert.Equal(taken.Length, new HashSet<Tagged>(taken).Count);
        foreach (var fromOne in taken.GroupBy(t => t.Producer))
            Assert.Equal(Enumerable.Range(0, perProducer), fromOne.Select(t => t.Sequence));
    }

    [Fact]
    public async Task 边塞边取_不丢不重_取完报告没有消息()
    {
        const int producers = 4, perProducer = 25_000, consumers = 2;
        var queue = new PriorityMailboxQueue();
        var taken = new ConcurrentBag<Tagged>();
        var finished = 0;

        var pushing = Task.WhenAll(Enumerable.Range(0, producers).Select(p => Task.Run(() => PushFrom(p))));
        var popping = Task.WhenAll(Enumerable.Range(0, consumers).Select(_ => Task.Run(() =>
        {
            // 发送方都塞完了、队列也空了才收工
            while (Volatile.Read(ref finished) < producers || queue.HasMessages)
                if (queue.Pop() is { } message)
                    taken.Add((Tagged)message);
        })));
        await Task.WhenAll(pushing, popping);

        var all = taken.ToArray();
        Assert.Equal(producers * perProducer, all.Length);
        Assert.Equal(all.Length, new HashSet<Tagged>(all).Count);
        Assert.False(queue.HasMessages);

        // 偶数号发送方塞的都是优先消息，奇数号塞的都是普通消息，两边各一半
        const long fromHalf = producers / 2 * perProducer;
        var stats = queue.Stats;
        Assert.Equal(fromHalf, stats.PriorityTaken);
        Assert.Equal(fromHalf, stats.NormalTaken);

        // 塞到一半出错也要报"塞完了"，不然取的一边会一直等下去
        void PushFrom(int p)
        {
            try
            {
                for (var i = 0; i < perProducer; i++)
                    queue.Push(p % 2 == 0 ? new UrgentTagged(p, i) : new PlainTagged(p, i));
            }
            finally
            {
                Interlocked.Increment(ref finished);
            }
        }
    }

    // 塞 count 条优先消息(priority 为 true)或普通消息
    private static void Push(PriorityMailboxQueue queue, bool priority, int count)
    {
        for (var i = 0; i < count; i++)
            queue.Push(priority ? new UrgentMessage() : new PlainMessage());
    }

    // 取空，按顺序记成字符串: U 是优先消息，N 是普通消息
    private static string Take(PriorityMailboxQueue queue)
    {
        var order = new StringBuilder();
        while (queue.Pop() is { } message)
            order.Append(message is UrgentMessage ? 'U' : 'N');
        return order.ToString();
    }

    // 一直取到队列报告没有消息
    private static List<object> Drain(PriorityMailboxQueue queue)
    {
        var taken = new List<object>();
        while (queue.Pop() is { } message) taken.Add(message);
        return taken;
    }
}
