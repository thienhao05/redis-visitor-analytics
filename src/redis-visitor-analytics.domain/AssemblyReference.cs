using System.Reflection;

namespace redis_visitor_analytics.application;

public static class AssemblyReference
{
    public static readonly Assembly Assembly = typeof(AssemblyReference).Assembly;
}