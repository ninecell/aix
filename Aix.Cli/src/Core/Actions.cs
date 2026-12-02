using System.Reflection;

namespace Aix.Cli.Core;

// 动作信息:Name=C# 方法名,Default=是否默认动作,Args 已按名字排序
public sealed record ActionInfo(
    // action 名字
    string Name,
    // action 描述
    string Desc,
    // action 方法的参数(对外只读)
    IReadOnlyList<ArgInfo> Args)
{
    // 是否是默认 action
    public bool Default { get; internal init; }
}

// [Action] 方法的发现模块:命令类的动作表(Resolve)在这
internal static class Actions
{
    // 动作=类上带 [Action] 的 public 方法;动作名就是方法名,命令行按它匹配(忽略大小写)
    internal static List<ActionInfo> Resolve(Type type, string name)
    {
        var actionFullname = typeof(ActionAttribute).FullName!;
        var actions = new List<ActionInfo>();
        foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            var attr = m.GetCustomAttributesData()
                .FirstOrDefault(a => a.AttributeType.FullName == actionFullname);
            if (attr is null) continue;

            // def 走构造参数([Action(true)]),Desc 走命名参数
            var def = (bool)attr.ConstructorArguments[0].Value!;
            var desc = "";
            foreach (var arg in attr.NamedArguments)
                if (arg.MemberName == "Desc")
                    desc = (string)arg.TypedValue.Value!;

            // 泛型方法没有命令行形态:执行侧调用时定不了泛型参数,Invoke 直接炸,扫描期就拦
            if (m.IsGenericMethodDefinition)
                throw new Exception(
                    $"{type.FullName}.{m.Name}: action must be a non-generic method");

            if (!Params.IsIntOrTaskInt(m.ReturnType))
                throw new Exception(
                    $"{type.FullName}.{m.Name}: action must return int or Task<int>");

            actions.Add(new ActionInfo(m.Name, desc, Params.Resolve(type, m))
                { Default = def });
        }

        // 同名动作(重载、仅大小写不同)报错:动作名是命令行敲的词,命令行分不出它们;
        // help 的参数表与执行时绑定的方法也会各挑各的重载,对不上。
        // 两个拼写都报出来:大小写变体时另一个长什么样得让写的人看见
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in actions)
            if (!seen.TryAdd(a.Name, a.Name))
                throw new Exception(
                    $"command '{name}' has duplicate action '{seen[a.Name]}' and '{a.Name}'");

        // 动作可以为空:分组节点只有子命令(BuildTree 那边查"既无动作又无子命令"的空节点)
        var defaults = actions.Where(a => a.Default).ToList();
        if (defaults.Count > 1)
            throw new Exception(
                $"command '{name}' has multiple default actions: {string.Join(", ", defaults.Select(a => a.Name))}");

        // 动作按名字排好:将来无论谁显示,顺序都是定的
        actions.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return actions;
    }
}
