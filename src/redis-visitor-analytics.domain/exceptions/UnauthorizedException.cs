namespace redis_visitor_analytics.domain.exceptions;

public class UnauthorizedException : DomainException
{
    public UnauthorizedException(string message, string? messageCode = null)
        : base("Unauthorized", message, messageCode)
    {
    }
}
