namespace redis_visitor_analytics.domain.exceptions;

public abstract class DomainException : Exception
{
    protected DomainException(string title, string message, string? messageCode = null, string? code = null)
        : base(message)
    {
        Title = title;
        MessageCode = messageCode;
        Code = string.IsNullOrWhiteSpace(code) ? NormalizeCode(title) : code;
    }

    public string Title { get; }

    public string? MessageCode { get; }

    public string Code { get; }






    public IReadOnlyDictionary<string, object?>? Extensions { get; init; }

    private static string NormalizeCode(string title)
    {
        var codeChars = new char[title.Length];
        var idx = 0;

        foreach (var c in title)
        {
            if (char.IsLetterOrDigit(c))
            {
                codeChars[idx++] = c;
            }
        }

        return idx == 0 ? "ServerError" : new string(codeChars, 0, idx);
    }
}
