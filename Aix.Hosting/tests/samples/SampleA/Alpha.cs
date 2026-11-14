using SampleB;

namespace SampleA;

// 样例: 引用 SampleB 的程序集。UseBeta 被调用时才会解析 SampleB, 测试靠它触发路由
public class Alpha
{
    public string UseBeta() => $"alpha-{new Beta().Name()}";

    // 暴露"本程序集视角解析到的 SampleB 实例": 热更测试靠它钉住新 A 绑的是名册里哪一份 B
    public System.Reflection.Assembly BetaAssembly() => typeof(Beta).Assembly;
}
