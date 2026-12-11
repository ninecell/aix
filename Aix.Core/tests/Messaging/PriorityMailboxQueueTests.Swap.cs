using Aix.Core.Messaging;
using Xunit;

namespace Aix.Core.Tests.Messaging;

// PriorityMailboxQueueTests 的另一部分，只放换新队列这一条规则的测试:
// 攒过的条数超过 4096，两条队列都空了之后换成新的
public sealed partial class PriorityMailboxQueueTests
{
    [Fact]
    public void 攒过的条数不超过4096_清空之后接着用原来的队列()
    {
        var queue = new PriorityMailboxQueue();
        Push(queue, priority: false, 4096);
        Take(queue);

        // 没换队列: 数组还留着，再塞一条不分配内存
        var next = new PlainMessage();
        var before = GC.GetAllocatedBytesForCurrentThread();
        queue.Push(next);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void 攒过的条数超过4096_清空之后换成新队列()
    {
        var queue = new PriorityMailboxQueue();
        Push(queue, priority: false, 4097);
        Take(queue);

        // 换了队列: 新队列里还没有数组，再塞一条要分配
        var next = new PlainMessage();
        var before = GC.GetAllocatedBytesForCurrentThread();
        queue.Push(next);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() > before);

        // 换的是装消息的数组，累计取走的条数接着数
        Assert.Equal(4097, queue.Stats.NormalTaken);
    }

    [Fact]
    public void 攒过的条数_算的是同时等着的最多条_不是来过的总数()
    {
        var queue = new PriorityMailboxQueue();
        Push(queue, priority: false, 4096);
        queue.Pop();
        Push(queue, priority: false, 1);
        Take(queue);

        // 来过 4097 条，但同时等着的最多的那一刻只有 4096 条: 没换队列，再塞一条不分配内存
        var next = new PlainMessage();
        var before = GC.GetAllocatedBytesForCurrentThread();
        queue.Push(next);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void 攒过的条数_两条队列加在一起算()
    {
        var queue = new PriorityMailboxQueue();
        Push(queue, priority: true, 2048);
        Push(queue, priority: false, 2049);
        Take(queue);

        // 两条队列各自都没超过 4096，加在一起超了: 换了队列，再塞一条要分配
        var next = new PlainMessage();
        var before = GC.GetAllocatedBytesForCurrentThread();
        queue.Push(next);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() > before);
    }

    [Fact]
    public void 换过一次之后_攒过的条数从头记()
    {
        var queue = new PriorityMailboxQueue();
        Push(queue, priority: false, 4097);
        Take(queue);

        // 这一次攒的没超过门槛，上一次攒的不接着算: 清空之后不换，再塞一条不分配内存
        Push(queue, priority: false, 4096);
        Take(queue);
        var next = new PlainMessage();
        var before = GC.GetAllocatedBytesForCurrentThread();
        queue.Push(next);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
}
