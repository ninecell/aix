using Aix.Core.Messaging;

namespace Aix.Core.Reloading;

public sealed class ReloadResponse(bool ok) : Response(ok);

public class ReloadRequest(Transaction transaction, ReloadTicket ticket) : Request<ReloadResponse>
{
    public readonly ReloadTicket Ticket = ticket;
    public readonly Transaction Transaction = transaction;
}
