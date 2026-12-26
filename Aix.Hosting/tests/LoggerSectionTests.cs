using System.Text;
using Aix.Conf;
using Aix.Hosting.Configs;
using Aix.Logging;
using Aix.Serilog;
using Xunit;

namespace Aix.Hosting.Tests;

// 检查默认日志配置、重新读取示例配置后的结果和控制台实际输出的格式。
public sealed class LoggerSectionTests
{
    [Fact]
    public void Default_全默认_只输出控制台_Info及以上_不写文件()
    {
        var options = LoggerSection.Default;

        Assert.Equal("logging", options.SectionName);
        Assert.True(options.Console);
        Assert.Empty(options.Level); // 没有指定 default 时，日志按 Info 级别过滤。
        Assert.Equal("{Timestamp:yyyy.MMdd.HHmm.ssfff} [{Level:u3}] {SourceContext}: {Message:l}{NewLine}{Exception}",
            options.Template);
        Assert.Equal("", options.File.Path);
    }

    [Fact]
    public void 样本_生成的toml装回配置树_绑定结果与默认一致()
    {
        // 示例中的空表应读回空字典。字典按引用比较，不能直接比较整个配置对象。
        var toml = LoggerSection.Default.Sample();

        // 即使级别表为空，示例也应保留这一项的配置说明。
        Assert.Contains("# level table", toml);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(toml));
        var space = Config.Load(stream);
        var bound = space.Get<LoggerSection>();

        Assert.True(bound.Console);
        Assert.Empty(bound.Level);
        Assert.Equal(LoggerSection.Default.Template, bound.Template);
        Assert.Equal(LoggerSection.Default.File, bound.File);
        Assert.Empty(bound.Extra);
    }

    [Fact]
    public void 默认行格式_经门面真的按默认模板渲染()
    {
        // 其他测试可能已配置过日志，先恢复默认状态，避免重复配置。
        LoggerFactory.Dispose();

        // 日志在后台写入，必须等写入完成后才能恢复标准输出。
        var output = new StringWriter();
        var original = Console.Out;
        Console.SetOut(output);
        try
        {
            var options = LoggerSection.Default;
            LoggerFactory.Config(options, new SerilogProvider(options));
            LoggerFactory.Create("Game.Lobby").Info("hello default");
            LoggerFactory.Dispose();
        }
        finally
        {
            Console.SetOut(original);
        }

        Assert.Matches(
            @"^\d{4}\.\d{4}\.\d{4}\.\d{5} \[INF\] Game\.Lobby: hello default\r?\n$",
            output.ToString());
    }
}
