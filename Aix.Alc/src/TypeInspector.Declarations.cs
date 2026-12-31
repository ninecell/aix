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
        lock (_gate) return Match(CandidateTypes(typeof(T), problems), typeof(T), problems, filter);
    }

    // 查找直接声明了指定特性的方法，包括非公开方法和实例方法。
    // 说明：默认遇错抛出；指定 problems 时记录错误，继续检查其他声明。
    internal IReadOnlyList<(MethodInfo Method, CustomAttributeData Attribute)> MethodsWithAttribute<T>(
        List<string>? problems = null) where T : Attribute
    {
        lock (_gate) return Match(CandidateMethods(typeof(T), problems), typeof(T), problems);
    }

    // 逐文件选出可能带有目标特性的声明。标识只在所属文件内有效，不能跨版本或跨文件比较。
    private IEnumerable<(ArraySegment<Type> Types, AssemblyImage.Declarations Declarations)> Candidates(
        Type attribute, HandleKind target, List<string>? problems)
    {
        var assemblyName = attribute.Assembly.GetName().Name;
        foreach (var image in Targets)
        {
            var declarations = image.FindDeclarations(attribute, target, assemblyName);
            if (declarations.Any) yield return (ReadTypes(image, problems), declarations);
        }
    }

    private IEnumerable<Type> CandidateTypes(Type attribute, List<string>? problems)
    {
        foreach (var (types, declarations) in Candidates(attribute, HandleKind.TypeDefinition, problems))
        foreach (var type in types)
            if (declarations.Contains(type.MetadataToken)) yield return type;
    }

    private IEnumerable<MethodInfo> CandidateMethods(Type attribute, List<string>? problems)
    {
        const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Static | BindingFlags.Instance;
        foreach (var (types, declarations) in Candidates(attribute, HandleKind.MethodDefinition, problems))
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

    // 先排除其他程序集中的同名特性，再在本检查器中核对类型身份。
    // 说明：只在实际遇到匹配的声明时解析目标特性，空集合不要求包含它所在的程序集。
    private List<(T, CustomAttributeData)> Match<T>(IEnumerable<T> members, Type definition, List<string>? problems,
        Func<T, bool>? filter = null)
        where T : MemberInfo
    {
        var matches = new List<(T, CustomAttributeData)>();
        Type? expected = null;
        var assemblyName = definition.Assembly.GetName().Name;

        bool Matches(Type actual)
        {
            if (expected is not null) return actual == expected;
            if (actual.FullName != definition.FullName ||
                !string.Equals(actual.Assembly.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase))
                return false;
            expected = Resolve(definition);
            return actual == expected;
        }

        foreach (var member in members)
        {
            var start = matches.Count;
            try
            {
                if (filter is not null && !filter(member)) continue;
                foreach (var data in member.GetCustomAttributesData())
                {
                    if (!Matches(data.AttributeType)) continue;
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
