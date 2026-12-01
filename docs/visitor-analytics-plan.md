# Real-time Visitor Analytics: Thiết kế và Kế hoạch triển khai

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Backend .NET 8 đếm page view, visitor duy nhất, người online và top trang theo thời gian thực bằng Redis, flush tổng hợp sang PostgreSQL, và có Version A (ghi thẳng PG) để benchmark.

**Architecture:** Clean Architecture sẵn có. `contract` giữ DTO, `application` giữ use case (MediatR) và interface, `infrastructure` cài đặt Redis, `persistence` cài đặt EF Core/PostgreSQL, `presentation` giữ endpoint Carter, `api` là host. Redis giữ dữ liệu realtime; một `BackgroundService` flush sang PG.

**Tech Stack:** .NET 8 (SDK 8.0.427), StackExchange.Redis, EF Core 8 + Npgsql, MediatR, Carter, SignalR, xUnit, FluentAssertions, Testcontainers (Redis + PostgreSQL), k6.

**Spec:** Phần 1 của chính tài liệu này (Thiết kế).

---

# Phần 1: Thiết kế

## Document Info

- **Feature**: Thống kê người truy cập website theo thời gian thực bằng Redis, tổng hợp xuống PostgreSQL, có Version A (chỉ dùng PostgreSQL) để benchmark.
- **Phạm vi**: Chỉ backend (.NET 8). Frontend làm sau.
- **Trạng thái**: Bản nháp, chờ người dùng duyệt toàn bộ. Đã chốt: SignalR kèm REST và 3 seam test.

## Context & Goals

### Problem

Một website bán hàng cần biết ngay lúc này: bao nhiêu người đang online, tổng lượt xem trang, hôm nay có bao nhiêu visitor duy nhất, và trang nào đang được xem nhiều nhất. Khi có hàng nghìn request cùng lúc, việc `UPDATE ... SET count = count + 1` trực tiếp trong PostgreSQL gây tranh chấp khóa và tốn kết nối.

Đây là dự án học tập: mục tiêu chính là hiểu Redis giải quyết vấn đề gì (đếm atomic, đếm duy nhất, trạng thái online có hạn, xếp hạng, phối hợp nhiều instance), không phải làm một sản phẩm analytics hoàn chỉnh.

Hiện trạng repo (đã kiểm tra): solution có 7 project theo Clean Architecture (`api`, `application`, `contract`, `domain`, `infrastructure`, `persistence`, `presentation`), toàn bộ là file mẫu `Class1.cs`; `Program.cs` còn là mẫu weatherforecast; chưa có test project; `redis-visitor-analytics.sln` mới chứa 5 project (thiếu `contract` và `infrastructure`).

### Goals

- Mỗi lượt xem hợp lệ làm tổng lượt xem tăng đúng 1, kể cả khi 1.000 request đến song song.
- Một visitor xem nhiều lần trong ngày chỉ được tính 1 visitor duy nhất.
- Số người online là số visitor có hoạt động trong 60 giây gần nhất.
- Top 10 trang được xem nhiều nhất trong ngày, sắp theo lượt xem giảm dần.
- Dữ liệu tổng hợp theo ngày được lưu vào PostgreSQL; chạy lại thao tác lưu không làm số liệu tăng gấp đôi.
- Có hai đường ghi để so sánh: Version A (ghi thẳng PostgreSQL) và Version B (Redis), đo bằng k6.
- Số liệu đẩy ra client qua SignalR và có thể đọc bằng REST `GET /stats`.

### Non-goals

- Frontend, dashboard, React.
- Đăng nhập, bảng `User`, phân quyền. Endpoint tracking và stats mở.
- Bảng `Visitor` trong PostgreSQL: visitor chỉ tồn tại trong Redis.
- Đếm chính xác "người thật": một người dùng nhiều thiết bị được tính nhiều visitor.
- Chống gian lận và rate limit (có thể thêm sau).
- Phase 5 (reliability: thử restart, AOF/RDB) chỉ là bài thực hành, chưa nằm trong thiết kế này.

## Quyết định đã chốt

| Mã | Quyết định | Nguồn |
| --- | --- | --- |
| D01 | Chỉ làm backend; không có User, không có bảng Visitor | Người dùng |
| D02 | 5 entity PostgreSQL: `Page`, `DailyStat`, `PageDailyStat`, `OnlineSnapshot`, `PageViewEvent` | Người dùng |
| D03 | Giữ Version A (`PageViewEvent`) để benchmark | Người dùng |
| D04 | Đẩy realtime bằng SignalR kèm REST `GET /stats` | Người dùng |
| D05 | Ngày tính theo UTC, định dạng `yyyy-MM-dd` | Claude |
| D06 | Heartbeat mỗi 30 giây; online nếu có hoạt động trong 60 giây | Claude |
| D07 | Key Redis của ngày có TTL 2 ngày | Claude |
| D08 | Worker flush mỗi 5 phút; snapshot online mỗi 1 phút | Claude |
| D09 | Flush ghi đè giá trị tuyệt đối (idempotent), không cộng dồn | Claude |
| D10 | Đường dẫn được chuẩn hoá: chữ thường, bỏ query, bỏ dấu `/` cuối (giữ `/` cho trang chủ) | Claude |

## Architecture

Hệ thống gồm các thành phần sau:

| Thành phần | Project | Trách nhiệm |
| --- | --- | --- |
| Endpoint tracking và stats | `presentation` (Carter) | Nhận request, kiểm tra đầu vào, gọi MediatR |
| Use case | `application` | `RecordPageViewCommand`, `HeartbeatCommand`, `GetStatsQuery`, chuẩn hoá path, định nghĩa `IRealtimeStatsStore` |
| Kho số liệu realtime | `infrastructure` | `RedisRealtimeStatsStore` (StackExchange.Redis) |
| Flush worker | `infrastructure` | `StatsFlushWorker` (BackgroundService) gọi `IStatsFlusher.FlushOnceAsync` |
| Broadcast worker | `infrastructure` | `StatsBroadcastWorker` đọc stats mỗi 2 giây rồi đẩy qua `StatsHub` |
| Lưu trữ bền | `persistence` | `AnalyticsDbContext`, migration, entity tổng hợp và `PageViewEvent` |
| Host | `api` | Đăng ký DI, MediatR, Carter, SignalR, Redis, PostgreSQL |

```mermaid
flowchart LR
    Client[Client / k6]
    subgraph Api[ASP.NET Core API]
        Track[POST /track/pageview<br/>POST /track/heartbeat]
        TrackPg[POST /track/pageview-pg]
        Stats[GET /stats<br/>GET /stats-pg]
        Hub[SignalR StatsHub]
        Flush[StatsFlushWorker<br/>mỗi 5 phút]
        Bcast[StatsBroadcastWorker<br/>mỗi 2 giây]
    end
    Redis[(Redis)]
    PG[(PostgreSQL)]

    Client -->|Version B| Track
    Client -->|Version A| TrackPg
    Client -->|đọc số liệu| Stats
    Client <-->|statsUpdated| Hub
    Track -->|INCR, SADD, ZADD, ZINCRBY| Redis
    TrackPg -->|INSERT PageViewEvent| PG
    Stats -->|GET, SCARD, ZCARD, ZREVRANGE| Redis
    Stats -->|COUNT, GROUP BY| PG
    Flush -->|đọc key của ngày| Redis
    Flush -->|upsert DailyStat, PageDailyStat, OnlineSnapshot| PG
    Bcast -->|đọc stats| Redis
    Bcast --> Hub
```

