using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

/// <summary>共享程序集的来源信息，用于指定装载计划应从哪个环境复用哪一份程序集。</summary>
/// <remarks>通过 FromDefault 或 AssemblyContext.Export 创建。保存来源信息不会阻止提供方卸载。</remarks>
public sealed class AssemblySource
{
    // 实际提供程序集的环境编号，不按可能重复的环境名查找。
    internal long Id { get; }
    // 要共享的程序集标识，供装载时核对名称、版本和公钥令牌。
    internal AssemblyName Name { get; }
    // 来源程序集的模块版本标识，用于识别同名程序集的不同编译结果。
    internal Guid Mvid { get; }
    // 自建环境提供的原始文件内容，用于核对文件是否一致和读取元数据。默认环境不提供此项。
    internal Metadata? Image { get; }

    private AssemblySource(long id, AssemblyName name, Guid mvid, Metadata? image)
    {
        Id = id;
        Name = name;
        Mvid = mvid;
        Image = image;
    }

    internal AssemblySource(long id, Metadata file) : this(id, file.Name, file.Guid, file) { }

    /// <summary>为默认环境中已加载的程序集创建共享来源，让其他环境复用同一实例。</summary>
    /// <param name="assembly">要共享的程序集，例如 typeof(IPlugin).Assembly。</param>
    public static AssemblySource FromDefault(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        if (assembly.IsDynamic || AssemblyLoadContext.GetLoadContext(assembly) != AssemblyLoadContext.Default)
            throw new FileLoadException($"Expected a default assembly: {assembly.FullName}");

        var name = assembly.GetName();
        if (!ReferenceEquals(AssemblyLoadContext.Default.LoadFromAssemblyName(name), assembly))
            throw new FileLoadException($"Default assembly mismatch: {name}");
        return new AssemblySource(ContextRegistry.DefaultId, name, assembly.ManifestModule.ModuleVersionId, null);
    }

    // 从已加载的契约实例取得真实来源，不接受其他加载器或绕过计划装入的副本。
    internal static AssemblySource FromLoaded(Assembly assembly)
    {
        if (AssemblyLoadContext.GetLoadContext(assembly) is not AssemblyContext.Loader loader)
            return FromDefault(assembly);

        return loader.Owner.ExportLoaded(assembly);
    }

    // 核对要共享的文件是否与指定来源一致。
    // 说明：默认环境不提供文件内容，只校验程序集标识和模块版本标识。
    internal void Validate(Metadata file)
    {
        AssemblyPlan.CheckIdentity(file.Name, Name);
        if (file.Guid != Mvid || Image is not null && !ReferenceEquals(Image, file) && !Image.SameContent(file))
            throw new FileLoadException($"Shared assembly file changed: {file.Dll}");
    }
}
