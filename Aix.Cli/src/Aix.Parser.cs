namespace Aix.Cli;

internal static partial class Aix
{
    private const string OptionPrefix = "--";

    // 纯切词:-- 开头进选项表(--key=val,裸 --key 当 true),其余全是裸词,相对顺序保留。
    // 哪个词是命令、子命令、动作词是查表分发的事(Run 逐层吃头,Runner 挑动作),
    // 词法层不做语义判断;选项位置随意(aix server --node=game start 与 aix server start --node=game 同效)
    private static (List<string> Words, Dictionary<string, List<string>> Options) ParseArgs(string[] args)
    {
        var words = new List<string>();
        // 选项按参数名绑定,大小写不敏感:命令行敲 --Node 也能对上参数 node;
        // 同键可重复 = 数组的取值形态(--items=a --items=b),值按出现顺序追加
        var options = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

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
                var key = pos < 0 ? body : body[..pos];
                var val = pos < 0 ? "true" : body[(pos + 1)..];
                if (!options.TryGetValue(key, out var list))
                {
                    list = [];
                    options[key] = list;
                }

                list.Add(val);
            }

        return (words, options);
    }
}