**Notes**:
- **Redis là nguồn sự thật của số liệu realtime trong ngày; PostgreSQL là nguồn sự thật của lịch sử.** Nếu Redis mất dữ liệu, ta mất tối đa số liệu chưa flush (tối đa khoảng 5 phút), lịch sử đã flush vẫn còn.
- **Tại sao đếm trong Redis mà không `UPDATE` trong PostgreSQL?** `INCR` là lệnh atomic chạy trên một luồng đơn của Redis, nên 1.000 request song song vẫn cộng đúng 1.000 mà không cần khóa dòng. PostgreSQL phải khóa dòng khi `UPDATE`, các request xếp hàng chờ nhau.
- **Một lần ghi gửi 4 lệnh qua một batch** (`IDatabase.CreateBatch`) để giảm số lần đi lại mạng. Batch không phải transaction: nếu lệnh giữa chừng lỗi, các lệnh còn lại vẫn chạy. Chấp nhận được với dữ liệu thống kê.
- **Flush ghi đè giá trị tuyệt đối** (`DailyStat.PageViews = giá trị đang có trong Redis`), không cộng dồn, nên worker chạy hai lần liên tiếp hoặc chạy lại sau lỗi không làm số liệu tăng gấp đôi.
- **Visitor duy nhất bằng Set** tốn bộ nhớ tăng theo số visitor (mỗi visitor một phần tử). Với bài học này chấp nhận được; `HyperLogLog` (`PFADD`/`PFCOUNT`) là phương án tốn ít bộ nhớ hơn nhưng chỉ cho số xấp xỉ. Đây là chủ đề mở rộng, không nằm trong phạm vi.
- **Version A và Version B chia sẻ cùng hình dạng response `RealtimeStats`**, để k6 và người dùng so sánh được cùng một kịch bản.
- **Thời gian lấy qua `TimeProvider`** để test điều khiển được đồng hồ (hết hạn online, qua nửa đêm).

## Sequence Diagram

### Ghi lượt xem và đọc số liệu (Version B)

```mermaid
sequenceDiagram
    autonumber
    actor V as Visitor
    participant A as API
    participant R as Redis
    participant W as StatsBroadcastWorker
    participant H as StatsHub

    V->>A: POST /track/pageview {visitorId, path}
    A->>A: Kiểm tra đầu vào, chuẩn hoá path
    alt Đầu vào không hợp lệ
        A-->>V: 400 ValidationError
    else Hợp lệ
        A->>R: batch: INCR pv, SADD visitors, ZADD online, ZINCRBY top-pages
        R-->>A: OK
        A-->>V: 202 Accepted
    end

    loop Mỗi 2 giây
        W->>R: GET pv, SCARD visitors, ZREMRANGEBYSCORE + ZCARD online, ZREVRANGE top-pages
        R-->>W: số liệu
        W->>H: SendAsync statsUpdated
        H-->>V: statsUpdated {pageViews, uniqueVisitors, online, topPages}
    end
```

### Heartbeat và số người online

```mermaid
sequenceDiagram
    autonumber
    actor V as Visitor
    participant A as API
    participant R as Redis

    loop Mỗi 30 giây khi tab còn mở
        V->>A: POST /track/heartbeat {visitorId}
        A->>R: ZADD online now visitorId
        A-->>V: 202 Accepted
    end

    Note over A,R: Khi đọc số online
    A->>R: ZREMRANGEBYSCORE online -inf (now - 60s)
    A->>R: ZCARD online
    R-->>A: số người online
```

### Flush sang PostgreSQL

```mermaid
sequenceDiagram
    autonumber
    participant W as StatsFlushWorker
    participant F as StatsFlusher
    participant R as Redis
    participant D as PostgreSQL

    loop Mỗi 5 phút
        W->>F: FlushOnceAsync
        F->>R: đọc pv, SCARD visitors, top-pages, online của ngày hiện tại
        R-->>F: số liệu tuyệt đối
        F->>D: mở transaction
        F->>D: upsert DailyStat (ghi đè PageViews, UniqueVisitors, PeakOnline = max)
        F->>D: upsert Page cho path chưa có
        F->>D: upsert PageDailyStat (ghi đè Views)
        F->>D: insert OnlineSnapshot (nếu đã qua 1 phút)
        F->>D: commit
    end
```

### Version A: ghi thẳng PostgreSQL

```mermaid
sequenceDiagram
    autonumber
    actor V as Visitor
    participant A as API
    participant D as PostgreSQL

    V->>A: POST /track/pageview-pg {visitorId, path}
    A->>D: upsert Page, INSERT PageViewEvent
    A-->>V: 202 Accepted
    V->>A: GET /stats-pg
    A->>D: COUNT, COUNT DISTINCT, GROUP BY, đếm visitor trong 60 giây
    A-->>V: 200 RealtimeStats
```

## Activity Diagram

Xử lý một request `POST /track/pageview`.

```mermaid
flowchart TD
    A[Nhận POST /track/pageview] --> B{visitorId rỗng hoặc dài hơn 64 ký tự?}
    B -->|Có| E1[400 ValidationError]
    B -->|Không| C{path rỗng hoặc dài hơn 256 ký tự?}
    C -->|Có| E1
    C -->|Không| D[Chuẩn hoá path: chữ thường, bỏ query, bỏ dấu / cuối]
    D --> F[Tính ngày hiện tại theo UTC]
    F --> G[Gửi batch 4 lệnh Redis]
    G --> H{Redis lỗi?}
    H -->|Có| E2[503 RedisUnavailable]
    H -->|Không| I[202 Accepted]
```

## State Diagram

### Trạng thái online của một visitor

```mermaid
stateDiagram-v2
    [*] --> Offline
    Offline --> Online: pageview hoặc heartbeat (ZADD online)
    Online --> Online: heartbeat trong vòng 60 giây
    Online --> Offline: im lặng hơn 60 giây (bị ZREMRANGEBYSCORE loại)
```

- `Offline`: không có trong sorted set `online`, hoặc điểm số cũ hơn 60 giây so với hiện tại.
- `Online`: có trong `online` với điểm số trong vòng 60 giây gần nhất.

### Vòng đời dữ liệu của một ngày

```mermaid
stateDiagram-v2
    [*] --> DangGhi: view đầu tiên của ngày tạo key
    DangGhi --> DangGhi: view mới, worker flush (ghi đè giá trị)
    DangGhi --> ChiDoc: qua 00:00 UTC (view mới vào key của ngày mới)
    ChiDoc --> ChiDoc: flush lần cuối
    ChiDoc --> HetHan: sau 2 ngày, TTL xoá key Redis
    HetHan --> [*]: dữ liệu còn trong PostgreSQL
```

