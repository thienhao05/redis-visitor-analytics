namespace redis_visitor_analytics.domain.exceptions;

public class NotFoundException : DomainException
{
    public NotFoundException(string message, string? messageCode = null)
        : base("Not Found", message, messageCode)
    {
    }
}
