using System.Reflection;
using System.Resources;
using System.Runtime.Loader;

namespace Aix.Alc;

// App Level 的 AssemblyLoadContext
// 每个 app 侧的 dll 一个 ALC
// name: 程序集名(取自 dll 元数据, 非文件名)
// LoadContext 被调用到的时机，以 A.dll 依赖 B.dll 为例:
// 当 A.dll 中的模块 A，第一次调用到 B.dll 中的模块 B 时
// 会从 A.dll 所属的 ALC 中去查找是否有模块 B，如果找到就返回模块 B
// 如果没找到(返回 null) 则在 Default ALC 中去找
// 找到就返回，找不到就报错
public class AssemblyContext(Metadata meta) : AssemblyLoadContext(meta.Name, true)
{
    // 从本 ALC 中查找程序集。查不到时, 返回 null 交默认 ALC
    protected override Assembly? Load(AssemblyName name)
    {
        // 卫星解析请求: <主名>.resources + 语种, 只会落到主人自己的 ALC(实测, 跨主取数也是)
        // 卫星不是业务件, 名册里没有它; 这类请求要么在这应答, 要么回 null 交运行时回退
        if (name.CultureName is { Length: > 0 }
            && name.Name!.EndsWith("resources", StringComparison.OrdinalIgnoreCase))
            return LoadResource(name);

        var m = Metadata.GetMeta(name.Name!);
        // 没有 metadata 的交给 Default ALC 加载
        return m is null ? null : Alc.Assemblies.Require(m.Dll);
    }

    // 加载主程序集的资源文件(使用同一个ALC)
    // name: 资源包的名字
    private Assembly? LoadResource(AssemblyName name)
    {
        var mainAsmName = meta.Name;
        if (meta.CultureResource.Location != UltimateResourceFallbackLocation.Satellite) return null;
        var culture = meta.CultureResource.Culture;
        if (!string.Equals(name.Name, $"{mainAsmName}.resources", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(name.CultureName, culture, StringComparison.OrdinalIgnoreCase))
            return null;

        // 装进主人自己的 ALC: 卫星跟主人同生共死, 热更换主时整 ALC 退役, 卫星跟着走
        var file = meta.ResourcePath();
        Assembly satellite;
        try
        {
            using var stream = File.OpenRead(file);
            satellite = LoadFromStream(stream);
        }
        catch (Exception e)
        {
            throw new Exception($"failed to load resource for '{meta.Dll}', culture '{culture}', file '{file}'", e);
        }

        // 路径对了不代表文件内容对(改名件): 核对卫星身份, 报清楚谁跟谁对不上
        var identity = satellite.GetName();
        if (!string.Equals(identity.Name, $"{mainAsmName}.resources", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(identity.CultureName, culture, StringComparison.OrdinalIgnoreCase))
            throw new Exception($"resource mismatch for '{meta.Dll}', culture '{culture}', " +
                                $"expected '{mainAsmName}.resources', found '{identity.FullName}'");
        return satellite;
    }

    // 退役时清快照: 卸载请求发出后这个 ALC 不该再解析任何东西
    internal void Drop()
    {
        throw new NotImplementedException();
    }
}