## Data Model

### PostgreSQL

Mọi thời điểm lưu kiểu `timestamptz` theo UTC; ngày lưu kiểu `date` theo UTC.

**`Page`** — một trang đã từng được xem.

| Cột | Kiểu | Ràng buộc | Ý nghĩa |
| --- | --- | --- | --- |
| `Id` | `uuid` | PK (Guid, app sinh) | |
| `Path` | `varchar(256)` | NOT NULL, UNIQUE | Đường dẫn đã chuẩn hoá, ví dụ `/products/redis` |
| `CreatedOnUtc` | `timestamptz` | NOT NULL | Lần đầu thấy trang |
| `ModifiedOnUtc` | `timestamptz` | NULL | Lần sửa gần nhất |
| `IsDeleted` | `boolean` | NOT NULL, default `false` | Xoá mềm |

**`DailyStat`** — tổng hợp một ngày.

| Cột | Kiểu | Ràng buộc | Ý nghĩa |
| --- | --- | --- | --- |
| `Id` | `uuid` | PK | |
| `Date` | `date` | NOT NULL, UNIQUE | Ngày (UTC) |
| `PageViews` | `numeric` | NOT NULL, CHECK `>= 0` | Tổng lượt xem |
| `UniqueVisitors` | `numeric` | NOT NULL, CHECK `>= 0` | Số visitor duy nhất |
| `PeakOnline` | `numeric` | NOT NULL, CHECK `>= 0` | Số người online cao nhất đã ghi nhận trong ngày |
| `TopPagesJson` | `text` | NULL | Top trang của ngày, dạng JSON |
| `CreatedOnUtc` | `timestamptz` | NOT NULL | Lần flush đầu của ngày |
| `ModifiedOnUtc` | `timestamptz` | NULL | Lần flush gần nhất |
| `IsDeleted` | `boolean` | NOT NULL, default `false` | Xoá mềm |

**`PageDailyStat`** — lượt xem của một trang trong một ngày.

| Cột | Kiểu | Ràng buộc | Ý nghĩa |
| --- | --- | --- | --- |
| `Id` | `uuid` | PK | |
| `Date` | `date` | NOT NULL, UNIQUE cùng `PageId` | Ngày (UTC) |
| `PageId` | `uuid` | NOT NULL, FK `Page`, UNIQUE cùng `Date` | Trang |
| `Views` | `numeric` | NOT NULL, CHECK `>= 0` | Lượt xem trong ngày |
| `CreatedOnUtc` | `timestamptz` | NOT NULL | |
| `ModifiedOnUtc` | `timestamptz` | NULL | |
| `IsDeleted` | `boolean` | NOT NULL, default `false` | Xoá mềm |

**`OnlineSnapshot`** — số người online tại một thời điểm (để vẽ biểu đồ).

| Cột | Kiểu | Ràng buộc | Ý nghĩa |
| --- | --- | --- | --- |
| `Id` | `uuid` | PK | |
| `CapturedAtUtc` | `timestamptz` | NOT NULL, INDEX | Thời điểm chụp |
| `OnlineCount` | `numeric` | NOT NULL, CHECK `>= 0` | Số người online |
| `CreatedOnUtc` | `timestamptz` | NOT NULL | |
| `ModifiedOnUtc` | `timestamptz` | NULL | |
| `IsDeleted` | `boolean` | NOT NULL, default `false` | Xoá mềm |

**`PageViewEvent`** — một lượt xem thô, chỉ dùng cho Version A.

| Cột | Kiểu | Ràng buộc | Ý nghĩa |
| --- | --- | --- | --- |
| `Id` | `uuid` | PK | |
| `PageId` | `uuid` | NOT NULL, FK `Page`, INDEX cùng `ViewedAtUtc` | Trang được xem |
| `VisitorId` | `varchar(64)` | NOT NULL | Visitor, không có bảng riêng |
| `ViewedAtUtc` | `timestamptz` | NOT NULL, INDEX | Thời điểm xem |
| `CreatedOnUtc` | `timestamptz` | NOT NULL | |
| `ModifiedOnUtc` | `timestamptz` | NULL | |
| `IsDeleted` | `boolean` | NOT NULL, default `false` | Xoá mềm |

```mermaid
erDiagram
    Page ||--o{ PageDailyStat : "PageId"
    Page ||--o{ PageViewEvent : "PageId"
    DailyStat {
        uuid Id PK
        date Date UK
        numeric PageViews
        numeric UniqueVisitors
        numeric PeakOnline
        text TopPagesJson
        timestamptz CreatedOnUtc
        timestamptz ModifiedOnUtc
        boolean IsDeleted
    }
    Page {
        uuid Id PK
        varchar Path UK
        timestamptz CreatedOnUtc
        timestamptz ModifiedOnUtc
        boolean IsDeleted
    }
    PageDailyStat {
        uuid Id PK
        date Date UK
        uuid PageId FK
        numeric Views
        timestamptz CreatedOnUtc
        timestamptz ModifiedOnUtc
        boolean IsDeleted
    }
    OnlineSnapshot {
        uuid Id PK
        timestamptz CapturedAtUtc
        numeric OnlineCount
        timestamptz CreatedOnUtc
        timestamptz ModifiedOnUtc
        boolean IsDeleted
    }
    PageViewEvent {
        uuid Id PK
        uuid PageId FK
        varchar VisitorId
        timestamptz ViewedAtUtc
        timestamptz CreatedOnUtc
        timestamptz ModifiedOnUtc
        boolean IsDeleted
    }
```

`DailyStat` và `OnlineSnapshot` không có khóa ngoại: chúng là số liệu tổng hợp độc lập, không thuộc một trang cụ thể.

#### Quan hệ EF Core

Domain: `Page` giữ `ICollection<PageDailyStat> DailyStats` và `ICollection<PageViewEvent> ViewEvents`; `PageDailyStat` và `PageViewEvent` giữ `PageId` và `Page`. Quan hệ cấu hình trong `persistence/configurations`, không dùng data annotation. Đặt tên ràng buộc rõ (`PK_`, `UX_`, `FK_`, `IX_`).

```csharp
// persistence/configurations/PageConfiguration.cs
public class PageConfiguration : IEntityTypeConfiguration<Page>
{
    public void Configure(EntityTypeBuilder<Page> builder)
    {
        builder.ToTable("Page");
        builder.HasKey(x => x.Id).HasName("PK_Page");
        builder.Property(x => x.Path).HasMaxLength(256).IsRequired();
        builder.HasIndex(x => x.Path).IsUnique().HasDatabaseName("UX_Page_Path");
        builder.Ignore(x => x.DomainEvents);

        builder.HasMany(x => x.DailyStats).WithOne(x => x.Page)
            .HasForeignKey(x => x.PageId).HasConstraintName("FK_PageDailyStat_Page")
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(x => x.ViewEvents).WithOne(x => x.Page)
            .HasForeignKey(x => x.PageId).HasConstraintName("FK_PageViewEvent_Page")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
```

