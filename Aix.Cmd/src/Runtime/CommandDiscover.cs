using System.Reflection;
using Aix.Alc;

namespace Aix.Cmd.Runtime;

// 保存从单个类型读出的命令和动作，供扫描结束后按父子关系构建命令树。
// 说明：只保留程序集名和类全名，释放检查器后仍能核对父子关系。
internal sealed record CommandDeclaration(string Name, string Classname, string Desc, IReadOnlyList<ActionInfo> Actions)
{
    // 父命令的类全名和所在程序集，防止同名的非命令类型指向其他程序集的命令。
    internal string? ParentType { get; init; }
    internal string? ParentAssembly { get; init; }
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
    // 扫描指定程序集集合，返回其中所有命令组成的命令树。
    // 说明：先汇总各类型的扫描错误。只有扫描无误时才检查父子关系和同级命令重名。
    internal static CommandTree Scan(Assemblies assemblies)
    {
        var problems = new List<string>();
        var declarations = new Dictionary<string, CommandDeclaration>();
        using (var inspector = assemblies.CreateTypeInspector())
        {
            var commands = inspector.TypesWithAttribute<CommandAttribute>(problems, type => type.IsClass);
            Collect(commands, declarations, problems, new CommandTypes(inspector.Resolve));
        }

        if (problems.Count > 0) throw new AlcException(problems);

        return BuildTree(declarations);
    }

    // 按类全名收集命令声明，并记录各类型的扫描错误。
    // 说明：父子命令可能分属不同程序集，须等所有类型检查完毕后再构建命令树。
    internal static void Collect(IEnumerable<(Type Type, CustomAttributeData Attribute)> commands,
        Dictionary<string, CommandDeclaration> declarations, List<string> problems, CommandTypes contracts)
    {
        foreach (var (type, attribute) in commands)
        {
            CommandDeclaration found;
            try
            {
                found = Resolve(type, attribute, contracts);
            }
            catch (ContractException e)
            {
                problems.Add(e.Message);
                continue;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // 读取基类或特性时才可能发现依赖缺失，提示中需保留类型名和程序集名。
                problems.Add(
                    $"cannot read type '{type.FullName}' of '{type.Assembly.GetName().Name}': {e.Message}");
                continue;
            }

            if (declarations.TryGetValue(found.Classname, out var old))
                problems.Add(
                    $"command class '{found.Classname}' is declared in both '{old.AsmName}' and '{found.AsmName}'");
            else
                declarations.Add(found.Classname, found);
        }
    }
}
