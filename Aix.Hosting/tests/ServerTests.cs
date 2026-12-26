using Aix.Cmd;
using Aix.Hosting.Commands;
using Xunit;

namespace Aix.Hosting.Tests;

// 检查 BASEDIR 未设置、为空或指定相对或绝对路径时，节点从哪里读取配置。
public class ServerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("../server")]
    [InlineData("absolute")]
    public async Task 启停都从服务器目录读取配置(string? basedir)
    {
        var root = Directory.CreateTempSubdirectory("aix-server-");
        var oldDir = Directory.GetCurrentDirectory();
        var oldBasedir = Environment.GetEnvironmentVariable("BASEDIR");
        try
        {
            var server = new Server(new CommandContext([]));
            var cwd = root.CreateSubdirectory("work").FullName;
            var serverDir = root.CreateSubdirectory("server").FullName;
            Directory.SetCurrentDirectory(cwd);
            Environment.SetEnvironmentVariable("BASEDIR", basedir == "absolute" ? serverDir : basedir);

            // 用缺失文件的完整路径验证实际查找的位置，不用启动节点或改动全局配置。
            const string file = "missing.toml";
            var expected = Path.Combine(string.IsNullOrEmpty(basedir) ? cwd : serverDir, file);
            var start = await Assert.ThrowsAsync<FileNotFoundException>(() => server.Start("test", conf: file));
            Assert.Equal(expected, start.FileName);
            var stop = await Assert.ThrowsAsync<FileNotFoundException>(() => server.Stop("test", file));
            Assert.Equal(expected, stop.FileName);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BASEDIR", oldBasedir);
            Directory.SetCurrentDirectory(oldDir);
            root.Delete(true);
        }
    }
}
