using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

// 在独立进程中运行需要首次登记的测试。由相关测试工程直接编译，沿用各自的依赖清单。
internal static class TestProcess
{
    // 只有测试程序集作为程序入口运行时，才在当前进程执行测试正文。
    internal static bool IsChild => Assembly.GetEntryAssembly() == typeof(TestProcess).Assembly;

    // 在新进程中执行当前测试并检查结果。父进程返回 true，子进程返回 false 并继续执行正文。
    // 注意：只用于无夹具、无构造参数的测试类，测试方法须返回 Task。
    internal static async Task<bool> Fork(object test, string? argument = null, int timeoutSeconds = 30,
        [CallerMemberName] string method = "")
    {
        if (IsChild) return false;
        var type = test.GetType();
        var args = new List<string> { type.Assembly.Location, type.FullName ?? type.Name, method };
        if (argument is not null) args.Add(argument);
        var result = await Run(AppContext.BaseDirectory, args, timeoutSeconds: timeoutSeconds);
        Assert.True(result.ExitCode == 0, $"{method} exited with {result.ExitCode}: {result.Stderr}{result.Stdout}");
        if (result.Stdout.Length > 0) Console.Write(result.Stdout);
        return true;
    }

    // 执行指定的单个测试，断言失败时把完整错误传回父进程。
    internal static async Task<int> Main(string[] args)
    {
        try
        {
            var type = typeof(TestProcess).Assembly.GetType(args[0]) ?? throw new TypeLoadException(args[0]);
            var method = type.GetMethod(args[1], BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (method?.GetCustomAttribute<FactAttribute>() is null || method.ReturnType != typeof(Task))
                throw new MissingMethodException(type.FullName, args[1]);
            var parameters = method.GetParameters();
            object?[] values = parameters.Length == 0 ? [] : [Convert.ChangeType(args[2], parameters[0].ParameterType)];
            var task = method.Invoke(Activator.CreateInstance(type), values) as Task;
            await (task ?? throw new InvalidOperationException("Test did not return a task"));
            return 0;
        }
        catch (Exception e)
        {
            await using var error = new StreamWriter(Console.OpenStandardError());
            await error.WriteLineAsync(e.ToString());
            return 1;
        }
    }

    // 用当前运行时所在的 dotnet 启动程序并分别收集两种输出。测试可能已清空 PATH。
    internal static async Task<(int ExitCode, string Stdout, string Stderr)> Run(
        string directory, IEnumerable<string> args, Action<ProcessStartInfo>? configure = null, int timeoutSeconds = 30)
    {
        var executable = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        var dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", executable));
        var start = new ProcessStartInfo(dotnet)
        {
            WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        // 调试输出会改变异常格式，仅由检查堆栈的测试显式开启。
        start.Environment.Remove("AIX_DEBUG");
        configure?.Invoke(start);
        using var process = Process.Start(start) ?? throw new Exception("Cannot start test process");
        using var output = process.StandardOutput;
        using var error = process.StandardError;
        using var stop = new CancellationTokenSource();
        var stdout = output.ReadToEndAsync(stop.Token);
        var stderr = error.ReadToEndAsync(stop.Token);
        try
        {
            await Task.WhenAll(process.WaitForExitAsync(), stdout, stderr).WaitAsync(TimeSpan.FromSeconds(timeoutSeconds));
            return (process.ExitCode, await stdout, await stderr);
        }
        catch (TimeoutException)
        {
            await stop.CancelAsync();
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            throw;
        }
    }
}
