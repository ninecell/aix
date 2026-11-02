using System.Reflection;
using Aix.Core.Reloading;
using Aix.Core.Service;
using Xunit;

namespace Aix.Core.Tests.Reloading;

// 迁移面 = 新类型里标了 [StateField] 的可读写成员,不限可见性;旧侧不看注解,按名字供值:
// 旧版本忘标的字段,新版本补上注解就能把数据迁过来(补救窗口在还没换版的新代码里)。
// 业务状态常写在私有字段、非 public 属性上(ServiceBase.Store 就是 protected internal),可见性不该决定状态存亡;
// 没标注的成员不迁——包着原生库数据的成员(如 C++ 寻路库的句柄)本来就不能按引用带进新版本,新实例自己重建;
// 自动属性的背板字段(<X>k__BackingField)不进面——属性本身已入面
public class TransferTests
{
    // 业务基类:私有/protected 状态写在基类上是常事(ServiceBase 自己就是),
    // 面要逐层收齐基类的 private 声明——反射的 NonPublic 不回基类的 private(CLR 语义)
    private abstract class WidgetBase
    {
        [StateField(Id = 7)] private int _baseSecret;
        [StateField(Id = 8)] protected int BaseGuard;

        protected WidgetBase()
        {
        }

        protected WidgetBase(int baseSecret, int baseGuard)
        {
            _baseSecret = baseSecret;
            BaseGuard = baseGuard;
        }
    }

    // 各形状成员齐全的样本:公开字段/真私有字段/internal 字段/只读属性/私有 setter 属性/protected internal 属性
    // (嵌套类的 private 外面读不到,真私有字段的断言走反射)
    private class Widget : WidgetBase
    {
        [StateField(Id = 1)] public int Open;
        [StateField(Id = 2)] private int _secret;
        [StateField(Id = 3)] internal string _name = "";
        [StateField(Id = 4)] public string? OnlyGet { get; }
        [StateField(Id = 5)] public string? PrivateSet { get; private set; }
        [StateField(Id = 6)] protected internal int Guarded { get; internal set; }

        // 没标注:不迁。现实对位是包着原生库数据的成员——换版后新实例自己重建,不按引用带过去
        public byte[]? Navmesh = [];

        public Widget()
        {
        }

        public Widget(int open, int secret, string name, string onlyGet, string privateSet, int guarded)
            : base(11, 12)
        {
            Open = open;
            _secret = secret;
            _name = name;
            OnlyGet = onlyGet;
            PrivateSet = privateSet;
            Guarded = guarded;
            Navmesh = [1, 2, 3];
        }
    }

    [Fact]
    public void 迁移_标注的成员迁得动_不限可见性()
    {
        var old = new Widget(1, 2, "old", "ro", "ps", 7);

        var plan = Transfer.GetPlan(typeof(Widget), typeof(Widget));
        var copy = Assert.IsType<Widget>(plan.Copy(old));

        var secret = typeof(Widget).GetField("_secret", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Assert.Equal(2, secret.GetValue(copy));
        Assert.Equal(1, copy.Open);
        Assert.Equal("old", copy._name);
        Assert.Equal("ps", copy.PrivateSet);
        Assert.Equal(7, copy.Guarded);

        Assert.Contains("_secret", plan.Copied);
        Assert.Contains("PrivateSet", plan.Copied);
        Assert.Contains("Guarded", plan.Copied);
        // 标注了但新侧写不进(只读属性)→ Dropped:新实例按无参构造走自己的默认值
        Assert.Null(copy.OnlyGet);
        Assert.Contains("OnlyGet", plan.Dropped);
    }

    [Fact]
    public void 迁移_没标注的成员不迁()
    {
        var old = new Widget(1, 2, "old", "ro", "ps", 7);

        var plan = Transfer.GetPlan(typeof(Widget), typeof(Widget));
        var copy = Assert.IsType<Widget>(plan.Copy(old));

        // 没标注 = 不在迁移面:旧实例里的值不带过去,新实例走自己的默认(字段初始化器给了空数组)
        // 现实对位:C++ 寻路库加载的数据留在旧实例里退役,新实例自己重新加载
        Assert.NotSame(old.Navmesh, copy.Navmesh);
        Assert.Empty(copy.Navmesh);
        foreach (var name in plan.Copied.Concat(plan.Dropped).Concat(plan.Defaulted))
            Assert.NotEqual("Navmesh", name);
    }

    [Fact]
    public void 迁移_基类的私有与protected状态也在面()
    {
        var old = new Widget(1, 2, "old", "ro", "ps", 7);

        var plan = Transfer.GetPlan(typeof(Widget), typeof(Widget));
        var copy = Assert.IsType<Widget>(plan.Copy(old));

        // 反射的 NonPublic 不回基类的 private 声明,面必须逐层 BaseType 收;
        // ServiceBase 就是真实对位:业务 service 的状态在基类上,丢了就是静默丢
        var baseSecret = typeof(WidgetBase).GetField("_baseSecret", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var baseGuard = typeof(WidgetBase).GetField("BaseGuard", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Assert.Equal(11, baseSecret.GetValue(copy));
        Assert.Equal(12, baseGuard.GetValue(copy));
        Assert.Contains("_baseSecret", plan.Copied);
        Assert.Contains("BaseGuard", plan.Copied);
    }

    [Fact]
    public void 迁移_背板字段与编译器生成字段不进面()
    {
        var plan = Transfer.GetPlan(typeof(Widget), typeof(Widget));

        foreach (var name in plan.Copied.Concat(plan.Dropped).Concat(plan.Defaulted))
            Assert.False(name.StartsWith('<'), $"compiler-generated member leaked into plan: {name}");
    }

    // 新旧两个版本形状不同:旧版 Gold 忘标注、新版补上;旧版 Legacy 标注、新版删掉;
    // Navmesh 两侧都没标(原生库数据对位)
    private class OldShape
    {
        public int Gold;
        [StateField(Id = 8)] public int Legacy = 5;
        public byte[]? Navmesh = [1];
    }

    private class NewShape
    {
        // 故意写成属性:新侧成员形状(字段/属性)不必与旧侧一致,按名字配对
        [StateField(Id = 1)] public int Gold { get; set; }

        public byte[]? Navmesh = [];
    }

    [Fact]
    public void 迁移_旧侧忘标注_新侧补标注_数据照样迁过来()
    {
        var old = new OldShape { Gold = 99 };

        var plan = Transfer.GetPlan(typeof(OldShape), typeof(NewShape));
        var copy = Assert.IsType<NewShape>(plan.Copy(old));

        // 标注以新侧为准:旧侧没标不妨碍,值按名字捞回来
        Assert.Equal(99, copy.Gold);
        Assert.Contains("Gold", plan.Copied);
        // 旧侧标了 Legacy、新侧没进面:不迁,但报出来
        Assert.Contains("Legacy", plan.Dropped);
        // 两侧都没标的 Navmesh:不在面上,新实例走自己的默认
        Assert.NotSame(old.Navmesh, copy.Navmesh);
        Assert.Empty(copy.Navmesh);
    }

    [Fact]
    public void 迁移_传null返回null()
    {
        var plan = Transfer.GetPlan(typeof(Widget), typeof(Widget));
        Assert.Null(plan.Copy(null));
    }
}
