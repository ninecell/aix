using System.Reflection;

namespace Aix.Cmd.Runtime;

// 从命令类中查找动作并检查动作声明。
internal static class Actions
{
    // 读取命令类直接声明的公共实例动作，按方法名排序并返回动作说明。
    internal static List<ActionInfo> Resolve(Type type, string name, CommandTypes contracts)
    {
        var actions = new List<ActionInfo>();
        foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            var attr = contracts.Find<ActionAttribute>(m);
            if (attr is null) continue;

            var desc = (string?)attr.ConstructorArguments[0].Value ?? "";
            var def = false;
            var raw = false;
            // Default 和 Raw 是不可空的布尔属性，显式指定时一定有值。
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

            // 命令行不能指定方法的类型参数，泛型方法无法直接调用。
            if (m.IsGenericMethodDefinition)
                throw new ContractException($"{type.FullName}.{m.Name}: action must be a non-generic method");

            if (!Params.IsIntOrTaskInt(m.ReturnType, contracts))
                throw new ContractException($"{type.FullName}.{m.Name}: action must return int or Task<int>");

            // GetParameters 只返回固定参数，反射调用不支持另带 __arglist 的方法。
            var varArgs = (m.CallingConvention & CallingConventions.VarArgs) != 0;
            if (!raw && varArgs)
                throw new ContractException($"{type.FullName}.{m.Name}: action must not use varargs");
            if (raw && (varArgs
                        || m.GetParameters() is not [var parameter]
                        || parameter.ParameterType != contracts.Resolve(typeof(string)).MakeArrayType()))
                throw new ContractException(
                    $"{type.FullName}.{m.Name}: raw action must take only one string[] parameter");

            actions.Add(new ActionInfo(m.Name, desc, raw ? [] : Params.Resolve(type, m, contracts))
                { Default = def, Raw = raw });
        }

        // 先排序，让动作表和报错都不依赖反射顺序；同名时默认动作在前。
        actions.Sort((a, b) =>
            a.Name == b.Name ? b.Default.CompareTo(a.Default) : string.CompareOrdinal(a.Name, b.Name));
        CheckNames(name, type, actions);
        return actions;
    }

    // 检查每个命令最多有一个默认动作，且具名动作的名称不重复。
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
