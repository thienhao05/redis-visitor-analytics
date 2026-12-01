namespace redis_visitor_analytics.domain.exceptions
{
    public sealed class AuthFlowException(int statusCode, string messageCode)
        : DomainException(TitleFor(statusCode), "Không thể hoàn tất yêu cầu đăng nhập. Vui lòng thử lại.", messageCode)
    {
        public int StatusCode { get; } = statusCode;
        private static string TitleFor(int status) => status switch
        {
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            409 => "Conflict",
            413 => "Payload Too Large",
            422 => "Validation Error",
            429 => "Too Many Requests",
            _ => "Service Unavailable"
        };
    }
}
