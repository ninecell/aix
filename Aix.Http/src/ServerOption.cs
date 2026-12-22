namespace Aix.Http;

public sealed record ServerOption(
    // bind host IP
    string Host = "127.0.0.1",
    // HTTP server port
    int Port = 8080,
    // worker count
    int Workers = 8,
    // max body size
    int MaxBodySize = 64 * 1024
)
{
    public string Address()
    {
        return $"{Host}:{Port}";
    }
}
