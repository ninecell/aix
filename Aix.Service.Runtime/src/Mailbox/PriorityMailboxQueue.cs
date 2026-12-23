using Aix.Service.Messaging;
using Proto;
using Proto.Mailbox;

namespace Aix.Core.Mailbox;

// 服务邮箱里装业务消息的队列：优先消息一条队列，普通消息一条队列，一把锁管着两条。
// 每个服务各建一份。proto 的邮箱每处理完一条消息，就从这个队列里取下一条；
// 系统消息(proto 自己的启动、停止那一类)走邮箱的另一条队列，不经过这里。
//
// 取的规则:
//   - 优先队列里有消息就先取优先的;
//   - 但连续取了 FairEvery 条优先消息之后，只要普通队列里有消息，就先让出 1 条:
//     优先消息接连不断时，普通消息至少每 FairEvery + 1 条里能处理到 1 条，不会被一直往后推;
//     取了普通消息、或者两条队列都空了，这个连续数从头数;
//   - 两条队列内部都是先来先处理，不插队。
//
// 两条队列都不记消息的类型: 记了就会把业务消息的类型留在框架里，服务所在的旧程序集卸载不掉。
internal sealed class PriorityMailboxQueue : IMailboxQueue
{
    // 连续取了多少条优先消息之后，让 1 条普通消息
    private const int FairEvery = 32;

    // 一次攒过的消息数(两条队列加起来)超过它，两条都空了之后换成新队列。
    // Queue 的数组撑大之后不会自己缩回去，不换的话每个服务会一直占着"最忙那一次"的数组
    // 如果不清理会浪费一些内存
    private const int SwapAfter = 4096;

    private readonly Lock _gate = new();

    // 优先队列到第一条优先消息来了才建: 大多数服务收不到几条优先消息
    private Queue<object>? _priorityMessages;

    private Queue<object> _normalMessages = new();

    // 两条队列加起来的条数。HasMessages 只认它: 有消息就说有、取空了就说没有，两边必须一致，
    // 否则 proto 的邮箱会空转(说有却取不到)或者卡住不取(说没有但其实还有)
    private int _count;

    // 连续取了几条优先消息
    private int _streak;

    // 上一次两条队列都空了之后，攒到过的最多条数
    private int _peak;

    // 建立以来各取走过多少条; 换新队列之后接着数
    private long _priorityTaken;
    private long _normalTaken;

    public bool HasMessages => Volatile.Read(ref _count) > 0;

    public int Length => Volatile.Read(ref _count);

    // 两条队列此刻各有多少条在等，建立以来各取走过多少条。
    // 给观察用的: 从哪里读还没定
    internal MailboxStats Stats
    {
        get
        {
            lock (_gate)
            {
                return new MailboxStats(_priorityMessages?.Count ?? 0, _normalMessages.Count, _priorityTaken,
                    _normalTaken);
            }
        }
    }

    public void Push(object message)
    {
        // 类型判断放在锁外面，锁里只做入队和计数
        var priority = IsPriority(message);
        lock (_gate)
        {
            if (priority)
                (_priorityMessages ??= new Queue<object>()).Enqueue(message);
            else
                _normalMessages.Enqueue(message);

            _count++;
            if (_count > _peak) _peak = _count;
        }
    }

    public object? Pop()
    {
        if (!HasMessages) return null;

        lock (_gate)
        {
            var message = Take();
            if (message is null) return null;

            _count--;
            if (_count == 0) Drained();
            return message;
        }
    }

    // 按取的规则拿下一条; 两条队列都空返回 null
    private object? Take()
    {
        if (_priorityMessages is { Count: > 0 } queue && (_streak < FairEvery || _normalMessages.Count == 0))
        {
            _priorityTaken++;
            // 数到 FairEvery 就不再往上加: 不然普通队列一直空着，连续取的条数过了 int 的上限会溢出成负数
            if (_streak < FairEvery) _streak++;
            return queue.Dequeue();
        }

        if (!_normalMessages.TryDequeue(out var normal)) return null;

        _normalTaken++;
        _streak = 0;
        return normal;
    }

    // 两条队列都空了: "连续取了几条优先"从头数(不从头数的话，隔了很久之后来的第一条会是普通消息)，
    // 上次攒得超过门槛的换成新队列
    private void Drained()
    {
        _streak = 0;
        if (_peak > SwapAfter)
        {
            _normalMessages = new Queue<object>();
            _priorityMessages = null;
        }

        _peak = 0;
    }

    // 只看 proto 交给队列的原对象来分: proto 发消息时会在外面套一层 MessageEnvelope(带着发送方和消息头)，
    // 有这层就看里面包着的消息，没有就直接看消息本身。
    // 取出来交给 proto 的还得是原对象，这一层不能拆
    private static bool IsPriority(object message)
    {
        return message is MessageEnvelope wrapped ? wrapped.Message is IPriorityRequest : message is IPriorityRequest;
    }
}

// 一个服务邮箱里两条队列的计数: 此刻各有多少条在等，建立以来各取走过多少条
internal readonly record struct MailboxStats(
    int PriorityWaiting,
    int NormalWaiting,
    long PriorityTaken,
    long NormalTaken);
