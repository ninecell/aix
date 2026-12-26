using Aix.Core;

namespace Aix.Service.Messaging;

// 在服务自己的消息对象和可跨服务传递的字节数据之间转换。
// 说明：收发双方须约定相同的消息编号和数据格式。
public interface IMessageCodec
{
    // 将消息编码为编号和字节数组。
    // 注意：返回的数组交给接收方独占使用，发送方不能再修改或复用。
    (int Id, byte[] Bytes) Encode(IMessage message);
    // 按消息编号将字节数据还原为本服务使用的消息对象。
    IMessage Decode(int id, ReadOnlySpan<byte> bytes);
}
