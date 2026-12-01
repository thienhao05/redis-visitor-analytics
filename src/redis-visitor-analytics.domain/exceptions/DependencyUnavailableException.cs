namespace redis_visitor_analytics.domain.exceptions;

public class DependencyUnavailableException(string message, string? messageCode = null)
    : DomainException("Dependency Unavailable", message, messageCode);