`PageDailyStatConfiguration`: `HasIndex(x => new { x.Date, x.PageId }).IsUnique()` (`UX_PageDailyStat_Date_PageId`). `PageViewEventConfiguration`: `HasIndex(x => new { x.PageId, x.ViewedAtUtc })` và `HasIndex(x => x.ViewedAtUtc)`. `DailyStatConfiguration`: `HasIndex(x => x.Date).IsUnique()`. Mọi cấu hình gọi `builder.Ignore(x => x.DomainEvents)`. Upsert flush dùng khoá duy nhất `Date` (và `Date, PageId`), không dùng `Id`.

### Redis

Dùng StackExchange.Redis. Mọi thời điểm là Unix giây (UTC).

| Key | Kiểu | Lệnh ghi | Lệnh đọc | TTL | Ý nghĩa |
| --- | --- | --- | --- | --- | --- |
| `pv:{yyyy-MM-dd}` | String | `INCR` | `GET` | 2 ngày | Tổng lượt xem của ngày |
| `visitors:{yyyy-MM-dd}` | Set | `SADD visitorId` | `SCARD` | 2 ngày | Visitor duy nhất của ngày |
| `top-pages:{yyyy-MM-dd}` | Sorted Set | `ZINCRBY 1 path` | `ZREVRANGE 0 9 WITHSCORES` | 2 ngày | Lượt xem theo trang, score = số lượt xem |
| `online` | Sorted Set | `ZADD now visitorId` | `ZREMRANGEBYSCORE -inf (now-60s` rồi `ZCARD` | không (tự dọn khi đọc) | Visitor và thời điểm hoạt động gần nhất |

Ví dụ trạng thái lúc 08:00 UTC ngày 2026-12-01:

| Key | Giá trị |
| --- | --- |
| `pv:2026-12-01` | `1500` |
| `visitors:2026-12-01` | `{visitor-1, visitor-2, ... }` (420 phần tử) |
| `top-pages:2026-12-01` | `/ : 600`, `/products/redis : 450`, `/blog/intro : 120` |
| `online` | `visitor-1: 1796112000`, `visitor-2: 1796111990` |

Với số liệu trên, `GET /stats` trả `pageViews = 1500`, `uniqueVisitors = 420`, `online` = số phần tử có score ≥ `now - 60`, top trang là `/`, `/products/redis`, `/blog/intro`.

**Khi Redis mất dữ liệu hoặc không kết nối được:**

| Tình huống | Hậu quả | Xử lý |
| --- | --- | --- |
| Redis restart không bật persistence | Mất số liệu chưa flush trong ngày | Chấp nhận (bài học Phase 5) |
| Redis không kết nối được khi ghi | Không đếm được lượt xem | Trả 503 `RedisUnavailable`, không ghi vào nơi khác |
| Redis lỗi khi flush | Chưa flush được lần này | Ghi log, lần chạy sau ghi đè giá trị tuyệt đối nên tự phục hồi |

## Internal API

### Tổng quan

Hệ thống có **5 REST endpoint** và **1 SignalR hub**. Tất cả đều công khai, không cần đăng nhập, không có rate limit (xem Câu hỏi còn mở).

| # | Method | Đường dẫn | Mục đích | Version | Thành công | Lỗi có thể gặp |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | POST | `/track/pageview` | Ghi một lượt xem vào Redis | B | 202 | 400, 415, 503 |
| 2 | POST | `/track/heartbeat` | Làm mới trạng thái online | B | 202 | 400, 415, 503 |
| 3 | GET | `/stats` | Số liệu realtime từ Redis | B | 200 | 503 |
| 4 | POST | `/track/pageview-pg` | Ghi một lượt xem thẳng vào PostgreSQL | A | 202 | 400, 415, 503 |
| 5 | GET | `/stats-pg` | Số liệu tính từ PostgreSQL | A | 200 | 503 |
| 6 | Hub | `/hubs/stats` | Đẩy `statsUpdated` mỗi 2 giây | B | message | Xem mục SignalR |

Quy ước chung:
- Request body là JSON (`Content-Type: application/json`), tên trường dạng camelCase.
- Endpoint ghi (POST) **không có body trong response thành công**: chỉ trả `202 Accepted`.
- Mỗi lần gọi `POST /track/pageview` hoặc `/track/pageview-pg` là một lượt xem mới: gọi hai lần sẽ cộng hai lần lượt xem (số visitor duy nhất vẫn là 1). `POST /track/heartbeat` thì gọi bao nhiêu lần cũng chỉ làm mới một visitor.
- Ngày thống kê luôn tính theo UTC.
- Heartbeat chỉ có cho Version B. Ở Version A, "online" là số visitor có lượt xem trong 60 giây gần nhất (không có heartbeat), nên kém chính xác hơn.

### Quy tắc kiểm tra đầu vào

| Trường | Endpoint | Quy tắc |
| --- | --- | --- |
| `visitorId` | 1, 2, 4 | Bắt buộc. Khớp `^[A-Za-z0-9_-]{1,64}$` (chữ, số, `_`, `-`, dài 1–64). Đầu và cuối bị cắt khoảng trắng trước khi kiểm tra |
| `path` | 1, 4 | Bắt buộc. Sau khi cắt khoảng trắng phải dài 1–256 ký tự và bắt đầu bằng `/` |

Đường dẫn được chuẩn hoá trước khi lưu (quyết định D10). Cả hai version dùng chung một hàm chuẩn hoá:

| `path` gửi lên | Lưu thành |
| --- | --- |
| `/Products/Redis` | `/products/redis` |
| `/products/redis/` | `/products/redis` |
| `/products/redis?utm=abc#top` | `/products/redis` |
| `/` | `/` |
| `/?ref=home` | `/` |

### Định dạng lỗi

Mọi lỗi do ứng dụng sinh ra đều có cùng cấu trúc:

```json
{
  "status": 400,
  "messageCode": "ValidationError",
  "detail": "Dữ liệu gửi lên không hợp lệ.",
  "errors": [
    {"field": "visitorId", "message": "visitorId chỉ gồm chữ, số, '_' và '-', dài 1 đến 64 ký tự."}
  ]
}
```

| Trường | Kiểu | Ý nghĩa |
| --- | --- | --- |
| `status` | number | Mã HTTP |
| `messageCode` | string | Mã lỗi cố định để client xử lý, không đổi theo ngôn ngữ |
| `detail` | string | Mô tả cho người đọc |
| `errors` | array | Chỉ có với `ValidationError`; mỗi phần tử gồm `field` và `message` |

### Bảng mã lỗi

