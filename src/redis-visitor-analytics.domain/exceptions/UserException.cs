namespace redis_visitor_analytics.domain.exceptions;

public static class UserException
{
    public class BadRequestException : global::redis_visitor_analytics.domain.exceptions.BadRequestException
    {
        public BadRequestException(string message, string? messageCode = null) : base(message, messageCode) { }
    }

    public class UnauthorizedException : global::redis_visitor_analytics.domain.exceptions.UnauthorizedException
    {
        public UnauthorizedException(string message, string? messageCode = null) : base(message, messageCode) { }
    }

    public class NotPermissionException : global::redis_visitor_analytics.domain.exceptions.NotPermissionException
    {
        public NotPermissionException(string message, string? messageCode = null) : base(message, messageCode) { }

        protected NotPermissionException(string title, string message, string? messageCode, string? code)
            : base(title, message, messageCode, code) { }
    }

    public class EmailNotVerifiedException : NotPermissionException
    {
        public EmailNotVerifiedException(string message, string? messageCode = null)
            : base("Email Not Verified", message, messageCode, "EmailNotVerified") { }
    }

    public class NotFoundException : global::redis_visitor_analytics.domain.exceptions.NotFoundException
    {
        public NotFoundException(string message, string? messageCode = null) : base(message, messageCode) { }
    }

    public class ConflictException : global::redis_visitor_analytics.domain.exceptions.ConflictException
    {
        public ConflictException(string message, string? messageCode = null) : base(message, messageCode) { }
    }
}
