using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Aix.Alc;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cmd.Tests;

// 检查命令契约转发和外部同名特性，不把生成的程序集加载到运行时。
public sealed class ForwardedCommandTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-forwarded-command-");

    public void Dispose() => _dir.Delete(true);

    [Fact]
    public void 命令契约转发到不同名称的程序集后首次匹配仍按类型身份判断()
    {
        Type[] contracts = [typeof(CommandAttribute), typeof(ActionAttribute), typeof(Command), typeof(CommandContext)];
        const string target = "Moved.Contracts";
        var implementation = Contracts(target, contracts);
        var assemblies = Assemblies.FromFiles([Forwarders(target, contracts), implementation]);
        using var inspector = assemblies.CreateTypeInspector();
        var types = new CommandTypes(inspector.Resolve);
        Check<CommandAttribute>();
        Check<ActionAttribute>();
        Check<Command>();
        Check<CommandContext>();

        void Check<T>()
        {
            var actual = Assert.Single(inspector.Types, type => type.FullName == typeof(T).FullName);
            Assert.Equal(target, actual.Assembly.GetName().Name);
            // 直接向检查器查询，避免提前填充 CommandTypes 的缓存而跳过首次匹配。
            Assert.Same(actual, inspector.Resolve<T>());
            Assert.True(types.Is<T>(actual));
        }
    }

    [Fact]
    public void 外部同名命令特性与缺少依赖的特性标在同一类型时不误报()
    {
        ConstructorInfo? marker = null;
        var library = Sample("Other.Contracts", module =>
        {
            var type = module.DefineType("Aix.Cmd.CommandAttribute", TypeAttributes.Public, typeof(Attribute));
            marker = type.CreateType().GetConstructors().Single();
        });
        var plugin = Sample("Plugin", module =>
        {
            var other = module.DefineType("NotACommand", TypeAttributes.Public);
            other.SetCustomAttribute(new CustomAttributeBuilder(Assert.IsAssignableFrom<ConstructorInfo>(marker), []));
            // 不提供 xunit.core。外部同名特性不应让扫描器读取此类型的其他特性。
            other.SetCustomAttribute(new CustomAttributeBuilder(typeof(FactAttribute).GetConstructors().Single(), []));
            other.CreateType();
            DefineCommand(module);
        });
        using var tree = CommandDiscover.Scan(Assemblies.FromFiles([typeof(Command).Assembly.Location, library, plugin]));
        Assert.Equal("real", Assert.Single(tree).Name);
    }

    [Fact]
    public void 旧命令库没有说明特性时忽略参数上的外部同名特性()
    {
        const string target = "Moved.Contracts";
        Type[] contracts = [typeof(CommandAttribute), typeof(ActionAttribute), typeof(Command), typeof(CommandContext)];
        var implementation = Contracts(target, contracts);
        var plugin = Sample("Plugin", module =>
        {
            var desc = module.DefineType("Aix.Cmd.DescAttribute", TypeAttributes.Public, typeof(Attribute)).CreateType();
            DefineCommand(module, desc);
        });
        using var tree = CommandDiscover.Scan(Assemblies.FromFiles([Forwarders(target, contracts), implementation, plugin]));
        var action = Assert.Single(Assert.Single(tree).Actions);
        Assert.Empty(Assert.Single(action.Args).Desc);
    }

    // 生成可用于扫描的契约，特性构造函数与插件中写入的字符串参数一致。
    private string Contracts(string target, Type[] contracts)
    {
        return Sample(target, module =>
        {
            foreach (var contract in contracts)
            {
                var type = module.DefineType(Assert.IsType<string>(contract.FullName), TypeAttributes.Public, contract.BaseType);
                if (contract.BaseType == typeof(Attribute))
                {
                    var ctor = type.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(string)]);
                    var il = ctor.GetILGenerator();
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Call, typeof(Attribute).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single());
                    il.Emit(OpCodes.Ret);
                }
                type.CreateType();
            }
        });
    }

    private static void DefineCommand(ModuleBuilder module, Type? desc = null)
    {
        var command = module.DefineType("RealCommand", TypeAttributes.Public, typeof(Command));
        command.SetCustomAttribute(new CustomAttributeBuilder(typeof(CommandAttribute).GetConstructors().Single(), ["real"]));
        var ctor = command.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(CommandContext)]);
        var il = ctor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, typeof(Command).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single());
        il.Emit(OpCodes.Ret);
        var run = command.DefineMethod("Run", MethodAttributes.Public, typeof(int), [typeof(int)]);
        run.SetCustomAttribute(new CustomAttributeBuilder(typeof(ActionAttribute).GetConstructors().Single(), ["run"]));
        var parameter = run.DefineParameter(1, ParameterAttributes.None, "value");
        if (desc is not null)
            parameter.SetCustomAttribute(new CustomAttributeBuilder(desc.GetConstructors().Single(), []));
        il = run.GetILGenerator();
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ret);
        command.CreateType();
    }

    private string Sample(string name, Action<ModuleBuilder> define)
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        define(assembly.DefineDynamicModule(name));
        var file = Path.Combine(_dir.FullName, name + ".dll");
        assembly.Save(file);
        return file;
    }

    // 用运行时契约的程序集身份生成只含类型转发声明的 Aix.Cmd。
    private string Forwarders(string target, Type[] contracts)
    {
        var name = typeof(Command).Assembly.GetName();
        var assembly = new PersistedAssemblyBuilder(name, typeof(object).Assembly);
        assembly.DefineDynamicModule(typeof(Command).Module.Name);
        var metadata = assembly.GenerateMetadata(out var il, out var fields);
        var reference = metadata.AddAssemblyReference(metadata.GetOrAddString(target), new Version(0, 0, 0, 0),
            default, default, default, default);
        const TypeAttributes forwarder = (TypeAttributes)0x00200000;
        foreach (var type in contracts)
            metadata.AddExportedType(forwarder, metadata.GetOrAddString(type.Namespace ?? ""),
                metadata.GetOrAddString(type.Name), reference, 0);
        var pe = new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), il, fields);
        var bytes = new BlobBuilder();
        pe.Serialize(bytes);
        var file = Path.Combine(_dir.FullName, name.Name + ".dll");
        File.WriteAllBytes(file, bytes.ToArray());
        return file;
    }
}
