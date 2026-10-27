namespace Aix.Hosting.Server;

// server start options

internal readonly record struct Options
{
    private const string DefaultNodeName = "game";
    private const string DefaultManifest = "manifest.toml";
    private const string OptionPrefix = "--";

    // keys for options
    private const string BasedirKey = "basedir";
    private const string NodeNameKey = "node";
    private const string NodeConfKey = "conf";
    private const string CommandKey = "command";
    private const string NodeManifestKey = "manifest";

    private Options(Dictionary<string, string> options)
    {
        Command = command;
        Basedir = options[BasedirKey];
        Node = options.GetValueOrDefault(NodeNameKey, DefaultNodeName);
        Conf = options.GetValueOrDefault(NodeConfKey, $"conf/{Node}.toml");
        Manifest = options.GetValueOrDefault(NodeManifestKey, DefaultManifest);
    }

    // command name
    public string Command { get; init; }

    // basedir
    public string Basedir { get; init; }

    // node name
    public string Node { get; init; }

    // node config file, default: <node-name>.toml
    public string Conf { get; init; }

    // node manifest file, default: manifest.toml
    public string Manifest { get; init; }

    // extra options
    public IReadOnlyDictionary<string, string> Extra { get; init; }

    // parse command args to options
    // for example: dotnet run hosting.exe -- --basedir=/path/to/here --node=game
    internal static Options Parse(string[] args)
    {
        var cmds = new List<string>();
        var opts = new Dictionary<string, string>();

        foreach (var arg in args)
            if (arg.StartsWith(OptionPrefix))
            {
                // --node=game -> node=game
                var body = arg[2..];
                var pos = body.IndexOf('=');
                // flags set to: key=true
                var key = pos < 0 ? body : body[..pos];
                var value = pos < 0 ? "true" : body[(pos + 1)..];
                opts[key] = value;
            }
            // args not start with --: treated as command
            else
            {
                cmds.Add(arg);
            }

        // basedir is required
        if (!opts.ContainsKey(BasedirKey)) throw new Exception($"missing option '{BasedirKey}'");

        // only one command allowed
        var count = cmds.Count;
        if (cmds.Count == 0) throw new Exception($"too many command '{string.Join(",", cmds)}'");
        opts.TryAdd(CommandKey, cmds[0]);
        return new Options(opts);
    }
}
