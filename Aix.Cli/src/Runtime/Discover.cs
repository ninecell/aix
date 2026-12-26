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
internal static partial class Discover
{
    // 只从本次扫描通过的程序集里发现命令。全部检查通过后才发布，避免留下半张命令表。
    internal static CommandCatalog Publish(Assemblies assemblies)
    {
        var problems = new List<string>();
        var commands = new Dictionary<string, CommandDeclaration>();
        using (var types = assemblies.ScanTypes(null, problems))
        {
            Scan(types, commands, problems);
        }

        if (problems.Count > 0) throw new AssemblyScanException(problems);

        var tree = BuildTree(commands);
        var builtin = BuiltinCommands();
        Merge(builtin, tree);
        return Commands.Publish(builtin, assemblies.Id);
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

    // 从一组类型里找出 [Command],收进调用方的收集表(按类全名建键:ParentType 记的是父类型全名,建树按同一口径找父节点;
    // 命令名可以在不同父节点下重复,留给 BuildTree 按层级检查)。
    // 认得出的进表,认不出的不抛:每条问题(一行)记进 problems,调用方扫完全部程序集再决定怎么报。
    // 收集表跨程序集共用:一个类全名只能有一条,再出现只能来自另一个程序集,记一条问题
    public static void Scan(IEnumerable<Type> types, Dictionary<string, CommandDeclaration> commands,
        List<string> problems)
    {
        foreach (var type in types)
        {
            // 没标 [Command] 的跳过;读不出来或违反契约的记一条问题,接着看下一个类型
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
                // 不是命令写错,是这个类型的元数据读不出来——最常见的是它依赖的程序集没部署:
                // MetadataLoadContext 下 GetTypes 照样给得出这种类型,要到碰它(基类、注解的类型)时才炸,
                // 异常消息里只有缺的那个程序集,不带类型和所在的 dll,这里补上。
                // 不是命令的类型只读到基类与注解这一层,不往下读成员;读不出来的都在这一条里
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
