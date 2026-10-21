namespace Aix.Core.Messaging;

public abstract class Request
{
}

public abstract class Request<T> : Request where T : Response
{
}
