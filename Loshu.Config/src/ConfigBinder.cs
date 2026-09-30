using System.Collections;
using System.Globalization;
using System.Reflection;

namespace Loshu.Config;

/// <summary>
/// 配置树与对象互转（Config 内部使用）：Decompose 把写入值分解为标量、数组或嵌套表，
/// Merge 做段合并（同键后写胜出，返回新表、不改入参），Bind 把段内容绑定到实例属性并拒绝段内未知键。
/// </summary>
internal static class ConfigBinder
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
        {
            if (value is Dictionary<string, object> subtree
                && merged.GetValueOrDefault(key) is Dictionary<string, object> existing)
            {
                merged[key] = Merge(existing, subtree);
            }
            else
            {
                merged[key] = value;
            }
        }
        return merged;
    }

    public static void Bind(Dictionary<string, object> values, object instance, string section)
    {
        Type type = instance.GetType();
        PropertyInfo[] props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PropertyInfo prop in props)
        {
            known.Add(prop.Name);
            if (!values.TryGetValue(prop.Name, out object? value))
            {
                continue;
            }
            if (!prop.CanWrite || prop.GetIndexParameters().Length > 0)
            {
                throw new ConfigException(
                    $"Property {type.Name}.{prop.Name} is not writable but config key \"{section}.{prop.Name}\" exists",
                    $"{section}.{prop.Name}");
            }
            prop.SetValue(instance, ConvertValue(value, prop.PropertyType, $"{section}.{prop.Name}"));
        }

        List<string>? rest = null;
        foreach (string key in values.Keys)
        {
            if (!known.Contains(key))
            {
                (rest ??= []).Add(key);
            }
        }
        if (rest is null)
        {
            return;
        }

        // 命名子项：未匹配到属性的键流入类型中唯一的字符串键字典属性（如 datasource.main/minor）；
        // 子项内部的键校验照旧严格。无字典属性可承接时才是未知键。
        PropertyInfo? sink = FindDictionarySink(props);
        if (sink is null)
        {
            throw new ConfigException(
                $"Unknown config keys in section \"{section}\": {string.Join(", ", rest)}", section);
        }
        var items = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in rest)
        {
            items[key] = values[key];
        }
        sink.SetValue(instance, ConvertValue(items, sink.PropertyType, section));
    }

    private static PropertyInfo? FindDictionarySink(PropertyInfo[] props)
    {
        PropertyInfo? sink = null;
        foreach (PropertyInfo prop in props)
        {
            if (prop.CanWrite && prop.GetIndexParameters().Length == 0 && IsStringKeyDictionary(prop.PropertyType))
            {
                if (sink is not null)
                {
                    return null;
                }
                sink = prop;
            }
        }
        return sink;
    }

    private static object ConvertValue(object value, Type target, string path)
    {
        Type type = Nullable.GetUnderlyingType(target) ?? target;

        if (value is Dictionary<string, object> table)
        {
            if (IsStringKeyDictionary(type))
            {
                if (type.IsInterface)
                {
                    type = typeof(Dictionary<,>).MakeGenericType(type.GetGenericArguments());
                }
                Type valueType = type.GetGenericArguments()[^1];
                if (Activator.CreateInstance(type) is not IDictionary result)
                {
                    throw new ConfigException($"Cannot create an instance of {type.Name} at \"{path}\"", path);
                }
                foreach (var (key, item) in table)
                {
                    result[key] = ConvertValue(item, valueType, $"{path}.{key}");
                }
                return result;
            }

            object? nested = Activator.CreateInstance(type);
            if (nested is null)
            {
                throw new ConfigException(
                    $"Cannot create an instance of {type.Name} (no parameterless constructor) at \"{path}\"", path);
            }
            Bind(table, nested, path);
            return nested;
        }

        if (value is object[] items)
        {
            if (type.IsArray && type.GetElementType() is { } elementType)
            {
                var result = Array.CreateInstance(elementType, items.Length);
                for (int i = 0; i < items.Length; i++)
                {
                    result.SetValue(ConvertValue(items[i], elementType, $"{path}[{i}]"), i);
                }
                return result;
            }
            if (IsList(type))
            {
                if (type.IsInterface)
                {
                    type = typeof(List<>).MakeGenericType(type.GetGenericArguments());
                }
                Type itemType = type.GetGenericArguments()[0];
                if (Activator.CreateInstance(type) is not IList list)
                {
                    throw new ConfigException($"Cannot create an instance of {type.Name} at \"{path}\"", path);
                }
                foreach (object item in items)
                {
                    list.Add(ConvertValue(item, itemType, $"{path}[]"));
                }
                return list;
            }
        }

        try
        {
            if (type.IsInstanceOfType(value))
            {
                return value;
            }
            if (type.IsEnum)
            {
                return Enum.Parse(type, (string)value, ignoreCase: true);
            }
            return System.Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
        }
        catch (Exception e)
        {
            throw new ConfigException(
                $"Value for config path \"{path}\" cannot be converted to {type.Name}: {value}", path, innerException: e);
        }
    }

    private static object DecomposeSequence(IList sequence, string path)
    {
        var items = new object[sequence.Count];
        for (int i = 0; i < sequence.Count; i++)
        {
            object? item = sequence[i];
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
            string childPath = $"{path}.{entry.Key}";
            table[(string)entry.Key] = entry.Value is null
                ? throw new ConfigException($"Cannot write null value at \"{childPath}\"", childPath)
                : Decompose(entry.Value, childPath);
        }
        return table;
    }

    private static object DecomposeObject(object value, string path)
    {
        Type type = value.GetType();
        if (type == typeof(object) || typeof(Delegate).IsAssignableFrom(type))
        {
            return value;
        }
        var table = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (PropertyInfo prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0)
            {
                continue;
            }
            string childPath = $"{path}.{prop.Name}";
            object? propValue = prop.GetValue(value);
            table[prop.Name] = propValue is null
                ? throw new ConfigException($"Cannot write null value at \"{childPath}\"", childPath)
                : Decompose(propValue, childPath);
        }
        return table;
    }

    private static bool IsStringKeyDictionary(Type type)
    {
        if (!type.IsGenericType || type.GetGenericArguments()[0] != typeof(string))
        {
            return false;
        }
        Type def = type.GetGenericTypeDefinition();
        return def == typeof(Dictionary<,>) || def == typeof(IDictionary<,>);
    }

    private static bool IsList(Type type)
    {
        if (!type.IsGenericType)
        {
            return false;
        }
        Type def = type.GetGenericTypeDefinition();
        return def == typeof(List<>) || def == typeof(IList<>);
    }
}
