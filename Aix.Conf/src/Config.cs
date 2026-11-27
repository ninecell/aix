using System.Text;
using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Parsing;

namespace Aix.Conf;

/// <summary>
///     配置门面：负责装载 TOML 文件和管理空间，自己不存配置。
///     两种装载：只给文件名的 <see cref="Load(string, LoadOptions?)" /> 造一个临时容器，谁调用谁拿着，
///     用完就扔（manifest 这类）；带空间名的 <see cref="Load(string, string, LoadOptions?)" /> 把文件
///     装进一个空间，进程里随处用 <see cref="Space(string)" /> 取到同一个容器，boot 装的节点配置走这里。
///     配置本身在 <see cref="Space" /> 容器上：读 Get、写 Set。
///     同一个空间装多个文件会合并（只盖后装文件里写出来的键）；同一个文件装两遍会报错。
/// </summary>
public static class Config
{
    // 临时空间名(不保存)
    private const string TransientSpace = "";

    // 空间登记表：空间名 → 容器。带空间名装载的配置都在这里，进程内随处可取
    private static readonly Lock RegistryLock = new();
    private static readonly Dictionary<string, Space> Container = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>装载一个 TOML 文件当临时配置容器：不登记空间，谁调用谁拿着用。</summary>
    /// <param name="path">TOML 文件路径。</param>
    /// <param name="options">装载设置，见 <see cref="LoadOptions" />。</param>
    /// <returns>装载出来的临时容器。</returns>
    /// <exception cref="ConfigException">不是合法 UTF-8、语法错误（含重复定义）、存在未定义变量，或同一层有只差大小写的键。</exception>
    public static Space Load(string path, LoadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var full = Path.GetFullPath(path);
        using var stream = File.OpenRead(full);
        return new Space(TransientSpace, Parse(stream, options, full), full);
    }

    /// <summary>从流装载一个临时配置容器（没有来源文件）。</summary>
    /// <param name="stream">TOML 内容流。</param>
    /// <param name="options">装载设置，见 <see cref="LoadOptions" />。</param>
    /// <returns>装载出来的临时容器。</returns>
    /// <exception cref="ConfigException">不是合法 UTF-8、语法错误（含重复定义）、存在未定义变量，或同一层有只差大小写的键。</exception>
    public static Space Load(Stream stream, LoadOptions? options = null)
    {
        return new Space(TransientSpace, Parse(stream, options, null));
    }

    /// <summary>
    ///     把 TOML 文件装进一个空间：空间还不存在就建一个容器并登记；已存在就把文件内容合并进那个容器
    ///     （两边都有的段，只盖文件里写出来的键，后装的盖先装的）。同一个文件往同一个空间装第二遍会报错。
    ///     返回值就是这个空间的容器，进程里其他地方用 <see cref="Space(string)" /> 取到的是同一个。
    /// </summary>
    /// <param name="space">空间名，自己定（如 "main"）；同名即同一个容器，不分大小写。</param>
    /// <param name="path">TOML 文件路径。</param>
    /// <param name="options">装载设置，见 <see cref="LoadOptions" />。</param>
    /// <returns>该空间的配置容器。</returns>
    /// <exception cref="ConfigException">不是合法 UTF-8、语法错误（含重复定义）、存在未定义变量、同一层有只差大小写的键，或同一文件重复装载。</exception>
    public static Space Load(string space, string path, LoadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(space);
        ArgumentNullException.ThrowIfNull(path);

        var full = Path.GetFullPath(path);
        using var stream = File.OpenRead(full);
        var root = Parse(stream, options, full);

        lock (RegistryLock)
        {
            if (!Container.TryGetValue(space, out var existing))
            {
                existing = new Space(space);
                Container[space] = existing;
            }

            existing.LoadMore(full, root);
            return existing;
        }
    }

    /// <summary>取一个空间的容器；这个空间还没装载过任何文件会报错。</summary>
    /// <param name="name">空间名，不分大小写。</param>
    public static Space Space(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        lock (RegistryLock)
        {
            return Container.TryGetValue(name, out var space)
                ? space
                : throw new ConfigException($"Config space \"{name}\" is not loaded yet");
        }
    }

    /// <summary>列出当前已装载的空间名。</summary>
    public static string[] Spaces()
    {
        lock (RegistryLock)
        {
            return [.. Container.Keys];
        }
    }

    // ---- 解析 ----

