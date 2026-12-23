using System.Globalization;
using Aix.Alc;
using Aix.Cmd;

namespace Aix.Hosting.Commands;

[Command("alc", Parent = typeof(Admin), Desc = "inspect assembly load contexts")]
internal sealed class AlcCommand(CommandContext ctx) : Command(ctx)
{
    [Action("list load contexts")]
    public int List()
    {
        var contexts = ContextRegistry.List();
        if (contexts.Count == 0) WriteLine("no contexts");
        foreach (var context in contexts)
            WriteLine(RegistryDisplay.Context(context));
        return Ok;
    }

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

[Command("assembly", Parent = typeof(Admin), Desc = "inspect loaded assemblies")]
internal sealed class AssemblyCommand(CommandContext ctx) : Command(ctx)
{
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

internal static class RegistryDisplay
{
    // 两个 show 都接受位置参数，也接受通常的 --key=value 写法。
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

    internal static string Context(ContextInfo context) =>
        $"id={context.Id} {context.Kind} {context.State} owner={context.Owner} instance={context.InstanceId} " +
        $"generation={context.Generation} collectible={context.IsCollectible} accesses={context.ActiveAccesses} " +
        $"assemblies={context.Assemblies.Count}" +
        (context.SharedIds.Count == 0 ? "" : $" shared={string.Join(',', context.SharedIds)}") +
        (context.ReplacesId is { } id ? $" replaces={id}" : "") +
        (context.UnloadError is { } error ? $" unloadError={error}" : "");

    internal static string Assembly(ContextInfo context, AssemblyInfo assembly)
    {
        var source = assembly.SourceId == context.Id ? "owned" : $"shared from={assembly.SourceId}";
        return $"  {assembly.Name} {assembly.Version} mvid={assembly.Mvid} {source}";
    }
}
