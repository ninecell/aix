using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

/// <summary>指定其他装载环境可以复用的一个程序集及其来源。</summary>
/// <remarks>由 FromDefault 或 AssemblyContext.Export 创建。保存来源本身不会延长提供方的寿命。</remarks>
public sealed class AssemblySource
{
    // 实际提供程序集的环境编号，不按可能重复的环境名查找。
    internal long Id { get; }
    internal AssemblyName Name { get; }
    internal Guid Mvid { get; }
    // 自建环境保留装载时选定的内容，用于核对共享文件和解析元数据。
    internal Metadata? Image { get; }

    private AssemblySource(long id, AssemblyName name, Guid mvid, Metadata? image)
    {
        Id = id;
        Name = name;
        Mvid = mvid;
        Image = image;
    }

    internal AssemblySource(long id, Metadata file) : this(id, file.Name, file.Guid, file) { }

    /// <summary>复用默认装载环境中的程序集，例如 typeof(IPlugin).Assembly。</summary>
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

    // 只核对入口实际用到的共享文件。默认环境没有提供原始字节，只能核对标识。
    internal void Validate(Metadata file)
    {
        AssemblyPlan.CheckIdentity(file.Name, Name);
        if (file.Guid != Mvid || Image is not null && !ReferenceEquals(Image, file) && !Image.SameContent(file))
            throw new FileLoadException($"Shared assembly file changed: {file.Dll}");
    }
}
