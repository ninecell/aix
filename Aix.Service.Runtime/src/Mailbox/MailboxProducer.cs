using Proto.Mailbox;

namespace Aix.Core.Mailbox;

// 为每个服务的 Actor 创建独立邮箱。
// 说明：系统消息沿用默认队列，服务请求使用支持优先级的队列。
internal static class MailboxProducer
{
    // 创建按请求优先级排队的服务邮箱。
    // 说明：系统消息队列的初始容量为 4，容量不设上限。
    internal static IMailbox Create()
    {
        return new DefaultMailbox(new LockingUnboundedMailboxQueue(4), new PriorityMailboxQueue());
    }
}
