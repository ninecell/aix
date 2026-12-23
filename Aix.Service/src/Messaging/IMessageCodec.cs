using Aix.Core;

namespace Aix.Service.Messaging;

// 编解码由服务在自己的环境中完成。编号在两端约定，返回的数组交给接收方独占使用。
public interface IMessageCodec
{
    (int Id, byte[] Bytes) Encode(IMessage message);
    IMessage Decode(int id, ReadOnlySpan<byte> bytes);
}
