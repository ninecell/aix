using System.Net;
using System.Text;
using System.Text.Json;
using Aix.Alc;
using Aix.Cmd;
using Aix.Hosting.Builtin;
using Aix.Hosting.Commands;
using Aix.Http;
using Xunit;

namespace Aix.Hosting.Tests;

// 检查管理查询能否准确显示程序集来源和加载状态，并区分参数错误与查无结果。
public class RegistryCommandTests
{
    [Fact]
    public void 查询默认上下文_按编号查看程序集_按名称只显示匹配项()
    {
        var context = Assert.Single(ContextRegistry.List(), c => c.Kind == ContextKind.Default);
        var assembly = Assert.Single(context.Assemblies, a => a.Name == "Aix.Alc");
        using var output = new StringWriter();
        using var error = new StringWriter();
        var ctx = new CommandContext([]) { Output = output, Error = error };
        var alc = new AlcCommand(ctx);

        Assert.Equal(Command.Ok, alc.List());
        Assert.Contains($"id={context.Id} Default", output.ToString());
        output.GetStringBuilder().Clear();
        Assert.Equal(Command.Ok, alc.Show([context.Id.ToString()]));
        Assert.Contains($"{assembly.Name} {assembly.Version} mvid={assembly.Mvid} owned", output.ToString());
        output.GetStringBuilder().Clear();
        Assert.Equal(Command.Ok, new AssemblyCommand(ctx).Show([assembly.Name]));
        Assert.Contains($"id={context.Id} Default", output.ToString());
        Assert.Contains($"mvid={assembly.Mvid}", output.ToString());
        Assert.DoesNotContain("System.Private.CoreLib", output.ToString());
        Assert.Empty(error.ToString());
    }

    [Fact]
    public void 诊断保留共享来源_替换目标和卸载失败原因()
    {
        var context = new ContextInfo(8, ContextKind.Shared, "node", 0, 2, ContextState.UnloadFailed, true, 0, [])
        {
            SharedIds = [2, 3], ReplacesId = 6, UnloadError = "callback failed"
        };
        var line = RegistryDisplay.Context(context);
        Assert.Contains("shared=2,3", line);
        Assert.Contains("replaces=6", line);
        Assert.Contains("unloadError=callback failed", line);
    }

    [Fact]
    public void 未命中时只写错误流_返回命令失败()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var ctx = new CommandContext([]) { Output = output, Error = error };
        Assert.Equal(Command.Error, new AlcCommand(ctx).Show([$"--id={long.MaxValue}"]));
        Assert.Equal(Command.Error, new AssemblyCommand(ctx).Show(["--name=Missing.RegistryCommandTests"]));
        Assert.Empty(output.ToString());
        Assert.Contains($"context {long.MaxValue} not found", error.ToString());
        Assert.Contains("assembly 'Missing.RegistryCommandTests' not found", error.ToString());
    }

    [Fact]
    public void 查询只接受一个有效参数()
    {
        var ctx = new CommandContext([]);
        var alc = new AlcCommand(ctx);
        var assembly = new AssemblyCommand(ctx);
        Assert.Throws<UsageException>(() => alc.Show([]));
        Assert.Throws<UsageException>(() => alc.Show(["abc"]));
        Assert.Throws<UsageException>(() => alc.Show(["1", "2"]));
        Assert.Throws<UsageException>(() => assembly.Show([" "]));
        Assert.Throws<UsageException>(() => assembly.Show(["--id=1"]));
        Assert.Throws<UsageException>(() => assembly.Show(["A", "B"]));
    }

    [Fact]
    public async Task 缺少节点名或子命令时本地拒绝()
    {
        var admin = new Admin(new CommandContext([]));
        await Assert.ThrowsAsync<UsageException>(() => admin.Run(["alc", "list"]));
        await Assert.ThrowsAsync<UsageException>(() => admin.Run(["--node=", "alc", "list"]));
        await Assert.ThrowsAsync<UsageException>(() => admin.Run(["--node=game"]));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("[null]")]
    public async Task 无效命令请求返回可读错误(string body)
    {
        var response = await new AdminConsole().Admin(new HttpRequest
        {
            Method = "POST", Path = "/", RawUrl = "/", Headers = { ["Content-Type"] = "application/json" },
            Body = Encoding.UTF8.GetBytes(body)
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.Status);
        using var json = JsonDocument.Parse(response.Body);
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("Error").GetString()));
    }
}
