using Aix.Logging.Options;
using Xunit;

namespace Aix.Logging.Tests;

// 门面是进程级静态状态：测试串行跑、用 try/finally 保证每个测试退场时都 Dispose 干净
public sealed class LoggerTests
{
    private static RootOptions NoOutput()
    {
        return new RootOptions { Console = false };
    }

    [Fact]
    public void 没Config就Create_直接抛出()
    {
        Assert.Throws<InvalidOperationException>(() => Logger.Create("Game"));
    }

    [Fact]
    public void Config两次_第二次抛出_第一份不受影响()
    {
        Logger.Config(NoOutput());
        try
        {
            Assert.Throws<InvalidOperationException>(() => Logger.Config(NoOutput()));
            Assert.NotNull(Logger.Create("Game"));
        }
        finally
        {
            Logger.Dispose();
        }
    }

    [Fact]
    public void Dispose之后_Create抛出_Config可以重来()
    {
        Logger.Config(NoOutput());
        Logger.Dispose();

        Assert.Throws<InvalidOperationException>(() => Logger.Create("Game"));

        Logger.Config(NoOutput());
        try
        {
            Assert.NotNull(Logger.Create("Game"));
        }
        finally
        {
            Logger.Dispose();
        }
    }

    [Fact]
    public void 调级别_经门面转发_立即生效()
    {
        Logger.Config(NoOutput());
        try
        {
            Assert.Equal(Level.Info, Logger.GetLevel("Game"));
            Logger.SetLevel("Game", Level.Trace);
            Assert.Equal(Level.Trace, Logger.GetLevel("Game"));
            Logger.ClearLevel("Game");
            Assert.Equal(Level.Info, Logger.GetLevel("Game"));
            Logger.SetLevel(Level.Warn);
            Assert.Equal(Level.Warn, Logger.GetLevel("Game"));
        }
        finally
        {
            Logger.Dispose();
        }
    }

    [Fact]
    public void 没Config就调级别_直接抛出()
    {
        Assert.Throws<InvalidOperationException>(() => Logger.SetLevel(Level.Debug));
        Assert.Throws<InvalidOperationException>(() => Logger.GetLevel("Game"));
    }
}
