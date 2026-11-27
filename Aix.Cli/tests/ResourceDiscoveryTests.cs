using Aix.Cli.Commands;
using Xunit;

namespace Aix.Cli.Tests;

public class ResourceDiscoveryTests
{
#if DEBUG
    private const string Configuration = "debug";
#else
    private const string Configuration = "release";
#endif

    [Fact]
    public void ResourceLibrariesWithSeveralCulturesKeepCoreCommandsWithoutDiagnostics() =>
        AssertDiscovery(includeMains: true);

    [Fact]
    public void SatellitesWithoutParentMainAreIgnoredWithoutDiagnostics() =>
        AssertDiscovery(includeMains: false);

    private static void AssertDiscovery(bool includeMains)
    {
        var directory = Path.Combine(Path.GetTempPath(), "aix-resource-discovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var previousError = Console.Error;
        using var diagnostics = new StringWriter();
        try
        {
            CopyFixtures(directory, includeMains);
            // 同一进程里别的测试可能已加载过样例, 只检查本次发现没有新增运行时程序集。
            var before = AppDomain.CurrentDomain.GetAssemblies().ToHashSet();
            Console.SetError(diagnostics);
            var commands = Discover.Scan(directory);
            Assert.Contains("help", commands.Keys);
            Assert.Contains("version", commands.Keys);
            Assert.Empty(diagnostics.ToString());
            Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies().Except(before),
                assembly => assembly.GetName().Name is "ResourceSatelliteEn" or "ResourceSatelliteFr"
                    or "ResourceSatelliteEn.resources" or "ResourceSatelliteFr.resources");
        }
        finally
        {
            Console.SetError(previousError);
            Directory.Delete(directory, true);
        }
    }

    private static void CopyFixtures(string destination, bool includeMains)
    {
        foreach (var project in new[] { "ResourceSatelliteEn", "ResourceSatelliteFr" })
        {
            var source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", project, Configuration));
            var main = Path.Combine(source, project + ".dll");
            Assert.True(File.Exists(main), $"Resource fixture not found: '{main}'; build '{project}.csproj' first.");
            if (includeMains) File.Copy(main, Path.Combine(destination, project + ".dll"));
            foreach (var culture in new[] { "en", "fr", "de" })
            {
                var satellite = Path.Combine(source, culture, project + ".resources.dll");
                Assert.True(File.Exists(satellite), $"Resource fixture not found: '{satellite}'.");
                var target = Path.Combine(destination, culture);
                Directory.CreateDirectory(target);
                File.Copy(satellite, Path.Combine(target, project + ".resources.dll"));
            }
        }
    }
}
