using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Resources;

namespace Aix.Alc;

// assembly metadata

public sealed record Metadata(
    // 文件路径
    string File,
    // 程序集名
    string Name,
    // 程序集版本号(在 .csproj 中定义的版本号)
    Version Version,
    // 程序集唯一标志，每次打包都不一样
    Guid Guid,
    // 程序集引用的其他程序集
    string[] Refs
)
{
    // 程序集的语言资源信息
    // 普通程序集为空, 卫星程序集如 en、zh-Hans
    // 为啥要这个字段? 主要原因就在于:
    // aix 框架作为游戏服务器的框架，需要保证同一个程序集只会有1个版本在运行
    // 不能并行跑同个程序集的多个版本，否则数据会混乱
    // 因此在 aix assembly registry 里面
    // 使用的是 Assembly.Name 作为 key 来缓存正在运行中的程序集
    // 而对于 C# 的 .resource.dll 多语言资源包，他们的 Assembly.Name 又全都是一样的
    // 这就导致在加载某些带语言包的程序集的时候，会被 aix assembly registry 拦住: 因为名字重复了
    // 但不加载语言包又不行: 因为有可能有些库，他们的默认语言也是放到语言包的(这就很烦)
    // 如果没有语言包，可能这些库在运行时就会报错
    // 出于上述原因，在 aix assembly registry 加载程序集的时候会按照以下规则来处理语言包:
    // 1. 主库中包含了默认语言资源: 只加载主库即可
    // 2. 默认语言资源放在独立资源包: 加载主库 + 默认语言包
    public string Culture { get; init; } = "";

    // 默认资源的语种和位置, 与程序集自身的 Culture 是两回事
    public string NeutralCulture { get; init; } = "";

    public UltimateResourceFallbackLocation FallbackLocation { get; init; } =
        UltimateResourceFallbackLocation.MainAssembly;

    public bool Equals(Metadata? other)
    {
        return other is not null
               && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase)
               && Guid == other.Guid;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Name), Guid);
    }


    // 从给定的文件中读取程序集的基本信息
    // 利用 PEReader 从元数据中读，并不会真正加载 Assembly 程序集
    internal static Metadata? Read(string file, bool? strict = true)
    {
        if (!Path.IsPathFullyQualified(file))
            throw new Exception($"assembly path is not absolute: '{file}'");
        file = Path.GetFullPath(file);

        using var fs = System.IO.File.OpenRead(file);
        return Read(file, fs, strict);
    }

    // strict = true: 没有 metadata 时报错
    internal static Metadata? Read(string file, FileStream stream, bool? strict = true)
    {
        try
        {
            using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
            if (!pe.HasMetadata)
                return strict == true
                    ? throw new Exception($"no metadata found(native dll?), file:'{file}'")
                    : null;

            var meta = pe.GetMetadataReader();

            // 自名以程序集内部元数据为准, 不看文件名(文件改名装载照常)
            var def = meta.GetAssemblyDefinition();
            var name = meta.GetString(def.Name)!;
            var version = def.Version;
            var guid = meta.GetGuid(meta.GetModuleDefinition().Mvid);

            // 引用表元数据原样, 不过滤: 名单外的名字由装载对账(Audit)兜底
            var refs = meta.AssemblyReferences
                .Select(meta.GetAssemblyReference)
                .Select(r => meta.GetString(r.Name))
                .ToArray();

            var culture = meta.GetString(def.Culture);
            var resource = ResourceDeclaration.Read(meta, def);
            // 调用方会继续用这条流装载, 从文件开头读取完整映像
            stream.Position = 0;
            return new Metadata(file, name, version, guid, refs)
            {
                Culture = culture,
                NeutralCulture = resource.Culture,
                FallbackLocation = resource.Location
            };
        }
        catch (BadImageFormatException e)
        {
            throw new BadImageFormatException($"invalid assembly '{file}'", e);
        }
    }
}
