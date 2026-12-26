using Aix.Alc;
using Aix.Cmd;
using Aix.Cmd.Runtime;

namespace Aix.Cli.Runtime;

// 记录单个类型声明的命令及其动作。
// 说明：用类全名表示父命令，不保留类型对象或构建命令树时的临时状态。
internal sealed record CommandDeclaration(string Name, string Classname, string Desc, IReadOnlyList<ActionInfo> Actions)
{
    // 父命令的类全名，根命令为 null。
    internal string? ParentType { get; init; }
    // 声明该命令的程序集简单名称。
    internal string AsmName { get; init; } = "";
    // 是否允许其他程序集为此命令添加直接子命令。
    internal bool Extensible { get; init; } = CommandAttribute.DefaultExtensible;
    // 是否由默认动作转发子命令及其参数。
    internal bool ForwardChildren { get; init; }
}

// 从程序集中的命令声明构建命令树。
// 说明：扫描完成后只保留命令描述，不持有命令类型。
internal static partial class CommandDiscover
{
    // 扫描指定程序集中的命令，与内置命令合并后发布命令表。
    // 注意：全部检查通过后才替换已发布的命令表。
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

    // 从当前运行的 aix 程序集构建内置命令树。
    private static Dictionary<string, CommandInfo> BuiltinCommands()
    {
        var commands = new Dictionary<string, CommandDeclaration>();
        foreach (var type in typeof(Aix).Assembly.GetTypes())
            if (Resolve(type) is { } cmd)
                commands.Add(cmd.Classname, cmd);

        return BuildTree(commands);
    }

    // 按类全名收集命令声明，并记录各类型的扫描错误。
    // 说明：父子命令可能分属不同程序集，须等所有类型检查完毕后再构建命令树。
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
                // 读取基类或特性时才可能发现依赖缺失，提示中需保留类型名和程序集名。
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
