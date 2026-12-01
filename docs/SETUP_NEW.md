# SETUP-NEW-PROJECT.md

How to start a new backend with a layered, CQRS-style structure (Clean Architecture, MediatR, Carter, EF Core, PostgreSQL), from an empty folder to the first working API call. This file is self-contained.

**Verification.** The commands and code below were built and run once in a throwaway folder: `dotnet build` gave 0 errors and 0 warnings, `dotnet ef migrations add` and `database update` worked, `POST` and `GET /api/v1/notes` returned `isSuccess: true`, and Swagger listed both routes. Docker Compose for PostgreSQL (section 2) was not run for this guide. The throwaway database was dropped afterwards.

Examples use the prefix `acme` (projects `acme-be.*`, namespaces `acme_be.*`). Replace it with your own.

## 1. Prerequisites

| Tool        | Version                                                                                  | Why                                               |
| ----------- | ---------------------------------------------------------------------------------------- | ------------------------------------------------- |
| .NET SDK    | 8.0.x (pin it in `global.json`, for example `8.0.427` with `rollForward: latestFeature`) | Build and run                                     |
| PostgreSQL  | 15 (`postgres:15-alpine` image)                                                          | Database                                          |
| `dotnet-ef` | 8.x (`dotnet tool install --global dotnet-ef --version 8.*`)                             | Migrations                                        |
| Docker      | any recent                                                                               | Run PostgreSQL locally (optional if you have one) |

## 2. Local PostgreSQL

```yaml
# docker-compose.yml
services:
  postgres:
    image: postgres:15-alpine
    environment:
      POSTGRES_USER: postgres
      POSTGRES_PASSWORD: change-me
      POSTGRES_DB: acme
    ports: ["5432:5432"]
    volumes: [acme_pg:/var/lib/postgresql/data]
volumes:
  acme_pg:
```

Run `docker compose up -d`. If port 5432 is already taken by another container, change the left side of `ports` (for example `5433:5432`) and use that port in the connection string.

## 3. Create the solution

The dependency direction is inward only: `domain` and `contract` reference nothing; `application` references `contract` and `domain`; `persistence` references `contract` and `domain`; `presentation` references `application` and `contract`; `api` is the composition root.

```bash
mkdir acme && cd acme
cat > global.json <<'EOF'
{ "sdk": { "version": "8.0.427", "rollForward": "latestFeature" } }
EOF
dotnet new sln -n acme-be

for p in domain contract application persistence infrastructure presentation; do
  dotnet new classlib -n acme-be.$p -o src/acme-be.$p -f net8.0
  rm src/acme-be.$p/Class1.cs
done
dotnet new web -n acme-be.api -o src/acme-be.api -f net8.0
dotnet sln add src/*/*.csproj

r() { dotnet add src/acme-be.$1 reference src/acme-be.$2/acme-be.$2.csproj; }
r application contract;  r application domain
r persistence contract;  r persistence domain
r infrastructure application; r infrastructure persistence
r presentation application;   r presentation contract
r api application; r api infrastructure; r api persistence; r api presentation
```

| Project          | Responsibility                                                   |
| ---------------- | ---------------------------------------------------------------- |
| `domain`         | Entities, repository interfaces (`IUnitOfWork`)                  |
| `contract`       | Commands, queries, responses, `Result`/`Error`, validators       |
| `application`    | Handlers, pipeline behaviors, ports                              |
| `persistence`    | `ApplicationDbContext`, configurations, migrations, repositories |
| `infrastructure` | Adapters for ports (mail, cache, storage). Empty for now         |
| `presentation`   | Carter endpoint modules                                          |
| `api`            | Host: `Program.cs`, middleware, DI wiring                        |

## 4. Packages

Pass `--version` explicitly. Use one MediatR version (12.4.0) in every project, as in the check above.

