using BenchmarkDotNet.Running;
using SerBench;
using SerBench.Bench;

// 用法（在 serlab 目录下，一律 -c Release）：
//   dotnet run -c Release -- sizes          体积表
//   dotnet run -c Release -- compat         版本兼容（加字段后新旧类型互解）
//   dotnet run -c Release -- fuzz           稳定性（每个编解码器一个子进程）
//   dotnet run -c Release -- fuzz-summary   只用已有的 results/fuzz/*.txt 重出汇总（改了汇总格式时用）
//   dotnet run -c Release -- bench --filter '*'        速度基准（全部形状；不给 filter 默认也是它）
//   dotnet run -c Release -- bench --filter '*Move*'   速度基准（只跑一个形状）
//   dotnet run -c Release -- all            以上四项（sizes + compat + fuzz + bench）
//   dotnet run -c Release -- sp-xcheck      sproto 交叉核对（参考实现能不能读 sproto-Csharp 的字节）-> results/sp-xcheck.md
//                                           可选参数：lua 可执行文件路径（默认 PATH 里的 lua）；
//                                           lua 没跑起来或有格子不是 ok/yes 时退出码 1
var mode = args.Length > 0 ? args[0] : "all";
var rest = args.Skip(1).ToArray();
// BenchmarkDotNet 没拿到 filter 参数时会打印菜单等键盘输入，不适合脚本化，所以默认传 "*"
var benchArgs = rest.Length > 0 ? rest : ["--filter", "*"];

switch (mode)
{
    case "sizes":
        Sizes.Run();
        break;
    case "compat":
        Compat.Run();
        break;
    case "fuzz":
        Fuzz.Parent(rest);
        break;
    case "fuzz-summary":
        Fuzz.Parent(rest, run: false);
        break;
    case "fuzz-child":
        if (rest.Length != 1)
        {
            Console.WriteLine("usage: SerBench fuzz-child <codec key>");
            return 2;
        }
        Fuzz.Child(rest[0]);
        break;
    case "bench":
        BenchmarkSwitcher.FromAssembly(typeof(BenchConfig).Assembly).Run(benchArgs, BenchConfig.Instance);
        break;
    case "sp-xcheck":
        if (!SpCross.Run(rest.Length > 0 ? rest[0] : "lua"))
            return 1;
        break;
    case "all":
        Sizes.Run();
        Compat.Run();
        Fuzz.Parent([]);
        BenchmarkSwitcher.FromAssembly(typeof(BenchConfig).Assembly).Run(benchArgs, BenchConfig.Instance);
        break;
    default:
        Console.WriteLine("usage: SerBench [sizes|compat|fuzz|fuzz-summary|bench|sp-xcheck|all] [bench args | lua path]");
        return 1;
}

return 0;
