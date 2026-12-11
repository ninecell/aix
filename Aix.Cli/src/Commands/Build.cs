using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Xml;
using Aix.Cli.Runtime;
using Aix.Cmd;

namespace Aix.Cli.Commands;

// build 方法的参数列表
[Options]
internal sealed record BuildOptions(
    [Desc("project or solution path")] string? Target = null,
    [Desc("build configuration")] string? Configuration = null,
    [Desc("skip restoring dependencies")] bool NoRestore = false,
    [Desc("MSBuild property (Name=Value)")]
    string[]? Property = null);

[Command("build", Desc = "build C# project/solution.", Extensible = false)]
internal sealed class Build(Context ctx) : Command(ctx)
{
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
            throw new CommandUsageException(e.Message, Context.Commands["build"]);
        }

        if (StartFromPath(process) is { } startError)
        {
            WriteError($"aix: {startError}");
            return Error;
        }

        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    // 启动成功返回 null。前面的候选启动失败并不妨碍后面的候选成功，所以不在循环里打印错误。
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
                // Unix 上文件存在但缺解释器或加载器时也会返回 ENOENT，不能误报为没找到 dotnet。
                if (File.Exists(file)) firstFailure ??= $"cannot start dotnet '{file}': required file not found";
            }
            catch (Win32Exception e) when (CandidateFailure(e.NativeErrorCode, windows) is { } reason)
            {
                firstFailure ??= $"cannot start dotnet '{file}': {reason}";
            }
        }
        return firstFailure ?? notFound;
    }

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

    private static bool IsMissingPathError(int error, bool windows)
    {
        const int fileNotFound = 2;   // ERROR_FILE_NOT_FOUND / ENOENT
        const int pathNotFound = 3;   // ERROR_PATH_NOT_FOUND
        const int notADirectory = 20; // ENOTDIR
        return error == fileNotFound || error == (windows ? pathNotFound : notADirectory);
    }

    // 有些目录可以正规化为绝对路径，但操作系统在启动时才报告它过长。
    private static bool IsPathTooLongError(int error)
    {
        const int filenameExcedRange = 206; // ERROR_FILENAME_EXCED_RANGE
        const int linuxNameTooLong = 36;    // ENAMETOOLONG
        const int bsdNameTooLong = 63;      // ENAMETOOLONG on macOS / FreeBSD
        if (OperatingSystem.IsWindows()) return error == filenameExcedRange;
        if (OperatingSystem.IsLinux()) return error == linuxNameTooLong;
        return (OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD()) && error == bsdNameTooLong;
    }

    private static string? CandidateFailure(int error, bool windows)
    {
        const int accessDenied = 5;       // ERROR_ACCESS_DENIED
        const int badExeFormat = 193;     // ERROR_BAD_EXE_FORMAT
        const int machineTypeMismatch = 216; // ERROR_EXE_MACHINE_TYPE_MISMATCH
        const int permissionDenied = 13;  // EACCES
        const int execFormatError = 8;    // ENOEXEC
        if (error == (windows ? accessDenied : permissionDenied)) return "permission denied";
        var invalidFormat = windows ? error is badExeFormat or machineTypeMismatch : error == execFormatError;
        if (invalidFormat) return "invalid executable format";
        return null;
    }

    internal static ProcessStartInfo StartInfo(BuildOptions options, DateTime now)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
        foreach (var arg in DotnetArguments(options)) start.ArgumentList.Add(arg);

        if (!start.Environment.TryGetValue("BuildNumber", out var number) || string.IsNullOrEmpty(number))
            start.Environment["BuildNumber"] =
                (now.Hour + now.Minute + now.Second).ToString(CultureInfo.InvariantCulture);
        return start;
    }

    private static IEnumerable<string> DotnetArguments(BuildOptions options)
    {
        yield return "build";
        if (options.Target is { } target)
        {
            if (string.IsNullOrWhiteSpace(target) || target.Contains('\0'))
                throw new UsageException("expected a project or solution path for --target");
            // 相对路径加 ./，防止 -、@ 或引号开头的文件名被解释为开关或响应文件。
            // Unix 绝对路径也可能长得像 /p:...，因此同样以相对路径交给 dotnet。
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

        // 即使是一个 argv 元素，MSBuild 仍会按逗号和分号拆属性，按引号分组。
        // 先转义百分号，避免把用户原本的 %3B 错当作分号。
        var value = property[(equals + 1)..].Replace("%", "%25").Replace(";", "%3B")
            .Replace(",", "%2C").Replace("\"", "%22");
        return $"-p:{name}={value}";
    }
}
