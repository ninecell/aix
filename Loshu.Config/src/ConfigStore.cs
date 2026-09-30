using System.Reflection;

namespace Loshu.Config;

/// <summary><see cref="IConfigStore"/> 默认实现。装配期单线程写、运行期只读，不加锁。</summary>
public sealed class ConfigStore : IConfigStore
{
    private readonly Dictionary<Type, object> _options = [];
    private readonly Dictionary<string, Type> _sections = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public T Get<T>() where T : class => (T)Get(typeof(T));

    /// <inheritdoc />
    public object Get(Type optionsType)
    {
        if (!_options.TryGetValue(optionsType, out object? value))
        {
            throw new ConfigException(
                $"配置段未注册: {optionsType.Name}（段名 \"{SectionName(optionsType)}\"）",
                SectionName(optionsType));
        }
        return value;
    }

    /// <inheritdoc />
    public bool TryGet<T>(out T? options) where T : class
    {
        if (_options.TryGetValue(typeof(T), out object? value))
        {
            options = (T)value;
            return true;
        }
        options = null;
        return false;
    }

    /// <inheritdoc />
    public void Set<T>(T options) where T : class => Set(typeof(T), options);

    /// <inheritdoc />
    public void Set(Type optionsType, object options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!optionsType.IsInstanceOfType(options))
        {
            throw new ConfigException(
                $"options 实例类型 {options.GetType().Name} 与登记类型 {optionsType.Name} 不符");
        }

        string section = SectionName(optionsType);
        if (_sections.TryGetValue(section, out Type? existing) && existing != optionsType)
        {
            throw new ConfigException(
                $"配置段名冲突: \"{section}\" 同时被 {existing.Name} 与 {optionsType.Name} 使用", section);
        }
        _sections[section] = optionsType;
        _options[optionsType] = options;
    }

    /// <inheritdoc />
    public void ApplyOverlay(ConfigOverlay overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        foreach (var (path, value) in overlay.Values)
        {
            if (!path.Contains('.'))
            {
                throw new ConfigException($"配置项必须位于段内（缺少段名）: \"{path}\"", path);
            }

            string head = path[..path.IndexOf('.')];
            if (!_sections.TryGetValue(head, out Type? optionsType))
            {
                throw new ConfigException(
                    $"未知配置段 \"{head}\"（已注册: {string.Join(", ", _sections.Keys)}）", path);
            }
            OverlayBinder.Bind(_options[optionsType], path, value);
        }
    }

    /// <summary>推导类型的配置段名：优先 <see cref="ConfigSectionAttribute"/>，否则类型名去 Options 后缀后小写。</summary>
    private static string SectionName(Type optionsType)
    {
        var attr = optionsType.GetCustomAttribute<ConfigSectionAttribute>();
        if (attr is not null)
        {
            return attr.Name;
        }
        string name = optionsType.Name;
        return name.EndsWith("Options", StringComparison.Ordinal)
            ? name[..^"Options".Length].ToLowerInvariant()
            : name.ToLowerInvariant();
    }
}
