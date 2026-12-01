namespace redis_visitor_analytics.domain.exceptions;

public class NotPermissionException : DomainException
{
    public NotPermissionException(string message, string? messageCode = null)
        : base("Forbidden", message, messageCode)
    {
    }

    protected NotPermissionException(string title, string message, string? messageCode, string? code)
        : base(title, message, messageCode, code)
    {
    }
}
