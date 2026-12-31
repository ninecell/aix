using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

/// <summary>描述一个装载环境导出的程序集，供其他环境复用同一实例。</summary>
/// <remarks>通过 FromDefault 或 AssemblyContext.Export 创建。导出不建立借用，也不会阻止提供方卸载。</remarks>
public sealed class AssemblyExport
{
    // 实际提供程序集的环境编号，不按可能重复的环境名查找。
    internal long ContextId { get; }
    // 要共享的程序集标识，供装载时核对名称、版本和公钥令牌。
    internal AssemblyName Name { get; }
    // 来源程序集的模块版本标识，用于识别同名程序集的不同编译结果。
    internal Guid Mvid { get; }
    // 提供方保存的程序集映像，可用于比较文件内容和读取元数据。默认环境不提供此项。
    internal AssemblyImage? Image { get; }

    private AssemblyExport(long contextId, AssemblyName name, Guid mvid, AssemblyImage? image)
    {
        ContextId = contextId;
        Name = name;
        Mvid = mvid;
        Image = image;
    }

    internal AssemblyExport(long contextId, AssemblyImage image) : this(contextId, image.Name, image.Mvid, image) { }

    /// <summary>为默认环境中已加载的程序集创建导出描述，供装载计划使用。</summary>
    /// <param name="assembly">要共享的程序集，例如 typeof(IPlugin).Assembly。</param>
    public static AssemblyExport FromDefault(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        if (assembly.IsDynamic || AssemblyLoadContext.GetLoadContext(assembly) != AssemblyLoadContext.Default)
            throw new FileLoadException($"Expected a default assembly: {assembly.FullName}");

        var name = assembly.GetName();
        if (!ReferenceEquals(AssemblyLoadContext.Default.LoadFromAssemblyName(name), assembly))
            throw new FileLoadException($"Default assembly mismatch: {name}");
        return new AssemblyExport(ContextRegistry.DefaultId, name, assembly.ManifestModule.ModuleVersionId, null);
    }

    // 从已加载的契约实例取得真实来源，不接受其他加载器或绕过计划装入的副本。
    internal static AssemblyExport FromLoaded(Assembly assembly)
    {
        if (AssemblyLoadContext.GetLoadContext(assembly) is not AssemblyContext.Loader loader)
            return FromDefault(assembly);

        return loader.Owner.ExportLoaded(assembly);
    }

    // 核对要共享的文件是否与指定来源一致。
    // 说明：默认环境不提供文件内容，只校验程序集标识和模块版本标识。
    internal void Validate(AssemblyImage image)
    {
        AssemblyPlan.CheckIdentity(image.Name, Name);
        if (image.Mvid != Mvid || Image is not null && !ReferenceEquals(Image, image) && !Image.SameContent(image))
            throw new FileLoadException($"Shared assembly file changed: {image.Dll}");
    }
}
