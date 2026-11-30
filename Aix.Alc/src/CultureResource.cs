using System.Globalization;
using System.Reflection;
using System.Resources;

namespace Aix.Alc;

// 程序集的语言包资源信息
// 补充说明这个类存在的原因:
// aix 框架作为游戏服务器的框架，不允许并行跑同个程序集的多个版本，否则数据会混乱
// 因此在 aix assembly registry 里面, 使用的是 Assembly.Name 作为 key 来缓存正在运行中的程序集
// 而 C# 的多语言资源包(XX.resource.dll 文件)的 Assembly.Name 又全都是一样的
// 这就导致在加载某些带语言包的程序集的时候，会被 aix assembly registry 拦住: 因为名字重复了
// 但不加载语言包又不行: 因为有可能有些库，他们的默认语言也是放到语言包的(这就很烦)
// 如果没有语言包，可能这些库在运行时就会报错
// 出于上述原因，在 aix assembly registry 加载程序集的时候会按照以下规则来处理语言包:
// 1. 主库中包含了默认语言资源: 只加载主库即可
// 2. 默认语言资源放在独立资源包: 加载主库 + 默认语言包

public sealed record CultureResource(
    // 所属主程序集的名字
    string Owner,
    // 程序集的语言资源信息
    // 普通程序集为空, 卫星程序集如 en、zh-Hans
    string Culture,
    // 资源包加载失败之后默认回退的资源包信息, 即: 默认资源包的信息
    // 若值为 UltimateResourceFallbackLocation.MainAssembly 则表示主程序集中自带默认语言包
    // 否则表示默认语言包是独立的程序集
    UltimateResourceFallbackLocation Location = UltimateResourceFallbackLocation.MainAssembly
)
{
    public const string FileSuffix = ".resources.dll";

    // 在元数据里按完整类型名识别特性, 不需要把定义特性的程序集装进运行时
    private const string AttributeName = "System.Resources.NeutralResourcesLanguageAttribute";

    // 第二个构造参数的枚举类型; 解码时既核对类型名, 也确定它在文件里占几个字节
    private const string LocationName = "System.Resources.UltimateResourceFallbackLocation";


    // 读取主程序集声明的默认资源语种和位置, 不是读取程序集自身的 Culture。
    // 没有声明时按 .NET 默认规则去主 DLL 内找资源; 重复声明报错, 不任意选其中一条
    internal static CultureResource Read(Assembly assembly)
    {
        var owner = assembly.GetName().Name!;
        var result = new CultureResource(owner, "");
        var seen = false;

        foreach (var data in assembly.GetCustomAttributesData())
        {
            // 影子 Type 与运行时 typeof 永远不等(实测 False), 只能按全名比对
            if (data.AttributeType.FullName != AttributeName) continue;
            if (seen) throw new BadImageFormatException("duplicate NeutralResourcesLanguageAttribute");
            result = Decode(owner, data);
            seen = true;
        }

        return result;
    }

    // 支持标准的两种构造: (语种) 默认在主 DLL 内, (语种, 位置) 可指定外置卫星件。
    // 只解文件里保存的实参, 不调用构造函数; 参数形状、枚举值和语种也在这里校验
    private static CultureResource Decode(string owner, CustomAttributeData data)
    {
        var args = data.ConstructorArguments;
        if (args.Count is < 1 or > 2 || args[0].ArgumentType.FullName != "System.String"
                                     || args[0].Value is not string culture || data.NamedArguments.Count != 0)
            throw new BadImageFormatException("invalid NeutralResourcesLanguageAttribute arguments");

        var location = UltimateResourceFallbackLocation.MainAssembly;
        if (args.Count == 2)
        {
            // 枚举实参到货是装箱的底层 int(实测), 类型按全名核对
            if (args[1].ArgumentType.FullName != LocationName || args[1].Value is not int number
                                                              || number is < 0 or > 1)
                throw new BadImageFormatException("invalid neutral resource fallback location");
            location = (UltimateResourceFallbackLocation)number;
        }

        try
        {
            _ = CultureInfo.GetCultureInfo(culture);
        }
        catch (CultureNotFoundException e)
        {
            throw new BadImageFormatException($"invalid neutral resource culture: '{culture}'", e);
        }

        if (location == UltimateResourceFallbackLocation.Satellite && culture.Length == 0)
            throw new BadImageFormatException("satellite fallback requires a non-empty neutral resource culture");
        return new CultureResource(owner, culture, location);
    }

    // 判断某个文件是否是资源文件
    public static bool IsResource(string file)
    {
        return file.EndsWith(FileSuffix, StringComparison.OrdinalIgnoreCase);
    }
}
