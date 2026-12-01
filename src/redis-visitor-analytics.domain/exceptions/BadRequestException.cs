namespace redis_visitor_analytics.domain.exceptions;

public class BadRequestException : DomainException
{
    public BadRequestException(string message, string? messageCode = null)
        : base("Bad Request", message, messageCode)
    {
    }
}
