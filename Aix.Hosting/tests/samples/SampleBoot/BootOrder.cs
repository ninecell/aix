namespace SampleBoot;

// 记录当前加载上下文内创建示例服务的顺序。
// 注意：不同加载上下文各有一份记录，不能据此推断整个节点的启动顺序。
public static class BootOrder
{
    // 按实例创建顺序记录的服务名称。
    public static List<string> Order { get; } = [];
}
