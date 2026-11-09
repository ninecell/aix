using System.Diagnostics.CodeAnalysis;

namespace Aix.Conf;

/// <summary>
///     一个配置容器：一棵配置树，加上它的来历（名字、由哪些文件装出来）。
///     读用 <see cref="Get{T}(string)" />：路径指到段（如 "datasource.main"）就把整段拼成一个对象，
///     指到单个键（如 "node.admin"）就转成数字、字符串这些；段或键不存在会报错，
///     可能不存在的用 <see cref="TryGet{T}(string, out T)" />。
///     继承 <see cref="Section" /> 的段类型可以省路径：Get&lt;NodeSection&gt;() 读它自己声明的那个段。
///     写用 <see cref="Set(string, object)" />：按路径改一个值，程序运行中改配置（如调日志级别）走这里。
///     容器由 <see cref="Config.Load(string, string, LoadOptions?)" /> 装出来：带空间名的进程里随处可取
///     （Config.Space），不带空间名的是临时容器（如 manifest），谁装载谁拿着，用完就扔，名字是空串。
///     线程安全：读完全不加锁；写不改旧树，先复制一份改完再整个换掉，读写可以同时进行。
///     为低频更新设计——每次写都要复制整条路径，高频写的数据请换别的载体。
/// </summary>
public sealed class Space
{
    // 这棵树由哪些文件装出来（完整路径，按装载顺序），用来挡"同一个文件往一个空间装两遍"
    private readonly List<string> _files = [];
    private readonly Lock _writeLock = new();

    // 当前这棵树。发布之后永不原地修改：写的时候复制一份、改完整个换掉，读的一边不用加锁。
    // 直接碰这个字段的只有下面两个出入口，读和写都走 Volatile
    private Dictionary<string, object> _root = new(StringComparer.OrdinalIgnoreCase);

    // 登记表建空间用：空容器，内容由 LoadMore 装进去
    internal Space(string name)
    {
        Name = name;
    }

    // 临时装载用：带上解析好的树；从文件装载时把文件记进取值来历
    internal Space(string name, Dictionary<string, object> root, string? file = null)
    {
        Name = name;
        Publish(root);
        if (file is not null) _files.Add(file);
    }

    // 读当前树：不加锁，拿到的一定是某一刻的完整版本
    private Dictionary<string, object> Root => Volatile.Read(ref _root);

    /// <summary>空间名：带空间名装载的容器就是它在登记表里的名字；临时容器是空串。</summary>
    public string Name { get; }

    /// <summary>这棵树由哪些文件装出来（完整路径，按装载顺序）；从流装载的没有来源文件，是空列表。</summary>
    public IReadOnlyList<string> Files => _files.AsReadOnly();

    // 整棵换树：旧树从此不再有人改，还拿着旧树的读者不受影响
    private void Publish(Dictionary<string, object> newRoot)
    {
        Volatile.Write(ref _root, newRoot);
    }

    // 把新解析的内容合并进这棵树（空间装第二、第三个文件时走这里）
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
    ///     按路径读一个配置并转成 T。路径指到段时 T 是一个类，把整段拼成对象
    ///     （段里没写的键保持属性默认值，段里出现类上没有的键会报错，除非类继承
    ///     <see cref="Section" />）；指到单个键时 T 是数字、字符串这些，直接转换。
    ///     如：Get&lt;NodeOptions&gt;("node")、Get&lt;int&gt;("node.admin")。
    /// </summary>
    /// <typeparam name="T">想读成的类型。</typeparam>
    /// <param name="path">dot 分隔的路径。</param>
    /// <exception cref="ConfigException">路径不存在、段内未知键或类型转换失败。</exception>
    public T Get<T>(string path)
    {
        if (!TryGetRaw(path, out var value))
            throw new ConfigException($"Config path \"{path}\" does not exist", path);
        return (T)Binder.ConvertValue(value, typeof(T), path);
    }

