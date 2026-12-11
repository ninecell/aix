using System.Reflection;
using Aix.Cmd;

namespace Aix.Cli.Runtime;

// [Action] 方法的发现模块:命令类的动作表(Resolve)在这
internal static class Actions
{
    // 默认动作没有命令行名字，只有显式动作按方法名匹配。
    internal static ActionInfo? FindNamedAction(this CommandInfo cmd, string name)
    {
        return cmd.Actions.FirstOrDefault(a =>
            !a.Default && string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    internal static List<ActionInfo> Resolve(Type type, string name)
    {
        var actionFullname = typeof(ActionAttribute).FullName!;
        var actions = new List<ActionInfo>();
        foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            var attr = m.GetCustomAttributesData()
                .FirstOrDefault(a => a.AttributeType.FullName == actionFullname);
            if (attr is null) continue;

            var desc = (string?)attr.ConstructorArguments[0].Value ?? "";
            var def = false;
            var raw = false;
            foreach (var arg in attr.NamedArguments)
                switch (arg.MemberName)
                {
                    case nameof(ActionAttribute.Default):
                        def = (bool)arg.TypedValue.Value!;
                        break;
                    case nameof(ActionAttribute.Raw):
                        raw = (bool)arg.TypedValue.Value!;
                        break;
                }

            // 泛型方法没有命令行形态:执行侧调用时定不了泛型参数,Invoke 直接炸,扫描期就拦
            if (m.IsGenericMethodDefinition)
                throw new ContractException($"{type.FullName}.{m.Name}: action must be a non-generic method");

            if (!Params.IsIntOrTaskInt(m.ReturnType))
                throw new ContractException($"{type.FullName}.{m.Name}: action must return int or Task<int>");

            // GetParameters 只列固定参数，看不到 string[] 之后的 __arglist。
            if (raw && ((m.CallingConvention & CallingConventions.VarArgs) != 0
                        || m.GetParameters() is not [{ ParameterType.FullName: "System.String[]" }]))
                throw new ContractException(
                    $"{type.FullName}.{m.Name}: raw action must take only one string[] parameter");

            actions.Add(new ActionInfo(m.Name, desc, raw ? [] : Params.Resolve(type, m))
                { Default = def, Raw = raw });
        }

        // 先排序，让动作表和报错都不依赖反射顺序；同名时默认动作在前。
        actions.Sort((a, b) =>
            a.Name == b.Name ? b.Default.CompareTo(a.Default) : string.CompareOrdinal(a.Name, b.Name));
        CheckNames(name, type, actions);
        return actions;
    }

    private static void CheckNames(string name, Type type, List<ActionInfo> actions)
    {
        var defaults = actions.Where(a => a.Default).Select(a => a.Name).ToList();
        if (defaults.Count > 1)
            throw new ContractException(
                $"command '{name}' ({type.FullName}) has multiple default actions: {defaults[0]}");

        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in actions.Where(a => !a.Default && !seen.TryAdd(a.Name, a.Name)))
            throw new ContractException($"command '{name}' ({type.FullName}) has duplicate action '{a.Name}'");
    }
}
