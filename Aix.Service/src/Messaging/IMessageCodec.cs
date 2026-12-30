using Aix.Core;

namespace Aix.Service.Messaging;

// 在服务自己的消息对象和可跨服务传递的字节数据之间转换。
// 说明：请求类型由服务独立加载时，发送方编码请求、解码业务响应，接收方解码请求、编码业务响应。
// 说明：框架错误响应 Error 由双方共享，不经过业务编解码器。
// 注意：双方须约定相同的消息编号和数据格式。热更新后仍可能收到按旧格式编码的请求。
public interface IMessageCodec
{
    // 将消息编码为编号和字节数组。
    // 注意：返回的数组交给接收方独占使用，发送方不能再修改或复用。
    (int Id, byte[] Bytes) Encode(IMessage message);
    // 按消息编号将字节数据还原为本服务使用的消息对象。
    IMessage Decode(int id, ReadOnlySpan<byte> bytes);
}