| HTTP | `messageCode` | Khi nào | Endpoint |
| --- | --- | --- | --- |
| 400 | `ValidationError` | `visitorId` hoặc `path` thiếu, rỗng, quá dài, sai định dạng | 1, 2, 4 |
| 400 | `InvalidRequestBody` | Body không phải JSON hợp lệ, hoặc rỗng | 1, 2, 4 |
| 415 | `UnsupportedMediaType` | `Content-Type` không phải `application/json` | 1, 2, 4 |
| 503 | `RedisUnavailable` | Không kết nối được Redis | 1, 2, 3 |
| 503 | `DatabaseUnavailable` | Không kết nối được PostgreSQL | 4, 5 |
| 500 | `InternalError` | Lỗi không lường trước; body không lộ chi tiết nội bộ | tất cả |

Các mã HTTP còn lại (404 route không tồn tại, 405 sai method) do ASP.NET Core trả theo mặc định, không có `messageCode`.

Khi ghi thất bại (503), lượt xem **không** được ghi ở nơi khác. Client có thể gửi lại; hệ thống không dedupe lượt xem nên gửi lại sau lỗi thật sự là một lượt xem mới.

### 1. POST /track/pageview

Ghi một lượt xem vào Redis. Một lần gọi thực hiện: `INCR pv:{date}`, `SADD visitors:{date}`, `ZADD online`, `ZINCRBY top-pages:{date}` trong một batch.

**Request**

| Trường | Kiểu | Bắt buộc | Mô tả |
| --- | --- | --- | --- |
| `visitorId` | string | có | Định danh trình duyệt do client tự sinh |
| `path` | string | có | Đường dẫn trang đang xem |

```
POST /track/pageview
Content-Type: application/json

{"visitorId": "visitor-123", "path": "/Products/Redis/?utm=abc"}
```

**Response**

| HTTP | Khi nào | Body |
| --- | --- | --- |
| 202 | Đã ghi vào Redis | Không có |
| 400 | `ValidationError` hoặc `InvalidRequestBody` | Cấu trúc lỗi ở trên |
| 415 | `UnsupportedMediaType` | Cấu trúc lỗi ở trên |
| 503 | `RedisUnavailable` | Cấu trúc lỗi ở trên |

```
HTTP/1.1 202 Accepted
```

```
HTTP/1.1 400 Bad Request
{
  "status": 400,
  "messageCode": "ValidationError",
  "detail": "Dữ liệu gửi lên không hợp lệ.",
  "errors": [
    {"field": "path", "message": "path phải bắt đầu bằng '/' và dài 1 đến 256 ký tự."}
  ]
}
```

```
HTTP/1.1 503 Service Unavailable
{"status": 503, "messageCode": "RedisUnavailable", "detail": "Không kết nối được Redis."}
```

### 2. POST /track/heartbeat

Báo visitor vẫn đang mở trang. Chỉ thực hiện `ZADD online <now> visitorId`. Client nên gọi mỗi 30 giây (D06). Visitor im lặng quá 60 giây bị coi là offline.

**Request**

| Trường | Kiểu | Bắt buộc | Mô tả |
| --- | --- | --- | --- |
| `visitorId` | string | có | Cùng giá trị đã gửi ở `/track/pageview` |

```
POST /track/heartbeat
Content-Type: application/json

{"visitorId": "visitor-123"}
```

**Response**

| HTTP | Khi nào | Body |
| --- | --- | --- |
| 202 | Đã làm mới trạng thái online | Không có |
| 400 | `ValidationError` hoặc `InvalidRequestBody` | Cấu trúc lỗi |
| 415 | `UnsupportedMediaType` | Cấu trúc lỗi |
| 503 | `RedisUnavailable` | Cấu trúc lỗi |

Heartbeat từ visitor chưa từng gửi `pageview` vẫn hợp lệ: visitor đó được tính online nhưng không được tính vào lượt xem hay visitor duy nhất.

### 3. GET /stats

Đọc số liệu realtime từ Redis cho **ngày UTC hiện tại**. Khi đọc, hệ thống loại visitor im lặng quá 60 giây khỏi `online` (`ZREMRANGEBYSCORE`) rồi đếm (`ZCARD`).

**Request**: không có tham số, không có body.

**Response**

| HTTP | Khi nào | Body |
| --- | --- | --- |
| 200 | Đọc thành công | `RealtimeStats` |
| 503 | `RedisUnavailable` | Cấu trúc lỗi |

`RealtimeStats`:

| Trường | Kiểu | Mô tả |
| --- | --- | --- |
| `pageViews` | number | Tổng lượt xem trong ngày |
| `uniqueVisitors` | number | Số visitor duy nhất trong ngày |
| `online` | number | Số visitor có hoạt động trong 60 giây gần nhất |
| `topPages` | array, tối đa 10 phần tử | Trang xem nhiều nhất, sắp theo `views` giảm dần |
| `topPages[].path` | string | Đường dẫn đã chuẩn hoá |
| `topPages[].views` | number | Lượt xem của trang trong ngày |

```
GET /stats

HTTP/1.1 200 OK
{
  "pageViews": 1500,
  "uniqueVisitors": 420,
  "online": 2,
  "topPages": [
    {"path": "/", "views": 600},
    {"path": "/products/redis", "views": 450},
    {"path": "/blog/intro", "views": 120}
  ]
}
```

Khi chưa có dữ liệu nào trong ngày (ví dụ ngay sau 00:00 UTC), response vẫn là 200:

```json
{"pageViews": 0, "uniqueVisitors": 0, "online": 0, "topPages": []}
```

Hai trang có cùng số lượt xem được sắp theo `path` tăng dần để thứ tự ổn định giữa các lần gọi.

### 4. POST /track/pageview-pg

Version A: ghi một lượt xem thẳng vào PostgreSQL. Request, quy tắc kiểm tra và chuẩn hoá path giống hệt endpoint 1. Một lần gọi thực hiện: upsert `Page` theo `Path`, rồi `INSERT PageViewEvent`.

**Response**

| HTTP | Khi nào | Body |
| --- | --- | --- |
| 202 | Đã ghi vào PostgreSQL | Không có |
| 400 | `ValidationError` hoặc `InvalidRequestBody` | Cấu trúc lỗi |
| 415 | `UnsupportedMediaType` | Cấu trúc lỗi |
| 503 | `DatabaseUnavailable` | Cấu trúc lỗi |

### 5. GET /stats-pg

Version A: tính số liệu của ngày UTC hiện tại từ `PageViewEvent`. Response có cùng cấu trúc `RealtimeStats` với endpoint 3 để so sánh trực tiếp.

| Trường | Cách tính |
| --- | --- |
| `pageViews` | `COUNT(*)` các dòng có `ViewedAtUtc` trong ngày |
| `uniqueVisitors` | `COUNT(DISTINCT VisitorId)` trong ngày |
| `online` | `COUNT(DISTINCT VisitorId)` có `ViewedAtUtc >= now - 60s` |
| `topPages` | `GROUP BY PageId`, sắp theo số dòng giảm dần rồi `Path` tăng dần, lấy 10 |

**Response**

| HTTP | Khi nào | Body |
| --- | --- | --- |
| 200 | Đọc thành công | `RealtimeStats` |
| 503 | `DatabaseUnavailable` | Cấu trúc lỗi |

