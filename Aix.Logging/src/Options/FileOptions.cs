namespace Aix.Logging.Options;

/// <summary>
/// 文件输出设置。日志文件每天换一个；配了 <see cref="MaxSizeMB"/> 时，单个文件写满也会换新文件接着写，不会停写。
/// 文件名里会插入日期：路径写 logs/game-.log，实际写的是 logs/game-20261013.log，
/// 同一天写满上限后依次是 logs/game-20261013_001.log、logs/game-20261013_002.log……
/// 进程重启后接着往当天最新的那个文件末尾追加。
/// </summary>
public sealed record FileOptions
{
    /// <summary>日志文件路径，为空表示不写文件。相对路径按进程的当前目录算；目录不存在会自动创建。</summary>
    public string Path { get; init; } = "";

    /// <summary>单个日志文件的大小上限，单位 MB，配了至少为 1。写满就换新文件接着写；不配（默认）不按大小换，只按天换。</summary>
    public int? MaxSizeMB { get; init; }

    /// <summary>
    /// 旧日志文件保留多少天，至少为 1：按文件名里的日期判断，每次换新文件时（包括进程启动时）删除超期的文件。
    /// 不设置表示一个都不删。
    /// </summary>
    public int? RetainDays { get; init; }
}
