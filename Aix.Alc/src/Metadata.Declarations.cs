using System.Reflection.Metadata;

namespace Aix.Alc;

public sealed partial record Metadata
{
    // 记录标注类型和方法的特性，供声明查询排除无关程序集。附加模块无法在这里检查时为 null。
    private readonly HashSet<AttributeKey>? _attributes;

    // 区分程序集自己定义和从外部引用的特性，避免把其他程序集自定义的同名特性当成目标。
    private readonly record struct AttributeKey(HandleKind Target, string Namespace, string Name, bool Local);

    // 判断程序集是否可能在指定位置声明了这个特性。最终仍由元数据上下文核对类型身份。
    internal bool MayDeclareAttribute(Type attribute, HandleKind target, string? assemblyName)
    {
        if (_attributes is null || attribute.IsGenericType) return true;
        var local = string.Equals(Identity.Name, assemblyName, StringComparison.OrdinalIgnoreCase);
        // 嵌套类型的命名空间记录在外层类型上，只按内层类名筛选。
        if (attribute.IsNested)
            return _attributes.Any(key => key.Target == target && key.Name == attribute.Name && (!key.Local || local));

        var external = new AttributeKey(target, attribute.Namespace ?? "", attribute.Name, false);
        return _attributes.Contains(external) || local && _attributes.Contains(external with { Local = true });
    }

    // 读取文件时记录特性标注的位置和类型名，不解析依赖，也不保留元数据读取器。
    private static HashSet<AttributeKey>? ReadAttributes(MetadataReader reader)
    {
        foreach (var file in reader.AssemblyFiles)
            if (reader.GetAssemblyFile(file).ContainsMetadata) return null;

        HashSet<AttributeKey> result = [];
        HashSet<(HandleKind, EntityHandle)> seen = [];
        foreach (var handle in reader.CustomAttributes)
        {
            var declaration = reader.GetCustomAttribute(handle);
            var target = declaration.Parent.Kind;
            if (target is not (HandleKind.TypeDefinition or HandleKind.MethodDefinition)) continue;
            var constructor = declaration.Constructor;
            if (!seen.Add((target, constructor))) continue;
            EntityHandle owner = constructor.Kind switch
            {
                HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType(),
                HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)constructor).Parent,
                _ => default
            };
            if (owner.Kind == HandleKind.TypeReference)
            {
                var type = reader.GetTypeReference((TypeReferenceHandle)owner);
                result.Add(new AttributeKey(target, reader.GetString(type.Namespace), reader.GetString(type.Name), false));
            }
            else if (owner.Kind == HandleKind.TypeDefinition)
            {
                var type = reader.GetTypeDefinition((TypeDefinitionHandle)owner);
                result.Add(new AttributeKey(target, reader.GetString(type.Namespace), reader.GetString(type.Name), true));
            }
            // 泛型特性不使用此索引，不能因为存在泛型特性就放宽其他特性的查找范围。
            else if (owner.Kind != HandleKind.TypeSpecification) return null;
        }
        return result;
    }
}
