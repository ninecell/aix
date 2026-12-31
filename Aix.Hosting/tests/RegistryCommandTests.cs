using System.Net;
using System.Text;
using System.Text.Json;
using Aix.Alc;
using Aix.Cmd;
using Aix.Hosting.Builtin;
using Aix.Hosting.Commands;
using Aix.Http;
using Aix.Service.Runtime;
using Xunit;

namespace Aix.Hosting.Tests;

// 检查管理查询能否准确显示程序集来源和加载状态，并区分参数错误与查无结果。
public class RegistryCommandTests
{
    [Fact]
    public void 环境详情区分计划与实际加载_查询不触发装载()
    {
        var export = AssemblyExport.FromDefault(typeof(RegistryCommandTests).Assembly);
        using var context = AssemblyPlan.FromFiles([], export).CreateContext("inspect");
        using var output = new StringWriter();
        var command = new AlcCommand(new CommandContext([]) { Output = output });
        Assert.Equal(Command.Ok, command.Show([context.Id.ToString()]));
        Assert.Contains("assemblies=0", output.ToString());
        Assert.Contains("planned Aix.Hosting.Tests ", output.ToString());
        Assert.Contains($"shared from={ContextRegistry.DefaultId}", output.ToString());
        Assert.Empty(context.Snapshot().Assemblies);
    }

    [Fact]
    public void 查询默认上下文_按编号查看程序集_按名称只显示匹配项()
    {
        var context = Assert.Single(ContextRegistry.List(), c => c.Id == ContextRegistry.DefaultId);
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
        using var owner = ServiceRegistry.CreateContext(AssemblyPlan.FromFiles([]), "node", new ServiceVersion(17, 2, 6));
        // 刚创建的加载上下文仍在登记表中，此时能查到尚未提交的服务版本。
        var (context, version) = ServiceRegistry.GetContext(owner.Id)!.Value;
        var pending = RegistryDisplay.Context(context, version);
        Assert.Contains("node Candidate instance=17 generation=2", pending);
        var line = RegistryDisplay.Context(context with
        {
            State = ContextState.UnloadFailed, SharedIds = [2, 3], UnloadError = "callback failed"
        }, version);
        Assert.Contains("node UnloadFailed instance=17 generation=2", line);
        Assert.Contains("shared=2,3", line);
        Assert.Contains("replaces=6", line);
        Assert.Contains("unloadError=callback failed", line);
    }

    [Fact]
    public void 提交后再打印之前的诊断快照_不会把两代都显示成现役()
    {
        var plan = AssemblyPlan.FromFiles([]);
        using var old = ServiceRegistry.CreateContext(plan, "agent", new ServiceVersion(17, 1));
        using var next = ServiceRegistry.CreateContext(plan, "agent", new ServiceVersion(17, 2, old.Id));
        var before = ServiceRegistry.ListContexts();
        ServiceRegistry.Replace(old, next);
        var after = ServiceRegistry.ListContexts();

        Assert.Contains("agent Active instance=17 generation=1", Line(before, old.Id));
        Assert.Contains("agent Candidate instance=17 generation=2", Line(before, next.Id));
        Assert.Contains("agent Retiring instance=17 generation=1", Line(after, old.Id));
        Assert.Contains("agent Active instance=17 generation=2", Line(after, next.Id));

        static string Line(IReadOnlyList<(ContextInfo Context, ServiceVersion? Version)> entries, long id)
        {
            var (context, version) = Assert.Single(entries, e => e.Context.Id == id);
            return RegistryDisplay.Context(context, version);
        }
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

    [Fact]
    public async Task 管理命令已登记但节点未就绪_有效命令返回503_错误用法仍返回400()
    {
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory]);
        using var commands = Cmd.Commands.Scan(assemblies);
        var admin = new AdminConsole();

        var unavailable = await Send("alc", "list");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.Status);
        using var json = JsonDocument.Parse(unavailable.Body);
        Assert.Equal("Node is not ready", json.RootElement.GetProperty("Error").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("unknown-command")).Status);

        Task<HttpResponse> Send(params string[] args) => admin.Admin(new HttpRequest
        {
            Method = "POST", Path = "/", RawUrl = "/", Headers = { ["Content-Type"] = "application/json" },
            Body = JsonSerializer.SerializeToUtf8Bytes(args)
        });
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
