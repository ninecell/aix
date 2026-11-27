using System.Globalization;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Resources;
using System.Runtime.Loader;
using Xunit;

namespace Aix.Alc.Tests;

public class ResourceTests
{
    [Fact]
    public void MetadataDefaultsToEmbeddedResources()
    {
        var metadata = new Metadata("unused", "Unused", new Version(1, 0), Guid.NewGuid(), []);
        Assert.Equal("", metadata.Culture);
        Assert.Equal("", metadata.NeutralCulture);
        Assert.Equal(UltimateResourceFallbackLocation.MainAssembly, metadata.FallbackLocation);
    }

    [Theory]
    [InlineData("ResourceNoAttribute", "", UltimateResourceFallbackLocation.MainAssembly)]
    [InlineData("ResourceOneArgument", "en", UltimateResourceFallbackLocation.MainAssembly)]
    [InlineData("ResourceMainAssembly", "en", UltimateResourceFallbackLocation.MainAssembly)]
    [InlineData("ResourceSatelliteEn", "en", UltimateResourceFallbackLocation.Satellite)]
    [InlineData("ResourceSatelliteFr", "fr", UltimateResourceFallbackLocation.Satellite)]
    public void ReadsCultureAndDeclarationWithoutLoading(string project, string neutral,
        UltimateResourceFallbackLocation location) => Isolated(() =>
    {
        var before = AppDomain.CurrentDomain.GetAssemblies().ToHashSet();
        var file = ResourceFixtures.MainFile(project);
        var metadata = Assert.IsType<Metadata>(Metadata.Read(file));
        Assert.Equal(project, metadata.Name);
        Assert.Equal("", metadata.Culture);
        Assert.Equal(neutral, metadata.NeutralCulture);
        Assert.Equal(location, metadata.FallbackLocation);
        using var stream = File.OpenRead(file);
        var streamed = Assert.IsType<Metadata>(Metadata.Read(file, stream));
        Assert.Equal(neutral, streamed.NeutralCulture);
        Assert.Equal(location, streamed.FallbackLocation);
        Assert.Equal(0L, stream.Position);
        var translation = Assert.IsType<Metadata>(Metadata.Read(ResourceFixtures.Satellite(project, "de")));
        Assert.Equal(project + ".resources", translation.Name);
        Assert.Equal("de", translation.Culture);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies().Except(before),
            assembly => assembly.GetName().Name?.StartsWith(project, StringComparison.Ordinal) == true);
        Assert.Empty(Registry.Metas());
        Assert.Empty(Registry.Assemblies());
    });

    [Theory]
    [InlineData("ResourceNoAttribute")]
    [InlineData("ResourceOneArgument")]
    [InlineData("ResourceMainAssembly")]
    public void EmbeddedFallbackIgnoresTranslationsAndUiCulture(string project) => Isolated(() =>
    {
        Assert.Empty(Scanner.Scan([ResourceFixtures.Directory(project)]));
        var before = AppDomain.CurrentDomain.GetAssemblies().ToHashSet();
        var main = Registry.Require(ResourceFixtures.MainFile(project));
        Assert.Equal("embedded-default", GetUsingUiCulture(main, "de-DE"));
        Assert.Equal("embedded-default", Get(main, "de"));
        Assert.Equal("embedded-default", Get(main, "ja-JP"));
        Assert.True(Context(main).IsCollectible);
        Assert.NotSame(AssemblyLoadContext.Default, Context(main));
        Assert.Null(Registry.GetMeta(project + ".resources"));
        Assert.Null(Registry.GetAssembly(project + ".resources"));
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies().Except(before),
            assembly => assembly.GetName().Name == project + ".resources");
        Assert.Same(main, Assert.Single(Registry.Assemblies()));
    });

    [Theory]
    [InlineData("ResourceSatelliteEn", "en", "en-default")]
    [InlineData("ResourceSatelliteFr", "fr", "fr-default")]
    public void DeclaredSatelliteIsPrivateCollectibleAndReused(string project, string neutral, string expected)
        => Isolated(() =>
    {
        Assert.Empty(Scanner.Scan([ResourceFixtures.Directory(project)]));
        var main = Registry.Require(ResourceFixtures.MainFile(project));
        Assert.Equal(expected, GetUsingUiCulture(main, "ja-JP"));
        foreach (var culture in new[] { "", neutral, "de", "de-DE", "en-US", "fr-CA" })
            Assert.Equal(expected, Get(main, culture));
        var satellite = main.GetSatelliteAssembly(new CultureInfo(neutral));
        Assert.Equal(project + ".resources", satellite.GetName().Name);
        Assert.Equal(neutral, satellite.GetName().CultureName);
        Assert.Equal(main.GetName().Version, satellite.GetName().Version);
        Assert.True(Context(main).IsCollectible);
        Assert.True(Context(satellite).IsCollectible);
        Assert.NotSame(Context(main), Context(satellite));
        Assert.NotSame(AssemblyLoadContext.Default, Context(satellite));
        Assert.Same(main, Assert.Single(Context(main).Assemblies));
        Assert.Same(satellite, Assert.Single(Context(satellite).Assemblies));
        Assert.Same(satellite, main.GetSatelliteAssembly(new CultureInfo(neutral)));
        Assert.Throws<FileNotFoundException>(() => Context(main).LoadFromAssemblyName(
            new AssemblyName { Name = "NotTheOwner.resources", CultureName = neutral }));
        Assert.Null(Registry.GetMeta(project + ".resources"));
        Assert.Null(Registry.GetAssembly(project + ".resources"));
        Assert.Same(main, Assert.Single(Registry.Assemblies()));
        Assert.Single(Registry.Metas());
    });

    [Fact]
    public void ScanningSeveralCulturesDoesNotReportTranslationDuplicates() => Isolated(() =>
    {
        var projects = new[] { "ResourceNoAttribute", "ResourceOneArgument", "ResourceMainAssembly",
            "ResourceSatelliteEn", "ResourceSatelliteFr" };
        Assert.Empty(Scanner.Scan(projects.Select(ResourceFixtures.Directory).ToArray()));
        Assert.Equal(projects.Order(), Registry.Metas().Keys.Order());
        Assert.All(Registry.Metas().Values, metadata => Assert.Equal("", metadata.Culture));
        Assert.Empty(Registry.Assemblies());
    });

    [Theory]
    [InlineData("ResourceSatelliteEn", "en")]
    [InlineData("ResourceSatelliteEn", "de")]
    [InlineData("ResourceSatelliteFr", "fr")]
    public void DirectSatelliteRequireAndLoadAreRejected(string project, string culture) => Isolated(() =>
    {
        var file = ResourceFixtures.Satellite(project, culture);
        foreach (var load in new Func<string, Assembly>[] { Registry.Require, Registry.Load })
        {
            var error = Assert.ThrowsAny<Exception>(() => load(file));
            Assert.Contains("satellite", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(culture, error.Message);
            Assert.Contains(file, error.Message);
        }
        Assert.Empty(Registry.Metas());
        Assert.Empty(Registry.Assemblies());
    });

    [Theory]
    [InlineData("missing")]
    [InlineData("corrupt")]
    [InlineData("wrong-culture")]
    [InlineData("wrong-name")]
    [InlineData("invalid-resource-section")]
    public void InvalidRequiredSatelliteReportsMainCultureAndPath(string fault) => Isolated(() =>
    {
        using var deployment = new ResourceDeployment("ResourceSatelliteEn");
        var satellite = Path.Combine(deployment.Root, "en", "ResourceSatelliteEn.resources.dll");
        switch (fault)
        {
            case "missing": File.Delete(satellite); break;
            case "corrupt": File.WriteAllText(satellite, "not a managed assembly"); break;
            case "wrong-culture":
                File.Copy(ResourceFixtures.Satellite("ResourceSatelliteEn", "de"), satellite, true); break;
            case "wrong-name":
                File.Copy(ResourceFixtures.Satellite("ResourceSatelliteFr", "en"), satellite, true); break;
            case "invalid-resource-section":
                CorruptHeader(satellite, 24, BitConverter.GetBytes(int.MaxValue)); break;
        }
        var problems = Scanner.Scan([deployment.Root]);
        Assert.Contains(problems, problem => problem.Contains(deployment.Main, StringComparison.Ordinal)
                                            && problem.Contains(satellite, StringComparison.Ordinal)
                                            && problem.Contains("en", StringComparison.Ordinal));
        Assert.Null(Registry.GetMeta("ResourceSatelliteEn"));
        foreach (var load in new Func<string, Assembly>[] { Registry.Require, Registry.Load })
        {
            var error = Assert.ThrowsAny<Exception>(() => load(deployment.Main));
            Assert.Contains(deployment.Main, error.Message);
            Assert.Contains("en", error.Message);
            Assert.Contains(satellite, error.Message);
        }
        Assert.Empty(Registry.Assemblies());
    });

    [Theory]
    [InlineData("ResourceSatelliteEn", "en-default")]
    [InlineData("ResourceSatelliteFr", "fr-default")]
    public void RenamedMainStillUsesItsMetadataName(string project, string expected) => Isolated(() =>
    {
        using var deployment = new ResourceDeployment(project, "Renamed.dll");
        Assert.Empty(Scanner.Scan([deployment.Root]));
        var main = Registry.Require(deployment.Main);
        Assert.Equal(project, main.GetName().Name);
        Assert.Equal(project, Context(main).Name);
        Assert.Equal(expected, Get(main, "de-DE"));
        Assert.Null(Registry.GetMeta("Renamed"));
    });

    [Fact]
    public void TemporaryReplacementUsesAdjacentResourcesWithoutChangingActiveCaches() => Isolated(() =>
    {
        using var deployment = new ResourceDeployment("ResourceSatelliteEnVariant");
        var temporary = Registry.Load(deployment.Main);
        Assert.Equal("en-replacement", Get(temporary, "ja-JP"));
        Assert.Empty(Registry.Metas());
        Assert.Empty(Registry.Assemblies());
        var active = Registry.Require(ResourceFixtures.MainFile("ResourceSatelliteEn"));
        var activeMeta = Assert.IsType<Metadata>(Registry.GetMeta("ResourceSatelliteEn"));
        Assert.Equal("en-default", Get(active, "ja-JP"));
        var replacement = Registry.Load(deployment.Main);
        Assert.Equal(active.GetName().FullName, replacement.GetName().FullName);
        Assert.NotEqual(active.ManifestModule.ModuleVersionId, replacement.ManifestModule.ModuleVersionId);
        Assert.NotSame(temporary, replacement);
        Assert.NotSame(Context(active), Context(replacement));
        Assert.Equal("en-replacement", Get(replacement, "de-DE"));
        var activeResource = active.GetSatelliteAssembly(new CultureInfo("en"));
        var replacementResource = replacement.GetSatelliteAssembly(new CultureInfo("en"));
        Assert.NotSame(activeResource, replacementResource);
        Assert.NotSame(Context(activeResource), Context(replacementResource));
        Assert.NotSame(temporary.GetSatelliteAssembly(new CultureInfo("en")), replacementResource);
        Assert.Equal("en-default", Get(active, "de-DE"));
        Assert.Same(active, Registry.Require(ResourceFixtures.MainFile("ResourceSatelliteEn")));
        Assert.Same(activeMeta, Registry.GetMeta("ResourceSatelliteEn"));
        Assert.Single(Registry.Metas());
        Assert.Same(active, Assert.Single(Registry.Assemblies()));
        Assert.Null(Registry.GetMeta("ResourceSatelliteEn.resources"));
        Assert.Null(Registry.GetAssembly("ResourceSatelliteEn.resources"));
    });

    [Fact]
    public void TopLevelAndRepeatedScanFindDeclaredDefaultResources() => Isolated(() =>
    {
        using var deployment = new ResourceDeployment("ResourceSatelliteEn");
        Assert.Empty(Scanner.Scan([deployment.Root], false));
        var metadata = Registry.GetMeta("ResourceSatelliteEn");
        Assert.NotNull(metadata);
        Assert.Empty(Scanner.Scan([deployment.Root]));
        Assert.Same(metadata, Registry.GetMeta("ResourceSatelliteEn"));
        Assert.Single(Registry.Metas());
        Assert.Equal("en-default", Get(Registry.Require(deployment.Main), "de"));
    });

    [Fact]
    public void OtherCultureRequestsNeverReceiveTheSelectedSatellite() => Isolated(() =>
    {
        var main = Registry.Require(ResourceFixtures.MainFile("ResourceSatelliteFr"));
        Assert.Throws<FileNotFoundException>(() => main.GetSatelliteAssembly(new CultureInfo("de")));
        var resource = main.GetSatelliteAssembly(new CultureInfo("fr"));
        Assert.Equal("fr", resource.GetName().CultureName);
        Assert.Throws<FileNotFoundException>(() => main.GetSatelliteAssembly(new CultureInfo("en")));
        Assert.Equal("fr-default", Get(main, "ja-JP"));
    });

    [Fact]
    public void PreparedResourceBytesDoNotChangeWithTheFile() => Isolated(() =>
    {
        using var deployment = new ResourceDeployment("ResourceSatelliteEn");
        var main = Registry.Require(deployment.Main);
        var resourceFile = Path.Combine(deployment.Root, "en", "ResourceSatelliteEn.resources.dll");
        // 主程序集已选定资源但还没读取文本, 磁盘文件换成新版也不影响这一份的资源
        File.Copy(ResourceFixtures.Satellite("ResourceSatelliteEnVariant", "en"), resourceFile, true);
        Assert.Equal("en-default", Get(main, "ja-JP"));
        var replacement = Registry.Load(deployment.Main);
        Assert.Equal("en-replacement", Get(replacement, "ja-JP"));
        Assert.Same(main, Registry.GetAssembly("ResourceSatelliteEn"));
    });

    [Fact]
    public void ParallelFirstLookupsShareTheDefaultSatellite() => Isolated(() =>
    {
        var main = Registry.Require(ResourceFixtures.MainFile("ResourceSatelliteFr"));
        var satellites = new Assembly[24];
        Parallel.For(0, satellites.Length, index =>
        {
            Assert.Equal("fr-default", Get(main, index % 2 == 0 ? "de-DE" : "ja-JP"));
            satellites[index] = main.GetSatelliteAssembly(new CultureInfo("fr"));
        });
        Assert.All(satellites, satellite => Assert.Same(satellites[0], satellite));
        Assert.Null(Registry.GetAssembly("ResourceSatelliteFr.resources"));
        Assert.Same(main, Assert.Single(Registry.Assemblies()));
    });

    [Fact]
    public void RuntimeIncompatibleSatelliteIsRejectedBeforeMainReturns() => Isolated(() =>
    {
        using var deployment = new ResourceDeployment("ResourceSatelliteEn");
        var satellite = Path.Combine(deployment.Root, "en", "ResourceSatelliteEn.resources.dll");
        // 身份元数据仍能读取, 但 CLR 头声明了运行时不支持的版本
        CorruptHeader(satellite, 4, BitConverter.GetBytes(ushort.MaxValue));
        Assert.Equal("ResourceSatelliteEn.resources", Metadata.Read(satellite)?.Name);
        foreach (var load in new Func<string, Assembly>[] { Registry.Require, Registry.Load })
        {
            var error = Assert.ThrowsAny<Exception>(() => load(deployment.Main));
            Assert.Contains(deployment.Main, error.Message);
            Assert.Contains(satellite, error.Message);
        }
        Assert.Empty(Registry.Assemblies());
    });

    private static void CorruptHeader(string file, int offset, byte[] value)
    {
        var image = File.ReadAllBytes(file);
        using var stream = new MemoryStream(image);
        using var pe = new PEReader(stream);
        value.CopyTo(image, pe.PEHeaders.CorHeaderStartOffset + offset);
        File.WriteAllBytes(file, image);
    }

    private static string Get(Assembly assembly, string? culture)
    {
        var type = Assert.IsAssignableFrom<Type>(assembly.GetType("ResourceSamples.Messages"));
        var method = Assert.IsAssignableFrom<MethodInfo>(type.GetMethod("Get"));
        return method.CreateDelegate<Func<string?, string>>()(culture);
    }

    private static string GetUsingUiCulture(Assembly assembly, string culture)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(culture);
            return Get(assembly, null);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    private static AssemblyLoadContext Context(Assembly assembly) =>
        Assert.IsAssignableFrom<AssemblyLoadContext>(AssemblyLoadContext.GetLoadContext(assembly));

    private static void Isolated(Action test)
    {
        var contexts = AssemblyLoadContext.All.ToHashSet();
        Registry.Clear();
        try { test(); }
        finally
        {
            Registry.Clear();
            // 清掉本次测试请求的上下文, 不依赖 GC 完成时间, 也不触碰此前已存在的上下文。
            foreach (var context in AssemblyLoadContext.All)
                if (context.IsCollectible && !contexts.Contains(context)) context.Unload();
        }
    }
}

