using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Aix.Alc;

public sealed partial record AssemblyImage
{
    // 记录本文件中显式标注在类型和方法上的特性。只保存文件内的事实，不保存解析出的 Type。
    private readonly Dictionary<AttributeKey, AttributeUses>? _attributes;

    // 用标注位置和特性全名查找候选。嵌套特性包含外层类型，例如 Game.Outer+MarkerAttribute。
    private readonly record struct AttributeKey(HandleKind Target, string FullName);

    // 同名特性可能来自多个程序集，每个原始来源各有一组被标注成员的编号。
    // 说明：Scope 是定义或引用中写明的程序集，不一定是类型转发后的实际定义程序集。
    private sealed class AttributeUses(AssemblyNameInfo scope, AttributeUses? next)
    {
        internal AssemblyNameInfo Scope { get; } = scope;
        // 当前来源标注的成员编号。建表结束后排序，只读不改，供各次查询直接复用。
        internal List<int> Tokens { get; } = [];
        // 同一全名和标注位置的另一个来源，通常没有。
        internal AttributeUses? Next { get; } = next;
    }

    // 一次查询在单个模块内需要检查的候选成员范围，不表示特性已经匹配。
    // 说明：tokens 按升序保存被标注类型或方法的元数据标识（Metadata Token），不是特性自身的编号。
    // 注意：默认值表示没有候选；无法可靠使用索引时用 All，交给检查器逐个核对。
    internal readonly struct Declarations(List<int>? tokens, bool all = false)
    {
        // 本模块的所有成员都要交给检查器，不能按编号排除。
        internal static readonly Declarations All = new(null, all: true);
        // 是否需要读取本模块的类型。
        internal bool Any => all || tokens is not null;

        // 判断当前成员是否需要反射核对。编号只在本模块内有效。
        internal bool Contains(int token)
        {
            return all || tokens?.BinarySearch(token) >= 0;
        }
    }

    // 先按标注位置和特性全名查找，再排除本次检查中已确定不匹配的来源。
    // 说明：单一来源直接复用原列表。多个来源可能转发到同一类型，不能只取第一组。
    internal Declarations FindDeclarations(HandleKind target, string fullName, Func<AssemblyNameInfo, bool> accepts)
    {
        if (_attributes is null) return Declarations.All;
        if (!_attributes.TryGetValue(new AttributeKey(target, fullName), out var uses)) return default;

        List<int>? first = null;
        List<int>? combined = null;
        for (; uses is not null; uses = uses.Next)
        {
            if (!accepts(uses.Scope)) continue;
            if (first is null) first = uses.Tokens;
            else (combined ??= [.. first]).AddRange(uses.Tokens);
        }
        combined?.Sort();
        return new Declarations(combined ?? first);
    }

    // 按原始来源收集标注了特性的类型和方法编号。
    // 说明：同一构造函数可以反复使用，同类成员只需解析一次构造函数的声明类型。
    // 注意：附加模块与主模块可能使用相同标识，这类程序集保留完整扫描。
    private Dictionary<AttributeKey, AttributeUses>? ReadAttributes(MetadataReader reader)
    {
        foreach (var file in reader.AssemblyFiles)
            if (reader.GetAssemblyFile(file).ContainsMetadata) return null;

        var constructors = new Dictionary<(HandleKind Target, EntityHandle Constructor), List<int>>();
        var index = new Dictionary<AttributeKey, AttributeUses>();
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
                var identity = AttributeName(reader, owner);
                if (identity is null) return null;
                var (fullName, scope) = identity.Value;
                tokens = Members(index, new AttributeKey(member.Kind, fullName), scope);
                constructors.Add((member.Kind, constructor), tokens);
            }
            tokens.Add(MetadataTokens.GetToken(member));
        }

        foreach (var head in index.Values)
        for (var uses = head; uses is not null; uses = uses.Next)
            uses.Tokens.Sort();
        return index;
    }

    // 同一来源的多个构造函数共用一份成员列表。只有同名特性来自不同来源时才增加分组。
    private static List<int> Members(Dictionary<AttributeKey, AttributeUses> index, AttributeKey key, AssemblyNameInfo scope)
    {
        index.TryGetValue(key, out var head);
        for (var uses = head; uses is not null; uses = uses.Next)
            if (uses.Scope == scope) return uses.Tokens;

        var added = new AttributeUses(scope, head);
        index[key] = added;
        return added.Tokens;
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

    // 从内层向外还原类型全名，最外层才给出命名空间和引用范围。
    // 说明：遇到不支持的范围或异常深的嵌套时放弃索引，避免循环引用导致读取无法结束。
    private (string FullName, AssemblyNameInfo Scope)? AttributeName(MetadataReader reader, EntityHandle owner)
    {
        var suffix = "";
        for (var depth = 0; depth < 64; depth++)
        {
            StringHandle name, ns;
            EntityHandle parent;
            if (owner.Kind == HandleKind.TypeReference)
            {
                var type = reader.GetTypeReference((TypeReferenceHandle)owner);
                (name, ns, parent) = (type.Name, type.Namespace, type.ResolutionScope);
            }
            else if (owner.Kind == HandleKind.TypeDefinition)
            {
                var type = reader.GetTypeDefinition((TypeDefinitionHandle)owner);
                (name, ns, parent) = (type.Name, type.Namespace, type.GetDeclaringType());
            }
            else return null;

            var part = reader.GetString(name);
            if (!parent.IsNil && parent.Kind is HandleKind.TypeReference or HandleKind.TypeDefinition)
            {
                suffix = "+" + part + suffix;
                owner = parent;
                continue;
            }
            var space = reader.GetString(ns);
            var fullName = space.Length == 0 ? part + suffix : space + "." + part + suffix;
            if (owner.Kind == HandleKind.TypeDefinition || (!parent.IsNil && parent.Kind == HandleKind.ModuleDefinition))
                return (fullName, Identity);
            if (parent.Kind != HandleKind.AssemblyReference || parent.IsNil) return null;
            var row = MetadataTokens.GetRowNumber((AssemblyReferenceHandle)parent);
            return row <= Refs.Length ? (fullName, Refs[row - 1]) : null;
        }
        return null;
    }
}
