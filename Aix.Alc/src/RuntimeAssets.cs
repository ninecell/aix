using System.Text.Json;

namespace Aix.Alc;

// 启动器的可见名单还包含应用依赖。只有提供 CoreLib 的运行包中的托管资产才自动共享。
internal static class RuntimeAssets
{
    private static readonly Lazy<HashSet<string>> Names = new(() => Read(
        AppContext.GetData("FX_DEPS_FILE") as string, AppContext.GetData("APP_CONTEXT_DEPS_FILES") as string ?? ""));

    internal static bool Contains(string name) => Names.Value.Contains(name);

    internal static HashSet<string> Read(string? framework, string manifests)
    {
        // 依赖框架运行时直接读根框架清单。独立发布没有该路径，宿主在所有平台都用分号分隔清单。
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
