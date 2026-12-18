using System.Diagnostics;
using System.Runtime.InteropServices;

// 只在实验进程中指定测量线程的核心，避免混合处理器的调度差异盖住传输成本。
namespace ProcessLab;

internal static class Lab
{
    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll")]
    private static extern nuint SetThreadAffinityMask(nint thread, nuint mask);

    internal static void Pin(int core)
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("LAB_PIN") != "1") return;
        Require(SetThreadAffinityMask(GetCurrentThread(), (nuint)1 << core) != 0, "Thread affinity failed");
    }

    internal static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    internal static double Ms(long start, long end)
    {
        return Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;
    }

    internal static long PrivateBytes()
    {
        using var self = Process.GetCurrentProcess();
        return self.PrivateMemorySize64;
    }

    private static int Main(string[] args)
    {
        try
        {
            if (args[0] == "worker") Worker.Run(args);
            else
            {
                Pin(2);
                var mode = args[1];
                Require(mode is "pipe" or "tcp" or "local", "Invalid mode");
                if (args[0] == "bench") Bench.Run(mode);
                else if (args[0] == "battle") Battle.Run(mode);
                else if (args[0] == "reload" && mode != "local") Reload.Run(mode, int.Parse(args[2]), args[3]);
                else if (args[0] == "check" && mode != "local") Checks.Run(mode);
                else throw new ArgumentException("Unknown suite or unsupported mode");
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
