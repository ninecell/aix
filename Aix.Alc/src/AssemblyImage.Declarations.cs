using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Aix.Alc;

public sealed partial record AssemblyImage
{
    // 各特性在本文件中标注的成员。索引随文件内容复用，不保留反射对象或扫描上下文。
    private readonly Dictionary<AttributeKey, List<int>>? _attributes;

    // 区分本文件定义和外部引用的特性，避免将自定义的同名特性当成外部声明。
    private readonly record struct AttributeKey(HandleKind Target, string Namespace, string Name, bool Local);

    // 限定本次查询要检查的成员。无法使用索引时检查全部成员，不把未知当作未命中。
    internal readonly struct Declarations(List<int>? external, List<int>? local, bool all = false)
    {
        internal static readonly Declarations All = new(null, null, all: true);
        internal bool Any => all || external is not null || local is not null;

        internal bool Contains(int token)
        {
            return all || external?.BinarySearch(token) >= 0 || local?.BinarySearch(token) >= 0;
        }
    }

    // 根据特性名称和标注位置筛选声明，最终仍须在同一元数据上下文中核对类型身份。
    internal Declarations FindDeclarations(Type attribute, HandleKind target, string? assemblyName)
    {
        if (_attributes is null || attribute.IsGenericType) return Declarations.All;
        // 嵌套类型的命名空间由外层类型指定，元数据中内层类型通常只记录类名。
        var key = new AttributeKey(target, attribute.IsNested ? "" : attribute.Namespace ?? "", attribute.Name, false);
        _attributes.TryGetValue(key, out var external);
        List<int>? local = null;
        if (string.Equals(Identity.Name, assemblyName, StringComparison.OrdinalIgnoreCase))
            _attributes.TryGetValue(key with { Local = true }, out local);
        return new Declarations(external, local);
    }

    // 读取文件时记录每种特性对应的成员标识。同一构造函数只需解析一次。
    // 注意：附加模块与主模块可能使用相同标识，这类程序集保留完整扫描。
    private static Dictionary<AttributeKey, List<int>>? ReadAttributes(MetadataReader reader)
    {
        foreach (var file in reader.AssemblyFiles)
            if (reader.GetAssemblyFile(file).ContainsMetadata) return null;

        var constructors = new Dictionary<(HandleKind, EntityHandle), List<int>>();
        var declarations = new Dictionary<AttributeKey, List<int>>();
        foreach (var handle in reader.CustomAttributes)
        {
            var attribute = reader.GetCustomAttribute(handle);
            var member = attribute.Parent;
            if (member.Kind is not (HandleKind.TypeDefinition or HandleKind.MethodDefinition)) continue;
            var constructor = attribute.Constructor;
            if (!constructors.TryGetValue((member.Kind, constructor), out var tokens))
            {
                var owner = AttributeType(reader, constructor);
                // 泛型特性查询本身采用完整扫描，不应让它影响普通特性的候选范围。
                if (owner.Kind == HandleKind.TypeSpecification) continue;
                var key = AttributeName(reader, member.Kind, owner);
                if (key is null) return null;
                if (!declarations.TryGetValue(key.Value, out tokens)) declarations.Add(key.Value, tokens = []);
                constructors.Add((member.Kind, constructor), tokens);
            }
            tokens.Add(MetadataTokens.GetToken(member));
        }

        foreach (var tokens in declarations.Values) tokens.Sort();
        return declarations;
    }

    // 通过构造函数找到特性类型，不加载它所在的程序集。
    private static EntityHandle AttributeType(MetadataReader reader, EntityHandle constructor)
    {
        return constructor.Kind switch
        {
            HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType(),
            HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)constructor).Parent,
            _ => default
        };
    }

    // 读取索引需要的类型名，无法确定时不排除任何候选。
    private static AttributeKey? AttributeName(MetadataReader reader, HandleKind target, EntityHandle owner)
    {
        if (owner.Kind == HandleKind.TypeReference)
        {
            var type = reader.GetTypeReference((TypeReferenceHandle)owner);
            return new AttributeKey(target, reader.GetString(type.Namespace), reader.GetString(type.Name), false);
        }
        if (owner.Kind == HandleKind.TypeDefinition)
        {
            var type = reader.GetTypeDefinition((TypeDefinitionHandle)owner);
            return new AttributeKey(target, reader.GetString(type.Namespace), reader.GetString(type.Name), true);
        }
        return null;
    }
}