### 6. SignalR hub `/hubs/stats`

Client kết nối bằng thư viện SignalR (ví dụ `@microsoft/signalr`). Hub không có phương thức nào cho client gọi; server chỉ đẩy dữ liệu.

| Hướng | Tên | Payload | Khi nào |
| --- | --- | --- | --- |
| Server → Client | `statsUpdated` | `RealtimeStats` (cùng cấu trúc endpoint 3) | Mỗi khoảng 2 giây, gửi cho mọi client đang kết nối |

Hành vi khi lỗi:
- Redis lỗi ở một chu kỳ: server bỏ qua chu kỳ đó, ghi log, **không** gửi message lỗi cho client; client giữ số cũ và nhận số mới ở chu kỳ thành công kế tiếp.
- Client mất kết nối: dùng cơ chế tự kết nối lại của thư viện SignalR; sau khi kết nối lại sẽ nhận `statsUpdated` ở chu kỳ kế tiếp (không có dữ liệu bù cho khoảng đã mất).
- Hub không yêu cầu đăng nhập (xem Câu hỏi còn mở).

### Tóm tắt mã trả về theo endpoint

| Endpoint | 200 | 202 | 400 | 415 | 500 | 503 |
| --- | --- | --- | --- | --- | --- | --- |
| `POST /track/pageview` | | ✓ | ✓ | ✓ | ✓ | ✓ `RedisUnavailable` |
| `POST /track/heartbeat` | | ✓ | ✓ | ✓ | ✓ | ✓ `RedisUnavailable` |
| `GET /stats` | ✓ | | | | ✓ | ✓ `RedisUnavailable` |
| `POST /track/pageview-pg` | | ✓ | ✓ | ✓ | ✓ | ✓ `DatabaseUnavailable` |
| `GET /stats-pg` | ✓ | | | | ✓ | ✓ `DatabaseUnavailable` |

## Câu hỏi còn mở

- Redis lỗi khi ghi: trả 503 hay bỏ qua im lặng? Thiết kế này chọn 503 (đề xuất của Claude, chưa chốt).
- Có cần rate limit cho endpoint tracking không? Hiện nằm ngoài phạm vi.
- CORS và xác thực cho SignalR hub: chưa quyết định; sẽ cần khi có frontend.

## References

- Kế hoạch triển khai: Phần 2 của tài liệu này.
- Lệnh Redis dùng trong thiết kế: `INCR`, `SADD`, `SCARD`, `ZADD`, `ZINCRBY`, `ZREVRANGE`, `ZREMRANGEBYSCORE`, `ZCARD`, `EXPIRE`.

## Change Log

| Ngày | Thay đổi |
| --- | --- |
| 2026-12-01 | Tạo bản nháp đầu tiên. |
| 2026-12-01 | Gộp tài liệu thiết kế và kế hoạch thành một file; xác nhận SignalR và 3 seam. |

---

# Phần 2: Kế hoạch triển khai (TDD)

## Global Constraints

- Target framework `net8.0`; SDK pin `8.0.427` trong `global.json`; solution là `redis-visitor-analytics.sln`.
- Tên key Redis đúng như sau:
  - `pv:{date}` (String, counter)
  - `visitors:{date}` (Set)
  - `top-pages:{date}` (Sorted Set, member = path đã chuẩn hoá)
  - `online` (Sorted Set, score = unix seconds)
- Thời gian lấy qua `TimeProvider` (có sẵn .NET 8), không gọi `DateTime.UtcNow` trực tiếp.
- Không mock Redis hay PostgreSQL: test dùng Testcontainers thật.

## TDD Seams (đã được người dùng xác nhận)

Theo quy tắc TDD: chỉ viết test ở seam đã thống nhất. Seam là ranh giới công khai mà test chạm vào, không chui vào bên trong code:

| Seam | Test qua | Bắt được | Bỏ sót |
|---|---|---|---|
| S1. Use case (MediatR `Send`) với Redis thật | Gửi command/query, đọc kết quả qua query | Logic đếm, dedupe, online, ranking | Wiring HTTP, serialization |
| S2. HTTP API (`WebApplicationFactory`) với Redis + PG thật | `POST`/`GET` thật | Route, validation, status code, DI | Chi tiết bên trong |
| S3. Flush worker: gọi một lần `FlushOnceAsync()` | Redis vào, PG ra | Idempotency, upsert đúng | Lịch chạy của timer |

Không test: `Program.cs` wiring thuần, nội dung SignalR hơn một test kết nối, script k6.

## Review Focus

1. Path có query string, dấu `/` cuối, hoa/thường (`/Products/?a=1`) phải gộp thành một trang (`/products`).
2. `visitorId` rỗng hoặc quá dài (>64 ký tự) hoặc `path` rỗng/quá dài (>256) trả `400`, không ghi gì vào Redis.
3. 1.000 request song song cùng visitor/path cho `pv` đúng 1.000 và unique đúng 1.
4. Flush chạy hai lần liên tiếp không làm số liệu PG tăng gấp đôi.
5. Qua nửa đêm UTC: view mới vào key của ngày mới; số của ngày cũ không đổi.

---

### Task 0: Khung solution và test project

**Files:**
- Modify: `redis-visitor-analytics.sln` (thêm `contract`, `infrastructure`)
- Create: `test/redis-visitor-analytics.tests/redis-visitor-analytics.tests.csproj`
- Create: `test/redis-visitor-analytics.tests/Support/RedisFixture.cs`
- Create: `test/redis-visitor-analytics.tests/Support/PostgresFixture.cs`

**Interfaces:**
- Produces: `RedisFixture` (xUnit `IAsyncLifetime`, `IConnectionMultiplexer Connection`, `Task FlushAsync()`), `PostgresFixture` (`string ConnectionString`).

- [ ] **Step 1:** `dotnet sln add src/redis-visitor-analytics.contract src/redis-visitor-analytics.infrastructure`. Chạy `dotnet build`, mong đợi 0 error.
- [ ] **Step 2:** Tạo project xUnit `net8.0`. Package: `xunit`, `FluentAssertions`, `Testcontainers.Redis`, `Testcontainers.PostgreSql`, `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.Extensions.TimeProvider.Testing`. Tham chiếu `api`. Thêm vào sln.
- [ ] **Step 3:** Cài hai fixture khởi động container và `FlushAsync` xoá sạch Redis giữa các test.
- [ ] **Step 4:** Test duy nhất `Fixtures_start_containers`: kết nối Redis, `PING` thành công. Chạy `dotnet test`, mong đợi 1 passed (cần Docker chạy).
- [ ] **Step 5:** Commit `chore: add test project with redis and postgres fixtures`.

### Task 1: Ghi page view vào Redis (S1)

**Files:**
- Create: `src/redis-visitor-analytics.contract/Tracking/RecordPageViewRequest.cs`
- Create: `src/redis-visitor-analytics.application/Tracking/RecordPageViewCommand.cs` (+ handler)
- Create: `src/redis-visitor-analytics.application/Abstractions/IRealtimeStatsStore.cs`
- Create: `src/redis-visitor-analytics.infrastructure/Redis/RedisRealtimeStatsStore.cs`
- Test: `test/redis-visitor-analytics.tests/Tracking/RecordPageViewTests.cs`