    // 把 TOML 流变成配置树：先过语法校验、再解析、把字符串里的 ${VAR} 换成变量值、逐层装进字典。
    // source：报错里标出处用的文件路径，从流装载时没有
    private static Dictionary<string, object> Parse(Stream stream, LoadOptions? options, string? source)
    {
        var text = ReadText(stream, source);
        TomlTable? table;
        try
        {
            // TOML 规范不许的重复定义（同一个键写两遍、同一个 [段] 写两遍等），直接读成 TomlTable 时
            // Tomlyn 不报错、只留后写的（TomlSerializerOptions.DuplicateKeyHandling 管不到这种读法，实测），
            // 先过一遍语法校验拦下，报错带行列
            var syntax = SyntaxParser.Parse(text, source ?? "<stream>", true);
            if (syntax.HasErrors)
                throw new ConfigException($"Failed to parse TOML: {FirstError(syntax.Diagnostics)}");
            table = TomlSerializer.Deserialize<TomlTable>(text);
        }
        // 解析器自己也会直接抛：嵌套过深抛 TomlException；字符串里的反斜杠正好落在文件末尾时
        // Tomlyn 有 bug，抛 ArgumentOutOfRangeException。一并包成 ConfigException（上面主动抛的不在此列）
        catch (Exception e) when (e is TomlException or ArgumentException)
        {
            throw new ConfigException($"Failed to parse TOML{At(source)}: {e.Message}", innerException: e);
        }

        if (table is null)
            throw new ConfigException("TOML root is not a table (configuration must be organized in [sections])");

        var root = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        CopyTable(table, root, "", options?.Variables ?? Variables.Empty);
        return root;
    }

    // 读出全文：TOML 规范要求文件是 UTF-8，只认 UTF-8（可以带 BOM，读的时候去掉）、严格解码。
    // 不是合法 UTF-8 的（比如存成了 GBK、带 BOM 的 UTF-16）当场说清楚，不让替换字符流进解析器，再报一串看不出原因的错
    //（不带 BOM 的 UTF-16 字节上恰好是合法 UTF-8，拦不住，交给后面的语法校验报错）。
    // 编码带上 BOM 标识、不让 StreamReader 自己认 BOM：否则它见到 UTF-8 的 BOM 会换成宽松的解码，坏字节又被悄悄替换
    private static string ReadText(Stream stream, string? source)
    {
        try
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);
            using var reader = new StreamReader(stream, utf8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException e)
        {
            throw new ConfigException($"Failed to read TOML{At(source)}: not valid UTF-8 text", innerException: e);
        }
    }

    // 只报第一条：校验器遇到错误后还会接着往下报，一处笔误常常连带出好几条，后面的只报个数
    private static string FirstError(IEnumerable<object> diagnostics)
    {
        var all = diagnostics.Select(d => d.ToString()).ToList();
        return all.Count > 1 ? $"{all[0]} (and {all.Count - 1} more)" : all[0]!;
    }

    // 报错里的出处：从文件装载时带上文件路径
    private static string At(string? source)
    {
        return source is null ? "" : $" in '{source}'";
    }

    // 配置树按键查不分大小写：同一层里只差大小写的两个键在 TOML 里是两个合法的键，装进树会合成一个
    //（后写的赢），在这拦下，两种写法都报出来。完全相同的键已被语法校验拦过，撞上的只会是这种
    private static void RejectCaseVariant(Dictionary<string, object> target, string key, string prefix, string path)
    {
        if (!target.ContainsKey(key)) return;
        var other = target.Keys.First(k => StringComparer.OrdinalIgnoreCase.Equals(k, key));
        var otherPath = prefix.Length == 0 ? other : $"{prefix}.{other}";
        throw new ConfigException($"Config key \"{path}\" differs only in case from \"{otherPath}\"", path);
    }

    private static void CopyTable(TomlTable source, Dictionary<string, object> target, string prefix,
        Variables vars)
    {
        foreach (var (key, value) in source)
        {
            var path = prefix.Length == 0 ? key : $"{prefix}.{key}";
            RejectCaseVariant(target, key, prefix, path);
            switch (value)
            {
                case TomlTable nested:
                    var child = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    target[key] = child;
                    CopyTable(nested, child, path, vars);
                    break;
                case string text:
                    target[key] = Expander.Expand(text, vars);
                    break;
                case TomlArray array:
                    target[key] = ExpandArray(array, vars, path);
                    break;
                case null:
                    throw new ConfigException($"Config value \"{path}\" is null (TOML does not allow null values)",
                        path);
                default:
                    // 整数(long)/浮点(double)/布尔/日期与 [[表数组]] 按原样放进树里，类型检查留到读取时
                    target[key] = value;
                    break;
            }
        }
    }

    private static object[] ExpandArray(TomlArray array, Variables vars, string path)
    {
        var items = new object[array.Count];
        for (var i = 0; i < array.Count; i++)
        {
            var item = array[i];
            items[i] = item switch
            {
                string text => Expander.Expand(text, vars),
                null => throw new ConfigException($"Null value inside a TOML array at \"{path}\"", path),
                _ => item
            };
        }

        return items;
    }
}
