using System.Reflection;
using System.Reflection.Emit;
using Aix.Alc;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cmd.Tests;

// 用独立程序集验证命令发现只识别实际契约，并能一次报告不同类型的错误。
public sealed class CommandDiscoveryTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-command-discovery-");

    public void Dispose() => _dir.Delete(true);

    // 保存测试声明，不将动态生成的文件装入运行时。
    private string Sample(string name, Action<ModuleBuilder> define)
    {
        var builder = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        define(builder.DefineDynamicModule(name));
        var path = Path.Combine(_dir.FullName, name + ".dll");
        builder.Save(path);
        return path;
    }

    // 创建与真正的特性全名相同、但来自不同程序集的特性。
    private static ConstructorInfo Lookalike(ModuleBuilder module, Type attribute)
    {
        var type = module.DefineType(attribute.FullName!, TypeAttributes.Public, typeof(Attribute));
        var parameters = attribute.GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToArray();
        var constructor = type.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, parameters);
        var il = constructor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(Attribute).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single());
        il.Emit(OpCodes.Ret);
        return type.CreateType().GetConstructors().Single();
    }

    private static CustomAttributeBuilder CommandMarker(string name) =>
        new(typeof(CommandAttribute).GetConstructor([typeof(string)])!, [name]);

    // 只提供扫描所需的命令契约和样例，不从测试目录补齐其他依赖。
    private static CommandTree Scan(params string[] paths) =>
        CommandDiscover.Scan(Assemblies.FromFiles([typeof(Command).Assembly.Location, .. paths]));

    [Fact]
    public void 同名命令特性不是框架命令_同一文件中的真实命令仍能发现()
    {
        var file = Sample("Mixed", module =>
        {
            var fake = Lookalike(module, typeof(CommandAttribute));
            var unrelated = module.DefineType("Other", TypeAttributes.Public);
            unrelated.SetCustomAttribute(new CustomAttributeBuilder(fake, ["fake"]));
            unrelated.CreateType();
            var valid = DefineCommand(module, "Real", "real");
            DefineAction(valid, "Run");
            valid.CreateType();
        });
        using var commands = Scan(file);
        Assert.Equal("real", Assert.Single(commands).Name);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "Mixed");
    }

    [Fact]
    public void 其他库提供的同名特性不要求额外部署命令契约()
    {
        ConstructorInfo? marker = null;
        var library = Sample("OtherLibrary", module => marker = Lookalike(module, typeof(CommandAttribute)));
        var plugin = Sample("OtherPlugin", module =>
        {
            var type = module.DefineType("NotACommand", TypeAttributes.Public);
            type.SetCustomAttribute(new CustomAttributeBuilder(Assert.IsAssignableFrom<ConstructorInfo>(marker), ["other"]));
            type.CreateType();
        });
        using var tree = CommandDiscover.Scan(Assemblies.FromFiles([library, plugin]));
        Assert.Empty(tree);
    }

    [Fact]
    public void 真正的选项对象与系统标量重名时仍按选项构造函数解析()
    {
        var file = Sample("OptionNames", module =>
        {
            var options = module.DefineType("System.String", TypeAttributes.Public);
            options.SetCustomAttribute(new CustomAttributeBuilder(typeof(OptionsAttribute).GetConstructor(Type.EmptyTypes)!, []));
            var ctor = options.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(int)]);
            ctor.DefineParameter(1, ParameterAttributes.None, "count");
            var il = ctor.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
            il.Emit(OpCodes.Ret);
            var command = DefineCommand(module, "Test", "test");
            DefineAction(command, "Run", parameter: options.CreateType()).DefineParameter(1, ParameterAttributes.None, "input");
            command.CreateType();
        });
        using var tree = Scan(file);
        var action = Assert.Single(Assert.Single(tree).Actions);
        Assert.Equal("count", Assert.Single(action.Args).Name);
    }

    [Fact]
    public void 父命令重复标注只报告一次_不按嵌套子命令数量重复报错()
    {
        var file = Sample("Duplicates", module =>
        {
            var parent = module.DefineType("Root", TypeAttributes.Public);
            parent.SetCustomAttribute(CommandMarker("first"));
            parent.SetCustomAttribute(CommandMarker("second"));
            foreach (var name in new[] { "Left", "Right" })
            {
                var child = parent.DefineNestedType(name, TypeAttributes.NestedPublic);
                child.SetCustomAttribute(CommandMarker(name));
                child.CreateType();
            }
            parent.CreateType();
        });
        var error = Assert.Throws<AlcException>(() => Scan(file));
        Assert.Equal("Root: duplicate CommandAttribute", Assert.Single(error.Problems));
    }

    [Fact]
    public void 重复标注的中间命令不会让显式指定它的子命令误认祖父()
    {
        var file = Sample("Nested", module =>
        {
            var root = module.DefineType("Root", TypeAttributes.Public);
            root.SetCustomAttribute(CommandMarker("root"));
            var parent = root.DefineNestedType("Parent", TypeAttributes.NestedPublic);
            parent.SetCustomAttribute(CommandMarker("first"));
            parent.SetCustomAttribute(CommandMarker("second"));
            var child = parent.DefineNestedType("Child", TypeAttributes.NestedPublic);
            child.SetCustomAttribute(new CustomAttributeBuilder(typeof(CommandAttribute).GetConstructor([typeof(string)])!,
                ["child"], [typeof(CommandAttribute).GetProperty(nameof(CommandAttribute.Parent))!], [parent]));
            child.CreateType();
            parent.CreateType();
            root.CreateType();
        });
        var error = Assert.Throws<AlcException>(() => Scan(file));
        Assert.Equal("Root+Parent: duplicate CommandAttribute", Assert.Single(error.Problems));
    }

    [Fact]
    public void 非类上的命令标注不参与命令契约校验()
    {
        var file = Sample("InvalidTargets", module =>
        {
            var type = module.DefineType("NotAClass", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
            type.SetCustomAttribute(CommandMarker("first"));
            type.SetCustomAttribute(CommandMarker("second"));
            var nested = type.DefineNestedType("Nested", TypeAttributes.NestedPublic, typeof(Command));
            DefineCommand(nested, CommandMarker("nested"), null);
            DefineAction(nested, "Run");
            nested.CreateType();
            type.CreateType();
        });
        using var commands = Scan(file);
        Assert.Equal("nested", Assert.Single(commands).Name);
    }

    [Fact]
    public void 同一参数重复声明说明特性时报告命令方法和特性名()
    {
        var file = Sample("DuplicateDescriptions", module =>
        {
            var type = DefineCommand(module, "OptionsDemo", "demo");
            var parameter = DefineAction(type, "Run", parameter: typeof(int)).DefineParameter(1, ParameterAttributes.None, "count");
            var marker = typeof(DescAttribute).GetConstructor([typeof(string)])!;
            parameter.SetCustomAttribute(new CustomAttributeBuilder(marker, ["first"]));
            parameter.SetCustomAttribute(new CustomAttributeBuilder(marker, ["second"]));
            type.CreateType();
        });
        var error = Assert.Throws<AlcException>(() => Scan(file));
        var problem = Assert.Single(error.Problems);
        Assert.Contains("OptionsDemo.Run", problem);
        Assert.Contains("count", problem);
        Assert.Contains("DescAttribute", problem);
    }

    [Fact]
    public void 同名动作和说明特性不参与命令发现()
    {
        var file = Sample("Actions", module =>
        {
            var fakeAction = Lookalike(module, typeof(ActionAttribute));
            var fakeDesc = Lookalike(module, typeof(DescAttribute));
            var type = DefineCommand(module, "Real", "real");
            DefineAction(type, "NotAnAction", fakeAction);
            var method = DefineAction(type, "Run", parameter: typeof(int));
            method.DefineParameter(1, ParameterAttributes.None, "count")
                .SetCustomAttribute(new CustomAttributeBuilder(fakeDesc, ["not a description"]));
            type.CreateType();
        });
        using var commands = Scan(file);
        var action = Assert.Single(Assert.Single(commands).Actions);
        Assert.Equal("Run", action.Name);
        Assert.Empty(Assert.Single(action.Args).Desc);
    }

    [Fact]
    public void 同名基类和上下文不能满足命令构造要求()
    {
        var file = Sample("WrongTypes", module =>
        {
            var fakeBase = module.DefineType(typeof(Command).FullName!, TypeAttributes.Public);
            fakeBase.DefineDefaultConstructor(MethodAttributes.Public);
            var wrongBase = module.DefineType("WrongBase", TypeAttributes.Public, fakeBase.CreateType());
            wrongBase.SetCustomAttribute(CommandMarker("wrong-base"));
            DefineAction(wrongBase, "Run");
            wrongBase.CreateType();

            var fakeContext = module.DefineType(typeof(CommandContext).FullName!, TypeAttributes.Public).CreateType();
            var wrongCtor = DefineCommand(module, "WrongConstructor", "wrong-ctor", fakeContext);
            DefineAction(wrongCtor, "Run");
            wrongCtor.CreateType();
        });
        var error = Assert.Throws<AlcException>(() => Scan(file));
        Assert.Equal(2, error.Problems.Count);
        Assert.Contains(error.Problems, p => p.Contains("WrongBase") && p.Contains("does not inherit"));
        Assert.Contains(error.Problems, p => p.Contains("WrongConstructor") && p.Contains("public constructor"));
    }

    [Fact]
    public void 已匹配命令构造函数后不解析无关重载的依赖()
    {
        var file = Sample("ExtraConstructor", module =>
        {
            var type = DefineCommand(module, "Valid", "valid");
            // 此重载不参与命令执行，扫描集合中也不提供它的参数类型所在的 xunit.core。
            var other = type.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(FactAttribute)]);
            var il = other.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Call, typeof(Command).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single());
            il.Emit(OpCodes.Ret);
            DefineAction(type, "Run");
            type.CreateType();
        });
        using var tree = Scan(file);
        Assert.Equal("valid", Assert.Single(tree).Name);
    }

    [Fact]
    public void 命令构造函数只有固定参数匹配但带有可变参数时拒绝登记()
    {
        var file = Sample("VarArgs", module =>
        {
            var type = module.DefineType("VarArgsCommand", TypeAttributes.Public, typeof(Command));
            type.SetCustomAttribute(CommandMarker("varargs"));
            var ctor = type.DefineConstructor(MethodAttributes.Public, CallingConventions.VarArgs, [typeof(CommandContext)]);
            var il = ctor.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, typeof(Command).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single());
            il.Emit(OpCodes.Ret);
            DefineAction(type, "Run");
            type.CreateType();
        });
        var error = Assert.Throws<AlcException>(() => Scan(file));
        Assert.Contains("public constructor", Assert.Single(error.Problems));
    }

    [Fact]
    public void 同名选项特性不能把普通参数当成选项对象()
    {
        var file = Sample("WrongOptions", module =>
        {
            var fake = Lookalike(module, typeof(OptionsAttribute));
            var options = module.DefineType("Input", TypeAttributes.Public);
            options.SetCustomAttribute(new CustomAttributeBuilder(fake, []));
            var type = DefineCommand(module, "Real", "real");
            DefineAction(type, "Run", parameter: options.CreateType())
                .DefineParameter(1, ParameterAttributes.None, "input");
            type.CreateType();
        });
        var error = Assert.Throws<AlcException>(() => Scan(file));
        Assert.Contains("parameter 'input' type Input is not supported", Assert.Single(error.Problems));
    }

    [Fact]
    public void 父命令必须来自指定的程序集_不能挂到另一个同名类型下()
    {
        var parent = Sample("Parent", module =>
        {
            var type = DefineCommand(module, "Root", "root");
            DefineAction(type, "Run");
            type.CreateType();
        });
        var child = Sample("Child", module =>
        {
            var other = module.DefineType("Root", TypeAttributes.Public).CreateType();
            var marker = new CustomAttributeBuilder(typeof(CommandAttribute).GetConstructor([typeof(string)])!,
                ["child"], [typeof(CommandAttribute).GetProperty(nameof(CommandAttribute.Parent))!], [other]);
            var type = DefineCommand(module, "Leaf", marker);
            DefineAction(type, "Run");
            type.CreateType();
        });
        var error = Assert.Throws<Exception>(() => Scan(parent, child));
        Assert.Contains("parent type 'Root' is not a scanned command", error.Message);
    }

    [Fact]
    public void 命令文件缺少依赖时仍报告同文件和其他文件里的声明错误()
    {
        var first = Sample("First", module =>
        {
            var missing = module.DefineType("NeedsDependency", TypeAttributes.Public);
            missing.SetCustomAttribute(new CustomAttributeBuilder(typeof(FactAttribute).GetConstructor(Type.EmptyTypes)!, []));
            missing.SetCustomAttribute(CommandMarker("missing"));
            missing.CreateType();
            Invalid(module, "BadOne");
        });
        var second = Sample("Second", module => Invalid(module, "BadTwo"));
        var error = Assert.Throws<AlcException>(() => Scan(first, second));
        Assert.Equal(3, error.Problems.Count);
        Assert.Contains(error.Problems, p => p.Contains("NeedsDependency") && p.Contains("First") && p.Contains("xunit.core"));
        Assert.Contains(error.Problems, p => p.Contains("BadOne") && p.Contains("whitespace"));
        Assert.Contains(error.Problems, p => p.Contains("BadTwo") && p.Contains("whitespace"));

        static void Invalid(ModuleBuilder module, string name)
        {
            var type = module.DefineType(name, TypeAttributes.Public);
            type.SetCustomAttribute(CommandMarker("bad name"));
            type.CreateType();
        }
    }

    [Fact]
    public void 没有命令声明的库不因无关类型缺少特性依赖而阻止命令发现()
    {
        var file = Sample("Unrelated", module =>
        {
            var type = module.DefineType("Plain", TypeAttributes.Public);
            type.SetCustomAttribute(new CustomAttributeBuilder(typeof(FactAttribute).GetConstructor(Type.EmptyTypes)!, []));
            type.CreateType();
        });
        using var tree = Scan(file);
        Assert.Empty(tree);
    }

    private sealed class GenericMarkerAttribute<T> : Attribute;

    [Fact]
    public void 泛型特性不会让无关程序集参与命令扫描()
    {
        var file = Sample("GenericMarker", module =>
        {
            var type = module.DefineType("Plain", TypeAttributes.Public);
            type.SetCustomAttribute(new CustomAttributeBuilder(typeof(GenericMarkerAttribute<int>).GetConstructor(Type.EmptyTypes)!, []));
            type.CreateType();
        });
        // 未提供泛型特性所在的测试程序集，命令发现不应尝试解析它。
        using var tree = Scan(file);
        Assert.Empty(tree);
    }

    [Fact]
    public void 同一程序集的普通类缺少特性依赖不阻止命令发现()
    {
        var file = Sample("MixedDeclarations", module =>
        {
            var unrelated = module.DefineType("Plain", TypeAttributes.Public);
            unrelated.SetCustomAttribute(new CustomAttributeBuilder(typeof(FactAttribute).GetConstructor(Type.EmptyTypes)!, []));
            unrelated.CreateType();
            var command = DefineCommand(module, "Valid", "valid");
            DefineAction(command, "Run");
            command.CreateType();
        });
        using var tree = Scan(file);
        Assert.Equal("valid", Assert.Single(tree).Name);
    }

    [Fact]
    public void 缺少命令契约时逐类型报告错误_空集合无需命令契约()
    {
        using var empty = CommandDiscover.Scan(Assemblies.FromFiles([]));
        Assert.Empty(empty);
        var file = Sample("MissingContract", module =>
        {
            DefineCommand(module, "First", "first").CreateType();
            DefineCommand(module, "Second", "second").CreateType();
        });
        var error = Assert.Throws<AlcException>(() => CommandDiscover.Scan(Assemblies.FromFiles([file])));
        Assert.Equal(2, error.Problems.Count);
        Assert.All(error.Problems, message => Assert.Contains("Aix.Cmd", message));
        Assert.Contains(error.Problems, message => message.Contains("First"));
        Assert.Contains(error.Problems, message => message.Contains("Second"));
    }

    private static TypeBuilder DefineCommand(ModuleBuilder module, string typeName, string name, Type? context = null) =>
        DefineCommand(module, typeName, CommandMarker(name), context);

    // 生成可供扫描的命令类，允许单独替换构造参数类型或父命令声明。
    private static TypeBuilder DefineCommand(ModuleBuilder module, string typeName, CustomAttributeBuilder marker,
        Type? context = null)
    {
        var type = module.DefineType(typeName, TypeAttributes.Public, typeof(Command));
        return DefineCommand(type, marker, context);
    }

    private static TypeBuilder DefineCommand(TypeBuilder type, CustomAttributeBuilder marker, Type? context)
    {
        type.SetCustomAttribute(marker);
        var ctor = type.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [context ?? typeof(CommandContext)]);
        var il = ctor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(context is null ? OpCodes.Ldarg_1 : OpCodes.Ldnull);
        il.Emit(OpCodes.Call, typeof(Command).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single());
        il.Emit(OpCodes.Ret);
        return type;
    }

    private static MethodBuilder DefineAction(TypeBuilder type, string name, ConstructorInfo? marker = null,
        Type? parameter = null)
    {
        var method = type.DefineMethod(name, MethodAttributes.Public, typeof(int), parameter is null ? [] : [parameter]);
        marker ??= typeof(ActionAttribute).GetConstructor([typeof(string)])!;
        method.SetCustomAttribute(new CustomAttributeBuilder(marker, [""]));
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);
        return method;
    }
}
