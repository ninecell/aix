using Proto;

namespace Aix.Core.Messaging;

// service message dispatcher

public class Dispatcher
{
    static bool IsSystemMessage(object message)
    {
        return message is Started or Stopping or Stopped or Restart;
    }

    public static Task Dispatch(IContext context)
    {

    }
}
