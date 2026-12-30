using System.Diagnostics.CodeAnalysis;

namespace Aix.Conf;

/// <summary>
///     保存一组配置，供调用者按路径读取或更新单个值和整段配置。
///     说明：路径用点分隔，不区分大小写。路径可能不存在时可用 <see cref="TryGet{T}(string, out T)" />。
///     读取 <see cref="Section" /> 子类时可以省略路径，使用该类型声明的段名。
///     注意：直接修改读到的原始字典或数组会绕过写锁，影响共享这些数据的读取操作。并发更新请用 <see cref="Set(string, object)" />。
/// </summary>
public sealed class Space
{
    // 按加载顺序记录文件的完整路径，用于识别同一空间内的重复加载。
    private readonly List<string> _files = [];
    // 串行执行文件合并和 Set 写入的锁。
    private readonly Lock _writeLock = new();

    // 保存当前配置树的根节点。
    // 说明：Set 和 LoadMore 复制需要更新的部分，再替换根节点。
    private Dictionary<string, object> _root = new(StringComparer.OrdinalIgnoreCase);

    // 创建空的共享空间，后续通过 LoadMore 加载文件。
    internal Space(string name)
    {
        Name = name;
    }

    // 用已解析的配置树创建临时空间，若来自文件则记录路径。
    internal Space(string name, Dictionary<string, object> root, string? file = null)
    {
        Name = name;
        Publish(root);
        if (file is not null) _files.Add(file);
    }

    // 取当前配置树的完整版本，供一次读取从头到尾使用。
    private Dictionary<string, object> Root => Volatile.Read(ref _root);

    /// <summary>用于查找共享空间的名称。临时空间的名称为空字符串。</summary>
    public string Name { get; }

    /// <summary>
    ///     按加载顺序列出来源文件的完整路径。从流加载时列表为空。
    ///     注意：这是随文件加载而更新的只读列表，不要在合并文件时并发枚举。
    /// </summary>
    public IReadOnlyList<string> Files => _files.AsReadOnly();

    // 发布新配置树，让后续读取看到更新，不影响正在读取旧版本的调用者。
    private void Publish(Dictionary<string, object> newRoot)
    {
        Volatile.Write(ref _root, newRoot);
    }

    // 合并一个文件的配置并记录来源。同一空间不允许重复加载相同的完整路径。
    internal void LoadMore(string full, Dictionary<string, object> incoming)
    {
        lock (_writeLock)
        {
            if (_files.Contains(full))
                throw new ConfigException($"Config file \"{full}\" is already loaded in space \"{Name}\"");
            Publish(Binder.Merge(Root, incoming));
            _files.Add(full);
        }
    }

    // ---- 读 ----

    /// <summary>
    ///     按路径读取单个值或整段配置，返回转换后的对象。
    ///     说明：例如 Get&lt;int&gt;("node.admin") 读取端口，Get&lt;NodeOptions&gt;("node") 读取整段。
    ///     注意：读取为对象时，未配置的属性保留默认值。只有 <see cref="Section" /> 子类会将未知键保存在 Extra 中，其他对象遇到未知键会报错。
    /// </summary>
    /// <typeparam name="T">想读成的类型。</typeparam>
    /// <param name="path">用点分隔的配置路径。</param>
    /// <exception cref="ConfigException">路径不存在、属性不可写、段内有未知键或类型转换失败。</exception>
    public T Get<T>(string path)
    {
        if (!TryGetRaw(path, out var value))
            throw new ConfigException($"Config path \"{path}\" does not exist", path);
        return (T)Binder.ConvertValue(value, typeof(T), path);
    }

    /// <summary>
    ///     尝试按路径读取配置并转换为指定类型，找到并转换成功时返回 true。
    ///     注意：仅路径不存在时返回 false，转换失败仍会抛出异常。
    /// </summary>
    /// <typeparam name="T">想读成的类型。</typeparam>
    /// <param name="path">用点分隔的配置路径。</param>
    /// <param name="value">读到的值；路径不存在为 default。</param>
    public bool TryGet<T>(string path, [MaybeNullWhen(false)] out T value)
    {
        if (!TryGetRaw(path, out var raw))
        {
            value = default;
            return false;
        }

        value = (T)Binder.ConvertValue(raw, typeof(T), path);
        return true;
    }

    /// <summary>
    ///     按 T 声明的 <see cref="Section.SectionName" /> 读取配置段，例如 Get&lt;NodeSection&gt;() 读取 [node]。
    ///     段可能不存在时用 <see cref="TryGet{T}(out T)" />。
    /// </summary>
    /// <typeparam name="T">声明段名的 <see cref="Section" /> 子类，须有公共无参构造函数。</typeparam>
    /// <exception cref="ConfigException">段不存在、属性不可写、嵌套对象含未知键或类型转换失败。</exception>
    public T Get<T>() where T : Section, new()
    {
        return Get<T>(SectionPaths<T>.Path);
    }

