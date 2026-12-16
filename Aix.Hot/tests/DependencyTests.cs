using System.Text.Json;
using Xunit;

// 检查热更类库的运行时依赖，防止共享规则把编译器或服务运行时带进来。

namespace Aix.Hot.Tests;

public class DependencyTests
{
    private static readonly string[] ForbiddenFamilies =
    [
        "Aix.Dev", "Aix.Analyzer", "Aix.Cli", "Aix.Core", "Aix.Hosting",
        "Proto.Actor", "Microsoft.CodeAnalysis", "Microsoft.Build"
    ];

    [Fact]
    public void 热更类库的运行时依赖不包含开发工具或服务运行时()
    {
        var names = RuntimeLibraries();
        Assert.Contains("Aix.Hot", names);
        Assert.DoesNotContain(names, IsForbidden);
    }

    [Theory]
    [InlineData("aix", true)]
    [InlineData("aix.Reference", true)]
    [InlineData("Aix.Alc", false)]
    [InlineData("Microsoft.CodeAnalysis.CSharp", true)]
    public void 依赖检查区分启动器名称和程序集前缀(string name, bool forbidden)
    {
        Assert.Equal(forbidden, IsForbidden(name));
    }

    private static string[] RuntimeLibraries()
    {
        // 只读类库自己的清单，避免把测试框架的依赖也算进去。
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var path = Path.Combine(output.FullName, "..", "..", "Aix.Hot", output.Name, "Aix.Hot.deps.json");
        using var deps = JsonDocument.Parse(File.ReadAllText(path));
        return deps.RootElement.GetProperty("libraries").EnumerateObject()
            .Select(library => library.Name.Split('/')[0]).ToArray();
    }

    private static bool IsForbidden(string name)
    {
        // 启动器的程序集名是 aix，按前缀匹配会把所有 Aix.* 都算进去。
        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        if (name.Equals("aix", comparison) || name.Equals("aix.Reference", comparison)) return true;

        return ForbiddenFamilies.Any(prefix => name.Equals(prefix, comparison)
                                               || name.StartsWith(prefix + ".", comparison));
    }
}
