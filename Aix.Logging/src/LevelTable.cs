using System.Collections.Concurrent;

namespace Aix.Logging;

/// <summary>
/// 级别表：所有级别判断的唯一依据。构造时吃进 [logging.level] 的配置当种子，
/// 之后 <see cref="Set"/>/<see cref="Clear"/>/<see cref="SetDefault"/> 在运行中改，改动对下一次日志调用立即生效。
/// 解析规则与配置一致：按点号断开做前缀匹配，最长的条目赢（运行时条目和种子同台竞争），都没有就用默认。
/// 读路径无锁——每次改动递增 <see cref="Version"/>，闸门发现版本变了才重新解析一次并缓存。
/// </summary>
internal sealed class LevelTable
{
    private readonly Level _seedDefault;
    private readonly Dictionary<string, Level> _seed;
    private readonly ConcurrentDictionary<string, Level> _runtime = new(StringComparer.Ordinal);

    // 运行时改过的全局默认：-1 表示没改过，其余是 (int)Level
    private int _runtimeDefault = -1;
    private int _version;

    public LevelTable(Level defaultLevel, IReadOnlyDictionary<string, Level> categories)
    {
        _seedDefault = defaultLevel;
        _seed = new Dictionary<string, Level>(categories, StringComparer.Ordinal);
    }

    /// <summary>条目内容的版本，任何改动都会 +1。</summary>
    public int Version => Volatile.Read(ref _version);

    /// <summary>名字当前生效的级别。</summary>
    public Level Effective(string name)
    {
        // 从最长的候选（全名）开始往短试，每一档先看运行时条目再看种子
        string candidate = name;
        while (true)
        {
            if (_runtime.TryGetValue(candidate, out Level level))
            {
                return level;
            }
            if (_seed.TryGetValue(candidate, out level))
            {
                return level;
            }
            int cut = candidate.LastIndexOf('.');
            if (cut <= 0)
            {
                break;
            }
            candidate = candidate[..cut];
        }
        int runtimeDefault = Volatile.Read(ref _runtimeDefault);
        return runtimeDefault >= 0 ? (Level)runtimeDefault : _seedDefault;
    }

    /// <summary>加一条或改一条运行时条目。</summary>
    public void Set(string name, Level level)
    {
        _runtime[name] = level;
        Interlocked.Increment(ref _version);
    }

    /// <summary>删一条运行时条目，回落到配置种子；没有这条时什么都不发生。</summary>
    public void Clear(string name)
    {
        if (_runtime.TryRemove(name, out _))
        {
            Interlocked.Increment(ref _version);
        }
    }

    /// <summary>改全局默认级别（运行时）。</summary>
    public void SetDefault(Level level)
    {
        Volatile.Write(ref _runtimeDefault, (int)level);
        Interlocked.Increment(ref _version);
    }
}
