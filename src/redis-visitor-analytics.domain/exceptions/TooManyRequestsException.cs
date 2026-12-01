namespace redis_visitor_analytics.domain.exceptions;

// A cap counted per account or per day was reached; HTTP 429. Set retryAfterSeconds in Extensions to send Retry-After.
public sealed class TooManyRequestsException(string message, string messageCode) : DomainException("Too Many Requests", message, messageCode);
