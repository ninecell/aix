using System.Globalization;
using System.Reflection.Metadata;
using System.Resources;

namespace Aix.Alc;

// 只解默认资源声明, 不装载程序集或执行特性构造函数
internal static class ResourceDeclaration
{
    // 在元数据里按完整类型名识别特性, 不需要把定义特性的程序集装进运行时
    private const string AttributeName = "System.Resources.NeutralResourcesLanguageAttribute";

    // 第二个构造参数的枚举类型; 解码时既核对类型名, 也确定它在文件里占几个字节
    private const string LocationName = "System.Resources.UltimateResourceFallbackLocation";

    // 无状态的类型说明器, 可重复使用; 用字符串表示类型并提供枚举底层类型, 不持有被扫描程序集的 Type 或 Assembly
    private static readonly AttributeTypes Types = new();

    // 读取主程序集声明的默认资源语种和位置, 不是读取程序集自身的 Culture。
    // 没有声明时按 .NET 默认规则去主 DLL 内找资源; 重复声明报错, 不任意选其中一条
    internal static (string Culture, UltimateResourceFallbackLocation Location) Read(
        MetadataReader reader, AssemblyDefinition assembly)
    {
        (string, UltimateResourceFallbackLocation) result = ("", UltimateResourceFallbackLocation.MainAssembly);
        var seen = false;

        // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
        foreach (var handle in assembly.GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (AttributeType(reader, attribute.Constructor) != AttributeName) continue;
            if (seen) throw new BadImageFormatException("duplicate NeutralResourcesLanguageAttribute");
            result = Decode(attribute);
            seen = true;
        }

        return result;
    }

    // 支持标准的两种构造: (语种) 默认在主 DLL 内, (语种, 位置) 可指定外置卫星件。
    // 只解文件里保存的实参, 不调用构造函数; 参数形状、枚举值和语种也在这里校验
    private static (string, UltimateResourceFallbackLocation) Decode(CustomAttribute attribute)
    {
        var value = attribute.DecodeValue(Types);
        var args = value.FixedArguments;
        if (args.Length is < 1 or > 2 || args[0].Type != "String" || args[0].Value is not string culture
            || value.NamedArguments.Length != 0)
            throw new BadImageFormatException("invalid NeutralResourcesLanguageAttribute arguments");

        var location = UltimateResourceFallbackLocation.MainAssembly;
        if (args.Length == 2)
        {
            if (args[1].Type != LocationName || args[1].Value is not int number || number is < 0 or > 1)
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
        return (culture, location);
    }

    // 特性记录指向构造方法, 要沿构造方法找到它所属的类型。
    // MemberReference 是对方法的引用, MethodDefinition 是本文件内的方法定义; 两种形状都能定位类型
    private static string AttributeType(MetadataReader reader, EntityHandle constructor)
    {
        var type = constructor.Kind switch
        {
            HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)constructor).Parent,
            HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)constructor)
                .GetDeclaringType(),
            _ => default
        };
        return type.Kind switch
        {
            HandleKind.TypeReference => Types.GetTypeFromReference(reader, (TypeReferenceHandle)type, 0),
            HandleKind.TypeDefinition => Types.GetTypeFromDefinition(reader, (TypeDefinitionHandle)type, 0),
            _ => ""
        };
    }

    // DecodeValue 负责二进制参数格式, 读到类型时会回调这里询问如何表示类型、枚举按什么整数解码。
    // 用字符串代替运行时 Type, 因此无需解析或装载被扫描文件的依赖程序集
    private sealed class AttributeTypes : ICustomAttributeTypeProvider<string>
    {
        // 基础类型保留元数据编码的名称, 上面的 Decode 用 "String" 识别语种参数
        public string GetPrimitiveType(PrimitiveTypeCode typeCode)
        {
            return typeCode.ToString();
        }

        // 以下类型、数组和序列化名称的转换是接口要求的能力; 本特性的合法实参不使用这些形状
        public string GetSystemType()
        {
            return "System.Type";
        }

        public bool IsSystemType(string type)
        {
            return type == "System.Type";
        }

        public string GetSZArrayType(string elementType)
        {
            return $"{elementType}[]";
        }

        public string GetTypeFromSerializedName(string name)
        {
            return name;
        }

        // 这里只接受资源位置这一种枚举, 它的底层是 Int32; 其他枚举说明特性签名不符合预期
        public PrimitiveTypeCode GetUnderlyingEnumType(string type)
        {
            return type == LocationName
                ? PrimitiveTypeCode.Int32
                : throw new BadImageFormatException($"unexpected resource attribute enum: {type}");
        }

        // 类型定义在本文件中:只取命名空间和名称, 不构造运行时类型
        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            var type = reader.GetTypeDefinition(handle);
            return $"{reader.GetString(type.Namespace)}.{reader.GetString(type.Name)}";
        }

        // 类型通过引用出现:名称已经在当前元数据里, 不必去打开定义它的那个 DLL
        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var type = reader.GetTypeReference(handle);
            return $"{reader.GetString(type.Namespace)}.{reader.GetString(type.Name)}";
        }
    }
}
