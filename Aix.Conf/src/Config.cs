using System.Text;
using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Parsing;

namespace Aix.Conf;

/// <summary>
///     从 TOML（Tom's Obvious, Minimal Language）文件或流加载配置，返回可读写的 <see cref="Space" />。
///     说明：不指定空间名时，每次加载都返回独立的临时空间。指定名称后，可用 <see cref="Space(string)" /> 取回共享空间。
///     注意：同一共享空间可以合并多个文件，但不能重复加载完整路径相同的文件。
/// </summary>
public static class Config
{
    // 临时空间用空字符串作为名称，不登记到空间表。
    private const string TransientSpace = "";

    // 保证按名称创建、查找和列出空间时，空间表不会被其他线程同时修改。
    private static readonly Lock RegistryLock = new();
    // 按名称保存进程内共享的配置空间，名称不区分大小写。
    private static readonly Dictionary<string, Space> Container = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>从 TOML 文件加载配置，返回不登记到空间表的临时空间。</summary>
    /// <param name="path">TOML 文件路径。</param>
    /// <param name="options">加载选项，见 <see cref="LoadOptions" />。</param>
    /// <returns>独立的临时配置空间。</returns>
    /// <exception cref="ConfigException">文件不是合法的 UTF-8 文本、语法有误（含重复定义）、变量未定义且没有默认值，或同一层有只差大小写的键。</exception>
    public static Space Load(string path, LoadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var full = Path.GetFullPath(path);
        using var stream = File.OpenRead(full);
        return new Space(TransientSpace, Parse(stream, options, full), full);
    }

    /// <summary>
    ///     从流的当前位置读取 TOML 配置，返回临时空间。
    ///     说明：读取后流仍保持打开。
    /// </summary>
    /// <param name="stream">TOML 内容流。</param>
    /// <param name="options">加载选项，见 <see cref="LoadOptions" />。</param>
    /// <returns>独立的临时配置空间。</returns>
    /// <exception cref="ConfigException">内容不是合法的 UTF-8 文本、语法有误（含重复定义）、变量未定义且没有默认值，或同一层有只差大小写的键。</exception>
    public static Space Load(Stream stream, LoadOptions? options = null)
    {
        return new Space(TransientSpace, Parse(stream, options, null));
    }

    /// <summary>
    ///     把 TOML 文件合并到指定的共享空间并返回该空间，不存在时先创建。
    ///     说明：同名段逐层合并，后加载的文件只覆盖它写明的键。
    ///     注意：按完整路径判断是否重复加载，路径比较区分大小写。
    /// </summary>
    /// <param name="space">空间名（如 "main"），不区分大小写。</param>
    /// <param name="path">TOML 文件路径。</param>
    /// <param name="options">加载选项，见 <see cref="LoadOptions" />。</param>
    /// <returns>合并后的共享配置空间。</returns>
    /// <exception cref="ConfigException">文件编码或语法有误、变量未定义且没有默认值、同一层有只差大小写的键，或同一空间重复加载同一文件。</exception>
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

    /// <summary>按名称取回共享的配置空间。</summary>
    /// <exception cref="ConfigException">指定的空间尚未加载。</exception>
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

    /// <summary>列出当前已加载的共享空间名称。</summary>
    public static string[] Spaces()
    {
        lock (RegistryLock)
        {
            return [.. Container.Keys];
        }
    }

    // ---- 解析 ----

    // 把 TOML 流解析成配置树，并替换字符串中的变量。
    // 说明：从文件加载时，source 用于在错误消息中标明文件路径。
    private static Dictionary<string, object> Parse(Stream stream, LoadOptions? options, string? source)
    {
        var text = ReadText(stream, source);
        TomlTable? table;
        try
        {
            // 直接反序列化为 TomlTable 会让重复的键或段覆盖前面的定义，DuplicateKeyHandling 在这里不起作用。
            // 先做语法校验，才能指出重复定义的行列。
            var syntax = SyntaxParser.Parse(text, source ?? "<stream>", true);
            if (syntax.HasErrors)
                throw new ConfigException($"Failed to parse TOML: {FirstError(syntax.Diagnostics)}");
            table = TomlSerializer.Deserialize<TomlTable>(text);
        }
        // 嵌套过深会触发 TomlException，文件在字符串的反斜杠处截断时，Tomlyn 还会抛出
        // ArgumentOutOfRangeException。两种错误都按配置解析失败报告。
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

    // 按 UTF-8 严格解码全文，允许开头带字节序标记（BOM，Byte Order Mark）。
    // 注意：无标记的 UTF-16 数据也可能是合法的 UTF-8 字节序列，此时只能靠后续语法校验发现问题。
    private static string ReadText(Stream stream, string? source)
    {
        try
        {
            // 让指定的编码处理标记。StreamReader 自动识别标记时可能换用宽松解码，悄悄替换非法字节。
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);
            using var reader = new StreamReader(stream, utf8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException e)
        {
            throw new ConfigException($"Failed to read TOML{At(source)}: not valid UTF-8 text", innerException: e);
        }
    }

    // 返回第一条语法错误和其余错误的数量，避免一处笔误引出一长串提示。
    // 说明：仅在校验失败时调用，Tomlyn 的诊断对象会提供非空的错误文本。
    private static string FirstError(IEnumerable<object> diagnostics)
    {
        var all = diagnostics.Select(d => d.ToString()).ToList();
        return all.Count > 1 ? $"{all[0]} (and {all.Count - 1} more)" : all[0]!;
    }

    // 为错误消息补上来源文件路径；从流加载时返回空字符串。
    private static string At(string? source)
    {
        return source is null ? "" : $" in '{source}'";
    }

    // 找出同一层中只差大小写的键，报错时列出两条完整路径。
    // 说明：TOML 区分大小写，但配置树不区分。若不检查，后写的值会覆盖前一个。
    private static void RejectCaseVariant(Dictionary<string, object> target, string key, string prefix, string path)
    {
        if (!target.ContainsKey(key)) return;
        var other = target.Keys.First(k => StringComparer.OrdinalIgnoreCase.Equals(k, key));
        var otherPath = prefix.Length == 0 ? other : $"{prefix}.{other}";
        throw new ConfigException($"Config key \"{path}\" differs only in case from \"{otherPath}\"", path);
    }

    // 将表和子表转成不区分键名大小写的字典，并展开字符串里的变量。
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
                    // 数字、布尔值、日期和表数组保留原值，读取时才知道要转换成什么类型。
                    target[key] = value;
                    break;
            }
        }
    }

    // 复制数组，只展开直接作为数组元素的字符串，不递归处理嵌套数组。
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