```bash
p() { dotnet add src/acme-be.$1 package $2 --version $3; }
p contract MediatR 12.4.0;  p contract FluentValidation 12.1.1
p application MediatR 12.4.0; p application FluentValidation 12.1.1
p application FluentValidation.DependencyInjectionExtensions 12.1.1
p application Microsoft.EntityFrameworkCore 8.0.0
p persistence Microsoft.EntityFrameworkCore 8.0.0
p persistence Npgsql.EntityFrameworkCore.PostgreSQL 8.0.0
p persistence Microsoft.EntityFrameworkCore.Design 8.0.0
p presentation Carter 8.1.0; p presentation MediatR 12.4.0
p presentation Asp.Versioning.Mvc.ApiExplorer 8.1.0
p api Carter 8.1.0; p api Asp.Versioning.Http 8.1.0
p api Asp.Versioning.Mvc.ApiExplorer 8.1.0
p api Swashbuckle.AspNetCore 8.1.1; p api DotNetEnv 3.1.1
p api Microsoft.EntityFrameworkCore.Design 8.0.0
```

## 5. Code for the first feature (`Note`)

Rule: put new code in the feature's folder in each layer (`services/note`, `usecases/.../note`, `apis/note`).

### contract

`src/acme-be.contract/abstractions/shared/Error.cs`

```csharp
namespace acme_be.contract.abstractions.shared;

public sealed record Error(string Code, string Message, string? MessageCode = null)
{
    public static readonly Error None = new(string.Empty, string.Empty);
}
```

`src/acme-be.contract/abstractions/shared/Result.cs`

```csharp
namespace acme_be.contract.abstractions.shared;

public class Result
{
    protected internal Result(bool isSuccess, Error error)
    {
        if (isSuccess && error != Error.None) throw new InvalidOperationException();
        if (!isSuccess && error == Error.None) throw new InvalidOperationException();
        IsSuccess = isSuccess;
        Error = error;
    }

    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public Error Error { get; }

    public static Result Success() => new(true, Error.None);
    public static Result<T> Success<T>(T value) => new(value, true, Error.None);
    public static Result Failure(Error error) => new(false, error);
    public static Result<T> Failure<T>(Error error) => new(default, false, error);
}

public class Result<T> : Result
{
    private readonly T? _value;

    protected internal Result(T? value, bool isSuccess, Error error) : base(isSuccess, error) => _value = value;

    public T Value => IsSuccess ? _value! : throw new InvalidOperationException("A failed result has no value.");
}
```

`src/acme-be.contract/abstractions/messages/Messages.cs`

```csharp
using MediatR;
using acme_be.contract.abstractions.shared;

namespace acme_be.contract.abstractions.messages;

public interface ICommand : IRequest<Result>;
public interface ICommand<TResponse> : IRequest<Result<TResponse>>;
public interface IQuery<TResponse> : IRequest<Result<TResponse>>;

public interface ICommandHandler<in TCommand, TResponse> : IRequestHandler<TCommand, Result<TResponse>>
    where TCommand : ICommand<TResponse>;

public interface IQueryHandler<in TQuery, TResponse> : IRequestHandler<TQuery, Result<TResponse>>
    where TQuery : IQuery<TResponse>;
```

`src/acme-be.contract/AssemblyReference.cs` (same file in `application` and `persistence`, change the namespace)

```csharp
using System.Reflection;

namespace acme_be.contract;

public static class AssemblyReference
{
    public static readonly Assembly Assembly = typeof(AssemblyReference).Assembly;
}
```

`src/acme-be.contract/services/note/` has four files. Requests are records nested in a static `Command` or `Query` class.

```csharp
// Command.cs
using acme_be.contract.abstractions.messages;
namespace acme_be.contract.services.note;
public static class Command
{
    public record CreateNoteCommand(string Title) : ICommand<Response.NoteResponse>;
}

// Query.cs
using acme_be.contract.abstractions.messages;
namespace acme_be.contract.services.note;
public static class Query
{
    public record GetNotesQuery : IQuery<List<Response.NoteResponse>>;
}

// Response.cs
namespace acme_be.contract.services.note;
public static class Response
{
    public record NoteResponse(Guid Id, string Title, DateTimeOffset CreatedAtUtc);
}

// validators/CreateNoteCommandValidator.cs
using FluentValidation;
namespace acme_be.contract.services.note.validators;
public class CreateNoteCommandValidator : AbstractValidator<Command.CreateNoteCommand>
{
    public CreateNoteCommandValidator() => RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
}
```

