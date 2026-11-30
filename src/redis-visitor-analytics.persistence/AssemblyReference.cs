using System.Reflection;

namespace redis_visitor_analytics.persistence;

public static class AssemblyReference
{
    public static readonly Assembly Assembly = typeof(AssemblyReference).Assembly;
}