using System.Reflection;
using System.Runtime.CompilerServices;
using Aix.Alc;
using Aix.Hosting.Configs;
using Aix.Hosting.Orchestration;
using Aix.Service.Runtime;

namespace Aix.Hosting.Booting;

using Orchestration = Orchestration.Orchestration;

internal partial class Booter
{
    // 查找编排入口时要检查的方法范围。
    // 说明：包含非公开方法和实例方法，以便把签名错误与缺少入口区分开。
    private const BindingFlags Flags = BindingFlags.DeclaredOnly
                                       | BindingFlags.Public
                                       | BindingFlags.NonPublic
                                       | BindingFlags.Static
                                       | BindingFlags.Instance;

    // 执行节点编排并加载附加配置，返回补齐依赖并排好顺序的启动清单。
    // 说明：选中程序集中的服务都会登记，但只有清单中的业务服务会随节点启动。
    private List<ServiceEntry> Orchestrate()
    {
        var assemblies = Assemblies.Current;
        using var types = assemblies.ScanTypes();
        var nodeConf = Node.Current;
        var (assemblyName, methodToken) = FindOrchestrator(types, nodeConf.Type);
        var orchestration = InvokeOrchestrator(assemblies, assemblyName, methodToken);

        foreach (var file in orchestration.ConfigFiles)
            ConfigSpaces.LoadMain(Basedir, file);
        nodeConf.CheckUnchanged(Node.Current);

        // 同一部署目录可包含多个节点，只校验本节点选中的程序集中的服务。
        var services = new ServiceDiscovery(types);
        services.Include(NodeAssemblies.HostingName);
        services.Include(assemblyName);
        var order = StartupOrder.Expand(orchestration.ServiceEntries.Entries, services.Resolve);

        var selected = services.Selected;
        var entries = selected.Values.Select(service => service.AssemblyName).Append(assemblyName);
        var node = new NodeAssemblies(assemblies, entries);
        ServiceSystem.Start(selected, node.ForService);
        node.Start();
        return order;
    }

    // 从元数据中查找节点唯一的编排入口，返回程序集名和方法标识。
    private static (string AssemblyName, int MethodToken) FindOrchestrator(TypeSnapshot types, string nodeType)
    {
        const StringComparison noCase = StringComparison.OrdinalIgnoreCase;
        var orchestratorAttribute = types.Resolve<OrchestratorAttribute>();
        // 跳过未引用编排特性所在程序集的依赖库，避免逐个检查其中的方法。
        var hosting = orchestratorAttribute.Assembly.GetName().Name;
        var sources = types.Select(t => t.Assembly)
            .Distinct()
            .Where(a => a.GetReferencedAssemblies().Any(r => string.Equals(r.Name, hosting, noCase)))
            .ToHashSet();

        MethodInfo? entry = null;
        foreach (var type in types)
        {
            if (!sources.Contains(type.Assembly)) continue;
            foreach (var method in type.GetMethods(Flags))
            {
                var attrs = method.GetCustomAttributesData();
                var attr = attrs.SingleOrDefault(a => a.AttributeType == orchestratorAttribute);
                if (attr is null) continue;
                var key = attr.ConstructorArguments[0].Value as string;
                if (string.IsNullOrWhiteSpace(key))
                    throw new Exception($"Empty orchestrator node type: {Describe(method)}");
                if (!string.Equals(key, nodeType, noCase)) continue;
                ValidateOrchestrator(types, method, attrs);
                if (entry is not null)
                    throw new Exception($"Duplicate orchestrators for node type '{nodeType}': " +
                                        $"{Describe(entry)} and {Describe(method)}");
                entry = method;
            }
        }

        if (entry is null) throw new Exception($"No orchestrator found for node type '{nodeType}'");
        var assembly = entry.Module.Assembly;
        if (entry.Module != assembly.ManifestModule)
            throw new NotSupportedException($"Orchestrator must be in the main module: {Describe(entry)}");
        var name = assembly.GetName().Name ?? throw new Exception("Missing orchestrator assembly name");
        return (name, entry.MetadataToken);
    }

    // 在独立的加载上下文中执行编排方法，返回附加配置文件路径和服务清单。
    // 说明：编排结束后释放上下文，以免 Add<T> 引用的服务类型阻止程序集卸载。
    private Orchestration InvokeOrchestrator(Assemblies assemblies, string assemblyName, int methodToken)
    {
        var plan = NodeAssemblies.Plan(assemblies, assemblyName);
        using var context = plan.CreateContext($"orchestrator:{NodeName}");
        var assembly = context.Require(assemblyName);
        // 从扫描时的同一份程序集按标识定位方法，避免误选同名重载。
        if (assembly.ManifestModule.ResolveMethod(methodToken) is not MethodInfo method)
            throw new MissingMethodException($"Orchestrator not found in {assemblyName}");
        var orchestration = new Orchestration();
        var configure = method.CreateDelegate<Action<Orchestration>>();
        configure(orchestration);
        return orchestration;
    }

    // 检查编排方法的签名，拒绝可能在清单填写完成前就返回的 async void 方法。
    private static void ValidateOrchestrator(TypeSnapshot types, MethodInfo method, IList<CustomAttributeData> attrs)
    {
        var asyncMarker = types.Resolve<AsyncStateMachineAttribute>();
        if (!method.IsPublic || !method.IsStatic || method.IsAbstract || method.ContainsGenericParameters ||
            method.CallingConvention.HasFlag(CallingConventions.VarArgs) ||
            method.ReturnType != types.Resolve(typeof(void)) ||
            method.GetParameters() is not [{ ParameterType: var input }] || input != types.Resolve<Orchestration>() ||
            attrs.Any(a => a.AttributeType == asyncMarker))
            throw new Exception(
                $"Invalid orchestrator {Describe(method)}: expected synchronous public static void method(Orchestration)");
    }

    // 标出程序集、类型和方法，便于定位重复或无效的声明。
    private static string Describe(MethodInfo method)
    {
        return $"{method.Module.Assembly.GetName().Name}:{method.DeclaringType?.FullName}.{method.Name}";
    }
}
