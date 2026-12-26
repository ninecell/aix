using Aix.Service.Messaging;
using Proto;
using Proto.Mailbox;

namespace Aix.Core.Mailbox;

// 为一个服务的邮箱保存待处理消息，优先取出标有优先级的请求。
// 说明：两条队列各自按入队顺序取消息。连续取出 32 条优先消息后，若有普通消息等待，先取一条普通消息。
// 注意：系统消息使用独立的队列。这里不缓存业务消息类型，以免阻止旧程序集卸载。
internal sealed class PriorityMailboxQueue : IMailboxQueue
{
    // 普通消息正在等待时，允许连续取出的优先消息数。
    private const int FairEvery = 32;

    // 决定队列清空后是否释放存储空间的消息数阈值。
    // 说明：积压峰值超过此数时换用新队列，避免长期占用高峰期扩大的数组。
    private const int SwapAfter = 4096;

    // 保护两条队列和相关计数，使每次入队和出队的更新保持一致。
    private readonly Lock _gate = new();

    // 保存待处理的优先消息，收到第一条时才创建。
    private Queue<object>? _priorityMessages;

    // 保存待处理的普通消息。
    private Queue<object> _normalMessages = new();

    // 两条队列中等待处理的消息总数。
    // 注意：邮箱据此决定是否继续取消息，计数不准可能导致空转或遗漏消息。
    private int _count;

    // 自上次取出普通消息或队列清空后连续取出的优先消息数，最多记到 FairEvery。
    private int _streak;

    // 上次清空以来两条队列的消息总数峰值。
    private int _peak;

    // 累计取出的优先消息数，更换队列后继续计数。
    private long _priorityTaken;
    // 累计取出的普通消息数，更换队列后继续计数。
    private long _normalTaken;

    // 表示邮箱中是否还有待处理的服务消息。
    public bool HasMessages => Volatile.Read(ref _count) > 0;

    // 当前等待处理的服务消息总数。
    public int Length => Volatile.Read(ref _count);

    // 取得两条队列的等待数和累计取出数在同一时刻的快照。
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

    // 按消息优先级将原始消息加入相应队列。
    public void Push(object message)
    {
        // 在加锁前判断优先级，缩短占用锁的时间。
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

    // 取出下一条消息并更新统计，队列为空时返回 null。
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

    // 选择本次应当处理的队列，取出一条消息并更新连续取出次数。
    private object? Take()
    {
        if (_priorityMessages is { Count: > 0 } queue && (_streak < FairEvery || _normalMessages.Count == 0))
        {
            _priorityTaken++;
            // 普通队列长期为空时，无需继续累加，以免计数溢出。
            if (_streak < FairEvery) _streak++;
            return queue.Dequeue();
        }

        if (!_normalMessages.TryDequeue(out var normal)) return null;

        _normalTaken++;
        _streak = 0;
        return normal;
    }

    // 在两条队列清空后重置连续计数，并释放高峰期占用的多余空间。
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

    // 判断原始消息或 MessageEnvelope 中的请求是否标有优先级。
    // 注意：入队时仍需保存原对象，否则会丢失发送方和消息头。
    private static bool IsPriority(object message)
    {
        return message is MessageEnvelope wrapped ? wrapped.Message is IPriorityRequest : message is IPriorityRequest;
    }
}

// 记录一个邮箱中优先消息和普通消息的等待数与累计取出数。
internal readonly record struct MailboxStats(
    int PriorityWaiting,
    int NormalWaiting,
    long PriorityTaken,
    long NormalTaken);
