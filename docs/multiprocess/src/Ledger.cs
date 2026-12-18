using System.Buffers.Binary;
using System.Runtime.InteropServices;

// 每个服务独占一份玩家账本。三个版本使用相同请求格式，V2 改公式，V3 同时扩展记录。
namespace ProcessLab;

internal sealed class Ledger
{
#if V3
    internal const int Version = 3;
#elif V2
    internal const int Version = 2;
#else
    internal const int Version = 1;
#endif
    internal const int CommandBytes = 64;
    private readonly long[] _cells;
    private readonly int _width;
    private readonly int _version;

    internal Ledger(int count, int version = Version)
    {
        _version = version;
        _width = version == 3 ? 3 : 2;
        _cells = new long[count * _width];
        for (var i = 0; i < count; i++) _cells[i * _width] = 1000 + i;
    }

    internal ReadOnlySpan<byte> Bytes => MemoryMarshal.AsBytes(_cells.AsSpan());

    internal int Apply(ReadOnlySpan<byte> commands)
    {
        var checksum = 0;
        while (!commands.IsEmpty)
        {
            var sequence = BinaryPrimitives.ReadInt32LittleEndian(commands);
            var slot = (int)((uint)sequence * 2654435761u % (uint)(_cells.Length / _width)) * _width;
            var change = (sequence & 31) + _version;
            _cells[slot] += change;
            _cells[slot + 1]++;
            if (_width == 3) _cells[slot + 2] += change;
            checksum = unchecked(checksum * 31 + (int)_cells[slot]);
            commands = commands[CommandBytes..];
        }
        return checksum;
    }

    // 两列旧记录按玩家顺序恢复。新增列从零开始，原有两列完整保留。
    internal void Restore(ReadOnlySpan<byte> snapshot)
    {
        var count = _cells.Length / _width;
        if (snapshot.Length != count * 16) throw new InvalidDataException("Unexpected V1 snapshot length.");
        var previous = MemoryMarshal.Cast<byte, long>(snapshot);
        if (_width == 2)
        {
            previous.CopyTo(_cells);
            return;
        }
        for (var i = 0; i < count; i++)
        {
            _cells[3 * i] = previous[2 * i];
            _cells[3 * i + 1] = previous[2 * i + 1];
            _cells[3 * i + 2] = 0;
        }
    }

    // 在切换前比较完整旧字段的摘要，同时检查新增列。逐字节比对另在计时外执行。
    internal static int Hash(ReadOnlySpan<byte> data)
    {
        uint hash = 2166136261;
        foreach (var cell in MemoryMarshal.Cast<byte, long>(data))
        {
            hash = (hash ^ (uint)cell) * 16777619;
            hash = (hash ^ (uint)(cell >> 32)) * 16777619;
        }
        return (int)hash;
    }

    internal int Checkpoint()
    {
        uint hash = 2166136261;
        for (var i = 0; i < _cells.Length; i += _width)
        {
            if (_width == 3 && _cells[i + 2] != 0) throw new InvalidDataException("New column is not empty.");
            for (var j = i; j < i + 2; j++)
            {
                hash = (hash ^ (uint)_cells[j]) * 16777619;
                hash = (hash ^ (uint)(_cells[j] >> 32)) * 16777619;
            }
        }
        return (int)hash;
    }
}