    /// <summary>按路径尝试读取并转成 T：路径不存在返回 false（类型转换失败仍然抛错）。</summary>
    /// <typeparam name="T">想读成的类型。</typeparam>
    /// <param name="path">dot 分隔的路径。</param>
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
    ///     读 T 自己声明的那个配置段，段名不传：取 T 的 <see cref="Section.SectionName" />
    ///     （如 Get&lt;NodeSection&gt;() 读 [node] 段）。段不存在会报错，
    ///     可能不存在的用 <see cref="TryGet{T}(out T)" />。
    /// </summary>
    /// <typeparam name="T">继承 <see cref="Section" /> 的段类型，需要无参构造（用它造一次性实例读段名）。</typeparam>
    /// <exception cref="ConfigException">段不存在、段内未知键或类型转换失败。</exception>
    public T Get<T>() where T : Section, new()
    {
        return Get<T>(SectionPaths<T>.Path);
    }

    /// <summary>尝试读 T 自己声明的那个配置段，段名不传：段不存在返回 false（类型转换失败仍然抛错）。</summary>
    /// <typeparam name="T">继承 <see cref="Section" /> 的段类型，需要无参构造（用它造一次性实例读段名）。</typeparam>
    /// <param name="value">读到的值；段不存在为 default。</param>
    public bool TryGet<T>([MaybeNullWhen(false)] out T value) where T : Section, new()
    {
        return TryGet(SectionPaths<T>.Path, out value);
    }

    // 给启动期检查用:那边只有 meta.Conf 这个 Type,没有泛型参数
    // 段名来源与泛型版同一条路:SectionName 是实例属性,造一个一次性实例来问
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

    /// <summary>列出 path 段下面的子段名（值是表的键才算段）；path 省略时列顶层段名。</summary>
    /// <param name="path">dot 分隔的路径，空串表示顶层。</param>
    /// <exception cref="ConfigException">路径不存在。</exception>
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

    // 沿路径走到目标键，拿到树里的原始值；读的是发布中的树，不加锁。树里不存 null 值，命中即非空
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
    ///     按路径写入一个配置项：路径上缺的段自动创建。
    ///     value 是数字、字符串或数组时直接替换原值；是对象或字典时会被拆开、合并进目标段，只覆盖写出来的键。
    /// </summary>
    /// <param name="path">dot 分隔的路径。</param>
    /// <param name="value">写入的值，不可为 null。</param>
    /// <exception cref="ConfigException">值无法分解（如含 null 值）。</exception>
    public void Set(string path, object value)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(value);

        var segments = path.Split('.');
        var decomposed = Binder.Decompose(value, path);

        // 写之前先复制：克隆根与写路径上的段，改完整个换掉；并发写由锁排好队，保证不丢写
        lock (_writeLock)
        {
            var newRoot = new Dictionary<string, object>(Root, StringComparer.OrdinalIgnoreCase);
            var current = newRoot;
            for (var i = 0; i < segments.Length - 1; i++)
            {
                var next = current.GetValueOrDefault(segments[i]) is Dictionary<string, object> source
                    ? new Dictionary<string, object>(source, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); // 中间段缺失或原为标量时盖成空段（后写胜出）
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

    // 无路径重载的段名来源：SectionName 是实例成员，只能造一个一次性实例来问。
    // 每个类型只问这一次（泛型静态字段按类型缓存），实例问完即弃、不收藏
    private static class SectionPaths<T> where T : Section, new()
    {
        // ReSharper disable once StaticFieldInGenericType —— 按类型各存一份正是缓存本意
        public static readonly string Path = Read();

        private static string Read()
        {
            var name = new T().SectionName;
            // 段名为空往下走只会报"path 不存在"那种看不懂的错，在门口给个点名 T 的
            return string.IsNullOrWhiteSpace(name)
                ? throw new ConfigException($"{typeof(T).Name}.SectionName returned an empty section name")
                : name;
        }
    }
}