internal static class ResourceFixtures
{
#if DEBUG
    private const string Configuration = "debug";
#else
    private const string Configuration = "release";
#endif

    internal static string Directory(string project) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", project, Configuration));

    internal static string Name(string project) =>
        project == "ResourceSatelliteEnVariant" ? "ResourceSatelliteEn" : project;

    internal static string MainFile(string project)
    {
        var file = Path.Combine(Directory(project), Name(project) + ".dll");
        Assert.True(File.Exists(file), $"Resource fixture not found: '{file}'; build '{project}.csproj' first.");
        return file;
    }

    internal static string Satellite(string project, string culture) =>
        Path.Combine(Directory(project), culture, Name(project) + ".resources.dll");
}

internal sealed class ResourceDeployment : IDisposable
{
    internal string Root { get; } = Path.Combine(Path.GetTempPath(), "aix-resources-" + Guid.NewGuid().ToString("N"));
    internal string Main { get; }

    internal ResourceDeployment(string project, string? mainFileName = null)
    {
        var source = ResourceFixtures.MainFile(project);
        Main = Path.Combine(Root, mainFileName ?? Path.GetFileName(source));
        foreach (var file in Directory.EnumerateFiles(ResourceFixtures.Directory(project), "*.dll", SearchOption.AllDirectories))
        {
            var target = file == source ? Main : Path.Combine(Root, Path.GetRelativePath(ResourceFixtures.Directory(project), file));
            Directory.CreateDirectory(Path.GetDirectoryName(target) ?? throw new InvalidOperationException("Missing directory"));
            File.Copy(file, target);
        }
    }

    public void Dispose() => Directory.Delete(Root, true);
}
