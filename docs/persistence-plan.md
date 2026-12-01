# Persistence — tổ chức theo chuẩn bmt-be

Tham chiếu: `bmt-be.domain`, `bmt-be.persistence`. Type dữ liệu giữ nguyên (Guid, decimal, DateOnly, DateTimeOffset).

## Domain
- 5 entity (`Page`, `DailyStat`, `PageDailyStat`, `PageViewEvent`, `OnlineSnapshot`): `Entity<Guid>, IAuditableEntity`, class không `sealed`.
- `Entity<T>`: `Id`, `IsDeleted`. Khác bmt: không dùng `[DatabaseGenerated(Identity)]` vì Guid sinh phía client.
- Không có navigation property; `PageDailyStat` và `PageViewEvent` chỉ giữ `PageId`.
- `IUnitOfWork`: 5 `IRepositoryBase<T, Guid>` + `BeginTransactionAsync`, `CompleteAsync`, `SaveChangesAsync`, `RollbackAsync`.

## Persistence
| Thành phần | File |
|---|---|
| DbContext (5 `DbSet`, `ApplyConfigurationsFromAssembly`) | `ApplicationDbContext.cs` |
| Design-time factory (biến môi trường `ConnectionStrings__PostgresSql`) | `ApplicationDbContextFactory.cs` |
| Tên bảng | `constants/TableNames.cs` |
| Cấu hình entity (`PK_`, `UX_`, `IX_`, `FK_`, `CK_`) | `configurations/*Configuration.cs` |
| Tự điền `CreatedOnUtc`/`ModifiedOnUtc` | `interceptors/UpdateAuditableEntitiesInterceptor.cs` |
| Xoá mềm (`Deleted` → `IsDeleted = true`) | `interceptors/DeleteAuditableEntitiesInterceptor.cs` |
| Repository, Unit of Work | `repositories/RepositoryBase.cs`, `EfUnitOfWork.cs` |
| DI | `AddInterceptorPersistence`, `AddPostgresSqlPersistence`, `AddRepositoryPersistence` |

Thứ tự gọi DI trong `Program.cs`: interceptor, rồi DbContext, rồi repository (DbContext lấy interceptor từ DI).

## Ràng buộc
- `Page`: `UX_Page_Path`. `DailyStat`: `UX_DailyStat_Date`, `CK_DailyStat_*` (`>= 0`).
- `PageDailyStat`: `UX_PageDailyStat_Date_PageId`, `FK_PageDailyStat_Page` (Cascade), `CK_PageDailyStat_Views`.
- `PageViewEvent`: `FK_PageViewEvent_Page` (Cascade), index `(PageId, ViewedAtUtc)` và `ViewedAtUtc`.
- `OnlineSnapshot`: index `CapturedAtUtc`, `CK_OnlineSnapshot_OnlineCount`.

## Migration
`dotnet ef migrations add <Name> --project src/redis-visitor-analytics.persistence --startup-project src/redis-visitor-analytics.api`. Migration đầu: `InitialSchema`. Không tự chạy `database update` khi khởi động. Chuỗi kết nối nằm trong `appsettings.Development.json` (git-ignore).

## Chưa làm
- Chưa chạy trên PostgreSQL thật (máy chưa có server chạy), nên chưa kiểm interceptor bằng test tích hợp.
- `Program.cs` chưa có chuỗi kết nối `ConnectionStrings:PostgresSql`.
