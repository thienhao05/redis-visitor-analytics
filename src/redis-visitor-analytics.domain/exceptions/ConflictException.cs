namespace redis_visitor_analytics.domain.exceptions;

public class ConflictException : DomainException
{
    public ConflictException(string message, string? messageCode = null)
        : base("Conflict", message, messageCode) { }
}
