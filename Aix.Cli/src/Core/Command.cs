using System.Reflection;
using Aix.Cli.Runtime;

namespace Aix.Cli.Core;

#region command related meta data

// 命令信息:扫描世界的全部产出,只装字符串,Actions/Subs 已按名字排序。
// 命令是一棵树:子命令住父节点的 Subs 里,根命令住扫描返回的根表里。
// 是 class 不是 record:建树要往身上挂 Subs、回填 Path(可变),record 的值相等把
// 正文属性也算进哈希——对象进了哈希容器后再改属性就失联(实测),可变节点要引用语义
public sealed class CommandInfo(
    // 命令的名字
    string name,
    // 命令所在模块的类名
    string typeName,
    // 命令所在模块文件名
    string dll,
    // 命令描述
    string desc,
    // 命令包含的 action 列表
    List<ActionInfo> actions)
{
    public string Name { get; } = name;

    public string TypeName { get; } = typeName;

    public string Dll { get; } = dll;

    public string Desc { get; } = desc;

    public List<ActionInfo> Actions { get; } = actions;

    // 父命令类的 FullName,建树用(嵌套=最近带 [Command] 的外层类,Parent=另一条来路);null = 根命令
    internal string? ParentType { get; set; }

    // 所在程序集的简单名:收集期分辨"同一程序集的再一份拷贝"与"不同程序集撞类名"用
    internal string AsmName { get; set; } = "";

    // 子命令:空 = 叶子命令,走原来的单命令执行路径
    public List<CommandInfo> Subs { get; } = [];

    // 从根到本节点的完整路径(如 "admin sys"):help 查找与错误提示都用它,根节点等于 Name
    public string Path { get; internal set; } = "";
}

#endregion

// 所有 command 的基类:把 Runner 造实例时递进来的 Context 收下来给动作方法用,
// 再给子类两条输出能力——动作方法里裸调 WriteLine/WriteError 即可,不用摸静态类
public abstract class Command(Context ctx)
{
    // 正常
    public const int Ok = 0;

    // 命令错误
    public const int Error = 1;

    // 用法错误
    public const int Invalid = 2;

    protected readonly Context Context = ctx;

    // 命令的输出能力:执行结果走 WriteLine(stdout),出错走 WriteError(stderr);
    // 经 Logger 落地,与框架侧(dispatch 的报错收口、banner)同一条通道
    protected static void WriteLine(string? txt = null)
    {
        Logger.WriteLine(txt);
    }

    protected static void WriteError(string? txt = null)
    {
        Logger.WriteError(txt);
    }
}

