using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// Defaults.Taken: 按文件路径判断, 已装进默认 ALC 的文件和 TPA 清单里的文件都归默认 ALC 一侧,
// 由 Default 装载, 不进按 dll 建的 ALC: 同一份装两次, 同一个类型会变成两套, 跨界传参直接炸。
// 只认路径不认名字: 同一个 dll 拷到别处的副本不算占用(部署约定同一个 dll 不放多份)
public class DefaultsTests
{
    public DefaultsTests()
    {
        Samples.RequireAll();
    }

    [Fact]
    public void 运行包_优先根框架清单_独立发布按分号分隔且只认运行包()
    {
        var dir = Directory.CreateTempSubdirectory("aix-manifests-");
        try
        {
            var framework = Manifest("package");
            var runtime = Manifest("runtimepack");
            var names = RuntimeAssets.Read(framework, $"{runtime};{framework}");
            Assert.Contains("package", names);
            Assert.DoesNotContain("runtimepack", names);
            names = RuntimeAssets.Read("", $"{framework};{runtime}");
            Assert.Contains("runtimepack", names);
            Assert.DoesNotContain("package", names);
        }
        finally { dir.Delete(true); }

        string Manifest(string type)
        {
            var path = Path.Combine(dir.FullName, $"{type}.deps.json");
            File.WriteAllText(path, $$"""
                {
                  "runtimeTarget": { "name": "target" },
                  "targets": { "target": { "lib": { "runtime": { "System.Private.CoreLib.dll": {}, "{{type}}.dll": {} } } } },
                  "libraries": { "lib": { "type": "{{type}}" } }
                }
                """);
            return path;
        }
    }

    [Fact]
    public void 占用_已装进默认ALC的文件()
    {
        // 来源一: 已装进默认 ALC 的文件。SampleC 的拷贝在独立临时目录里、不在 TPA 清单里,
        // Taken 为真就只能来自这条来源(怎么装进去的见 Samples.CInDefault)
        var copy = Samples.CInDefault;
        Assert.DoesNotContain(copy, Defaults.FrameworkAssemblies(), StringComparer.OrdinalIgnoreCase);
        // 前提(Windows): 装入时用的正斜杠写法被 Location 原样记着, 下面的比较两侧写法不同
        var loaded = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "SampleC"
                                                                          && AssemblyLoadContext.GetLoadContext(a) == AssemblyLoadContext.Default);
        if (OperatingSystem.IsWindows()) Assert.NotEqual(copy, loaded.Location);

        Assert.True(Defaults.Taken(copy));
        Assert.Equal(OperatingSystem.IsWindows(), Defaults.Taken(copy.ToUpperInvariant()));
    }

    [Fact]
    public void 占用_TPA清单里的框架文件()
    {
        // 来源二: TPA(Trusted Platform Assemblies)清单里的全路径。
        // 挑件有讲究: System.Runtime/System.Linq 这类早被测试框架装进 Default, 撞的是
        // 已装那条来源分不出来; 得挑本进程不会去用的框架件, 前置断言它确实没装,
        // Taken 为真就只能来自 TPA 清单这条来源
        const string name = "System.IO.Pipes.AccessControl";
        Assert.DoesNotContain(name, AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name));
        var file = Defaults.FrameworkAssemblies()
            .Single(f => string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase));

        Assert.True(Defaults.Taken(file));
        Assert.Equal(OperatingSystem.IsWindows(), Defaults.Taken(file.ToLowerInvariant()));
    }

    [Fact]
    public void 名字_TPA清单里的按文件名认_不区分大小写()
    {
        // 名字在 TPA 清单里 = 有个 TPA 文件的文件名(去掉 .dll)就是它, 与运行时按名字查 TPA 同一口径
        Assert.True(Defaults.IsFrameworkName("System.Net.Ping"));
        Assert.True(Defaults.IsFrameworkName("SYSTEM.NET.PING"));
        Assert.False(Defaults.IsFrameworkName("SampleC"));
    }

    [Fact]
    public void 不占用_两侧来源都没有的路径()
    {
        Assert.False(Defaults.Taken(Path.Combine(Path.GetTempPath(), "aix-no-such", "NoSuch.dll")));
    }

    [Fact]
    public void 不占用_默认ALC里有动态程序集时判断照常()
    {
        // 动态生成的程序集(Emit、表达式编译)也挂在默认 ALC 上, 没有文件(Location 为空串):
        // 不算占用, 也不能让判断抛错(空串交给 GetFullPath 会抛)
        AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("AixDynamicProbe"), AssemblyBuilderAccess.Run);
        Assert.Contains(AssemblyLoadContext.Default.Assemblies, a => a.IsDynamic);

        Assert.False(Defaults.Taken(Path.Combine(Path.GetTempPath(), "aix-no-such", "NoSuch.dll")));
    }

    [Fact]
    public void 不占用_默认侧文件拷到别处的副本()
    {
        // 只认路径: 测试程序集拷一份到临时目录, 内容一样也不算占用
        var dir = Path.Combine(TempDir.Create(), "defaults-copy");
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, "Aix.Alc.Tests.dll");
        File.Copy(typeof(DefaultsTests).Assembly.Location, copy, true);

        Assert.False(Defaults.Taken(copy));
    }
}
