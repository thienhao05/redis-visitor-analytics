namespace redis_visitor_analytics.domain.abstractions.repositories;

public interface IUnitOfWork : IAsyncDisposable
{
    //IAsyncDisposable: It gives you a way to clean up things C# does not clean up for you — 
    //like files, network connections, DB connections — without waiting around (you can do other work while it closes).

}
