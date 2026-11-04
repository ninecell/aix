namespace SampleBoot;

// 记录服务实例的创建顺序;测试不引用本工程,用反射读它来断言拓扑序
public static class BootOrder
{
    public static List<string> Order { get; } = [];
}
