using SampleB;

namespace SampleA;

// 样例: 引用 SampleB 的程序集。UseBeta 被调用时才会解析 SampleB, 测试靠它触发路由
public class Alpha
{
    public string UseBeta() => $"alpha-{new Beta().Name()}";
}
