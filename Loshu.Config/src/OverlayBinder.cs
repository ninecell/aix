using System.Collections;
using System.Globalization;
using System.Reflection;

namespace Loshu.Config;

/// <summary>
/// 把 overlay 的单个路径值织入 options 实例（装配期专用，ConfigStore 内部使用）：
/// 跳过首段（配置段名）后逐段解析属性或字典键（大小写不敏感），末端做类型转换后写入。
/// 嵌套对象/字典项不存在时按需用无参构造创建（TOML 只写了深层路径、中间层用类型默认的场景）。
/// </summary>
internal static class OverlayBinder
{
    public static void Bind(object options, string path, object value)
    {
        string[] segments = path.Split('.');

        object current = options;
        for (int i = 1; i < segments.Length - 1; i++)
        {
            current = Descend(current, segments[i], path);
        }

        string leaf = segments[^1];
        PropertyInfo? prop = FindProperty(current.GetType(), leaf);
        if (prop is null)
        {
            throw new ConfigException(
                $"Unknown config path \"{path}\" ({current.GetType().Name} has no property {leaf})", path);
        }
        object converted = Convert(value, prop.PropertyType, path);
        prop.SetValue(current, converted);
    }

    private static object Descend(object current, string segment, string path)
    {
        // 字符串键字典：段名作为键（datasource.sources.main 这类命名子项）
        if (AsStringKeyDictionary(current) is { } dict)
        {
            if (dict[segment] is object existing)
            {
                return existing;
            }
            Type valueType = current.GetType().GetGenericArguments()[^1];
            object created = CreateInstance(valueType, path);
            dict[segment] = created;
            return created;
        }

        PropertyInfo? prop = FindProperty(current.GetType(), segment);
        if (prop is null)
        {
            throw new ConfigException(
                $"Unknown config path \"{path}\" ({current.GetType().Name} has no property {segment})", path);
        }

        object? nested = prop.GetValue(current);
        if (nested is null)
        {
            nested = CreateInstance(prop.PropertyType, path);
            prop.SetValue(current, nested);
        }
        return nested;
    }

    private static IDictionary? AsStringKeyDictionary(object obj)
    {
        if (obj is not IDictionary dict)
        {
            return null;
        }
        Type type = obj.GetType();
        return type.IsGenericType && type.GetGenericArguments()[0] == typeof(string) ? dict : null;
    }

    private static PropertyInfo? FindProperty(Type type, string name)
    {
        foreach (PropertyInfo prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return prop;
            }
        }
        return null;
    }

    private static object CreateInstance(Type type, string path)
    {
        object? instance = Activator.CreateInstance(type);
        if (instance is null)
        {
            throw new ConfigException(
                $"Cannot create an instance of {type.Name} (no parameterless constructor) at \"{path}\"", path);
        }
        return instance;
    }

    private static object Convert(object value, Type target, string path)
    {
        Type type = Nullable.GetUnderlyingType(target) ?? target;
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
}
