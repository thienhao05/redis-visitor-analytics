using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using redis_visitor_analytics.domain.abstractions.repositories;
using redis_visitor_analytics.persistence.interceptors;
using redis_visitor_analytics.persistence.repositories;

namespace redis_visitor_analytics.persistence.dependencyInjection.extensions;

public static class ServiceCollectionExtensions
{
    public static void AddPostgresSqlPersistence(this IServiceCollection services)
    {
        services.AddDbContext<ApplicationDbContext>((provider, builder) =>
        {
            var configuration = provider.GetRequiredService<IConfiguration>();
            var environment = provider.GetRequiredService<IHostEnvironment>();

            builder
                .EnableDetailedErrors(environment.IsDevelopment())
                .EnableSensitiveDataLogging(false)
                .UseNpgsql(
                    configuration.GetConnectionString("PostgresSql"),
                    npgsql => npgsql
                        .MigrationsAssembly(typeof(ApplicationDbContext).Assembly.GetName().Name)
                        .UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                .AddInterceptors(
                    provider.GetRequiredService<UpdateAuditableEntitiesInterceptor>(),
                    provider.GetRequiredService<DeleteAuditableEntitiesInterceptor>());
        });
    }

    public static void AddInterceptorPersistence(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<UpdateAuditableEntitiesInterceptor>();
        services.AddSingleton<DeleteAuditableEntitiesInterceptor>();
    }

    public static void AddRepositoryPersistence(this IServiceCollection services)
    {
        services.AddTransient(typeof(IRepositoryBase<,>), typeof(RepositoryBase<,>));
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
    }
}
