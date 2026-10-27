namespace Aix.Cli.Commands;

// 将一个类标记为 Aix Command 接口类
// 配合 OptionAttribute 可以定义每个 command 的 options
// 示例:
// [Command("start", Desc="start server"]
// public sealed class Server.Start : ICommand
// {
//     [Option("node", Desc="node name")]
//     public string Node {get; set; } = "";
//
//     [Option("basedir", Desc="node base directory")]
//     public string? Basedir {get; set; }
// }
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CommandAttribute(string name) : Attribute
{
    // command name, unique;get-only:只能走构造参数,堵死命名参数二次赋值
    public string Name { get; } = name;

    // command desc
    public string Desc { get; set; } = "";
}

// command option:挂在命令类的属性上
// 类型与开关不在这里声明,由属性自身表达:属性类型即选项类型,bool 即开关(不带值);
// 默认值就是属性初始化器
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class OptionAttribute(string name) : Attribute
{
    // option name
    public string Name { get; } = name;

    // option desc
    public string Desc { get; set; } = "";
}

public sealed record OptionInfo(string Name)
{
    public string Desc { get; internal set; } = "";

    // 选项的数据类型,即属性声明所用的名字(string/int/float/bool);
    // bool 意味着开关(不带值),开关与否由它推导,不另设字段
    public string DataType { get; internal set; } = "string";
}

public sealed record CommandInfo(
    string Name,
    string TypeName,
    string DllPath,
    string Desc,
    List<OptionInfo> Options);

// 命令执行契约:返回进程退出码——0 成功;2 用法错,1 运行错
public interface ICommand
{
    int Execute(Context ctx);
}
