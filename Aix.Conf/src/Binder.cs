using System.Collections;
using System.Globalization;
using System.Reflection;

namespace Aix.Conf;

/// <summary>
/// 在配置树和调用者使用的对象之间转换数据，并按键合并配置段。
/// </summary>
internal static class Binder
{
    // 把要写入的值转成配置树能保存的形式：单个值、数组或嵌套的表。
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

    // 把 source 中的键合并到 target 的副本中，不修改原表。
    // 说明：同名子表逐层合并，其他同名键以 source 为准。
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

    // 按配置键给实例的同名属性赋值，未配置的属性保持原值。
    // 注意：只有 Section 会把未知键保存在 Extra 中，其他对象遇到未知键会报错。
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

        if (instance is Section section)
        {
            foreach (var key in rest) section.Extra[key] = values[key];
            return;
        }

        throw new ConfigException(
            $"Unknown config keys in section \"{path}\": {string.Join(", ", rest)}", path);
    }

    // 将配置值转换为指定类型。
    // 说明：类型已匹配时直接返回原值。修改这样取得的原始字典或数组会改变配置。
    internal static object ConvertValue(object value, Type target, string path)
    {
        var type = Nullable.GetUnderlyingType(target) ?? target;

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

            // 先指出配置路径和类型不匹配，避免反射异常掩盖原因。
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

    // 把列表转成配置数组，遇到 null 时在错误消息中标明元素下标。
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

    // 把字符串键字典转成配置段，保留每个键对应的完整路径用于报错。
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

    // 把对象的公共可读属性转成配置项，跳过索引属性。
    private static object DecomposeObject(object value, string path)
    {
        var type = value.GetType();
        if (type == typeof(object) || typeof(Delegate).IsAssignableFrom(type)) return value;
        var table = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0) continue;
            // SectionName 是只读属性，写进配置后再读取整段就会因无法赋值而失败。
            if (value is Section && prop.Name == nameof(Section.SectionName)) continue;
            var childPath = $"{path}.{prop.Name}";
            var propValue = prop.GetValue(value);
            table[prop.Name] = propValue is null
                ? throw new ConfigException($"Cannot write null value at \"{childPath}\"", childPath)
                : Decompose(propValue, childPath);
        }

        return table;
    }

    // 判断能否按字符串键字典读取配置段，只支持 Dictionary 和 IDictionary。
    private static bool IsStringKeyDictionary(Type type)
    {
        if (!type.IsGenericType || type.GetGenericArguments()[0] != typeof(string)) return false;
        var def = type.GetGenericTypeDefinition();
        return def == typeof(Dictionary<,>) || def == typeof(IDictionary<,>);
    }

    // 判断能否按列表读取配置数组，只支持 List 和 IList。
    private static bool IsList(Type type)
    {
        if (!type.IsGenericType) return false;
        var def = type.GetGenericTypeDefinition();
        return def == typeof(List<>) || def == typeof(IList<>);
    }
}
