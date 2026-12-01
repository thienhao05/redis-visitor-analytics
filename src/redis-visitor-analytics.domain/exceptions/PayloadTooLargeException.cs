namespace redis_visitor_analytics.domain.exceptions;

public sealed class PayloadTooLargeException(string message, string messageCode) : DomainException("Payload Too Large", message, messageCode);
