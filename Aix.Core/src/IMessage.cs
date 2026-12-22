namespace Aix.Core;

// service message

public interface IMessage;

public interface IRequest : IMessage;

public interface IRequest<T> : IRequest where T : IResponse;

public interface IResponse : IMessage;
