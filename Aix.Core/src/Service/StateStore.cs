namespace Aix.Core.Service;

// 运行时数据存储仓库
// 凡是需要热更时保留的数据,都应放在 store 中
// 否则热更时会丢失

public class StateStore
{
    // 两态格子:运行期活对象 / 换版后待还原字节,互斥
    private readonly record struct Slot(object? Live, byte[]? Bytes);

    // 双层表:category → (主键串 → 格子);平格子 = 默认 category
    private readonly Dictionary<string, Dictionary<string, Slot>> _slots = new();


}