// [Command] 类的解析模块:识别登记(Add)与建树(BuildTree)都在这
internal static class CommandTable
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;

    // 识别一个类型:不是命令直接跳过,是命令就读注解、记父命令、校验、登记。
    // 这一步只收集单类型的静态信息;名字查重、父子挂接都在后面的 BuildTree(那时才看得见全树)
    internal static void Add(Dictionary<string, CommandInfo> commands, Type type, string dll)
    {
        // 注解按编译期规矩只能挂类,这里按运行期形状再挡一道(手搓 IL 绕得过编译器)
        if (!type.IsClass) return;

        // 注解按全名字符串匹配:metadata 世界的 Type 对象和真实 Type 对象永远不相等
        var cmd = type.GetCustomAttributesData()
            .FirstOrDefault(a => a.AttributeType.FullName == typeof(CommandAttribute).FullName);
        if (cmd is null) return;

        // name 走构造参数([Command("start")]),在 ConstructorArguments 里;Desc 在命名参数表里
        var name = (string)cmd.ConstructorArguments[0].Value!;
        var desc = "";
        foreach (var arg in cmd.NamedArguments)
            if (arg.MemberName == "Desc")
                desc = (string)arg.TypedValue.Value!;

        // 命令路径按空格分段(入口下钻/help 查找都靠它),名字里带空白没法和路径自洽,扫描期就拦
        if (name.Any(char.IsWhiteSpace))
            throw new Exception(
                $"command name '{name}' ({type.FullName}) must not contain whitespace");

        // 同一个 FullName 已登记:只有"同一程序集的再一份拷贝"(构建输出拷引用、改名部署)才跳过;
        // 不同程序集撞同一个类名 = 有一条命令会无声消失,当场报错点名两条 dll。
        // 类类型的 FullName 必非空(GetTypes 吐出来的 TypeDef 都带名字),! 是放心的
        if (commands.TryGetValue(type.FullName!, out var dup))
        {
            if (type.Assembly.GetName().Name == dup.AsmName) return;
            throw new Exception(
                $"command type '{type.FullName}' found in both '{dup.Dll}' and '{dll}'");
        }

        var actions = Actions.Resolve(type, name);

        // 构造契约只对带动作的节点生效:分组节点(只有子命令)永不实例化,不需要构造函数,
        // static class 容器想写也写不出构造函数
        if (actions.Count > 0) ValidateContract(type, name);

        commands.Add(type.FullName!,
            new CommandInfo(name, type.FullName!, dll, desc, actions)
            {
                ParentType = ParentName(type, cmd),
                AsmName = type.Assembly.GetName().Name ?? ""
            });
    }

    // 父命令的两条来路:嵌套(往上找最近的带 [Command] 的外层类)与 Parent=typeof(显式指认)。
    // 两条都给且不是同一个类 = 两个事实源打架,当场报错;一条都没有 = 根命令
    private static string? ParentName(Type type, CustomAttributeData cmd)
    {
        string? parented = null;
        foreach (var arg in cmd.NamedArguments)
            if (arg is { MemberName: "Parent", TypedValue.Value: Type t })
                parented = t.FullName;

        // 嵌套在不带 [Command] 的普通类里只是代码组织,不算父子,要越过它继续往上找
        var declaring = type.DeclaringType;
        while (declaring is not null)
        {
            var nested = declaring.GetCustomAttributesData()
                .Any(a => a.AttributeType.FullName == typeof(CommandAttribute).FullName);
            if (nested)
            {
                if (parented is not null && parented != declaring.FullName)
                    throw new Exception(
                        $"{type.FullName}: nested in '{declaring.FullName}' but Parent points to '{parented}'");
                return parented ?? declaring.FullName;
            }

            declaring = declaring.DeclaringType;
        }

        return parented;
    }

    // 建树:每个节点沿 ParentType 挂到父节点的 Subs 下,查孤儿/环/兄弟重名/与父动作撞名,
    // 回填完整路径;返回根命令表——子命令不出现在根表里,住父节点的 Subs
    internal static Dictionary<string, CommandInfo> BuildTree(Dictionary<string, CommandInfo> commands)
    {
        // 根表按忽略大小写建键:命令名匹配全库一个口径(命令/子命令/动作/选项都不区分)。
        // 连带效果:仅大小写不同的两个名字在这里直接撞键报重名
        var roots = new Dictionary<string, CommandInfo>(NoCase);
        foreach (var node in commands.Values)
        {
            if (node.ParentType is not { } parentType)
            {
                // 根级同名不同类 = 真重名(同类在收集侧已按 FullName 去重);大小写不同也算
                if (!roots.TryAdd(node.Name, node))
                    throw new Exception(
                        $"duplicate command '{node.Name}' found in {node.TypeName} and {roots[node.Name].TypeName}");
                continue;
            }

            if (!commands.TryGetValue(parentType, out var parent))
                throw new Exception(
                    $"command '{node.Name}' ({node.TypeName}): parent type '{parentType}' is not a scanned command");
            if (parent.Subs.Any(s => string.Equals(s.Name, node.Name, StringComparison.OrdinalIgnoreCase)))
                throw new Exception(
                    $"duplicate sub command '{node.Name}' under '{parent.Name}' ({node.TypeName})");
            // 子命令名与父命令自己的动作名撞车:运行期下一个词没法分辨指谁,扫描期就报
            if (parent.Actions.Any(a => string.Equals(a.Name, node.Name, StringComparison.OrdinalIgnoreCase)))
                throw new Exception(
                    $"sub command '{node.Name}' conflicts with action '{node.Name}' of command '{parent.Name}'");
            parent.Subs.Add(node);
        }

        // 子命令排序与动作一致:无论谁显示,顺序都是定的
        foreach (var node in commands.Values)
            node.Subs.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        // 从根走一遍:回填路径、查"既无动作又无子命令"的空节点。
        // 孤儿在上面已拦,挂完后还有节点走不到 = 父链成环
        var seen = new HashSet<CommandInfo>();
        foreach (var root in roots.Values) Walk(root, "");
        var lost = commands.Values.Where(n => !seen.Contains(n)).ToList();
        if (lost.Count > 0)
            throw new Exception(
                $"command parent cycle involving: {string.Join(", ", lost.Select(n => n.TypeName))}");
        return roots;

        void Walk(CommandInfo node, string parentPath)
        {
            seen.Add(node);
            node.Path = parentPath == "" ? node.Name : $"{parentPath} {node.Name}";
            if (node.Actions.Count == 0 && node.Subs.Count == 0)
                throw new Exception(
                    $"command '{node.Path}' ({node.TypeName}) has no [Action] method and no sub command");
            foreach (var sub in node.Subs) Walk(sub, node.Path);
        }
    }

    // 命令类契约:public 构造函数收一个 Context——Runner 造实例时递给它,经 Command 基类交给动作方法。
    // 只对带动作的节点生效;分组容器(不带动作)永不实例化不受此限——静态类在 IL 里就是抽象的
    private static void ValidateContract(Type type, string name)
    {
        if (type.IsAbstract)
            throw new Exception(
                $"command '{name}' ({type.FullName}) is abstract and cannot run actions");
        var ok = type.GetConstructors().Any(c =>
            c.GetParameters() is { Length: 1 } ps
            && ps[0].ParameterType.FullName == typeof(Context).FullName);
        if (!ok)
            throw new Exception(
                $"command '{name}' ({type.FullName}) must have a public constructor taking a Context");
    }
}