### domain

`src/acme-be.domain/entities/Note.cs`

```csharp
namespace acme_be.domain.entities;

public class Note
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
}
```

`src/acme-be.domain/abstractions/repositories/Repositories.cs`

```csharp
using acme_be.domain.entities;

namespace acme_be.domain.abstractions.repositories;

public interface INoteRepository
{
    void Add(Note note);
    IQueryable<Note> Query();
}

public interface IUnitOfWork
{
    INoteRepository Notes { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
```

### persistence

Entity configuration lives here, not in annotations. Name constraints explicitly (`PK_`, `UX_`, `CK_`, `IX_`).

```csharp
// ApplicationDbContext.cs
using Microsoft.EntityFrameworkCore;
using acme_be.domain.entities;
namespace acme_be.persistence;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : DbContext(options)
{
    public DbSet<Note> Notes => Set<Note>();

    protected override void OnModelCreating(ModelBuilder builder) =>
        builder.ApplyConfigurationsFromAssembly(AssemblyReference.Assembly);
}

// configurations/NoteConfiguration.cs
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using acme_be.domain.entities;
namespace acme_be.persistence.configurations;

public class NoteConfiguration : IEntityTypeConfiguration<Note>
{
    public void Configure(EntityTypeBuilder<Note> builder)
    {
        builder.ToTable("Note");
        builder.HasKey(x => x.Id).HasName("PK_Note");
        builder.Property(x => x.Title).HasMaxLength(200).IsRequired();
        builder.Property(x => x.CreatedAtUtc).IsRequired();
        builder.ToTable(t => t.HasCheckConstraint("CK_Note_Title", "btrim(\"Title\") <> ''"));
    }
}

// repositories/Repositories.cs
using acme_be.domain.abstractions.repositories;
using acme_be.domain.entities;
namespace acme_be.persistence.repositories;

public class NoteRepository(ApplicationDbContext db) : INoteRepository
{
    public void Add(Note note) => db.Notes.Add(note);
    public IQueryable<Note> Query() => db.Notes;
}

public class EfUnitOfWork(ApplicationDbContext db, INoteRepository notes) : IUnitOfWork
{
    public INoteRepository Notes => notes;
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => db.SaveChangesAsync(cancellationToken);
}

// dependencyInjection/extensions/ServiceCollectionExtensions.cs
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using acme_be.domain.abstractions.repositories;
using acme_be.persistence.repositories;
namespace acme_be.persistence.dependencyInjection.extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddPostgresSqlPersistence(this IServiceCollection services)
    {
        services.AddDbContext<ApplicationDbContext>((provider, builder) =>
            builder.UseNpgsql(
                provider.GetRequiredService<IConfiguration>().GetConnectionString("PostgresSql"),
                npgsql => npgsql.MigrationsAssembly(typeof(ApplicationDbContext).Assembly.FullName)));

        services.AddScoped<INoteRepository, NoteRepository>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        return services;
    }
}
```

### application

Use `TimeProvider`, never `DateTime.UtcNow`. Handlers use `IUnitOfWork`, never `DbContext`.