    /// <summary>
    ///     尝试按 T 声明的段名读取配置，段不存在时返回 false。
    ///     注意：转换失败仍会抛出异常。
    /// </summary>
    /// <typeparam name="T">声明段名的 <see cref="Section" /> 子类，须有公共无参构造函数。</typeparam>
    /// <param name="value">读到的值；段不存在为 default。</param>
    public bool TryGet<T>([MaybeNullWhen(false)] out T value) where T : Section, new()
    {
        return TryGet(SectionPaths<T>.Path, out value);
    }

    // 按运行时指定的类型读取它声明的配置段，段不存在时返回 false。
    // 注意：类型须为有公共无参构造函数的非抽象 Section 子类，才能创建非空实例读取段名。转换失败仍会抛出异常。
    public bool TryGet(Type section, [MaybeNullWhen(false)] out object? value)
    {
        var path = ((Section)Activator.CreateInstance(section)!).SectionName;
        if (!TryGetRaw(path, out var raw))
        {
            value = null;
            return false;
        }

        value = Binder.ConvertValue(raw, section, path);
        return true;
    }

    /// <summary>列出指定段的直接子段名，不含普通键。省略路径时列出顶层段名。</summary>
    /// <param name="path">用点分隔的路径，空字符串表示顶层。</param>
    /// <exception cref="ConfigException">路径不存在或指向的不是段。</exception>
    public string[] Sections(string path = "")
    {
        ArgumentNullException.ThrowIfNull(path);
        var current = Root;
        if (path.Length > 0)
            foreach (var segment in path.Split('.'))
            {
                if (current.GetValueOrDefault(segment) is not Dictionary<string, object> nested)
                    throw new ConfigException($"Config path '{path}' does not exist", path);
                current = nested;
            }

        var names = new List<string>();
        foreach (var (key, value) in current)
            if (value is Dictionary<string, object>)
                names.Add(key);
        return [.. names];
    }

    // 按路径查找未经转换的配置值。配置树不存 null，因此找到时值一定非空。
    private bool TryGetRaw(string path, [NotNullWhen(true)] out object? value)
    {
        ArgumentNullException.ThrowIfNull(path);
        value = null;
        var segments = path.Split('.');
        var current = Root;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            if (current.GetValueOrDefault(segments[i]) is not Dictionary<string, object> nested) return false;
            current = nested;
        }

        return current.TryGetValue(segments[^1], out value);
    }

    // ---- 写 ----

    /// <summary>
    ///     按路径更新内存中的配置，自动创建缺少的段，不写回源文件。
    ///     说明：对象或字典与已有段按键合并，数字、字符串和数组直接替换原值。
    ///     注意：写入对象时，属性的默认值也会覆盖同名键。如果路径中间某个键原来不是段，新段会替换它的值。
    /// </summary>
    /// <param name="path">用点分隔的配置路径。</param>
    /// <param name="value">写入的值，不可为 null。</param>
    /// <exception cref="ConfigException">值无法分解（如含 null 值）。</exception>
    public void Set(string path, object value)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(value);

        var segments = path.Split('.');
        var decomposed = Binder.Decompose(value, path);

        // 只复制要改的路径，其他分支可与旧版本共享。锁内必须从最新版本开始，才能保留其他线程的更新。
        lock (_writeLock)
        {
            var newRoot = new Dictionary<string, object>(Root, StringComparer.OrdinalIgnoreCase);
            var current = newRoot;
            for (var i = 0; i < segments.Length - 1; i++)
            {
                var next = current.GetValueOrDefault(segments[i]) is Dictionary<string, object> source
                    ? new Dictionary<string, object>(source, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); // 路径经过已有的标量时，新段会取代它。
                current[segments[i]] = next;
                current = next;
            }

            var leaf = segments[^1];
            current[leaf] = decomposed is Dictionary<string, object> subtree
                            && current.GetValueOrDefault(leaf) is Dictionary<string, object> target
                ? Binder.Merge(target, subtree)
                : decomposed;

            Publish(newRoot);
        }
    }

    // 为省略路径的读取操作缓存每种配置类型的段名。
    // 说明：SectionName 是实例属性，只在首次读取段名时创建临时实例，不保留实例。
    private static class SectionPaths<T> where T : Section, new()
    {
        // 配置类型 T 声明的段名。
        // ReSharper disable once StaticFieldInGenericType —— 按类型各存一份正是缓存本意
        public static readonly string Path = Read();

        // 读取并校验段名，避免把错误的类型声明误报为配置路径不存在。
        private static string Read()
        {
            var name = new T().SectionName;
            return string.IsNullOrWhiteSpace(name)
                ? throw new ConfigException($"{typeof(T).Name}.SectionName returned an empty section name")
                : name;
        }
    }
}
