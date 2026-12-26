using System.Collections.Concurrent;

namespace Aix.Logging;

/// <summary>
/// 根据配置和运行时设置确定各类别的最低日志级别。
/// 说明：类别名不区分大小写，按点号分段，优先采用最长的匹配前缀。同一前缀以运行时设置为准。
/// 没有匹配项时使用默认级别。运行时修改从下一次日志调用起生效。
/// </summary>
internal sealed class LevelTable(Level defaultLevel, IReadOnlyDictionary<string, Level> categories)
{
    // 配置中指定的默认级别。
    private readonly Level _configDefault = ValidDefault(defaultLevel);
    // 配置中各类别的最低级别。
    private readonly Dictionary<string, Level> _config = new(categories, StringComparer.OrdinalIgnoreCase);

    // 运行时为各类别单独设置的最低级别。
    private readonly ConcurrentDictionary<string, Level> _runtime = new(StringComparer.OrdinalIgnoreCase);

    // 运行时指定的默认级别，-1 表示沿用配置中的默认值。
    private int _runtimeDefault = -1;
    // 级别设置的版本号，用于判断缓存的级别是否仍有效。
    private int _version;

    /// <summary>级别表的版本号，供日志记录器判断是否需要重新查询级别。</summary>
    public int Version => Volatile.Read(ref _version);

    /// <summary>返回指定类别当前生效的最低日志级别。</summary>
    public Level EffectiveLevel(string name)
    {
        var candidate = name;
        while (true)
        {
            if (_runtime.TryGetValue(candidate, out var level)) return level;
            if (_config.TryGetValue(candidate, out level)) return level;
            var cut = candidate.LastIndexOf('.');
            if (cut <= 0) break;
            candidate = candidate[..cut];
        }

        var runtimeDefault = Volatile.Read(ref _runtimeDefault);
        return runtimeDefault >= 0 ? (Level)runtimeDefault : _configDefault;
    }

    /// <summary>设置指定类别的最低日志级别。</summary>
    public void SetLevel(string name, Level level)
    {
        _runtime[name] = level;
        Interlocked.Increment(ref _version);
    }

    /// <summary>清除指定类别的运行时设置，保留原有配置。没有对应设置时不做修改。</summary>
    public void ClearLevel(string name)
    {
        if (_runtime.TryRemove(name, out _)) Interlocked.Increment(ref _version);
    }

    /// <summary>修改默认日志级别，只允许 Trace 到 Fatal。</summary>
    public void SetDefaultLevel(Level level)
    {
        Volatile.Write(ref _runtimeDefault, (int)ValidDefault(level));
        Interlocked.Increment(ref _version);
    }

    // 检查并返回默认日志级别，不在 Trace 到 Fatal 范围内时抛出异常。
    // 注意：数字也能转换为枚举值，因此只排除 None 还不够。
    private static Level ValidDefault(Level level)
    {
        return level is >= Level.Trace and < Level.None
            ? level
            : throw new ArgumentException(
                $"Default log level must be Trace, Debug, Info, Warn, Error or Fatal, but was {level}: " +
                "None (or anything above it) turns off every log in the process. Use None only on specific categories.");
    }
}
