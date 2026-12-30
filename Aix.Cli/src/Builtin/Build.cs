using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Xml;
using Aix.Cmd;
using Aix.Cmd.Runtime;

namespace Aix.Cli.Builtin;

// 定义 build 命令接受的选项，用于生成传给 dotnet build 的参数。
[Options]
internal sealed record BuildOptions(
    [Desc("project or solution path")] string? Target = null,
    [Desc("build configuration")] string? Configuration = null,
    [Desc("skip restoring dependencies")] bool NoRestore = false,
    [Desc("MSBuild property (Name=Value)")]
    string[]? Property = null);

// 调用 dotnet build 构建项目或解决方案。
[Command("build", Desc = "build C# project/solution.", Extensible = false)]
internal sealed class Build(CommandContext ctx) : Command(ctx)
{
    // 按指定选项启动构建，等待结束并返回构建进程的退出码。
    // 说明：在 PATH 中找不到可用的 dotnet 时，报告错误并返回 1。
    [Action(Default = true)]
    public async Task<int> Run(BuildOptions options)
    {
        using var process = new Process();
        try
        {
            process.StartInfo = StartInfo(options, DateTime.Now);
        }
        catch (UsageException e)
        {
            // 只有已登记的 build 动作会进入此处。
            throw new CommandUsageException(e.Message, Commands.GetInfo("build")!);
        }

        if (StartFromPath(process) is { } startError)
        {
            WriteError($"aix: {startError}");
            return Error;
        }

        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    // 按 PATH 中的目录顺序尝试启动 dotnet，成功时返回 null。
    // 说明：空路径项不代表当前目录。跳过缺失、路径过长、无执行权限或格式错误的文件，
    // 所有候选都不可用时返回首条记录的启动错误，未记录错误时提示找不到 dotnet。
    private static string? StartFromPath(Process process)
    {
        const string notFound = "cannot find dotnet on PATH; install the .NET SDK to build projects";
        var start = process.StartInfo;
        if (!start.Environment.TryGetValue("PATH", out var path) || string.IsNullOrEmpty(path)) return notFound;

        var windows = OperatingSystem.IsWindows();
        string? firstFailure = null;
        foreach (var entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var file = CandidatePath(entry, windows);
            if (file is null) continue;
            start.FileName = file;
            try
            {
                if (process.Start()) return null;
                throw new InvalidOperationException($"no process was started for '{file}'");
            }
            catch (Win32Exception e) when (IsPathTooLongError(e.NativeErrorCode))
            {
                continue;
            }
            catch (Win32Exception e) when (IsMissingPathError(e.NativeErrorCode, windows))
            {
                // 在 Unix 上，缺少解释器或加载器也会报告文件不存在，需区分 dotnet 本身是否存在。
                if (File.Exists(file)) firstFailure ??= $"cannot start dotnet '{file}': required file not found";
            }
            catch (Win32Exception e) when (CandidateFailure(e.NativeErrorCode, windows) is { } reason)
            {
                firstFailure ??= $"cannot start dotnet '{file}': {reason}";
            }
        }

        return firstFailure ?? notFound;
    }

    // 从一个搜索目录生成 dotnet 的绝对路径，无法解析时返回 null。
    private static string? CandidatePath(string entry, bool windows)
    {
        var dir = windows && entry.Length >= 2 && entry[0] == '"' && entry[^1] == '"' ? entry[1..^1] : entry;
        if (dir.Length == 0) return null;
        try
        {
            return Path.GetFullPath(Path.Combine(dir, windows ? "dotnet.exe" : "dotnet"));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    // 判断启动错误是否表示文件或路径不存在。
    private static bool IsMissingPathError(int error, bool windows)
    {
        const int fileNotFound = 2; // ERROR_FILE_NOT_FOUND / ENOENT
        const int pathNotFound = 3; // ERROR_PATH_NOT_FOUND
        const int notADirectory = 20; // ENOTDIR
        return error == fileNotFound || error == (windows ? pathNotFound : notADirectory);
    }

    // 判断当前系统是否因路径过长而拒绝启动。
    // 说明：部分过长的路径仍可转换为绝对路径，直到启动时才会报错。
    private static bool IsPathTooLongError(int error)
    {
        const int filenameExcedRange = 206; // ERROR_FILENAME_EXCED_RANGE
        const int linuxNameTooLong = 36; // ENAMETOOLONG
        const int bsdNameTooLong = 63; // ENAMETOOLONG on macOS / FreeBSD
        if (OperatingSystem.IsWindows()) return error == filenameExcedRange;
        if (OperatingSystem.IsLinux()) return error == linuxNameTooLong;
        return (OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD()) && error == bsdNameTooLong;
    }

    // 为权限不足或可执行文件格式错误生成提示，其他错误返回 null。
    private static string? CandidateFailure(int error, bool windows)
    {
        const int accessDenied = 5; // ERROR_ACCESS_DENIED
        const int badExeFormat = 193; // ERROR_BAD_EXE_FORMAT
        const int machineTypeMismatch = 216; // ERROR_EXE_MACHINE_TYPE_MISMATCH
        const int permissionDenied = 13; // EACCES
        const int execFormatError = 8; // ENOEXEC
        if (error == (windows ? accessDenied : permissionDenied)) return "permission denied";
        var invalidFormat = windows ? error is badExeFormat or machineTypeMismatch : error == execFormatError;
        if (invalidFormat) return "invalid executable format";
        return null;
    }

    // 根据构建选项创建 dotnet 进程的启动配置。
    // 说明：仅在继承的环境变量 BuildNumber 缺失或为空时，将指定时间的时、分、秒之和用作子进程的构建号。
    internal static ProcessStartInfo StartInfo(BuildOptions options, DateTime now)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
        foreach (var arg in DotnetArguments(options)) start.ArgumentList.Add(arg);

        if (!start.Environment.TryGetValue("BuildNumber", out var number) || string.IsNullOrEmpty(number))
            start.Environment["BuildNumber"] =
                (now.Hour + now.Minute + now.Second).ToString(CultureInfo.InvariantCulture);
        return start;
    }

    // 校验构建选项，生成逐个传给 dotnet build 的参数。
    private static IEnumerable<string> DotnetArguments(BuildOptions options)
    {
        yield return "build";
        if (options.Target is { } target)
        {
            if (string.IsNullOrWhiteSpace(target) || target.Contains('\0'))
                throw new UsageException("expected a project or solution path for --target");
            // 相对路径加 ./，防止 -、@ 或引号开头的文件名被解释为开关或响应文件。
            // Unix 绝对路径也可能被识别为 /p:... 这样的属性参数，因此同样转换成相对路径。
            var path = Path.GetRelativePath(Environment.CurrentDirectory, target);
            yield return Path.IsPathFullyQualified(path) ? path : "./" + path;
        }

        if (options.Configuration is { } configuration)
        {
            var name = configuration.TrimStart();
            if (name.Length == 0 || name[0] is '-' or '/' or '@' or '[' ||
                configuration.Contains('"') || configuration.Contains('\0'))
                throw new UsageException("expected a configuration name for --configuration");
            yield return "-c";
            yield return configuration;
        }

        if (options.NoRestore) yield return "--no-restore";
        foreach (var property in options.Property ?? []) yield return PropertyArgument(property);
    }

    // 校验构建属性名，将一组名称和值转换成单个 MSBuild 属性参数。
    private static string PropertyArgument(string property)
    {
        var equals = property.IndexOf('=');
        if (equals <= 0 || property.Contains('\0')) throw new UsageException("expected Name=Value for --property");
        var name = property[..equals];
        try
        {
            XmlConvert.VerifyNCName(name);
        }
        catch (XmlException)
        {
            throw new UsageException("invalid MSBuild property name for --property");
        }

        // 即使只传入一个参数，MSBuild 仍会按逗号和分号拆分属性，并按引号分组。
        // 先转义百分号，避免把原值中的 %3B 误当作分号。
        var value = property[(equals + 1)..].Replace("%", "%25").Replace(";", "%3B")
            .Replace(",", "%2C").Replace("\"", "%22");
        return $"-p:{name}={value}";
    }
}
