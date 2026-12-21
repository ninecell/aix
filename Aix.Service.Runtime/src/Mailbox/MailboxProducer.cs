using Proto.Mailbox;

namespace Aix.Core.Mailbox;

// 服务的邮箱。邮箱沿用 proto 的默认邮箱，只把装业务消息的队列换成带优先的那条;
// 系统消息的队列照 proto 默认邮箱的配法。后面的 4 是这条队列一开始的容量，不是上限。
// 每个服务各建一份邮箱和队列; 这里和队列都不记业务的 Type，记了旧的程序集就卸载不掉。
internal static class MailboxProducer
{
    internal static IMailbox Create()
    {
        return new DefaultMailbox(new LockingUnboundedMailboxQueue(4), new PriorityMailboxQueue());
    }
}
