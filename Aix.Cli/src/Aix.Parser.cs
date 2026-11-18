namespace Aix.Cli;

internal static partial class Aix
{
    private const string OptionPrefix = "--";
    private const string HelpCommand = "help";

    // 解析用户输入的命令
    // 用户输入的命令必须是有序的,参数可以无需
    // 以下几种顺序都可以:
    // aix <command> [action] [[--key=val] ...]
    // aix [[--key=val] ...] <command> [action]
    // aix <command> [[--key=val] ...] [action]
    // 但 [action] 在 <command> 前面不行,如:
    // aix ... [action] <command> ...
    // command: 命令名 , 必须能对应上某一个 [Command] 注解所标注的类, 否则会报错
    // action : [Action] 注解标注的方法名,前面可以隔着多级子命令名;
    // 如果没有输入 action 则会找 [Action(true)] 的方法
    // 参数即对应 action 标注的方法的参数,按参数名赋值,而不是顺序;
    // 例外: action 方法末参若是 string[],动作词之后剩下的裸词按顺序全进它(不是选项)
    private static (string Command, List<string> Actions, Dictionary<string, string> Options) ParseArgs(string[] args)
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

        switch (words.Count)
        {
            // 没有裸词(顶多带 --help 这类选项) = 想看用法:这些选项没有收件人,不往 help 传
            case 0:
                return (HelpCommand, [], []);
            // aix help <命令路径> = 看这条命令的用法:路径是裸词(help 之后的全部,子命令可多级),
            // 轮不到动作匹配,拼成空格分隔的路径翻译成 --command 递给 help。
            // help 词本身也按全库口径忽略大小写(命令/子命令/动作/选项同规)
            case > 1 when string.Equals(words[0], HelpCommand, StringComparison.OrdinalIgnoreCase):
                options["command"] = string.Join(' ', words[1..]);
                return (HelpCommand, [], options);
            default:
                // 其余:第一个词是命令,后面的(动作词 + 剩余裸词)交给命令自己
                return (words[0], words[1..], options);
        }
    }
}
