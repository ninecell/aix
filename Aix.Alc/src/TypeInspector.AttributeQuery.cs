using System.Reflection;
using System.Reflection.Metadata;

namespace Aix.Alc;

public sealed partial class TypeInspector
{
    // 在一次查询中把运行时特性映射到当前集合。候选筛选和最终匹配共用同一个解析结果。
    // 注意：同一映像在不同版本中可能通过不同程序集转发，解析结果不能写回映像。
    private sealed class AttributeQuery(TypeInspector inspector, Type definition)
    {
        internal Type Definition { get; } = definition;
        // 特性全名包含嵌套外层类型，泛型特性还包含类型参数。
        internal string FullName { get; } = definition.FullName ?? throw new ArgumentException("Unnamed attribute type");
        private readonly AssemblyName _assembly = definition.Assembly.GetName();
        private Type? _expected;
        // 区分还未尝试解析和已确认当前集合中没有目标契约。
        private bool _resolved;

        // 只在出现同名候选时解析目标。其他库的同名声明不要求额外部署目标契约。
        private Type? Expected
        {
            get
            {
                if (_resolved) return _expected;
                Assembly assembly;
                try { assembly = inspector.Context.LoadFromAssemblyName(_assembly); }
                catch (FileNotFoundException)
                {
                    _resolved = true;
                    return null;
                }
                // 旧版程序集可能尚未定义该特性。声明自身缺少引用时，读取 AttributeType 仍会报错。
                _expected = assembly.GetType(FullName, throwOnError: false);
                _resolved = true;
                return _expected;
            }
        }

        // 判断这个来源的同名特性是否还需要逐成员检查。
        // 说明：来源可能转发到目标类型。无法确认来源时也要保留候选，由成员检查报告错误。
        internal bool MayMatch(AssemblyNameInfo scope)
        {
            if (string.Equals(scope.Name, _assembly.Name, StringComparison.OrdinalIgnoreCase)) return true;
            try
            {
                var assembly = inspector.Context.LoadFromAssemblyName(scope.ToAssemblyName());
                var actual = assembly.GetType(FullName, throwOnError: false);
                return actual is null || actual == Expected;
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException or BadImageFormatException)
            {
                return true;
            }
        }

        // 对候选成员上的特性做最终身份比较。类型转发不改变全名，但会改变定义程序集。
        internal bool Matches(Type actual)
        {
            if (_expected is not null) return actual == _expected;
            return actual.FullName == FullName && actual == Expected;
        }
    }
}
