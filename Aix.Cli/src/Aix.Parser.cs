namespace Aix.Cli;

internal static partial class Aix
{
    private const string OptionPrefix = "--";

    // 纯切词:-- 开头进选项表(--key=val,裸 --key 当 true),其余全是裸词,相对顺序保留。
    // 哪个词是命令、子命令、动作词、尾参是查表分发的事(Run 逐层吃头,Runner 挑动作),
    // 词法层不做语义判断;选项位置随意(aix server --node=game start 与 aix server start --node=game 同效)
    private static (List<string> Words, Dictionary<string, string> Options) ParseArgs(string[] args)
    {
        var words = new List<string>();
        // 选项按参数名绑定,大小写不敏感:命令行敲 --Node 也能对上参数 node
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var arg in args)
            if (!arg.StartsWith(OptionPrefix))
            {
                words.Add(arg);
            }
            else
            {
                // --key=value -> key=value
                var body = arg[2..];
                var pos = body.IndexOf('=');
                if (pos < 0) options[body] = "true";
                else options[body[..pos]] = body[(pos + 1)..];
            }

        return (words, options);
    }
}
