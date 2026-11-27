using System.Globalization;
using System.Resources;

#if RESOURCE_ONE_ARGUMENT
[assembly: NeutralResourcesLanguage("en")]
#elif RESOURCE_MAIN_ASSEMBLY
[assembly: NeutralResourcesLanguage("en", UltimateResourceFallbackLocation.MainAssembly)]
#elif RESOURCE_SATELLITE_EN
[assembly: NeutralResourcesLanguage("en", UltimateResourceFallbackLocation.Satellite)]
#elif RESOURCE_SATELLITE_FR
[assembly: NeutralResourcesLanguage("fr", UltimateResourceFallbackLocation.Satellite)]
#endif

#if RESOURCE_VARIANT
[assembly: System.Reflection.AssemblyMetadata("ResourceVariant", "replacement")]
#endif

namespace ResourceSamples;

public static class Messages
{
    public static string Get(string? culture)
    {
        var assembly = typeof(Messages).Assembly;
        var resources = new ResourceManager(assembly.GetName().Name + ".Strings", assembly);
        return resources.GetString("Message", culture is null ? null : new CultureInfo(culture))
               ?? throw new MissingManifestResourceException("Message resource not found");
    }
}