**Interfaces:**
- Produces:
  - `record RecordPageViewCommand(string VisitorId, string Path) : IRequest`
  - `interface IRealtimeStatsStore { Task RecordPageViewAsync(string visitorId, string path, DateTimeOffset at, CancellationToken ct); Task HeartbeatAsync(string visitorId, DateTimeOffset at, CancellationToken ct); Task<RealtimeStats> GetAsync(DateTimeOffset at, CancellationToken ct); }`
  - `record RealtimeStats(decimal PageViews, decimal UniqueVisitors, decimal Online, IReadOnlyList<PageCount> TopPages)` và `record PageCount(string Path, decimal Views)` (trong `contract`).
- Vòng lặp: mỗi slice dưới đây là một chu trình đỏ → xanh riêng, không viết trước test của slice sau.

- [ ] **Slice 1a: tổng lượt xem.** Test `RecordPageView_twice_counts_two_page_views`: gửi hai command (visitor khác nhau) rồi query stats; `PageViews.Should().Be(2)`. Chạy, thấy FAIL. Cài `RecordPageViewAsync` bằng `INCR pv:{date}`. Chạy, thấy PASS.
- [ ] **Slice 1b: visitor duy nhất.** Test `Same_visitor_viewing_twice_counts_one_unique_visitor`: cùng `visitorId` hai lần; `UniqueVisitors.Should().Be(1)` và `PageViews.Should().Be(2)`. Thêm `SADD visitors:{date}`.
- [ ] **Slice 1c: top trang.** Test `Top_pages_are_ordered_by_views_descending`: `/a` 3 lần, `/b` 1 lần; `TopPages.Select(p => p.Path).Should().Equal("/a", "/b")` và view đúng 3, 1. Thêm `ZINCRBY top-pages:{date}`; đọc bằng `ZREVRANGE 0 9 WITHSCORES`.
- [ ] **Slice 1d: chuẩn hoá path.** Test `Paths_differing_by_case_slash_or_query_are_one_page`: ba biến thể của `/products` cho một dòng với `Views == 3`. Cài chuẩn hoá (lowercase, bỏ query, bỏ `/` cuối, giữ `/` cho trang chủ) trong handler, trước khi gọi store.
- [ ] **Slice 1e: đồng thời.** Test `Thousand_parallel_views_are_all_counted`: `Parallel.ForEachAsync` 1.000 lần cùng visitor/path; `PageViews == 1000`, `UniqueVisitors == 1`. Chạy; nếu đã PASS thì giữ làm test hồi quy (INCR vốn atomic). Các lệnh Redis của một lần ghi gửi qua một batch (`IDatabase.CreateBatch`).
- [ ] **Step cuối:** `dotnet test --filter RecordPageViewTests` mong đợi tất cả PASS. Commit `feat: record page views in redis`.

### Task 2: Heartbeat và số người online (S1)

**Files:**
- Create: `src/redis-visitor-analytics.application/Tracking/HeartbeatCommand.cs` (+ handler)
- Modify: `RedisRealtimeStatsStore.cs`, `RedisFixture` không đổi
- Test: `test/redis-visitor-analytics.tests/Tracking/OnlineTests.cs`

**Interfaces:**
- Consumes: `IRealtimeStatsStore.HeartbeatAsync`, `GetAsync`, `TimeProvider` (dùng `FakeTimeProvider`).
- Produces: `record HeartbeatCommand(string VisitorId) : IRequest`.

- [ ] **Slice 2a:** Test `Heartbeat_makes_visitor_online`: một heartbeat, `Online == 1`. Cài `ZADD online <unix> visitorId`; `GetAsync` chạy `ZREMRANGEBYSCORE online -inf (now-60s)` rồi `ZCARD online`.
- [ ] **Slice 2b:** Test `Visitor_silent_for_over_60_seconds_is_offline`: heartbeat, `fakeTime.Advance(61s)`, `Online == 0`. Test `Visitor_who_beats_again_stays_online`: heartbeat, advance 40s, heartbeat, advance 40s, `Online == 1`.
- [ ] **Slice 2c:** Test `Page_view_also_marks_visitor_online` (page view không cần heartbeat trước): `Online == 1`. Thêm `ZADD online` vào lần ghi page view.
- [ ] **Step cuối:** `dotnet test --filter OnlineTests` PASS. Commit `feat: track online visitors with sorted set`.

### Task 3: HTTP API cho tracking và stats (S2)

**Files:**
- Create: `src/redis-visitor-analytics.presentation/Tracking/TrackingModule.cs` (Carter `ICarterModule`)
- Create: `src/redis-visitor-analytics.application/Tracking/GetStatsQuery.cs` (+ handler)
- Modify: `src/redis-visitor-analytics.api/Program.cs` (đăng ký MediatR, Carter, Redis `IConnectionMultiplexer`, `TimeProvider.System`, `IRealtimeStatsStore`; bỏ mẫu weatherforecast)
- Modify: `appsettings.json` (thêm `ConnectionStrings:Redis`)
- Test: `test/redis-visitor-analytics.tests/Api/TrackingApiTests.cs`

**Interfaces:**
- Produces: `POST /track/pageview` body `{ "visitorId", "path" }` → `202`; `POST /track/heartbeat` body `{ "visitorId" }` → `202`; `GET /stats` → `200` với `RealtimeStats` JSON.

- [ ] **Slice 3a:** Test `Pageview_then_stats_returns_the_view`: `POST` pageview rồi `GET /stats`; `PageViews == 1`. Cài endpoint + DI. Test host ghi đè `ConnectionStrings:Redis` bằng container của `RedisFixture`.
- [ ] **Slice 3b:** Test `Pageview_with_empty_or_oversized_fields_returns_400` (Theory: visitorId rỗng, visitorId 65 ký tự, visitorId chứa ký tự ngoài `[A-Za-z0-9_-]`, path rỗng, path 257 ký tự, path không bắt đầu bằng `/`): status `400`, body có `messageCode == "ValidationError"` và `errors[0].field` đúng tên trường lỗi; body JSON hỏng trả `400 InvalidRequestBody`; `Content-Type` khác JSON trả `415` và `GET /stats` sau đó `PageViews == 0`. Cài FluentValidation validator cho request (đã có package).
- [ ] **Slice 3c:** Test `Heartbeat_returns_202_and_counts_online`. Cài endpoint.
- [ ] **Step cuối:** cập nhật `redis-visitor-analytics.api.http` với ba request ví dụ. `dotnet test --filter TrackingApiTests` PASS. Commit `feat: expose tracking and stats endpoints`.

### Task 4: Entity PostgreSQL và flush worker (S3)

