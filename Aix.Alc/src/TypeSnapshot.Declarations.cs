using System.Reflection;
using System.Reflection.Metadata;

namespace Aix.Alc;

public sealed partial class TypeSnapshot
{
    // 查找可能带有指定特性的类型，供需要逐类型核对特性并汇总错误的查询使用。
    // 注意：不提前解析特性类型，缺少特性依赖时仍能定位到每个受影响的声明。
    internal IReadOnlyList<Type> CandidateTypes<T>(List<string> problems) where T : Attribute
    {
        lock (_gate) return CandidateTypes(typeof(T), problems).ToArray();
    }

    // 逐文件选出可能带有目标特性的声明。标识只在所属文件内有效，不能跨版本或跨文件比较。
    private IEnumerable<(ArraySegment<Type> Types, AssemblyImage.Declarations Declarations)> Candidates(
        Type attribute, HandleKind target, List<string>? problems = null)
    {
        var assemblyName = attribute.Assembly.GetName().Name;
        foreach (var source in Sources)
        {
            var declarations = source.Image?.FindDeclarations(attribute, target, assemblyName) ?? AssemblyImage.Declarations.All;
            if (declarations.Any) yield return (ReadTypes(source, problems), declarations);
        }
    }

    private IEnumerable<Type> CandidateTypes(Type attribute, List<string>? problems = null)
    {
        foreach (var (types, declarations) in Candidates(attribute, HandleKind.TypeDefinition, problems))
        foreach (var type in types)
            if (declarations.Contains(type.MetadataToken)) yield return type;
    }

    private IEnumerable<MethodInfo> CandidateMethods(Type attribute)
    {
        const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Static | BindingFlags.Instance;
        foreach (var (types, declarations) in Candidates(attribute, HandleKind.MethodDefinition))
        foreach (var type in types)
        foreach (var method in type.GetMethods(flags))
            if (declarations.Contains(method.MetadataToken)) yield return method;
    }

    // 查找直接声明了指定特性的类型及其特性数据，不执行特性构造函数。
    internal IReadOnlyList<(Type Type, CustomAttributeData Attribute)> TypesWithAttribute<T>() where T : Attribute
    {
        lock (_gate)
        {
            var attribute = Resolve<T>();
            return Match(CandidateTypes(attribute), attribute, typeof(T));
        }
    }

    // 查找直接声明了指定特性的方法及其特性数据，不执行特性构造函数。
    // 说明：保留非公开方法和实例方法，由调用方判断签名是否有效。
    internal IReadOnlyList<(MethodInfo Method, CustomAttributeData Attribute)> MethodsWithAttribute<T>() where T : Attribute
    {
        lock (_gate)
        {
            var attribute = Resolve<T>();
            return Match(CandidateMethods(attribute), attribute, typeof(T));
        }
    }

    // 按元数据类型身份匹配特性。只返回命中的声明，避免未遍历完的查询保留整个程序集集合。
    private static List<(T, CustomAttributeData)> Match<T>(IEnumerable<T> members, Type attribute, Type definition)
        where T : MemberInfo
    {
        var matches = new List<(T, CustomAttributeData)>();
        foreach (var member in members)
        {
            var found = false;
            foreach (var data in member.GetCustomAttributesData())
            {
                if (data.AttributeType != attribute) continue;
                if (found && definition.GetCustomAttribute<AttributeUsageAttribute>()?.AllowMultiple != true)
                    throw new AmbiguousMatchException($"Duplicate {attribute.FullName} on {member.Name}");
                matches.Add((member, data));
                found = true;
            }
        }
        return matches;
    }
}
