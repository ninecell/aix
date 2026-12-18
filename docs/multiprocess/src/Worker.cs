using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

// 仅用于本机受信任的实验。一次只处理一个请求；控制端必须读完回复才能发下一条。
namespace ProcessLab;

internal enum Op { Update, Delay, Save, Restore, Reject, Exit, Ready, Received, Continue, Stop, Stall }

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct Header(Op Op, int Id, int Value)
{
    internal const int Size = 12;

    internal static Header Read(Stream stream)
    {
        Span<byte> bytes = stackalloc byte[Size];
        stream.ReadExactly(bytes);
        return MemoryMarshal.Read<Header>(bytes);
    }

    internal void Send(Stream stream)
    {
        Span<byte> bytes = stackalloc byte[Size];
        MemoryMarshal.Write(bytes, in this);
        stream.Write(bytes);
    }
}

internal static class Worker
{
    internal static void Run(string[] args)
    {
        Lab.Pin(int.Parse(args[4]));
        using var stream = Connect(args[1], args[2]);
        var count = int.Parse(args[3]);
        var ledger = new Ledger(count);
        var buffer = new byte[128 * Ledger.CommandBytes];
        // 只预热一个小样本，不能把额外的大账本算到进程常驻内存中。
        var warmup = new Ledger(128);
        warmup.Apply(buffer);
        warmup.Restore(new byte[128 * 16]);
        warmup.Checkpoint();
        new Header(Op.Ready, Environment.ProcessId, Ledger.Version).Send(stream);
        while (true)
        {
            var request = Header.Read(stream);
            if (request.Op == Op.Stop) return;
            Handle(stream, request, ledger, buffer);
        }
    }

    private static void Handle(Stream stream, Header request, Ledger ledger, byte[] buffer)
    {
        switch (request.Op)
        {
            case Op.Save:
                (request with { Value = ledger.Bytes.Length }).Send(stream);
                stream.Write(ledger.Bytes);
                return;
            case Op.Restore:
            case Op.Reject:
                var state = new byte[request.Value];
                stream.ReadExactly(state);
                ledger.Restore(state);
                var hash = ledger.Checkpoint();
                // 故障注入：候选已恢复数据，但不通过最后的校验。
                (request with { Value = request.Op == Op.Reject ? ~hash : hash }).Send(stream);
                return;
            case Op.Update:
            case Op.Delay:
            case Op.Exit:
            case Op.Stall:
                var commands = buffer.AsSpan(0, request.Value);
                stream.ReadExactly(commands);
                if (request.Op == Op.Delay)
                {
                    new Header(Op.Received, request.Id, 0).Send(stream);
                    Lab.Require(Header.Read(stream) == new Header(Op.Continue, request.Id, 0), "Missing pause confirmation");
                    Thread.Sleep(20);
                }
                int result = ledger.Apply(commands);
                if (request.Op == Op.Exit) Environment.Exit(42);
                if (request.Op == Op.Stall) Thread.Sleep(15000);
                (request with { Value = result }).Send(stream);
                return;
            default: throw new InvalidDataException("Unknown operation.");
        }
    }

    private static Stream Connect(string mode, string address)
    {
        if (mode == "pipe")
        {
            var pipe = new NamedPipeClientStream(".", address, PipeDirection.InOut);
            pipe.Connect(5000);
            return pipe;
        }
        var client = new TcpClient { NoDelay = true };
        client.Connect(IPAddress.Loopback, int.Parse(address));
        return client.GetStream();
    }
}
