using Aix.Alc;
using Aix.Cmd;
using Aix.Cmd.Runtime;

namespace Aix.Cli.Runtime;

// 一个类型自己声明的命令信息。父类型用类全名记录，不引用类型对象，也不持有建树状态。
internal sealed record CommandDeclaration(string Name, string Classname, string Desc, IReadOnlyList<ActionInfo> Actions)
{
    internal string? ParentType { get; init; }
    internal string AsmName { get; init; } = "";
    internal bool Extensible { get; init; } = CommandAttribute.DefaultExtensible;
    internal bool ForwardChildren { get; init; }
}

// 从类型声明构建命令树。扫描完成后只保留命令描述，不持有业务类型。
internal static partial class CommandDiscover
{
    // 只从本次扫描通过的程序集里发现命令。全部检查通过后才发布，避免留下半张命令表。
    internal static CommandCatalog Scan(Assemblies assemblies)
    {
        var problems = new List<string>();
        var declarations = new Dictionary<string, CommandDeclaration>();
        using (var types = assemblies.ScanTypes(null, problems))
        {
            Collect(types, declarations, problems);
        }

        if (problems.Count > 0) throw new AssemblyScanException(problems);

        var discovered = BuildTree(declarations);
        var roots = BuiltinCommands();
        Merge(roots, discovered);
        return Commands.Publish(roots, assemblies.Id);
    }

    // 内置命令直接从正在运行的 aix 中取得，和扫描到的命令使用同一套建树规则。
    private static Dictionary<string, CommandInfo> BuiltinCommands()
    {
        var commands = new Dictionary<string, CommandDeclaration>();
        foreach (var type in typeof(Aix).Assembly.GetTypes())
            if (Resolve(type) is { } cmd)
                commands.Add(cmd.Classname, cmd);

        return BuildTree(commands);
    }

    // 先按类全名收集命令声明。父子命令可能分属不同程序集，等收集完才能建树。
    // 遇到错误时记录原因并继续检查，最后一次报告所有问题。
    internal static void Collect(IEnumerable<Type> types, Dictionary<string, CommandDeclaration> commands,
        List<string> problems)
    {
        foreach (var type in types)
        {
            CommandDeclaration? found;
            try
            {
                found = Resolve(type);
            }
            catch (ContractException e)
            {
                problems.Add(e.Message);
                continue;
            }
            catch (Exception e)
            {
                // 缺失的依赖可能在读取基类或注解时才暴露，错误里要带上出错的类型和程序集。
                problems.Add(
                    $"cannot read type '{type.FullName}' of '{type.Assembly.GetName().Name}': {e.Message}");
                continue;
            }

            if (found is null) continue;
            if (commands.TryGetValue(found.Classname, out var old))
                problems.Add(
                    $"command class '{found.Classname}' is declared in both '{old.AsmName}' and '{found.AsmName}'");
            else
                commands.Add(found.Classname, found);
        }
    }
}
