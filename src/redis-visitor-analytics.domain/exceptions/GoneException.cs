namespace redis_visitor_analytics.domain.exceptions;

public sealed class GoneException(string message, string messageCode) : DomainException("Gone", message, messageCode);
