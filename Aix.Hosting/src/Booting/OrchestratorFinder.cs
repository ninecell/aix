using System.Reflection;
using System.Runtime.CompilerServices;
using Aix.Alc;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

using Orchestration = Aix.Hosting.Orchestration.Orchestration;

// 从节点选中的程序集里查找编排入口，只读取元数据，不执行业务代码。
internal static class OrchestratorFinder
{
    // 同时检查非公开方法和实例方法，避免把错误的声明误报为缺少入口。
    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic |
                                          BindingFlags.Static | BindingFlags.Instance;

    // 按节点类型选择唯一的编排方法，返回其程序集名和模块内的方法标识。
    internal static (string AssemblyName, int MethodToken) Find(TypeSnapshot types, IReadOnlySet<string> candidates,
        string nodeType)
    {
        var attribute = types.Resolve<OrchestratorAttribute>();
        var entries = new Dictionary<string, MethodInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in types)
        {
            if (!candidates.Contains(types.SourceFile(type))) continue;
            foreach (var method in type.GetMethods(Declared))
            {
                var attrs = method.GetCustomAttributesData();
                var attr = attrs.SingleOrDefault(a => a.AttributeType == attribute);
                if (attr is null) continue;
                var key = attr.ConstructorArguments[0].Value as string;
                if (string.IsNullOrWhiteSpace(key))
                    throw new Exception($"Empty orchestrator node type: {Describe(method)}");
                Validate(types, method, attrs);
                if (!entries.TryAdd(key, method))
                    throw new Exception($"Duplicate orchestrators for node type '{key}': " +
                                        $"{Describe(entries[key])} and {Describe(method)}");
            }
        }

        if (!entries.TryGetValue(nodeType, out var entry))
            throw new Exception($"No orchestrator found for node type '{nodeType}'");

        // 装载计划使用与扫描相同的程序集内容，按方法标识调用不会误选同名重载。
        var assembly = entry.Module.Assembly;
        if (entry.Module != assembly.ManifestModule)
            throw new NotSupportedException($"Orchestrator must be in the main module: {Describe(entry)}");
        var name = assembly.GetName().Name ?? throw new Exception("Missing orchestrator assembly name");
        return (name, entry.MetadataToken);
    }

    // 编排方法必须在返回前填完清单，不能使用 async void。
    private static void Validate(TypeSnapshot types, MethodInfo method, IList<CustomAttributeData> attrs)
    {
        if (!method.IsPublic || !method.IsStatic || method.IsAbstract || method.ContainsGenericParameters ||
            method.CallingConvention.HasFlag(CallingConventions.VarArgs) || method.ReturnType != types.Resolve(typeof(void)) ||
            method.GetParameters() is not [{ ParameterType: var input }] || input != types.Resolve<Orchestration>() ||
            attrs.Any(a => a.AttributeType == types.Resolve<AsyncStateMachineAttribute>()))
            throw new Exception($"Invalid orchestrator {Describe(method)}: expected synchronous public static void method(Orchestration)");
    }

    // 标出程序集、类型和方法，便于定位重复或无效的声明。
    private static string Describe(MethodInfo method) =>
        $"{method.Module.Assembly.GetName().Name}:{method.DeclaringType?.FullName}.{method.Name}";
}
