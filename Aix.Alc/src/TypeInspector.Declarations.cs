using System.Reflection;
using System.Reflection.Metadata;

namespace Aix.Alc;

public sealed partial class TypeInspector
{
    // 查找直接声明了指定特性的类型及其特性数据，不执行特性构造函数。
    // 说明：默认遇错抛出；指定 problems 时记录错误，继续检查其他声明。
    // 说明：filter 在读取特性前执行，可跳过不适用的类型。
    internal IReadOnlyList<(Type Type, CustomAttributeData Attribute)> TypesWithAttribute<T>(
        List<string>? problems = null, Func<Type, bool>? filter = null) where T : Attribute
    {
        lock (_gate)
        {
            var query = new AttributeQuery(this, typeof(T));
            return Match(CandidateTypes(query, problems), query, problems, filter);
        }
    }

    // 查找直接声明了指定特性的方法，包括非公开方法和实例方法。
    // 说明：默认遇错抛出；指定 problems 时记录错误，继续检查其他声明。
    internal IReadOnlyList<(MethodInfo Method, CustomAttributeData Attribute)> MethodsWithAttribute<T>(
        List<string>? problems = null) where T : Attribute
    {
        lock (_gate)
        {
            var query = new AttributeQuery(this, typeof(T));
            return Match(CandidateMethods(query, problems), query, problems);
        }
    }

    // 逐文件选出可能带有目标特性的声明。标识只在所属文件内有效，不能跨版本或跨文件比较。
    private IEnumerable<(ArraySegment<Type> Types, AssemblyImage.Declarations Declarations)> Candidates(
        AttributeQuery query, HandleKind target, List<string>? problems)
    {
        // 泛型参数和反射名称中的转义符不能直接用原始元数据名称比较。
        var scanAll = query.Definition.IsGenericType || query.FullName.Contains('\\');
        Func<AssemblyNameInfo, bool> accepts = query.MayMatch;
        foreach (var image in Targets)
        {
            var declarations = scanAll ? AssemblyImage.Declarations.All : image.FindDeclarations(target, query.FullName, accepts);
            if (declarations.Any) yield return (ReadTypes(image, problems), declarations);
        }
    }

    private IEnumerable<Type> CandidateTypes(AttributeQuery query, List<string>? problems)
    {
        foreach (var (types, declarations) in Candidates(query, HandleKind.TypeDefinition, problems))
        foreach (var type in types)
            if (declarations.Contains(type.MetadataToken)) yield return type;
    }

    private IEnumerable<MethodInfo> CandidateMethods(AttributeQuery query, List<string>? problems)
    {
        const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Static | BindingFlags.Instance;
        foreach (var (types, declarations) in Candidates(query, HandleKind.MethodDefinition, problems))
        foreach (var type in types)
        {
            MethodInfo[] methods;
            try { methods = type.GetMethods(flags); }
            catch (Exception e) when (problems is not null && e is not OutOfMemoryException and not ObjectDisposedException)
            {
                problems.Add(ReadError(type, e));
                continue;
            }
            foreach (var method in methods)
                if (declarations.Contains(method.MetadataToken)) yield return method;
        }
    }

    // 在同一元数据上下文中核对类型身份，不能用运行时程序集名称拒绝已经转发的类型。
    private static List<(T, CustomAttributeData)> Match<T>(IEnumerable<T> members, AttributeQuery query,
        List<string>? problems, Func<T, bool>? filter = null)
        where T : MemberInfo
    {
        var matches = new List<(T, CustomAttributeData)>();
        var definition = query.Definition;
        foreach (var member in members)
        {
            var start = matches.Count;
            try
            {
                if (filter is not null && !filter(member)) continue;
                foreach (var data in member.GetCustomAttributesData())
                {
                    if (!query.Matches(data.AttributeType)) continue;
                    if (matches.Count != start && definition.GetCustomAttribute<AttributeUsageAttribute>()?.AllowMultiple != true)
                        throw new AmbiguousMatchException($"{Location(member)}: duplicate {definition.Name}");
                    matches.Add((member, data));
                }
            }
            catch (Exception e) when (problems is not null && e is not OutOfMemoryException and not ObjectDisposedException)
            {
                // 同一成员后续特性读取失败时，不能保留前面已经匹配的部分结果。
                matches.RemoveRange(start, matches.Count - start);
                problems.Add(e is AmbiguousMatchException ? e.Message : ReadError(member, e));
            }
        }
        return matches;
    }

    private static string Location(MemberInfo member) => member is Type type
        ? type.FullName ?? type.Name
        : $"{member.DeclaringType?.FullName}.{member.Name}";

    private static string ReadError(MemberInfo member, Exception error)
    {
        var kind = member is Type ? "type" : "method";
        return $"cannot read {kind} '{Location(member)}' of '{member.Module.Assembly.GetName().Name}': {error.Message}";
    }
}
