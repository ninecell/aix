using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using Aix.Alc;
using Xunit;

namespace Aix.Alc.Tests;

// 验证默认环境按文件路径判断归属，按简单名查找启动器指定的程序集。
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
        // 副本不在启动器清单中，只有实际加载后才归默认环境管理。
        var copy = Samples.CInDefault;
        Assert.DoesNotContain(copy, Defaults.FrameworkAssemblies(), StringComparer.OrdinalIgnoreCase);
        // Windows 会保留加载时的斜杠写法，比较路径时必须先统一格式。
        var loaded = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "SampleC"
                                                                          && AssemblyLoadContext.GetLoadContext(a) == AssemblyLoadContext.Default);
        if (OperatingSystem.IsWindows()) Assert.NotEqual(copy, loaded.Location);

        Assert.True(Defaults.Taken(copy));
        Assert.Equal(OperatingSystem.IsWindows(), Defaults.Taken(copy.ToUpperInvariant()));
    }

    [Fact]
    public void 占用_TPA清单里的框架文件()
    {
        // 选一个尚未加载的程序集，确认仅凭启动器清单也能判断文件归属。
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
        // 这里查的是启动器指定的文件名，不是已经加载的程序集列表。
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
        // 动态程序集没有文件路径，不能对它的空路径调用 GetFullPath。
        AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("AixDynamicProbe"), AssemblyBuilderAccess.Run);
        Assert.Contains(AssemblyLoadContext.Default.Assemblies, a => a.IsDynamic);

        Assert.False(Defaults.Taken(Path.Combine(Path.GetTempPath(), "aix-no-such", "NoSuch.dll")));
    }

    [Fact]
    public void 不占用_默认侧文件拷到别处的副本()
    {
        // 即使内容相同，临时目录中的副本也不属于默认环境。
        var dir = Path.Combine(TempDir.Create(), "defaults-copy");
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, "Aix.Alc.Tests.dll");
        File.Copy(typeof(DefaultsTests).Assembly.Location, copy, true);

        Assert.False(Defaults.Taken(copy));
    }
}
