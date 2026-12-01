namespace redis_visitor_analytics.domain.exceptions;

public static class IdentityException
{
    public class TokenException : DomainException
    {
        public TokenException(string message, string? messageCode = null)
            : base("Token Exception", message, messageCode)
        {
        }
    }
}
