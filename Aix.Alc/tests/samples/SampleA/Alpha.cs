using SampleB;

namespace SampleA;

// 通过引用 SampleB 验证程序集依赖的解析和装载。
public class Alpha
{
    // 调用 Beta.Name，首次调用时会加载 SampleB。
    public string UseBeta() => $"alpha-{new Beta().Name()}";

    // 让测试直接比较 SampleA 使用的 SampleB 实例，区分共享装载和独立装载。
    public System.Reflection.Assembly BetaAssembly() => typeof(Beta).Assembly;
}
