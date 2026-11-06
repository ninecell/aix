using System.Collections;
using System.Globalization;
using System.Reflection;

namespace Aix.Conf;

/// <summary>
/// 配置树与对象互转（Config 内部使用）：Decompose 把写入值分解为标量、数组或嵌套表，
/// Merge 做段合并（同键后写胜出，返回新表、不改入参），Bind 把段内容填到实例属性上，
/// ConvertValue 把树里的一个值转成想要的类型。
/// </summary>
internal static class Binder
{
    public static object Decompose(object value, string path)
    {
        switch (value)
        {
            case string or bool or char:
            case byte or sbyte or short or ushort or int or uint or long or ulong:
            case float or double or decimal:
            case DateTime or DateTimeOffset or Guid or TimeSpan:
                return value;
            case Enum e:
                return e.ToString();
            case IList sequence:
                return DecomposeSequence(sequence, path);
            case IDictionary source:
                return DecomposeDictionary(source, path);
            default:
                return DecomposeObject(value, path);
        }
    }

    public static Dictionary<string, object> Merge(Dictionary<string, object> target, Dictionary<string, object> source)
    {
        var merged = new Dictionary<string, object>(target, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
            if (value is Dictionary<string, object> subtree
                && merged.GetValueOrDefault(key) is Dictionary<string, object> existing)
                merged[key] = Merge(existing, subtree);
            else
                merged[key] = value;

        return merged;
    }

    public static void Bind(Dictionary<string, object> values, object instance, string path)
    {
        var type = instance.GetType();
        var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in props)
        {
            known.Add(prop.Name);
            if (!values.TryGetValue(prop.Name, out var value)) continue;
            if (!prop.CanWrite || prop.GetIndexParameters().Length > 0)
                throw new ConfigException(
                    $"Property {type.Name}.{prop.Name} is not writable but config key \"{path}.{prop.Name}\" exists",
                    $"{path}.{prop.Name}");
            prop.SetValue(instance, ConvertValue(value, prop.PropertyType, $"{path}.{prop.Name}"));
        }

        List<string>? rest = null;
        foreach (var key in values.Keys)
            if (!known.Contains(key))
                (rest ??= []).Add(key);

        if (rest is null) return;

        // 类型继承 Section 时，对不上的键收进 Extra（这个类型声明过允许带自定义参数）；
        // 不继承的类型对不上的键直接报错（多半是配置写错了，越早报越好）。
        // 按属性配对象、按字典配字典，各走各的：字典形状的段把目标类型写成字典属性就行
        if (instance is Section section)
        {
            foreach (var key in rest) section.Extra[key] = values[key];
            return;
        }

        throw new ConfigException(
            $"Unknown config keys in section \"{path}\": {string.Join(", ", rest)}", path);
    }

    // Config.Get<T> 的转换出口：把树里的一个值转成想要的类型
    internal static object ConvertValue(object value, Type target, string path)
    {
        var type = Nullable.GetUnderlyingType(target) ?? target;

        // 目标类型装得下当前值就原样返回（object 装任何值、long 装已经是 long 的数）
        if (type.IsInstanceOfType(value)) return value;

        if (value is Dictionary<string, object> table)
        {
            if (IsStringKeyDictionary(type))
            {
                if (type.IsInterface) type = typeof(Dictionary<,>).MakeGenericType(type.GetGenericArguments());
                var valueType = type.GetGenericArguments()[^1];
                if (Activator.CreateInstance(type) is not IDictionary result)
                    throw new ConfigException($"Cannot create an instance of {type.Name} at \"{path}\"", path);
                foreach (var (key, item) in table) result[key] = ConvertValue(item, valueType, $"{path}.{key}");
                return result;
            }

            // 段配到了标量类型上，报个能看懂的错，别往下走出一堆反射异常
            if (type.IsPrimitive || type.IsEnum || type == typeof(string))
                throw new ConfigException(
                    $"Value for config path \"{path}\" is a table and cannot convert to {type.Name}", path);

            var nested = Activator.CreateInstance(type);
            if (nested is null)
                throw new ConfigException(
                    $"Cannot create an instance of {type.Name} (no parameterless constructor) at \"{path}\"", path);
            Bind(table, nested, path);
            return nested;
        }

        if (value is object[] items)
        {
            if (type.IsArray && type.GetElementType() is { } elementType)
            {
                var result = Array.CreateInstance(elementType, items.Length);
                for (var i = 0; i < items.Length; i++)
                    result.SetValue(ConvertValue(items[i], elementType, $"{path}[{i}]"), i);
                return result;
            }

            if (IsList(type))
            {
                if (type.IsInterface) type = typeof(List<>).MakeGenericType(type.GetGenericArguments());
                var itemType = type.GetGenericArguments()[0];
                if (Activator.CreateInstance(type) is not IList list)
                    throw new ConfigException($"Cannot create an instance of {type.Name} at \"{path}\"", path);
                foreach (var item in items) list.Add(ConvertValue(item, itemType, $"{path}[]"));
                return list;
            }
        }

        try
        {
            if (type.IsEnum) return Enum.Parse(type, (string)value, true);
            return Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
        }
        catch (Exception e)
        {
            throw new ConfigException(
                $"Value for config path \"{path}\" cannot be converted to {type.Name}: {value}", path, e);
        }
    }

    private static object DecomposeSequence(IList sequence, string path)
    {
        var items = new object[sequence.Count];
        for (var i = 0; i < sequence.Count; i++)
        {
            var item = sequence[i];
            items[i] = item is null
                ? throw new ConfigException($"Cannot write null value at \"{path}[{i}]\"")
                : Decompose(item, $"{path}[{i}]");
        }

        return items;
    }

    private static object DecomposeDictionary(IDictionary source, string path)
    {
        var table = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in source)
        {
            var childPath = $"{path}.{entry.Key}";
            table[(string)entry.Key] = entry.Value is null
                ? throw new ConfigException($"Cannot write null value at \"{childPath}\"", childPath)
                : Decompose(entry.Value, childPath);
        }

        return table;
    }

    private static object DecomposeObject(object value, string path)
    {
        var type = value.GetType();
        if (type == typeof(object) || typeof(Delegate).IsAssignableFrom(type)) return value;
        var table = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0) continue;
            // 段名是类型声明的元数据（SectionName 只读），不进树：
            // 写进去读取端会因"不可写属性"拒绝整段，这段就再也读不回来了
            if (value is Section && prop.Name == nameof(Section.SectionName)) continue;
            var childPath = $"{path}.{prop.Name}";
            var propValue = prop.GetValue(value);
            table[prop.Name] = propValue is null
                ? throw new ConfigException($"Cannot write null value at \"{childPath}\"", childPath)
                : Decompose(propValue, childPath);
        }

        return table;
    }

    private static bool IsStringKeyDictionary(Type type)
    {
        if (!type.IsGenericType || type.GetGenericArguments()[0] != typeof(string)) return false;
        var def = type.GetGenericTypeDefinition();
        return def == typeof(Dictionary<,>) || def == typeof(IDictionary<,>);
    }

    private static bool IsList(Type type)
    {
        if (!type.IsGenericType) return false;
        var def = type.GetGenericTypeDefinition();
        return def == typeof(List<>) || def == typeof(IList<>);
    }
}
