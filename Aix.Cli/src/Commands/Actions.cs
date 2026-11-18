using System.Reflection;

namespace Aix.Cli.Commands;

// 动作信息:Name=C# 方法名,Default=是否默认动作,Args 已按名字排序;
// Words=末参 string[] 的(参数名, 描述):动作词之后剩下的裸词全进它,动作没有这个口子则为 null
public sealed record ActionInfo(string Name, string Desc, List<ArgInfo> Args)
{
    public bool Default { get; internal set; }
    public (string Name, string Desc)? Words { get; internal set; }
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

            if (!Params.IsIntOrTaskInt(m.ReturnType))
                throw new Exception(
                    $"{type.FullName}.{m.Name}: action must return int or Task<int>");

            actions.Add(new ActionInfo(m.Name, desc, Params.Resolve(type, m, out var words))
                { Default = def, Words = words });
        }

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
