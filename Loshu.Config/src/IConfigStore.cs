namespace Loshu.Config;

/// <summary>
/// 进程内共享的 options 配置存储：以类型为键注册实例，支持把路径级覆盖织入已注册实例。
/// 典型组装次序：类型默认值（options 属性初值）→ <see cref="Set{T}"/> 写入组装终值
/// → <see cref="ApplyOverlay"/> 织入路径级覆盖。
/// 写入不加锁：全部注册与覆盖须在并发读取开始前单线程完成。
/// </summary>
public interface IConfigStore
{
    /// <summary>读取指定类型的 options。</summary>
    /// <typeparam name="T">options 类型。</typeparam>
    /// <returns>该类型的 options 实例。</returns>
    /// <exception cref="ConfigException">该类型未注册。</exception>
    T Get<T>() where T : class;

    /// <summary>读取指定类型的 options（非泛型版，按 <see cref="Type"/> 动态读取）。</summary>
    /// <param name="optionsType">options 类型。</param>
    /// <returns>该类型的 options 实例。</returns>
    /// <exception cref="ConfigException">该类型未注册。</exception>
    object Get(Type optionsType);

    /// <summary>尝试读取指定类型的 options。</summary>
    /// <typeparam name="T">options 类型。</typeparam>
    /// <param name="options">命中的实例；未注册为 null。</param>
    /// <returns>是否注册过。</returns>
    bool TryGet<T>(out T? options) where T : class;

    /// <summary>注册 options 实例；同一类型再次注册时替换旧实例。</summary>
    /// <typeparam name="T">options 类型。</typeparam>
    /// <param name="options">装配好的终值实例。</param>
    /// <exception cref="ConfigException">段名与其他类型冲突。</exception>
    void Set<T>(T options) where T : class;

    /// <summary>注册或覆盖 options 实例（非泛型版）。</summary>
    /// <param name="optionsType">options 类型。</param>
    /// <param name="options">实例，必须可赋给 <paramref name="optionsType"/>。</param>
    /// <exception cref="ConfigException">段名与其他类型冲突或实例类型不符。</exception>
    void Set(Type optionsType, object options);

    /// <summary>
    /// 把路径级覆盖织入已注册的 options：未知配置段/路径、类型不匹配立即抛错（fail-fast）。
    /// 就地修改已存实例，须在任何读取之前完成。
    /// </summary>
    /// <param name="overlay">已展开的路径级覆盖。</param>
    /// <exception cref="ConfigException">存在未知路径或值无法转换。</exception>
    void ApplyOverlay(ConfigOverlay overlay);
}
