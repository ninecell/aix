using System.Reflection;
using Aix.Cmd;
using Aix.Cmd.Runtime;

namespace Aix.Cli.Runtime;

// [Command] 类的解析模块:识别一个类型是不是命令、读出命令信息(Resolve);建树在 Discover.Builder.cs
internal static partial class Discover
{
    // 识别一个类型:不是命令给 null;是命令就读注解、记父命令、校验,返回命令信息,由调用方收集
    public static CommandDeclaration? Resolve(Type type)
    {
        // 注解按编译期规矩只能挂类,这里按运行期形状再挡一道(手搓 IL 绕得过编译器)
        if (!type.IsClass) return null;

        // 注解按全名字符串匹配:metadata 世界的 Type 对象和真实 Type 对象永远不相等
        var cmd = type.GetCustomAttributesData()
            .FirstOrDefault(a =>
                a.AttributeType.FullName == typeof(CommandAttribute).FullName
            );
        if (cmd is null) return null;

        // name 走构造参数([Command("start")]),在 ConstructorArguments 里;Desc/Extensible 在命名参数表里,
        // 只有显式写了的才在表里,没写的按注解的默认值算
        var name = (string)cmd.ConstructorArguments[0].Value!;
        var desc = "";
        var extensible = CommandAttribute.DefaultExtensible;
        foreach (var arg in cmd.NamedArguments)
            switch (arg.MemberName)
            {
                case "Desc":
                    desc = (string)arg.TypedValue.Value!;
                    break;
                case "Extensible":
                    extensible = (bool)arg.TypedValue.Value!;
                    break;
            }

        // 空名字敲不出来、也拼不进命令路径
        if (string.IsNullOrEmpty(name))
            throw new ContractException($"command name '' ({type.FullName}) must not be empty");

        // 命令路径按空格分段,名字里带空白没法和路径自洽,扫描期就拦
        if (name.Any(char.IsWhiteSpace))
            throw new ContractException($"command name '{name}' ({type.FullName}) must not contain whitespace");

        var actions = Actions.Resolve(type, name);

        // 构造契约只对带动作的节点生效:分组节点(只有子命令)永不实例化,不需要构造函数,
        // static class 容器想写也写不出构造函数
        if (actions.Count > 0) ValidateContract(type, name);

        return new CommandDeclaration(name, type.FullName!, desc, actions)
        {
            ParentType = ParentName(type, cmd),
            AsmName = type.Assembly.GetName().Name ?? "",
            Extensible = extensible,
            ForwardChildren = cmd.NamedArguments.Any(a =>
                a.MemberName == nameof(CommandAttribute.ForwardChildren) && a.TypedValue.Value is true)
        };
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
                    throw new ContractException(
                        $"{type.FullName}: nested in '{declaring.FullName}' but Parent points to '{parented}'");
                return parented ?? declaring.FullName;
            }

            declaring = declaring.DeclaringType;
        }

        return parented;
    }

    // 命令类契约:必须继承 Command(造出实例后按基类调用动作),并有 public 构造函数收一个 Context
    //(造实例时递进去,基类收下再交给动作方法)。两样都在扫描期拦,不留到造实例时才炸。
    // 只对带动作的节点生效;分组容器(不带动作)永不实例化不受此限——静态类在 IL 里就是抽象的
    private static void ValidateContract(Type type, string name)
    {
        if (type.IsAbstract)
            throw new ContractException(
                $"command '{name}' ({type.FullName}) is abstract and cannot run actions");
        // 开放泛型(自己或外层类带类型参数)造不出实例:命令行没有能递类型参数的形态。
        // 它不抽象、构造函数也查得出,下面两条检查都拦不住它,所以单列一条在扫描期就报,不留到造实例时才炸
        if (type.ContainsGenericParameters)
            throw new ContractException(
                $"command '{name}' ({type.FullName}) is an open generic type and cannot run actions");
        if (!InheritsCommand(type))
            throw new ContractException(
                $"command '{name}' ({type.FullName}) does not inherit from Command");
        var ok = type.GetConstructors().Any(c =>
            c.GetParameters() is { Length: 1 } ps
            && ps[0].ParameterType.FullName == typeof(CommandContext).FullName);
        if (!ok)
            throw new ContractException(
                $"command '{name}' ({type.FullName}) must have a public constructor taking a Context");
    }

    // 沿父链找 Command:metadata 世界的 Type 和真实 Type 永不相等,按全名比
    private static bool InheritsCommand(Type type)
    {
        for (var t = type.BaseType; t is not null; t = t.BaseType)
            if (t.FullName == typeof(Command).FullName)
                return true;
        return false;
    }
}
