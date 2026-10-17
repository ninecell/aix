using System.Globalization;

namespace Aix.Core.Service;

internal static class ServiceIdentity
{
    /// <summary>
    /// 把业务侧的 id 转成 cluster 用的 identity 字符串。
    /// 同一个 id 值必须永远转出同一个字符串,所以数字类走 InvariantCulture。
    /// </summary>
    public static string ToIdentity<TId>(TId id)
        => id switch
        {
            null => throw new ArgumentNullException(nameof(id)),
            string s => s,
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => id.ToString()
                 ?? throw new InvalidOperationException($"{typeof(TId).Name}.ToString() returned null"),
        };
}
