using System.Text.RegularExpressions;
using Aix.Logging;
using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Xunit;

namespace Aix.Logging.Tests;

// ILoggerOptions 的测试桩：库已不持有默认值（生产的默认值只有 Aix.Hosting 的 LoggerSection 一份），
// 测试自己造数。默认值是测试的口径：不写控制台 + 最小合法模板。
// public 是被 FileOnly 的返回类型逼的：public 脚手架的成员不能往回吐 internal 类型
public sealed record TestOptions : ILoggerOptions
{
    public Dictionary<string, Level> Level { get; init; } = [];

    public bool Console { get; init; }

    public string Template { get; init; } = "{Message:l}{NewLine}";

    public FileOptions File { get; init; } = new();
}

// 各测试类共用的脚手架：每个测试一个临时目录，日志文件都写在这里
public abstract class LogTestBase : IDisposable
{
    // 脚手架自带日期和类别名的行格式，Line 正则按它解析；产品默认格式的渲染在 Hosting 的 LoggerSectionTests 锁
    private const string FileTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:l}{NewLine}{Exception}";

    // 每行：时间 [级别] 类别: 消息
    protected static readonly Regex Line = new(
        @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} \[(?<level>[A-Z]{3})\] (?<category>\S+): (?<message>.*)$");

    protected readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-logging-");

    public void Dispose()
    {
        _dir.Delete(true);
    }

    // 只写文件不写控制台，日志文件落在临时目录里
    protected TestOptions FileOnly(string template = FileTemplate, int? maxSizeMB = null)
    {
        return new TestOptions
        {
            Console = false,
            Template = template,
            File = new FileOptions { Path = Path.Combine(_dir.FullName, "test-.log"), MaxSizeMB = maxSizeMB }
        };
    }

    // 按文件名排序读出全部行的原始文本，不按行格式解析；换文件的测试用它拿全部内容
    protected string[] RawLines()
    {
        return Files()
            .SelectMany(f => File.ReadAllLines(f.FullName))
            .ToArray();
    }

    // 按文件名排序读出全部行并解析成行结构：test-20261013.log 排在 test-20261013_001.log 之前，正好是写入的先后
    protected List<Match> ReadLines()
    {
        var lines = new List<Match>();
        foreach (var file in Files())
        foreach (var text in File.ReadAllLines(file.FullName))
        {
            var match = Line.Match(text);
            Assert.True(match.Success, $"Malformed line: {text}");
            lines.Add(match);
        }

        return lines;
    }

    // 第一行是框架自己写的启动行，跳过
    protected string[] Messages()
    {
        return ReadLines().Skip(1).Select(Message).ToArray();
    }

    protected static string Message(Match line)
    {
        return line.Groups["message"].Value;
    }

    private FileInfo[] Files()
    {
        return _dir.GetFiles("test-*.log").OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
    }
}
