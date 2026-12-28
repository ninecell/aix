using System.Globalization;
using Aix.Alc;
using Aix.Cmd;

namespace Aix.Hosting.Commands;

// 查询节点中的程序集加载上下文。
[Command("alc", Parent = typeof(Admin), Desc = "inspect assembly load contexts")]
internal sealed class AlcCommand(CommandContext ctx) : Command(ctx)
{
    // 列出已登记的加载上下文及其状态。
    [Action("list load contexts")]
    public int List()
    {
        var contexts = ContextRegistry.List();
        if (contexts.Count == 0) WriteLine("no contexts");
        foreach (var context in contexts)
            WriteLine(RegistryDisplay.Context(context));
        return Ok;
    }

    // 按编号显示加载上下文及其中的程序集。
    [Action("show a load context: alc show <id>", Raw = true)]
    public int Show(string[] args)
    {
        var value = RegistryDisplay.Argument(args, "id");
        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            throw new UsageException("expected a numeric context id");
        if (ContextRegistry.GetInfo(id) is not { } context)
        {
            WriteError($"context {id} not found");
            return Error;
        }

        WriteLine(RegistryDisplay.Context(context));
        foreach (var assembly in context.Assemblies)
            WriteLine(RegistryDisplay.Assembly(context, assembly));
        return Ok;
    }
}

// 按程序集名称查询加载情况。
[Command("assembly", Parent = typeof(Admin), Desc = "inspect loaded assemblies")]
internal sealed class AssemblyCommand(CommandContext ctx) : Command(ctx)
{
    // 列出加载了指定程序集的上下文和对应的程序集信息。
    [Action("show matching contexts: assembly show <name>", Raw = true)]
    public int Show(string[] args)
    {
        var name = RegistryDisplay.Argument(args, "name");
        var contexts = ContextRegistry.FindByAssembly(name);
        if (contexts.Count == 0)
        {
            WriteError($"assembly '{name}' not found");
            return Error;
        }

        foreach (var context in contexts)
        {
            WriteLine(RegistryDisplay.Context(context));
            foreach (var assembly in context.Assemblies)
                if (string.Equals(assembly.Name, name, StringComparison.OrdinalIgnoreCase))
                    WriteLine(RegistryDisplay.Assembly(context, assembly));
        }

        return Ok;
    }
}

// 解析查询参数，并将加载上下文和程序集信息格式化为文本。
internal static class RegistryDisplay
{
    // 读取唯一的查询参数，支持位置参数和 --key=value 两种写法。
    internal static string Argument(string[] args, string key)
    {
        if (args is [var value])
        {
            var prefix = $"--{key}=";
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) value = value[prefix.Length..];
            if (!string.IsNullOrWhiteSpace(value) && !value.StartsWith("--", StringComparison.Ordinal)) return value;
        }

        throw new UsageException($"expected one <{key}>");
    }

    // 将加载上下文的状态、归属和共享关系整理成一行文本。
    internal static string Context(ContextInfo context) =>
        $"id={context.Id} {context.Name} {context.State} " +
        (context.InstanceId == 0 ? "" : $"instance={context.InstanceId} ") +
        (context.Generation == 0 ? "" : $"generation={context.Generation} ") +
        $"collectible={context.IsCollectible} accesses={context.ActiveAccesses} " +
        $"assemblies={context.Assemblies.Count}" +
        (context.SharedIds.Count == 0 ? "" : $" shared={string.Join(',', context.SharedIds)}") +
        (context.ReplacesId is { } id ? $" replaces={id}" : "") +
        (context.UnloadError is { } error ? $" unloadError={error}" : "");

    // 显示程序集的版本、模块标识及其是否来自其他上下文。
    internal static string Assembly(ContextInfo context, AssemblyInfo assembly)
    {
        var source = assembly.SourceId == context.Id ? "owned" : $"shared from={assembly.SourceId}";
        return $"  {assembly.Name} {assembly.Version} mvid={assembly.Mvid} {source}";
    }
}
