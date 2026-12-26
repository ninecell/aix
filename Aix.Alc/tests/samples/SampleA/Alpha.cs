using SampleB;

namespace SampleA;

// 通过引用 SampleB 验证程序集依赖的解析和装载。
public class Alpha
{
    // 调用 Beta.Name，首次调用时会加载 SampleB。
    public string UseBeta() => $"alpha-{new Beta().Name()}";

    // 返回当前 SampleA 实际引用的 SampleB 程序集。
    public System.Reflection.Assembly BetaAssembly() => typeof(Beta).Assembly;
}