**Files:**
- Create: `src/redis-visitor-analytics.domain/Entities/{Page,DailyStat,PageDailyStat,OnlineSnapshot}.cs`
- Create: `src/redis-visitor-analytics.persistence/AnalyticsDbContext.cs`, `configurations/{Page,DailyStat,PageDailyStat,OnlineSnapshot}Configuration.cs` (quan hệ `Page` 1-n) + migration đầu tiên
- Create: `src/redis-visitor-analytics.application/Flush/IStatsFlusher.cs`
- Create: `src/redis-visitor-analytics.infrastructure/Flush/StatsFlusher.cs`, `StatsFlushWorker.cs` (`BackgroundService`)
- Test: `test/redis-visitor-analytics.tests/Flush/StatsFlusherTests.cs`

**Interfaces:**
- Consumes: `IRealtimeStatsStore.GetAsync`, `AnalyticsDbContext`.
- Produces: `interface IStatsFlusher { Task FlushOnceAsync(CancellationToken ct); }`. Entity: `DailyStat(Guid Id, DateOnly Date, decimal PageViews, decimal UniqueVisitors, decimal PeakOnline, string? TopPagesJson)`, `PageDailyStat(Guid Id, DateOnly Date, Guid PageId, decimal Views)`, `Page(Guid Id, string Path)` với `Path` unique, `OnlineSnapshot(Guid Id, DateTimeOffset CapturedAtUtc, decimal OnlineCount)`. Cả bốn kế thừa `AggregateRoot<Guid>` và `IAuditableEntity`.

- [ ] **Slice 4a:** Test `Flush_writes_daily_and_per_page_stats`: ghi 3 view (`/a` x2, `/b` x1, hai visitor) qua use case, gọi `FlushOnceAsync`; đọc PG: `DailyStat` có `PageViews == 3`, `UniqueVisitors == 2`; `PageDailyStat` của `/a` là 2. Cài flusher; tạo `Page` nếu chưa có.
- [ ] **Slice 4b:** Test `Flushing_twice_does_not_double_count`: flush hai lần, số liệu vẫn 3/2/2. Cài upsert ghi đè giá trị tuyệt đối.
- [ ] **Slice 4c:** Test `Flush_after_more_views_updates_existing_rows`: flush, thêm 1 view, flush, `PageViews == 4`, vẫn một dòng `DailyStat`.
- [ ] **Slice 4d:** Test `Flush_records_online_snapshot_and_peak`: `Online == 2` lúc flush; có một `OnlineSnapshot(OnlineCount: 2)`; `DailyStat.PeakOnline == 2`; sau khi online giảm về 1 và flush lại, `PeakOnline` vẫn là 2.
- [ ] **Slice 4e:** Review focus #5 (qua nửa đêm): test `Views_after_midnight_utc_go_to_new_day`: `FakeTimeProvider` ở `23:59:59` ghi một view, advance 2 giây, ghi một view; flush; hai `DailyStat` khác ngày, mỗi bên `PageViews == 1`.
- [ ] **Slice 4f:** `StatsFlushWorker` gọi `FlushOnceAsync` mỗi 5 phút (`PeriodicTimer`), đăng ký trong `Program.cs`. Không viết test cho timer; một lần chạy thật bằng `dotnet run` để xem log.
- [ ] **Step cuối:** `dotnet test --filter StatsFlusherTests` PASS. Commit `feat: flush redis stats into postgres`.

### Task 5: Version A, ghi thẳng PostgreSQL (S2)

**Files:**
- Create: `src/redis-visitor-analytics.domain/Entities/PageViewEvent.cs` (`Guid Id, Guid PageId, string VisitorId, DateTimeOffset ViewedAtUtc`) + migration
- Create: `src/redis-visitor-analytics.application/Tracking/RecordPageViewDirectCommand.cs` (+ handler), `GetStatsDirectQuery.cs`
- Modify: `TrackingModule.cs`
- Test: `test/redis-visitor-analytics.tests/Api/DirectApiTests.cs`

**Interfaces:**
- Produces: `POST /track/pageview-pg` (cùng body với `/track/pageview`) → `202`; `GET /stats-pg` → `200` cùng hình dạng `RealtimeStats` (tính bằng `COUNT`/`GROUP BY`; `Online` là số visitor có event trong 60 giây gần nhất).

- [ ] **Slice 5a:** Test `Pageview_pg_then_stats_pg_matches_redis_semantics`: gửi cùng kịch bản của Task 1c (cùng dữ liệu) vào `/track/pageview-pg`; `GET /stats-pg` cho cùng `PageViews`, `UniqueVisitors`, thứ tự `TopPages`.
- [ ] **Slice 5b:** Test `Pageview_pg_validates_like_redis_endpoint`: tái dùng bộ Theory của Task 3b.
- [ ] **Step cuối:** `dotnet test --filter DirectApiTests` PASS. Commit `feat: add postgres-only version A for benchmarking`.

### Task 6: Đẩy realtime qua SignalR

**Files:**
- Create: `src/redis-visitor-analytics.presentation/Realtime/StatsHub.cs`, `src/redis-visitor-analytics.infrastructure/Realtime/StatsBroadcastWorker.cs`
- Modify: `Program.cs` (`AddSignalR`, `MapHub<StatsHub>("/hubs/stats")`)
- Test: `test/redis-visitor-analytics.tests/Realtime/StatsHubTests.cs`

**Interfaces:**
- Produces: hub `/hubs/stats`; client nhận message `statsUpdated` mang `RealtimeStats` mỗi ~2 giây.

- [ ] **Slice 6a:** Test `Connected_client_receives_stats_update`: ghi một view, kết nối `HubConnection` (qua `WebApplicationFactory` handler), chờ `statsUpdated` trong tối đa 5 giây; `PageViews == 1`. Cài worker đọc `IRealtimeStatsStore.GetAsync` mỗi 2 giây rồi `Clients.All.SendAsync`.
- [ ] **Step cuối:** `dotnet test --filter StatsHubTests` PASS. Commit `feat: broadcast stats over signalr`.

### Task 7: Benchmark k6 (không TDD)

**Files:**
- Create: `bench/k6/pageview-redis.js`, `bench/k6/pageview-pg.js`, `bench/README.md`

- [ ] **Step 1:** Mỗi script gọi một endpoint (`/track/pageview` hoặc `/track/pageview-pg`) với 1.000 VU, visitorId ngẫu nhiên, path chọn từ 20 đường dẫn.
- [ ] **Step 2:** Chạy cả hai, ghi `http_req_duration` p95 và `http_reqs/s` vào `bench/README.md` để so sánh. Commit `docs: add k6 benchmark scripts and results`.

## Self-review (đã kiểm)

- Mỗi quyết định ở "Quyết định đã chốt" có task: 5 entity (Task 4, 5), Version A (Task 5), SignalR + REST (Task 3, 6), UTC và nửa đêm (4e), heartbeat 60s (2b).
- Tên dùng nhất quán: `IRealtimeStatsStore`, `RealtimeStats`, `IStatsFlusher.FlushOnceAsync`.
- Review Focus #1 → 1d; #2 → 3b; #3 → 1e; #4 → 4b; #5 → 4e.
