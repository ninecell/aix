using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Aix.Cmd;

namespace Aix.Cli.Commands;

[Command(Build.Name, Desc = "build with dotnet; arguments after 'build' are passed to dotnet build (see 'aix build --help')", Extensible = false)]
internal sealed class Build(Context ctx) : Command(ctx)
{
    internal const string Name = "build";

    [Action(true)]
    public async Task<int> Run()
    {
        using var process = new Process { StartInfo = StartInfo(Context.Args.Skip(1), DateTime.Now) };
        if (!StartFromPath(process))
        {
            WriteError("aix: cannot find dotnet on PATH; install the .NET SDK to build projects");
            return Error;
        }

        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    private static bool StartFromPath(Process process)
    {
        var start = process.StartInfo;
        if (!start.Environment.TryGetValue("PATH", out var path) || string.IsNullOrEmpty(path)) return false;

        bool windows = OperatingSystem.IsWindows();
        foreach (var entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var dir = windows && entry.Length >= 2 && entry[0] == '"' && entry[^1] == '"' ? entry[1..^1] : entry;
            if (dir.Length == 0) continue;
            try
            {
                var file = Path.GetFullPath(Path.Combine(dir, windows ? "dotnet.exe" : "dotnet"));
                if (!File.Exists(file)) continue;
                start.FileName = file;
                // 让操作系统判断当前用户能否执行；只查 Unix 权限位会漏掉 ACL 和 noexec 挂载。
                return process.Start();
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { }
            catch (Win32Exception e) when (windows ? e.NativeErrorCode is 2 or 3 or 5 or 193
                                                   : e.NativeErrorCode is 2 or 8 or 13) { }
        }
        return false;
    }

    internal static ProcessStartInfo StartInfo(IEnumerable<string> args, DateTime now)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
        start.ArgumentList.Add("build");
        foreach (var arg in args) start.ArgumentList.Add(arg);

        if (!start.Environment.TryGetValue("BuildNumber", out var number) || string.IsNullOrEmpty(number))
            start.Environment["BuildNumber"] = (now.Hour + now.Minute + now.Second).ToString(CultureInfo.InvariantCulture);
        return start;
    }
}