```csharp
// dependencyInjection/extensions/ServiceCollectionExtensions.cs
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
namespace acme_be.application.dependencyInjection.extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddMediatRApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddMediatR(c => c.RegisterServicesFromAssembly(AssemblyReference.Assembly));
        services.AddValidatorsFromAssembly(contract.AssemblyReference.Assembly, includeInternalTypes: true);
        return services;
    }
}

// usecases/commands/note/CreateNoteCommandHandler.cs
using acme_be.contract.abstractions.messages;
using acme_be.contract.abstractions.shared;
using acme_be.contract.services.note;
using acme_be.domain.abstractions.repositories;
using acme_be.domain.entities;
namespace acme_be.application.usecases.commands.note;

public class CreateNoteCommandHandler(IUnitOfWork unitOfWork, TimeProvider timeProvider)
    : ICommandHandler<Command.CreateNoteCommand, Response.NoteResponse>
{
    public async Task<Result<Response.NoteResponse>> Handle(Command.CreateNoteCommand request, CancellationToken cancellationToken)
    {
        var note = new Note { Id = Guid.NewGuid(), Title = request.Title.Trim(), CreatedAtUtc = timeProvider.GetUtcNow() };
        unitOfWork.Notes.Add(note);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(new Response.NoteResponse(note.Id, note.Title, note.CreatedAtUtc));
    }
}

// usecases/queries/note/GetNotesQueryHandler.cs
using Microsoft.EntityFrameworkCore;
using acme_be.contract.abstractions.messages;
using acme_be.contract.abstractions.shared;
using acme_be.contract.services.note;
using acme_be.domain.abstractions.repositories;
namespace acme_be.application.usecases.queries.note;

public class GetNotesQueryHandler(IUnitOfWork unitOfWork)
    : IQueryHandler<Query.GetNotesQuery, List<Response.NoteResponse>>
{
    public async Task<Result<List<Response.NoteResponse>>> Handle(Query.GetNotesQuery request, CancellationToken cancellationToken)
    {
        var items = await unitOfWork.Notes.Query().AsNoTracking()
            .OrderByDescending(x => x.CreatedAtUtc)
            .Select(x => new Response.NoteResponse(x.Id, x.Title, x.CreatedAtUtc))
            .ToListAsync(cancellationToken);
        return Result.Success(items);
    }
}
```

### presentation

Endpoints parse and map only. Every route gets `.WithSummary(...)` and `.Produces<Result<T>>()`.

```csharp
// abstractions/ApiEndpoint.cs
using Microsoft.AspNetCore.Http;
using acme_be.contract.abstractions.shared;
namespace acme_be.presentation.abstractions;

public abstract class ApiEndpoint
{
    protected static IResult HandlerFailure(Result result) =>
        Results.BadRequest(new { type = result.Error.Code, detail = result.Error.Message, status = 400 });
}

// apis/note/NoteApi.cs
using Asp.Versioning;
using Asp.Versioning.Builder;
using Carter;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using acme_be.contract.abstractions.shared;
using acme_be.contract.services.note;
using acme_be.presentation.abstractions;
namespace acme_be.presentation.apis.note;

public class NoteApi : ApiEndpoint, ICarterModule
{
    private const string BaseUrl = "/api/v{version:apiVersion}/notes";

    public void AddRoutes(IEndpointRouteBuilder app)
    {
        var group = app.NewVersionedApi("Note").MapGroup(BaseUrl).HasApiVersion(1);

        group.MapPost("", CreateNoteV1)
            .WithSummary("Create a note")
            .Produces<Result<Response.NoteResponse>>();

        group.MapGet("", GetNotesV1)
            .WithSummary("List notes, newest first")
            .Produces<Result<List<Response.NoteResponse>>>();
    }

    private static async Task<IResult> CreateNoteV1(ISender sender, Command.CreateNoteCommand body, CancellationToken ct)
    {
        var result = await sender.Send(body, ct);
        return result.IsSuccess ? Results.Ok(result) : HandlerFailure(result);
    }

    private static async Task<IResult> GetNotesV1(ISender sender, CancellationToken ct)
    {
        var result = await sender.Send(new Query.GetNotesQuery(), ct);
        return result.IsSuccess ? Results.Ok(result) : HandlerFailure(result);
    }
}
```

### api (host)

`src/acme-be.api/Program.cs`. Carter finds `NoteApi` because `api` references `presentation`.

```csharp
using Carter;
using DotNetEnv;
using Microsoft.OpenApi.Models;
using acme_be.application.dependencyInjection.extensions;
using acme_be.persistence.dependencyInjection.extensions;

Env.Load();

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCarter();
builder.Services
    .AddApiVersioning(options => options.ReportApiVersions = true)
    .AddApiExplorer(options =>
    {
        options.GroupNameFormat = "'v'VVV";
        options.SubstituteApiVersionInUrl = true;
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o => o.SwaggerDoc("v1", new OpenApiInfo { Title = "Acme API", Version = "v1" }));

builder.Services.AddMediatRApplication();
builder.Services.AddPostgresSqlPersistence();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/swagger/v1/swagger.json", "Acme API v1"));
}

app.MapCarter();
app.Run();
```

