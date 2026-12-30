using System.Text.Json;

namespace Aix.Alc;

// 识别 .NET 运行时自带的程序集，区分运行时依赖和应用依赖。
internal static class RuntimeAssets
{
    // 当前进程使用的 .NET 运行时程序集名称。
    private static readonly Lazy<HashSet<string>> Names = new(() => Read(
        AppContext.GetData("FX_DEPS_FILE") as string, AppContext.GetData("APP_CONTEXT_DEPS_FILES") as string ?? ""));

    // 判断指定简单名是否属于 .NET 运行时。
    internal static bool Contains(string name) => Names.Value.Contains(name);

    // 从依赖清单中找出提供核心库的运行时包，返回其中的托管程序集名称。
    internal static HashSet<string> Read(string? framework, string manifests)
    {
        // 自包含发布没有单独的框架清单，需从应用依赖清单中找出运行时包。
        // APP_CONTEXT_DEPS_FILES 在各平台都用分号分隔路径。
        string[] files = !string.IsNullOrEmpty(framework) ? [framework] : manifests.Split(';', StringSplitOptions.RemoveEmptyEntries);
        var core = typeof(object).Assembly.GetName().Name + ".dll";
        foreach (var file in files)
        {
            if (!File.Exists(file)) continue;
            using var stream = File.OpenRead(file);
            using var doc = JsonDocument.Parse(stream);
            var root = doc.RootElement;
            var target = root.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
            var libraries = root.GetProperty("libraries");
            foreach (var package in root.GetProperty("targets").GetProperty(target).EnumerateObject())
            {
                if (!package.Value.TryGetProperty("runtime", out var assets)) continue;
                if (string.IsNullOrEmpty(framework) && libraries.GetProperty(package.Name).GetProperty("type").GetString() != "runtimepack")
                    continue;
                if (!assets.TryGetProperty(core, out _)) continue;
                return assets.EnumerateObject().Select(asset => Path.GetFileNameWithoutExtension(asset.Name))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
        }
        throw new InvalidOperationException("Cannot identify the runtime pack from the active dependency manifests.");
    }
}
