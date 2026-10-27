namespace Aix.Hosting;

public static class Program
{
    private const string BaseDirKey = "BASEDIR";

    public static Task<int> Main(string[] args)
    {
        var basedir = Environment.GetEnvironmentVariable(BaseDirKey);
        ArgumentException.ThrowIfNullOrEmpty(basedir);
        return new Server.Server(basedir).Run(args);
    }
}