## 6. Configuration

Secrets come from environment variables, never from git. For local runs put them in `src/acme-be.api/.env` (loaded by `Env.Load()`) and add `.env` to `.gitignore`.

```bash
# src/acme-be.api/.env
ASPNETCORE_ENVIRONMENT=Development
ConnectionStrings__PostgresSql=Host=localhost:5432;Database=acme;Username=postgres;Password=change-me
```

`ASPNETCORE_ENVIRONMENT=Development` turns Swagger on. Add every new setting to your compose file and env sample as well.

## 7. Migration, run, call

```bash
dotnet build acme-be.sln
dotnet ef migrations add InitialNote --project src/acme-be.persistence --startup-project src/acme-be.api
dotnet ef database update            --project src/acme-be.persistence --startup-project src/acme-be.api
dotnet run --project src/acme-be.api --urls http://localhost:8080
```

`dotnet ef` reads the connection string from the environment. If `.env` is not exported in your shell, run `export ConnectionStrings__PostgresSql='...'` first.

```bash
curl -s -X POST http://localhost:8080/api/v1/notes \
  -H 'Content-Type: application/json' -d '{"title":"hello"}'
curl -s http://localhost:8080/api/v1/notes
```

Expected: `"isSuccess":true` with the created note, then a list containing it. Swagger UI is at `http://localhost:8080/swagger`.

Troubleshooting:

| Symptom                                            | Cause                                                                  | Fix                                                                          |
| -------------------------------------------------- | ---------------------------------------------------------------------- | ---------------------------------------------------------------------------- |
| `500` on `GET /api/v1/notes`                       | Database does not exist or migration not applied                       | Create the database, run `database update`                                   |
| `Unrecognized command or argument '--version ...'` | Version passed through a shell variable that does not word-split (zsh) | Pass `--version` as its own argument, as in section 4                        |
| `column ... already exists` on `database update`   | Schema exists but `__EFMigrationsHistory` has no row for it            | Do not drop. Compare history with the schema first, then fix the history row |
| Port already in use                                | Another API or container holds it                                      | Change `--urls` or the compose port                                          |

## 8. Known gaps in this skeleton

This is the smallest path to a first call. The items below are not built and not verified here.

- **No validation.** The validator is registered but nothing runs it. `POST` with `{"title":""}` returned `500` in the check above (the database `CK_Note_Title` constraint rejected it). Add a MediatR pipeline behavior that runs all `IValidator<TRequest>` and returns a failed `Result` (HTTP `422`) before the handler runs.
- **No exception middleware.** Add one middleware that maps typed exceptions (not found, conflict, bad request, forbidden) to `404`, `409`, `400`, `403` and logs unexpected errors as `500`.
- **No transaction behavior.** Add a pipeline behavior that opens a transaction only for requests marked with a marker interface such as `ITransactionalRequest`.
- **No auth, no current-user service, no permissions.**
- **No tests.** Add `acme-be.application.tests` (xUnit, FluentAssertions, NSubstitute, EF InMemory). Give every handler at least a success test and a failure test.

## 9. Conventions worth keeping from day one

- Handlers return `Result` or `Result<T>`. Use `Result.Failure(new Error(...))` for expected business failures. Throw only for exceptional cases.
- Inject `TimeProvider`. Never call `DateTime.UtcNow` in handlers.
- Handlers and endpoints use `IUnitOfWork` and repositories, never `DbContext` directly.
- Endpoints only parse and map. They send a MediatR request and return the `Result`.
- Entity configuration lives in `persistence/configurations`, not in data annotations. Name constraints explicitly (`PK_`, `UX_`, `CK_`, `IX_`).
- One feature, one migration. Do not patch an unreleased feature with a second migration. Never apply migrations at startup.
- Never return an entity from an API. Return a response record from `contract`.
- Keep secrets in environment variables, never in git.

## 10. Next steps, in order

1. Add the validation behavior and exception middleware, then re-run the empty-title call. Expect `422`.
2. Add the test project and a CI workflow that runs `dotnet build` and `dotnet test`.
3. Add authentication and permission-based authorization.
4. Add Redis, a message bus and Docker packaging only when a feature needs them.
