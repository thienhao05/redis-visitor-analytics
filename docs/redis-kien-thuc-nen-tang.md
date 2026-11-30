# Redis: kiến thức nền tảng phải nắm chắc

Tài liệu học đi kèm dự án `redis-visitor-analytics`. Mục tiêu là hiểu **vì sao** Redis hoạt động như vậy, không chỉ thuộc lệnh. Mỗi khái niệm đều có: định nghĩa, ví dụ chạy được trong `redis-cli`, và chỗ nó xuất hiện trong dự án.

**Thấy trừu tượng, khó hình dung? Đọc `redis-giai-thich-tung-buoc.md` trước.** File đó chạy chậm từng khái niệm (atomic, pipeline, TTL, sorted set online, idempotent) với bảng trạng thái sau mỗi bước.

**Cách học đề xuất:** đọc một chương, chạy ví dụ trong `redis-cli`, rồi mới sang chương sau. Chương 1–5 là bắt buộc trước khi làm Task 1. Chương 6–7 cần cho Task 1–2. Chương 8–12 cần cho Phase 3–5.

**Chạy Redis để thực hành:**

```bash
docker run -d --name redis-lab -p 6379:6379 redis:7
docker exec -it redis-lab redis-cli
```

**Lưu ý phiên bản:** các ví dụ dùng Redis 7.x. Lệnh nào chỉ có từ phiên bản mới được ghi chú ngay tại chỗ. Các con số về tốc độ và bộ nhớ trong tài liệu chỉ là bậc độ lớn để hình dung, chưa được đo trên máy của ông; số thật phải đo bằng k6 và `redis-cli` ở Phase 3.

## Mục lục

1. Redis là gì, vì sao nhanh
2. Key, value và cách đặt tên key
3. Atomic và race condition (khái niệm quan trọng nhất)
4. Các kiểu dữ liệu và khi nào dùng kiểu nào
5. TTL và hết hạn key
6. Pipeline, transaction và Lua script
7. Dùng Redis trong .NET với StackExchange.Redis
8. Pub/Sub và Streams
9. Persistence: dữ liệu có mất khi Redis restart không
10. Bộ nhớ và eviction
11. Replication, Sentinel và Cluster
12. Các pattern hay gặp: cache, khóa phân tán, rate limit
13. Quan sát và gỡ lỗi
14. Bản đồ: khái niệm nào dùng ở đâu trong dự án
15. Bài thực hành theo phase
16. Từ điển thuật ngữ khó
17. Câu hỏi tự kiểm tra

---

## 1. Redis là gì, vì sao nhanh

**Redis** (REmote DIctionary Server) là một **kho dữ liệu nằm trong RAM**, truy cập qua mạng, lưu theo dạng **key → value**. Điểm khác với một database thông thường: value không chỉ là chuỗi mà là các **cấu trúc dữ liệu có sẵn** (set, sorted set, hash, list...), và Redis cung cấp lệnh để thao tác trực tiếp trên cấu trúc đó ngay trên server.

Ví dụ khác biệt: muốn "đếm số visitor duy nhất", với database thường ta phải `SELECT COUNT(DISTINCT visitor_id)`. Với Redis, ta có sẵn kiểu Set: `SADD` thêm, `SCARD` đếm, độ phức tạp O(1).

### Vì sao Redis nhanh

Có ba lý do, theo thứ tự quan trọng:

1. **Dữ liệu nằm trong RAM.** Truy cập RAM nhanh hơn đĩa nhiều bậc độ lớn. Không có chuyện chờ ổ đĩa quay hay SSD.
2. **Thực thi lệnh trên một luồng duy nhất.** Redis xử lý từng lệnh một, lần lượt, không có khóa (lock) giữa các luồng, không có chuyển ngữ cảnh. Chi phí này gần như bằng 0.
3. **Cấu trúc dữ liệu được chọn kỹ.** Mỗi lệnh có độ phức tạp thuật toán rõ ràng (O(1), O(log N)...), nên ta biết trước lệnh nào đắt.

```mermaid
flowchart LR
    C1[Client 1] --> Q
    C2[Client 2] --> Q
    C3[Client 3] --> Q
    Q["Hàng đợi lệnh<br/>mạng đưa vào"] --> L["Vòng lặp sự kiện<br/>1 luồng thực thi lệnh"]
    L --> M[("Dữ liệu trong RAM")]
    L --> R[Trả kết quả cho từng client]
```

> **Hiểu đúng "single-threaded":** từ Redis 6, phần **đọc/ghi socket mạng** có thể chạy đa luồng (cấu hình `io-threads`), nhưng **việc thực thi lệnh vẫn tuần tự trên một luồng**. Hệ quả quan trọng nhất: **mỗi lệnh Redis là nguyên tử (atomic)**. Chương 3 sẽ đào sâu.

### Mặt trái của một luồng

Vì chỉ có một luồng thực thi, **một lệnh chậm chặn tất cả client khác**. Ví dụ: `KEYS *` trên 10 triệu key làm Redis đứng hình vài giây, mọi request của mọi client đều chờ. Đây là lý do có quy tắc "không dùng `KEYS`, không `SMEMBERS` trên set khổng lồ trên production" (chương 13).

### Redis không chỉ là cache

| Vai trò | Ví dụ | Kiểu dữ liệu thường dùng |
| --- | --- | --- |
| Cache | Lưu kết quả query | String, Hash |
| Bộ đếm | Lượt xem, like | String (`INCR`) |
| Trạng thái tạm | Phiên đăng nhập, ai đang online | Hash, Sorted Set |
| Xếp hạng | Top trang, bảng điểm | Sorted Set |
| Hàng đợi, sự kiện | Job nền, log sự kiện | List, Stream |
| Phối hợp nhiều server | Khóa phân tán, rate limit | String + TTL, Lua |

Dự án này dùng Redis ở 4 vai trò đầu.

---

## 2. Key, value và cách đặt tên key

**Key** là một chuỗi nhị phân an toàn (binary safe), tối đa 512 MB nhưng thực tế nên ngắn. **Value** có một trong các kiểu ở chương 4.

Redis không có "bảng" hay "namespace" thật sự. Quy ước phổ biến là dùng dấu `:` để tạo cấu trúc phân tầng:

```
pv:2026-12-01
visitors:2026-12-01
top-pages:2026-12-01
online
```

Quy tắc đặt tên đáng nhớ:
- **Có tiền tố theo loại dữ liệu** (`pv:`, `visitors:`) để dễ tìm và tránh đụng nhau.
- **Đưa phần thay đổi (ngày, id) vào cuối key.** Mỗi ngày một key riêng là cách đơn giản để dữ liệu ngày cũ tự hết hạn bằng TTL, không cần xoá tay.
- **Giữ key ngắn vừa đủ.** Key được lưu trong RAM cho mỗi bản ghi; hàng triệu key dài tốn bộ nhớ thật.

### Database số (0–15)

Redis có 16 database đánh số 0–15 (lệnh `SELECT 1`). Chúng chỉ chia ngăn không gian key, **không cô lập tài nguyên** (chung RAM, chung một luồng). Thực tế người ta hiếm dùng; Redis Cluster chỉ hỗ trợ database 0. Dự án dùng database mặc định.

### Cách duyệt key: `KEYS` và `SCAN`

| Lệnh | Cách hoạt động | Dùng ở production? |
| --- | --- | --- |
| `KEYS pattern` | Quét toàn bộ key trong một lệnh, O(N), **chặn server** | Không |
| `SCAN cursor MATCH pattern COUNT n` | Quét từng đợt nhỏ, trả cursor để gọi tiếp | Có |

```
127.0.0.1:6379> SCAN 0 MATCH pv:* COUNT 100
1) "0"
2) 1) "pv:2026-12-01"
```

Khi cursor trả về `"0"` nghĩa là đã quét hết. Lưu ý `SCAN` có thể trả trùng một key hai lần; code phải chịu được điều đó.

---

## 3. Atomic và race condition (khái niệm quan trọng nhất)

### Atomic là gì

**Atomic (nguyên tử)** nghĩa là một thao tác **hoặc chạy trọn vẹn, hoặc không chạy**, và **không ai thấy trạng thái dở dang** của nó. Với Redis: mỗi lệnh đơn là atomic, vì chỉ có một luồng thực thi nên không có hai lệnh nào chạy chồng lên nhau.

### Race condition là gì

**Race condition (tranh chấp)** xảy ra khi kết quả phụ thuộc vào thứ tự xen kẽ của nhiều tiến trình. Ví dụ kinh điển là đếm bằng "đọc rồi ghi":

```
GET pv        -> 100
(tính 100 + 1 = 101 ở phía client)
SET pv 101
```

Hai API instance cùng làm việc này:

```mermaid
sequenceDiagram
    participant A as API instance A
    participant R as Redis
    participant B as API instance B
    A->>R: GET pv
    R-->>A: 100
    B->>R: GET pv
    R-->>B: 100
    A->>R: SET pv 101
    B->>R: SET pv 101
    Note over R: Cả hai cộng 1 nhưng kết quả chỉ tăng 1. Mất một lượt xem.
```

Mất dữ liệu mà không có lỗi nào được báo. Đây là lỗi **rất khó thấy** vì chạy ít request thì không bao giờ xảy ra.

### Lời giải: để Redis làm phép tăng

```
127.0.0.1:6379> INCR pv
(integer) 1
127.0.0.1:6379> INCR pv
(integer) 2
```

`INCR` đọc, cộng 1, ghi trong **một lệnh atomic** ngay trên server. Hai instance cùng gọi `INCR` thì Redis xếp lần lượt, kết quả luôn đúng.

```mermaid
sequenceDiagram
    participant A as API instance A
    participant R as Redis
    participant B as API instance B
    A->>R: INCR pv
    B->>R: INCR pv
    R-->>A: 101
    R-->>B: 102
    Note over R: Redis xếp tuần tự, không bao giờ mất lượt nào.
```

> **Quy tắc vàng:** nếu thao tác cần "đọc rồi sửa rồi ghi", hãy tìm một lệnh Redis làm cả ba bước (`INCR`, `SADD`, `ZINCRBY`, `HINCRBY`, `SET NX`...). Nếu không có lệnh nào như vậy, dùng `MULTI/EXEC` hoặc Lua script (chương 6).

### Atomic không có nghĩa là mọi thứ đều an toàn

Hai lệnh atomic **liền nhau** vẫn không atomic **cùng nhau**. Ví dụ rất hay gặp:

```
INCR pv:2026-12-01        # atomic
EXPIRE pv:2026-12-01 172800   # atomic
```

Nếu ứng dụng sập giữa hai lệnh, key `pv:...` tồn tại **vĩnh viễn không có TTL**. Đây là lỗi thật có thể xảy ra trong dự án (Task 1). Cách xử lý: dùng Lua script (chương 6) hoặc `EXPIRE key seconds NX` (Redis 7.0+: chỉ đặt TTL nếu key chưa có TTL), gửi chung trong một batch hoặc transaction.

### Idempotent là gì (hay đi kèm atomic)

**Idempotent** nghĩa là làm một thao tác nhiều lần cho kết quả giống làm một lần. `SADD visitors visitor-1` gọi 10 lần vẫn chỉ có một phần tử: idempotent. `INCR pv` gọi 10 lần tăng 10: **không** idempotent. Dự án cần biết thao tác nào thuộc loại nào, vì flush sang PostgreSQL phải idempotent (ghi đè giá trị tuyệt đối thay vì cộng dồn).

---

## 4. Các kiểu dữ liệu và khi nào dùng kiểu nào

```mermaid
flowchart TD
    S{Dữ liệu của ông là gì?}
    S -->|Một số hoặc một chuỗi đơn| STR[String]
    S -->|Tập phần tử không trùng, cần kiểm tra có/không| SET[Set]
    S -->|Phần tử có điểm số, cần xếp hạng hoặc lọc theo điểm| ZS[Sorted Set]
    S -->|Một đối tượng có nhiều trường| H[Hash]
    S -->|Danh sách có thứ tự, thêm đầu hoặc cuối| L[List]
    S -->|Chuỗi sự kiện, nhiều bên đọc, cần xác nhận| ST[Stream]
    S -->|Chỉ cần đếm số lượng duy nhất xấp xỉ| HLL[HyperLogLog]
    S -->|Cờ có/không cho rất nhiều id số| BM[Bitmap]
```

### 4.1. String

Kiểu cơ bản nhất. Value là chuỗi byte (tối đa 512 MB), nhưng nếu nội dung là số nguyên thì Redis cho phép cộng trừ trực tiếp.

| Lệnh | Tác dụng | Độ phức tạp |
| --- | --- | --- |
| `SET key value` | Ghi | O(1) |
| `GET key` | Đọc | O(1) |
| `INCR key` / `INCRBY key n` | Cộng số nguyên atomic | O(1) |
| `SET key value NX EX 60` | Ghi nếu chưa có, hết hạn sau 60 giây | O(1) |
| `MGET k1 k2 ...` | Đọc nhiều key một lần | O(N) |

```
127.0.0.1:6379> INCR pv:2026-12-01
(integer) 1
127.0.0.1:6379> INCRBY pv:2026-12-01 10
(integer) 11
127.0.0.1:6379> GET pv:2026-12-01
"11"
127.0.0.1:6379> SET pv:2026-12-01 abc
OK
127.0.0.1:6379> INCR pv:2026-12-01
(error) ERR value is not an integer or out of range
```

**Chú ý:** `INCR` trên key chưa tồn tại coi giá trị là 0 rồi tăng lên 1. `INCR` giữ nguyên TTL của key; còn `SET` **xoá TTL** (trừ khi thêm `KEEPTTL`).

**Trong dự án:** `pv:{date}` đếm tổng lượt xem.

### 4.2. Set

Tập hợp các chuỗi **không trùng**, **không có thứ tự**.

| Lệnh | Tác dụng | Độ phức tạp |
| --- | --- | --- |
| `SADD key m1 m2` | Thêm; trả số phần tử **mới** thêm | O(1) mỗi phần tử |
| `SISMEMBER key m` | Có trong set không | O(1) |
| `SCARD key` | Đếm số phần tử | O(1) |
| `SMEMBERS key` | Lấy tất cả | O(N), nguy hiểm khi set lớn |
| `SREM key m` | Xoá | O(1) |
| `SUNION`, `SINTER`, `SDIFF` | Hợp, giao, hiệu | tuỳ kích thước |

```
127.0.0.1:6379> SADD visitors:2026-12-01 visitor-1
(integer) 1
127.0.0.1:6379> SADD visitors:2026-12-01 visitor-1
(integer) 0
127.0.0.1:6379> SADD visitors:2026-12-01 visitor-2
(integer) 1
127.0.0.1:6379> SCARD visitors:2026-12-01
(integer) 2
```

Số trả về của `SADD` (1 hoặc 0) cho biết "visitor này **mới** hay **đã có**". Đây là cách dự án biết một lượt truy cập có phải visitor mới hay không mà không cần lệnh kiểm tra riêng, tránh race condition giữa "kiểm tra" và "thêm".

**Chi phí:** set lưu **từng phần tử một**, nên bộ nhớ tăng theo số visitor. Hàng triệu visitor mỗi ngày sẽ tốn nhiều RAM. Phương án thay thế tiết kiệm hơn là HyperLogLog (4.7).

**Trong dự án:** `visitors:{date}` đếm visitor duy nhất.

### 4.3. Sorted Set (ZSET)

Giống Set (phần tử không trùng) nhưng mỗi phần tử có thêm một **score** (số thực), và Redis **luôn giữ các phần tử xếp theo score**. Đây là kiểu dữ liệu mạnh nhất của Redis và là trung tâm của dự án.

| Lệnh | Tác dụng | Độ phức tạp |
| --- | --- | --- |
| `ZADD key score member` | Thêm hoặc **cập nhật** score | O(log N) |
| `ZINCRBY key delta member` | Cộng delta vào score (tạo mới nếu chưa có) | O(log N) |
| `ZRANGE key 0 9 REV WITHSCORES` | Lấy top theo rank giảm dần (Redis 6.2+) | O(log N + M) |
| `ZREVRANGE key 0 9 WITHSCORES` | Như trên, lệnh cũ (đã deprecated nhưng vẫn chạy) | O(log N + M) |
| `ZRANGEBYSCORE key min max` | Lấy theo khoảng score | O(log N + M) |
| `ZREMRANGEBYSCORE key min max` | Xoá theo khoảng score | O(log N + M) |
| `ZCARD key` | Đếm số phần tử | O(1) |
| `ZSCORE key member` | Đọc score | O(1) |
| `ZRANK` / `ZREVRANK` | Thứ hạng | O(log N) |

(`N` là số phần tử trong set, `M` là số phần tử trả về hoặc bị xoá.)

**Hai cách dùng, hai ý nghĩa của score** (đây là điểm cốt lõi của dự án):

**Cách 1: score là bộ đếm → bảng xếp hạng.**

```
127.0.0.1:6379> ZINCRBY top-pages:2026-12-01 1 /products/redis
"1"
127.0.0.1:6379> ZINCRBY top-pages:2026-12-01 1 /products/redis
"2"
127.0.0.1:6379> ZINCRBY top-pages:2026-12-01 1 /
"1"
127.0.0.1:6379> ZRANGE top-pages:2026-12-01 0 9 REV WITHSCORES
1) "/products/redis"
2) "2"
3) "/"
4) "1"
```

**Cách 2: score là thời gian → "hoạt động gần nhất", dùng cho online.**

```
127.0.0.1:6379> ZADD online 1796112000 visitor-1
(integer) 1
127.0.0.1:6379> ZADD online 1796112010 visitor-2
(integer) 1
127.0.0.1:6379> ZADD online 1796112030 visitor-1
(integer) 0
```

Dòng cuối: `visitor-1` đã có nên `ZADD` chỉ **cập nhật score** (trả 0 = không có phần tử mới). Đó chính là một heartbeat.

Giả sử bây giờ là `1796112070`. Muốn biết ai online trong 60 giây gần nhất, loại những ai có score cũ hơn `now - 60 = 1796112010`:

```
127.0.0.1:6379> ZREMRANGEBYSCORE online -inf (1796112010
(integer) 0
127.0.0.1:6379> ZCARD online
(integer) 2
```

Dấu `(` trước số nghĩa là **loại trừ chính giá trị đó** (khoảng mở): xoá score **nhỏ hơn** `1796112010`, giữ lại score **bằng** nó. `-inf` là âm vô cực. Thiếu dấu `(` sẽ xoá nhầm cả mốc biên.

```mermaid
flowchart LR
    subgraph online["Sorted Set online, xếp theo score tăng dần"]
        A["visitor-3<br/>score 1796112000"]
        B["visitor-2<br/>score 1796112010"]
        C["visitor-1<br/>score 1796112030"]
    end
    CUT["Mốc cắt: now - 60<br/>= 1796112010"]
    A -.->|score nhỏ hơn mốc: bị xoá| X[Offline]
    B -->|score bằng mốc: giữ lại| K1[Online]
    C -->|score lớn hơn mốc: giữ lại| K2[Online]
```

**Vì sao nhanh:** Redis cài sorted set bằng **skip list** kết hợp **hash table**. Hash table cho `ZSCORE` O(1); skip list là danh sách liên kết nhiều tầng cho phép "nhảy" nên tìm, chèn, xoá theo thứ tự đều O(log N). Với tập nhỏ, Redis dùng một dạng nén gọi là listpack để tiết kiệm bộ nhớ.

**Trong dự án:** `top-pages:{date}` (cách 1) và `online` (cách 2).

### 4.4. Hash

Một key chứa **nhiều cặp trường-giá trị**, giống một đối tượng nhỏ.

| Lệnh | Tác dụng | Độ phức tạp |
| --- | --- | --- |
| `HSET key f1 v1 f2 v2` | Ghi nhiều trường | O(số trường) |
| `HGET key f` / `HGETALL key` | Đọc | O(1) / O(N) |
| `HINCRBY key f n` | Cộng số nguyên vào một trường | O(1) |
| `HDEL key f` | Xoá trường | O(1) |

```
127.0.0.1:6379> HSET visitor:visitor-1 firstSeen 1796100000 lastPath /products/redis
(integer) 2
127.0.0.1:6379> HINCRBY visitor:visitor-1 views 1
(integer) 1
127.0.0.1:6379> HGETALL visitor:visitor-1
1) "firstSeen"
2) "1796100000"
3) "lastPath"
4) "/products/redis"
5) "views"
6) "1"
```

Hash tiết kiệm bộ nhớ hơn so với lưu mỗi trường thành một key riêng. Hạn chế: **không đặt TTL riêng cho từng trường**, chỉ đặt TTL cho cả key (Redis 7.4 trở lên có TTL theo trường, nhưng đừng dựa vào nó khi chưa kiểm tra phiên bản đang chạy).

**Trong dự án:** chưa bắt buộc (bảng `Visitor` đã bị loại), nhưng là kiểu đáng thử ở Phase mở rộng để lưu thông tin visitor.

### 4.5. List

Danh sách có thứ tự, thêm/lấy ở **hai đầu** O(1).

| Lệnh | Tác dụng |
| --- | --- |
| `LPUSH` / `RPUSH key v` | Thêm đầu / cuối |
| `LPOP` / `RPOP key` | Lấy đầu / cuối |
| `BLPOP key timeout` | Lấy và **chờ** nếu rỗng (blocking) |
| `LRANGE key 0 -1` | Xem một đoạn, O(N) |

Dùng làm hàng đợi đơn giản (push một đầu, pop đầu kia). Nhược điểm: lấy ra là mất, nếu worker sập giữa chừng thì job biến mất. Nhu cầu nghiêm túc hơn nên dùng Stream (chương 8).

### 4.6. Stream

Nhật ký sự kiện chỉ ghi thêm (append-only), mỗi sự kiện có ID tăng dần. Hỗ trợ **consumer group** và **xác nhận (`XACK`)**. Giải thích kỹ ở chương 8.

### 4.7. HyperLogLog

Cấu trúc **xác suất** để đếm số phần tử **duy nhất xấp xỉ** với bộ nhớ cố định (tối đa khoảng 12 KB mỗi key), bất kể có bao nhiêu phần tử, sai số chuẩn khoảng 0,81%.

```
127.0.0.1:6379> PFADD uv:2026-12-01 visitor-1 visitor-2 visitor-1
(integer) 1
127.0.0.1:6379> PFCOUNT uv:2026-12-01
(integer) 2
```

Đánh đổi: **không lấy lại được danh sách** phần tử, **không kiểm tra** một phần tử có tồn tại, và con số chỉ gần đúng. Nếu cần "visitor-1 đã đến chưa" thì dùng Set; nếu chỉ cần "khoảng bao nhiêu người" với hàng chục triệu visitor thì HyperLogLog tiết kiệm bộ nhớ rất nhiều.

### 4.8. Bitmap

Thực chất là String được xem như dãy bit. `SETBIT key offset 1` đặt bit thứ `offset`, `BITCOUNT key` đếm số bit 1. Hợp với dữ liệu "id số nguyên liên tục, có/không" (ví dụ user id 1..10 triệu đã đăng nhập hôm nay) cực kỳ tiết kiệm. Visitor id của dự án là chuỗi nên không áp dụng trực tiếp.

### Bảng chọn nhanh

| Câu hỏi nghiệp vụ | Kiểu | Vì sao |
| --- | --- | --- |
| Có bao nhiêu lượt xem? | String + `INCR` | Một con số, cộng atomic |
| Có bao nhiêu visitor duy nhất? | Set (chính xác) hoặc HyperLogLog (xấp xỉ) | Loại trùng tự động |
| Ai đang online? | Sorted Set, score = thời gian | Loại theo khoảng thời gian bằng một lệnh |
| Trang nào xem nhiều nhất? | Sorted Set, score = lượt xem | Redis tự giữ xếp hạng |
| Thông tin chi tiết một visitor? | Hash | Nhiều trường trong một key |

---

## 5. TTL và hết hạn key

**TTL (Time To Live)** là thời gian sống còn lại của key. Hết giờ, Redis tự xoá key. Đây là công cụ dọn rác miễn phí và là nền tảng của cache, session, và dữ liệu "tạm".

| Lệnh | Tác dụng |
| --- | --- |
| `EXPIRE key seconds` | Đặt TTL theo giây |
| `PEXPIRE key ms` | Đặt TTL theo mili giây |
| `EXPIREAT key unix-seconds` | Đặt thời điểm hết hạn tuyệt đối |
| `TTL key` | Xem còn bao nhiêu giây: `-1` = không có TTL, `-2` = key không tồn tại |
| `PERSIST key` | Bỏ TTL |
| `SET key v EX 60` | Ghi và đặt TTL trong **một** lệnh atomic |

```
127.0.0.1:6379> SET temp hello EX 30
OK
127.0.0.1:6379> TTL temp
(integer) 28
127.0.0.1:6379> TTL pv:chua-co
(integer) -2
127.0.0.1:6379> SET khong-ttl 1
OK
127.0.0.1:6379> TTL khong-ttl
(integer) -1
```

### Redis xoá key hết hạn như thế nào

Redis không dùng một bộ đếm giờ riêng cho mỗi key. Nó kết hợp hai cách:

1. **Xoá khi truy cập (lazy):** khi một lệnh chạm vào key đã hết hạn, Redis xoá nó và trả "không tồn tại".
2. **Xoá định kỳ (active):** nhiều lần mỗi giây, Redis lấy mẫu ngẫu nhiên một số key có TTL, xoá những key đã hết hạn.

```mermaid
flowchart TD
    A[Một lệnh truy cập key] --> B{Key đã quá hạn?}
    B -->|Có| C[Xoá key, coi như không tồn tại]
    B -->|Không| D[Thực thi lệnh bình thường]
    E["Chu kỳ nền, vài lần mỗi giây"] --> F[Lấy mẫu ngẫu nhiên key có TTL]
    F --> G{Key nào đã quá hạn?}
    G -->|Có| H[Xoá]
    G -->|Không| I[Bỏ qua]
```

Hệ quả: một key đã hết hạn có thể **còn chiếm RAM một lúc** cho đến khi bị truy cập hoặc bị lấy mẫu. Nhưng bạn **không bao giờ đọc được** dữ liệu của key đã quá hạn.

### Những cái bẫy TTL phải nhớ

| Bẫy | Chi tiết |
| --- | --- |
| `SET` xoá TTL | `SET key v` ghi đè và **bỏ TTL cũ**. Muốn giữ phải thêm `KEEPTTL` (Redis 6.0+). `INCR`, `ZINCRBY`, `SADD` thì **giữ** TTL |
| TTL áp dụng cho cả key | Không đặt được TTL cho **một phần tử** của Set hoặc Sorted Set. Vì vậy dự án mô phỏng "hết hạn" cho `online` bằng **score = thời gian** rồi tự dọn bằng `ZREMRANGEBYSCORE` |
| Tạo key rồi mới đặt TTL | Giữa hai bước, ứng dụng sập thì key sống vĩnh viễn (chương 3) |
| Xoá key thì mất TTL | `DEL` rồi tạo lại là key mới, TTL không còn |
| Hết hạn hàng loạt | Nhiều key cùng hết một giây có thể gây tải đột biến; thêm độ lệch ngẫu nhiên vào TTL của cache để tránh |

**Trong dự án:** các key của ngày (`pv`, `visitors`, `top-pages`) có TTL 2 ngày. Lý do chọn 2 ngày (không phải 1): worker flush vẫn cần đọc được dữ liệu "hôm qua" ngay sau nửa đêm để flush lần cuối.

---

## 6. Pipeline, transaction và Lua script

Ba công cụ này hay bị nhầm lẫn. Hiểu sự khác nhau là một trong những phần quan trọng nhất của dự án.

### 6.1. Vấn đề: độ trễ mạng (RTT)

**RTT (Round-Trip Time)** là thời gian một gói tin đi từ client tới Redis và quay về. Redis xử lý một lệnh rất nhanh, nhưng mỗi lần gửi-nhận qua mạng tốn RTT. Ghi một lượt xem cần 4 lệnh (`INCR`, `SADD`, `ZADD`, `ZINCRBY`). Gửi từng lệnh một chờ trả lời mới gửi tiếp tốn **4 RTT**; con số này thường lớn hơn nhiều so với thời gian Redis thật sự xử lý.

### 6.2. Pipeline: gửi nhiều lệnh một lượt

**Pipeline** là gửi một loạt lệnh liên tiếp không chờ kết quả từng lệnh, rồi đọc tất cả kết quả sau. Chỉ tốn **1 RTT**.

```mermaid
sequenceDiagram
    participant C as Client
    participant R as Redis
    Note over C,R: Không pipeline: 4 lần đi về
    C->>R: INCR pv
    R-->>C: 1
    C->>R: SADD visitors v1
    R-->>C: 1
    C->>R: ZADD online t v1
    R-->>C: 1
    C->>R: ZINCRBY top 1 /a
    R-->>C: 1
    Note over C,R: Có pipeline: 1 lần đi về
    C->>R: INCR pv, SADD, ZADD, ZINCRBY
    R-->>C: 1, 1, 1, 1
```

**Pipeline KHÔNG atomic.** Các lệnh của client khác có thể xen vào giữa các lệnh của pipeline. Nếu một lệnh lỗi, các lệnh còn lại vẫn chạy. Pipeline chỉ là tối ưu mạng.

### 6.3. Transaction: `MULTI` / `EXEC`

**Transaction** gom lệnh vào một khối: sau `MULTI`, các lệnh được xếp hàng; `EXEC` chạy cả khối **liền nhau, không ai xen vào**.

```
127.0.0.1:6379> MULTI
OK
127.0.0.1:6379> INCR pv
QUEUED
127.0.0.1:6379> SADD visitors v1
QUEUED
127.0.0.1:6379> EXEC
1) (integer) 1
2) (integer) 1
```

Những điều dễ hiểu sai:
- **Không có rollback như SQL.** Nếu lệnh thứ 2 lỗi lúc chạy (ví dụ `INCR` trên chuỗi chữ), lệnh thứ 1 và 3 **vẫn đã chạy**. Redis chỉ đảm bảo "không xen kẽ", không đảm bảo "tất cả hoặc không gì".
- Lỗi cú pháp lúc xếp hàng thì `EXEC` từ chối cả khối.
- Bên trong khối **không đọc được kết quả để quyết định lệnh tiếp theo** (vì mọi thứ chạy lúc `EXEC`). Muốn "nếu A thì làm B" phải dùng `WATCH` hoặc Lua.

**`WATCH`** là khóa lạc quan: `WATCH key` rồi `MULTI ... EXEC`; nếu key bị client khác sửa trước khi `EXEC` thì cả khối bị huỷ (trả `nil`) và client phải thử lại.

### 6.4. Lua script: logic có điều kiện, atomic

**Lua script** cho phép gửi một đoạn mã nhỏ lên Redis chạy **ngay trên server**, từ đầu đến cuối **không bị xen vào**, và có thể có `if`, vòng lặp, đọc kết quả giữa chừng.

Ví dụ giải đúng bài toán `INCR` + `EXPIRE` ở chương 3, atomic và không bao giờ để lại key không TTL:

```lua
-- KEYS[1] = tên key, ARGV[1] = TTL tính bằng giây
local value = redis.call('INCR', KEYS[1])
if value == 1 then
  redis.call('EXPIRE', KEYS[1], ARGV[1])
end
return value
```

```
127.0.0.1:6379> EVAL "local v = redis.call('INCR', KEYS[1]) if v == 1 then redis.call('EXPIRE', KEYS[1], ARGV[1]) end return v" 1 pv:2026-12-01 172800
(integer) 1
```

Quy tắc khi viết Lua:
- Truyền tên key qua `KEYS`, giá trị qua `ARGV`. Không "ghép chuỗi" tên key trong script (cần thiết cho Redis Cluster biết key nằm ở đâu).
- Script chạy **chặn cả server**. Giữ script **ngắn và nhanh**, không có vòng lặp lớn.
- Redis lưu script đã biên dịch; lần sau gọi bằng mã băm (`EVALSHA`) để khỏi gửi lại nội dung.

### 6.5. So sánh

| | Pipeline | `MULTI`/`EXEC` | Lua script |
| --- | --- | --- | --- |
| Giảm RTT | Có | Có | Có |
| Không bị xen lệnh | Không | Có | Có |
| Rollback khi lỗi | Không | Không | Không |
| Dùng kết quả giữa chừng để quyết định | Không | Không (trừ `WATCH`) | Có |
| Độ phức tạp | Thấp nhất | Thấp | Cao nhất |

**Chọn thế nào:** chỉ cần nhanh → pipeline. Cần không bị xen và lệnh độc lập → `MULTI/EXEC`. Cần logic điều kiện → Lua.

**Trong dự án:** ghi lượt xem dùng **pipeline/batch** (Task 1). Phần `INCR`+`EXPIRE` an toàn nên dùng **Lua** hoặc `EXPIRE ... NX`. Đây là chỗ nên tự tay thử cả hai cách rồi so sánh.

---

## 7. Dùng Redis trong .NET với StackExchange.Redis

### 7.1. Kết nối: một `ConnectionMultiplexer` cho cả ứng dụng

`ConnectionMultiplexer` là đối tượng quản lý kết nối. Nó **an toàn đa luồng** và **được thiết kế để dùng chung**: tạo **một** lần, dùng suốt vòng đời ứng dụng (đăng ký singleton trong DI). **Không** tạo mới cho mỗi request, vì tạo kết nối rất tốn.

```csharp
// Program.cs
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    ConnectionMultiplexer.Connect("localhost:6379,abortConnect=false"));
```

`abortConnect=false` cho phép ứng dụng khởi động ngay cả khi Redis chưa sẵn sàng và tự kết nối lại sau, thay vì sập ngay lúc khởi động.

`IDatabase` lấy từ `mux.GetDatabase()` là đối tượng **nhẹ**, có thể lấy lại bao nhiêu lần cũng được.

### 7.2. Ánh xạ lệnh sang C#

```csharp
IDatabase db = mux.GetDatabase();

await db.StringIncrementAsync("pv:2026-12-01");                        // INCR
bool isNew = await db.SetAddAsync("visitors:2026-12-01", "visitor-1"); // SADD (true = phần tử mới)
long uniques = await db.SetLengthAsync("visitors:2026-12-01");         // SCARD

await db.SortedSetIncrementAsync("top-pages:2026-12-01", "/products", 1);   // ZINCRBY
await db.SortedSetAddAsync("online", "visitor-1", nowUnixSeconds);          // ZADD

var top = await db.SortedSetRangeByRankWithScoresAsync(
    "top-pages:2026-12-01", 0, 9, Order.Descending);                        // top 10
foreach (var e in top) Console.WriteLine($"{e.Element} {e.Score}");

// Xoá score < cutoff (khoảng mở ở phía stop, tương đương "(cutoff")
await db.SortedSetRemoveRangeByScoreAsync(
    "online", double.NegativeInfinity, cutoff, Exclude.Stop);
long online = await db.SortedSetLengthAsync("online");                      // ZCARD
```

### 7.3. Batch và transaction

```csharp
// Batch = pipeline: gửi gộp, KHÔNG atomic
var batch = db.CreateBatch();
var t1 = batch.StringIncrementAsync("pv:2026-12-01");
var t2 = batch.SetAddAsync("visitors:2026-12-01", "visitor-1");
var t3 = batch.SortedSetAddAsync("online", "visitor-1", nowUnixSeconds);
var t4 = batch.SortedSetIncrementAsync("top-pages:2026-12-01", "/products", 1);
batch.Execute();                       // gửi đi
await Task.WhenAll(t1, t2, t3, t4);    // rồi mới chờ kết quả

// Transaction = MULTI/EXEC: atomic theo nghĩa "không xen lệnh"
var tran = db.CreateTransaction();
_ = tran.StringIncrementAsync("pv:2026-12-01");
_ = tran.SetAddAsync("visitors:2026-12-01", "visitor-1");
bool committed = await tran.ExecuteAsync();
```

Điểm hay nhầm: với batch/transaction **không `await` từng lệnh trước khi `Execute()`**, vì lệnh chưa được gửi đi thì `await` sẽ chờ mãi (treo).

### 7.4. Lua trong C#

```csharp
var script = LuaScript.Prepare(@"
    local v = redis.call('INCR', @key)
    if v == 1 then redis.call('EXPIRE', @key, @ttl) end
    return v");
long value = (long)await db.ScriptEvaluateAsync(
    script, new { key = (RedisKey)"pv:2026-12-01", ttl = 172800 });
```

### 7.5. Những điều cần biết về thư viện

| Chủ đề | Nội dung |
| --- | --- |
| Tự động pipeline | Khi nhiều luồng cùng gọi async trên một multiplexer, thư viện tự gộp lệnh gửi đi. Đó là lý do một multiplexer đủ cho cả ứng dụng |
| Timeout | Mặc định vài giây; một lệnh chậm (hoặc server bị chặn) làm các lệnh phía sau cùng timeout |
| `KEYS` | Thư viện có `server.Keys(...)` dùng `SCAN`; không tự gọi `KEYS *` trên production |
| Kiểu giá trị | `RedisValue` tự chuyển qua lại với `string`, `long`, `byte[]` |
| Fire-and-forget | `CommandFlags.FireAndForget` bỏ qua kết quả để nhanh hơn; chỉ dùng cho thao tác chấp nhận mất |
| Mất kết nối | Thư viện tự kết nối lại; lệnh gửi trong lúc mất kết nối sẽ ném `RedisConnectionException`. Dự án ánh xạ lỗi này thành HTTP 503 `RedisUnavailable` |

---

## 8. Pub/Sub và Streams

### 8.1. Pub/Sub

**Publish/Subscribe:** người gửi (`PUBLISH channel msg`) đẩy tin vào một **kênh**; tất cả client đang **subscribe** kênh đó nhận được ngay.

```
# Terminal A
127.0.0.1:6379> SUBSCRIBE news
# Terminal B
127.0.0.1:6379> PUBLISH news "xin chao"
(integer) 1
```

Giá trị trả về là số subscriber đã nhận. Đặc tính **phải nhớ**:

- **Fire-and-forget, không lưu trữ.** Ai không đang subscribe ở thời điểm publish thì **mất tin vĩnh viễn**.
- **At-most-once:** mỗi tin gửi nhiều nhất một lần, không có xác nhận hay gửi lại.
- Subscriber chậm có thể bị Redis ngắt kết nối nếu bộ đệm đầu ra đầy.

Hợp với: thông báo "có thay đổi, hãy làm mới" (chấp nhận mất tin), đồng bộ cache giữa các instance. **Không** hợp với: việc quan trọng không được mất.

**Trong dự án:** SignalR Redis backplane (package `Microsoft.AspNetCore.SignalR.StackExchangeRedis`) dùng chính Pub/Sub. Khi chạy 2 API instance, client A kết nối instance 1 và client B kết nối instance 2; muốn tin gửi từ instance 1 tới được client B, instance 1 publish lên Redis, instance 2 nhận và đẩy cho client B.

```mermaid
flowchart LR
    CA[Client A] <--> I1[API instance 1]
    CB[Client B] <--> I2[API instance 2]
    I1 -->|PUBLISH| R[(Redis Pub/Sub)]
    R -->|tin nhắn| I1
    R -->|tin nhắn| I2
```

### 8.2. Streams

**Stream** là một nhật ký sự kiện **được lưu**, mỗi bản ghi có ID dạng `thời-gian-số-thứ-tự`.

```
127.0.0.1:6379> XADD pageviews * visitor v1 path /home
"1796112000000-0"
127.0.0.1:6379> XRANGE pageviews - +
1) 1) "1796112000000-0"
   2) 1) "visitor"
      2) "v1"
      3) "path"
      4) "/home"
```

Khác Pub/Sub: tin **được giữ lại**, đọc lại được, nhiều **consumer group** chia nhau xử lý, và consumer phải **`XACK`** để xác nhận đã xong; tin chưa xác nhận có thể được giao lại. Đây là cách làm hàng đợi bền hơn List.

| | Pub/Sub | List làm queue | Stream |
| --- | --- | --- | --- |
| Lưu tin | Không | Có (đến khi lấy ra) | Có (đến khi bị cắt) |
| Nhiều người nhận cùng một tin | Có | Không | Có (nhiều group) |
| Xác nhận, gửi lại | Không | Không | Có |
| Đọc lại lịch sử | Không | Không | Có |

Dự án hiện **không dùng Stream**. Nếu muốn mở rộng (ghi mọi lượt xem thành sự kiện rồi worker xử lý), đây là công cụ phù hợp.

---

## 9. Persistence: dữ liệu có mất khi Redis restart không

Dữ liệu Redis nằm trong RAM. RAM mất điện là mất. **Persistence** là cơ chế ghi dữ liệu ra đĩa để khôi phục sau khi khởi động lại. Có hai cơ chế, dùng riêng hoặc cùng nhau.

### 9.1. RDB (snapshot)

Định kỳ Redis **chụp toàn bộ dữ liệu** ra một file nhị phân (`dump.rdb`). Cách làm: Redis `fork` ra một tiến trình con; tiến trình con ghi file từ "ảnh chụp" bộ nhớ tại thời điểm fork (nhờ cơ chế copy-on-write của hệ điều hành), tiến trình cha tiếp tục phục vụ client.

Cấu hình mặc định kiểu "chụp nếu có ít nhất N thay đổi trong T giây", ví dụ `save 3600 1 300 100 60 10000`.

- **Ưu:** file gọn, khôi phục nhanh, ít ảnh hưởng hiệu năng.
- **Nhược:** **mất dữ liệu kể từ lần chụp cuối**. Nếu chụp mỗi 5 phút và sập ở phút thứ 4, mất 4 phút dữ liệu.

### 9.2. AOF (Append Only File)

Redis **ghi nối tiếp mọi lệnh ghi** vào một file log. Khi khởi động lại, nó chạy lại các lệnh đó để dựng lại dữ liệu. Mức an toàn quyết định bởi `appendfsync`:

| `appendfsync` | Ý nghĩa | Mất tối đa khi sập | Tốc độ |
| --- | --- | --- | --- |
| `always` | Ghi đĩa sau **mỗi lệnh** | Gần như không | Chậm nhất |
| `everysec` | Ghi đĩa mỗi giây | Khoảng 1 giây | Cân bằng, thường dùng |
| `no` | Để hệ điều hành tự quyết | Có thể nhiều giây | Nhanh nhất |

File AOF phình dần, nên Redis có **AOF rewrite**: tạo file mới gọn hơn mô tả cùng trạng thái hiện tại, rồi thay thế file cũ.

### 9.3. So sánh và lựa chọn

| | RDB | AOF | Cả hai |
| --- | --- | --- | --- |
| Mất dữ liệu tối đa | Từ lần chụp cuối | Khoảng 1 giây (`everysec`) | Dùng AOF để khôi phục |
| Kích thước file | Nhỏ | Lớn hơn | Cả hai |
| Tốc độ khôi phục | Nhanh | Chậm hơn | Tuỳ |
| Phù hợp | Backup, chấp nhận mất vài phút | Cần mất ít dữ liệu | Production nghiêm túc |

Mặc định image Docker `redis:7` bật RDB theo các quy tắc `save` mặc định và **tắt AOF**. Bật AOF: `redis-server --appendonly yes`.

```mermaid
flowchart TD
    W[Lệnh ghi từ client] --> M[(Bộ nhớ RAM)]
    M -->|snapshot định kỳ, fork| RDB[dump.rdb]
    W -->|ghi nối tiếp mỗi lệnh| AOF[appendonly.aof]
    AOF -->|fsync theo appendfsync| D[Đĩa]
    RDB --> D
```

### 9.4. Áp dụng vào dự án (nền tảng cho Phase 5)

Thiết kế của dự án đã chấp nhận Redis có thể mất dữ liệu: số liệu quan trọng được **flush sang PostgreSQL mỗi 5 phút**, nên Redis sập chỉ mất tối đa khoảng 5 phút dữ liệu chưa flush. Bài thực hành Phase 5: chạy Redis với RDB, AOF `everysec`, và không persistence; ghi dữ liệu, `docker restart`, rồi so sánh phần dữ liệu còn lại.

---

## 10. Bộ nhớ và eviction

RAM có hạn. Hai câu hỏi: **dữ liệu của ông tốn bao nhiêu RAM**, và **khi đầy RAM thì Redis làm gì**.

### 10.1. `maxmemory` và eviction

`maxmemory` đặt trần bộ nhớ. Mặc định là 0 (không giới hạn, đến khi hệ điều hành hết RAM). Khi chạm trần, chính sách `maxmemory-policy` quyết định:

| Policy | Hành vi |
| --- | --- |
| `noeviction` (mặc định) | Không xoá gì; **từ chối lệnh ghi** với lỗi `OOM` |
| `allkeys-lru` | Xoá key **ít được dùng gần đây nhất** trong **mọi** key |
| `allkeys-lfu` | Xoá key **ít được dùng thường xuyên nhất** trong mọi key |
| `volatile-lru` / `volatile-lfu` | Như trên nhưng **chỉ** trong các key **có TTL** |
| `volatile-ttl` | Xoá key sắp hết hạn nhất |
| `allkeys-random` / `volatile-random` | Xoá ngẫu nhiên |

(LRU = Least Recently Used; LFU = Least Frequently Used.)

**Chọn gì:** dùng Redis làm **cache** → `allkeys-lru`. Dùng Redis làm **kho dữ liệu thật** (như bộ đếm của dự án) → `noeviction`, vì để Redis tự xoá bộ đếm là mất dữ liệu âm thầm; thà báo lỗi để biết mà xử lý.

### 10.2. Dữ liệu tốn bao nhiêu RAM

- Mỗi key có chi phí cố định (tên key, metadata), nên **hàng triệu key nhỏ** tốn hơn một key chứa hàng triệu phần tử.
- Redis dùng **encoding nén** cho tập nhỏ (ví dụ `listpack`, `intset`) và tự chuyển sang dạng đầy đủ (`hashtable`, `skiplist`) khi vượt ngưỡng. Xem bằng `OBJECT ENCODING key`.
- Set `visitors:{date}` lớn dần theo số visitor. Đo thật bằng `MEMORY USAGE key`; đừng đoán.

```
127.0.0.1:6379> MEMORY USAGE visitors:2026-12-01
(integer) 1024
127.0.0.1:6379> OBJECT ENCODING visitors:2026-12-01
"listpack"
```

### 10.3. Big key và hot key

- **Big key:** một key chứa quá nhiều phần tử hoặc value quá lớn. Mọi thao tác trên nó (xoá, đọc toàn bộ) chặn server. Giải pháp: chia nhỏ key (theo ngày, theo giờ, theo bucket).
- **Hot key:** một key bị truy cập dồn dập (ví dụ `pv:2026-12-01` mọi request đều `INCR`). Với một Redis đơn, một key nóng vẫn ổn (O(1)), nhưng với Cluster toàn bộ tải rơi vào một node.

---

## 11. Replication, Sentinel và Cluster

Một Redis đơn lẻ là **điểm chết duy nhất** và bị giới hạn bởi một máy. Ba cơ chế giải quyết.

### 11.1. Replication (nhân bản)

Một **master** (primary) nhận ghi; một hoặc nhiều **replica** sao chép dữ liệu từ master. Replica dùng để đọc và để dự phòng.

Điều phải nhớ: replication **bất đồng bộ**. Master trả `OK` cho client **trước khi** replica kịp nhận. Nếu master sập đúng lúc đó, **lệnh ghi vừa xong có thể mất** dù client đã thấy thành công. (`WAIT` có thể chờ replica xác nhận nhưng không biến nó thành đồng bộ tuyệt đối.)

### 11.2. Sentinel (tự động chuyển dự phòng)

**Sentinel** là các tiến trình giám sát master. Khi đa số (quorum) Sentinel thấy master chết, chúng bầu một replica lên làm master mới và báo client biết địa chỉ mới. Giải quyết vấn đề **sẵn sàng cao** nhưng **không** giải quyết vấn đề dữ liệu quá lớn cho một máy.

```mermaid
flowchart TD
    S1[Sentinel 1] --- M
    S2[Sentinel 2] --- M
    S3[Sentinel 3] --- M
    M[Master] -->|sao chép bất đồng bộ| R1[Replica 1]
    M -->|sao chép bất đồng bộ| R2[Replica 2]
    S1 -.->|master chết: bầu replica lên thay| R1
```

### 11.3. Cluster (chia nhỏ dữ liệu)

**Redis Cluster** chia dữ liệu ra nhiều node. Không gian key được chia thành **16384 hash slot**; mỗi key thuộc một slot theo công thức `slot = CRC16(key) mod 16384`; mỗi node giữ một dải slot.

Hệ quả quan trọng nhất cho người viết code: **lệnh nhiều key (hoặc Lua, `MULTI`) chỉ chạy được khi tất cả key ở cùng một slot.** Muốn ép nhiều key vào cùng slot dùng **hash tag**: chỉ phần trong `{}` được băm.

```
pv:{2026-12-01}
visitors:{2026-12-01}
top-pages:{2026-12-01}
```

Ba key trên cùng slot (chỉ băm `2026-12-01`), nên một Lua script đụng cả ba chạy được trong Cluster. Dự án chạy Redis đơn nên chưa cần, nhưng đặt tên key có ý thức về điều này từ đầu là thói quen tốt.

| | Replication | Sentinel | Cluster |
| --- | --- | --- | --- |
| Giải quyết | Dự phòng, đọc nhiều | Tự động failover | Dữ liệu lớn hơn một máy, ghi nhiều |
| Có failover tự động | Không | Có | Có |
| Chia dữ liệu | Không | Không | Có |
| Ràng buộc lệnh nhiều key | Không | Không | Có (cùng slot) |

---

## 12. Các pattern hay gặp: cache, khóa phân tán, rate limit

### 12.1. Cache-aside

Cách dùng cache phổ biến nhất: ứng dụng tự quản lý.

```mermaid
flowchart TD
    A[Cần dữ liệu X] --> B{Có trong Redis?}
    B -->|Có: cache hit| C[Trả về]
    B -->|Không: cache miss| D[Đọc từ PostgreSQL]
    D --> E[Ghi vào Redis kèm TTL]
    E --> C
```

Ba sự cố kinh điển:

| Sự cố | Nguyên nhân | Cách giảm |
| --- | --- | --- |
| **Cache penetration** | Truy vấn key không bao giờ tồn tại, mọi lần đều miss rồi đập vào DB | Cache luôn cả kết quả "không có" với TTL ngắn |
| **Cache stampede** | Một key nóng hết hạn, hàng trăm request cùng miss và cùng đập vào DB | Khóa khi nạp lại (một request nạp, số khác chờ), hoặc làm mới sớm |
| **Cache avalanche** | Rất nhiều key hết hạn cùng lúc | Cộng thêm độ lệch ngẫu nhiên vào TTL |

**Trong dự án:** `GET /stats` đã đọc thẳng Redis nên không cần cache-aside. Nhưng nếu thêm endpoint đọc dữ liệu lịch sử từ PostgreSQL (`DailyStat` của các ngày trước), đây là chỗ áp dụng.

### 12.2. Khóa phân tán (distributed lock)

Khi chạy nhiều API instance, có việc chỉ **một** instance được làm tại một thời điểm (ví dụ worker flush). Khóa đơn giản bằng Redis:

```
SET lock:flush <token-ngau-nhien> NX PX 30000
```

- `NX`: chỉ đặt nếu chưa có → ai đặt được là giữ khóa.
- `PX 30000`: tự hết hạn sau 30 giây, nên instance chết giữa chừng không giữ khóa mãi.
- `<token>` ngẫu nhiên riêng cho mỗi người giữ khóa, để **chỉ chủ khóa mới được mở**.

Mở khóa phải **kiểm tra token rồi xoá, atomic** (đây là chỗ Lua cần thiết):

```lua
if redis.call('GET', KEYS[1]) == ARGV[1] then
  return redis.call('DEL', KEYS[1])
else
  return 0
end
```

Nếu chỉ `DEL` thẳng, có thể xoá nhầm khóa của người khác (khóa của mình đã hết hạn và người khác đã giữ).

Giới hạn trung thực: khóa này an toàn với **một** Redis đơn; khi dùng nhiều Redis và failover, các đảm bảo yếu đi (có tranh luận nổi tiếng về thuật toán Redlock). Với bài học này, hiểu cơ chế `NX` + TTL + token là đủ.

**Trong dự án:** `StatsFlushWorker` của thiết kế **idempotent** (ghi đè giá trị tuyệt đối), nên nếu hai instance cùng flush thì kết quả vẫn đúng, chỉ tốn công thừa. Khóa là tối ưu, không phải điều kiện đúng đắn. Đây là ví dụ đẹp về việc **thiết kế idempotent giúp tránh phải dùng khóa**.

### 12.3. Rate limit (giới hạn tốc độ)

Cửa sổ cố định: tối đa 100 request mỗi phút cho mỗi IP.

```
INCR rl:1.2.3.4:202612010800     # key theo phút
EXPIRE rl:1.2.3.4:202612010800 60   # nếu INCR trả 1
```

Nếu kết quả `INCR` > 100 thì từ chối. Lại gặp bài toán `INCR` + `EXPIRE` atomic: dùng Lua ở 6.4. Nhược điểm của cửa sổ cố định: ngay ranh giới phút có thể lọt gấp đôi giới hạn (100 request cuối phút này + 100 đầu phút sau). Dự án hiện không có rate limit (nằm ngoài phạm vi) nhưng đây là bài tập mở rộng tốt.

---

## 13. Quan sát và gỡ lỗi

### 13.1. Công cụ trong `redis-cli`

| Lệnh | Dùng để |
| --- | --- |
| `INFO` (`INFO memory`, `INFO stats`, `INFO persistence`) | Xem tình trạng server |
| `DBSIZE` | Số key |
| `TYPE key`, `TTL key`, `OBJECT ENCODING key` | Xem kiểu, TTL, cách lưu |
| `MEMORY USAGE key` | RAM của một key |
| `SLOWLOG GET 10` | 10 lệnh chậm gần nhất |
| `MONITOR` | In **mọi** lệnh server nhận. Chỉ dùng để học/gỡ lỗi, **không dùng production** (làm chậm mạnh) |
| `redis-cli --latency` | Đo độ trễ |
| `redis-cli --bigkeys` | Tìm key lớn (dùng `SCAN` bên trong) |

**`MONITOR` là cách học tốt nhất:** mở một terminal chạy `MONITOR`, gọi API của dự án, và xem đúng 4 lệnh Redis mà một lượt `POST /track/pageview` sinh ra. Nếu số lệnh khác dự kiến, code đang sai.

### 13.2. Những lệnh nguy hiểm trên production

| Lệnh | Vì sao nguy hiểm | Thay bằng |
| --- | --- | --- |
| `KEYS *` | O(N), chặn server | `SCAN` |
| `SMEMBERS` trên set lớn | Trả hàng triệu phần tử một lúc | `SSCAN` |
| `HGETALL` trên hash lớn | Như trên | `HSCAN` |
| `FLUSHALL` / `FLUSHDB` | Xoá sạch dữ liệu | Hạn chế quyền, đổi tên lệnh |
| `DEL` key rất lớn | Xoá đồng bộ, chặn | `UNLINK` (xoá ở luồng nền) |

---

## 14. Bản đồ: khái niệm nào dùng ở đâu trong dự án

| Khái niệm | Chương | Dùng ở | Task |
| --- | --- | --- | --- |
| String + `INCR` (atomic) | 3, 4.1 | Tổng lượt xem `pv:{date}` | 1 |
| Set + trả về của `SADD` | 4.2 | Visitor duy nhất `visitors:{date}` | 1 |
| Sorted Set, score = bộ đếm | 4.3 | Top trang `top-pages:{date}` | 1 |
| Sorted Set, score = thời gian | 4.3 | Online `online`, heartbeat | 2 |
| TTL, và bẫy `INCR`+`EXPIRE` | 3, 5 | Hết hạn key theo ngày | 1 |
| Pipeline / batch | 6.2, 7.3 | Gói 4 lệnh của một lượt xem | 1 |
| Lua script | 6.4 | `INCR` + `EXPIRE` atomic | 1 |
| Idempotent | 3 | Flush ghi đè giá trị tuyệt đối | 4 |
| `ConnectionMultiplexer` | 7.1 | Đăng ký singleton trong DI | 3 |
| Pub/Sub | 8.1 | SignalR backplane (nhiều instance) | 6, Phase 4 |
| Persistence RDB/AOF | 9 | Thực hành restart Redis | Phase 5 |
| Distributed lock | 12.2 | (Tuỳ chọn) khóa cho flush worker | Phase 4 |
| `MONITOR`, `SLOWLOG` | 13 | Kiểm tra lệnh thật, đo benchmark | Phase 3 |

---

## 15. Bài thực hành theo phase

Mỗi bài có **dự đoán trước, chạy sau**: ghi lại kết quả ông nghĩ sẽ thấy, rồi chạy và so sánh. Chỗ sai chính là chỗ đang hiểu nhầm.

### Phase 1: nền tảng (trước Task 1)

**Bài 1.1: chứng kiến race condition.** Viết một đoạn code nhỏ (hoặc script) dùng 1.000 tác vụ song song làm `GET` → cộng 1 → `SET`. Kết quả cuối có bằng 1.000 không? Thay bằng `INCR`, so sánh.

**Bài 1.2: ý nghĩa của giá trị trả về `SADD`.**

```
SADD visitors:test a
SADD visitors:test a
SADD visitors:test b
SCARD visitors:test
```

Dự đoán 4 con số trả về.

**Bài 1.3: khoảng mở của sorted set.**

```
ZADD online 100 a 110 b 120 c
ZREMRANGEBYSCORE online -inf (110
ZRANGE online 0 -1 WITHSCORES
```

Dự đoán còn những phần tử nào. Thử lại bỏ dấu `(`, so sánh.

**Bài 1.4: bẫy TTL.**

```
SET k 1 EX 100
TTL k
INCR k
TTL k
SET k 5
TTL k
```

Dự đoán TTL sau mỗi bước.

### Phase 2: realtime (Task 2 và 6)

**Bài 2.1:** chạy `MONITOR` ở một terminal, gọi `/track/heartbeat` rồi `/stats`, ghi lại chính xác các lệnh Redis xuất hiện.

**Bài 2.2:** thử hai instance API và để ý số `online` không đổi theo instance nào nhận heartbeat (vì trạng thái nằm trong Redis chứ không nằm trong bộ nhớ ứng dụng).

### Phase 3: hiệu năng

**Bài 3.1:** chạy k6 vào `/track/pageview` (Redis) và `/track/pageview-pg` (PostgreSQL) với cùng kịch bản. Ghi `http_req_duration` p95 và `http_reqs`. Dùng `redis-cli INFO stats` xem `instantaneous_ops_per_sec`.

**Bài 3.2:** so sánh một lượt xem **không pipeline** (4 lệnh tuần tự) với **batch**. Đo chênh lệch thời gian.

### Phase 4: nhiều instance

**Bài 4.1:** chạy 2 API instance với SignalR backplane, nối một client vào mỗi instance, gửi tracking vào một instance, xem cả hai client có nhận `statsUpdated` không.

**Bài 4.2:** để hai instance cùng chạy flush worker; kiểm tra `DailyStat` không bị tăng gấp đôi (nhờ idempotent).

### Phase 5: độ bền

**Bài 5.1:** ghi dữ liệu, `docker restart redis-lab`, kiểm tra còn gì trong ba cấu hình: mặc định, `--appendonly yes`, và `--save "" --appendonly no`.

**Bài 5.2:** tắt Redis hẳn, gọi `/track/pageview`, xác nhận trả 503 `RedisUnavailable`; bật lại và xác nhận API tự phục hồi mà không cần khởi động lại.

---

## 16. Từ điển thuật ngữ khó

| Thuật ngữ | Giải thích ngắn |
| --- | --- |
| **Atomic** | Thao tác chạy trọn vẹn, không ai thấy trạng thái dở dang hoặc xen vào giữa |
| **Race condition** | Kết quả sai do thứ tự xen kẽ của nhiều tiến trình; thường chỉ lộ ra khi tải cao |
| **Idempotent** | Làm nhiều lần cho kết quả giống làm một lần |
| **RTT** | Thời gian một lần đi-về qua mạng giữa client và server |
| **Pipeline** | Gửi nhiều lệnh liền nhau không chờ từng kết quả; giảm RTT, không atomic |
| **Transaction (`MULTI/EXEC`)** | Khối lệnh chạy liền nhau không bị xen; không rollback |
| **TTL** | Thời gian sống còn lại của key trước khi tự bị xoá |
| **Lazy / active expiration** | Hai cách Redis dọn key hết hạn: khi bị truy cập, và lấy mẫu định kỳ |
| **Eviction** | Redis chủ động xoá key để giải phóng RAM khi chạm `maxmemory` |
| **LRU / LFU** | Xoá key ít dùng gần đây nhất / ít dùng thường xuyên nhất |
| **RDB** | Persistence bằng ảnh chụp định kỳ |
| **AOF** | Persistence bằng nhật ký ghi nối tiếp mọi lệnh ghi |
| **`fsync`** | Yêu cầu hệ điều hành ghi dữ liệu xuống đĩa thật sự |
| **Fork / copy-on-write** | Tạo tiến trình con chia sẻ bộ nhớ; chỉ sao chép trang nào bị sửa; nền tảng của RDB |
| **Skip list** | Danh sách liên kết nhiều tầng cho phép tìm/chèn O(log N); nền tảng của sorted set |
| **Listpack** | Dạng lưu nén gọn cho tập nhỏ để tiết kiệm RAM |
| **Replica lag** | Độ trễ giữa master và replica; nguồn gốc của việc mất ghi khi failover |
| **Quorum** | Số phiếu tối thiểu để Sentinel coi master đã chết |
| **Hash slot** | Ô trong 16384 ô mà Cluster dùng để chia key cho các node |
| **Hash tag `{}`** | Phần của key dùng để tính slot; ép nhiều key vào cùng slot |
| **Big key** | Key chứa quá nhiều dữ liệu; mọi thao tác trên nó chặn server |
| **Hot key** | Key bị truy cập dồn dập |
| **Cache-aside** | Ứng dụng tự kiểm tra cache, miss thì đọc DB rồi nạp lại |
| **Backplane** | Kênh chung (ở đây là Redis Pub/Sub) giúp nhiều instance ứng dụng chia sẻ tin nhắn |
| **Distributed lock** | Khóa dùng chung giữa nhiều tiến trình/máy; Redis làm bằng `SET NX PX` + token |

---

## 17. Câu hỏi tự kiểm tra

Trả lời không nhìn tài liệu. Đáp án để trong phần mở rộng bên dưới mỗi câu.

**1.** Vì sao hai instance cùng `GET` rồi `SET` để đếm sẽ mất lượt xem, còn `INCR` thì không?

<details><summary>Đáp án</summary>
`GET`+`SET` là hai lệnh riêng; giữa chúng lệnh của instance khác xen vào, cả hai cùng đọc 100 và cùng ghi 101. `INCR` là một lệnh atomic, Redis chạy tuần tự trên một luồng nên mỗi lần tăng thấy kết quả của lần trước.
</details>

**2.** `SADD visitors:today v1` trả `0`. Điều đó nói gì?

<details><summary>Đáp án</summary>
`v1` đã có trong set, không thêm phần tử mới. Trả `1` nghĩa là phần tử mới.
</details>

**3.** Vì sao `ZREMRANGEBYSCORE online -inf (cutoff` cần dấu `(`?

<details><summary>Đáp án</summary>
`(` làm khoảng mở: loại trừ chính `cutoff`. Visitor có score đúng bằng `now-60` vẫn tính là online; thiếu `(` sẽ xoá nhầm họ.
</details>

**4.** Pipeline và `MULTI/EXEC` khác nhau ở đâu? Cái nào giảm RTT?

<details><summary>Đáp án</summary>
Cả hai đều giảm RTT. Pipeline **không** đảm bảo không bị xen lệnh; `MULTI/EXEC` đảm bảo các lệnh chạy liền nhau. Cả hai đều không rollback.
</details>

**5.** Chuyện gì xảy ra nếu ứng dụng sập giữa `INCR pv:today` và `EXPIRE pv:today 172800`? Sửa thế nào?

<details><summary>Đáp án</summary>
Key tồn tại không có TTL, không bao giờ tự xoá. Sửa bằng Lua script (hoặc `EXPIRE ... NX` trong cùng batch/transaction) để đặt TTL atomic cùng lúc tạo key.
</details>

**6.** Redis restart. Với cấu hình mặc định của image `redis:7`, dữ liệu mất bao nhiêu? Dự án giảm thiểu rủi ro này thế nào?

<details><summary>Đáp án</summary>
Mặc định chỉ có RDB, nên mất mọi thay đổi kể từ lần snapshot cuối. Dự án flush tổng hợp sang PostgreSQL mỗi 5 phút nên mất tối đa khoảng 5 phút dữ liệu chưa flush.
</details>

**7.** Vì sao dự án để `noeviction` thay vì `allkeys-lru` cho Redis này?

<details><summary>Đáp án</summary>
Đây là kho bộ đếm thật, không phải cache. `allkeys-lru` sẽ xoá bộ đếm âm thầm khi đầy RAM; `noeviction` báo lỗi để ta biết và xử lý.
</details>

**8.** Hai API instance, một client nối instance 1 và một client nối instance 2. Điều gì giúp cả hai nhận cùng một `statsUpdated`?

<details><summary>Đáp án</summary>
SignalR Redis backplane: instance publish lên Redis Pub/Sub, mọi instance subscribe và đẩy cho client của mình. Chú ý Pub/Sub không lưu tin nên client mất kết nối sẽ lỡ tin.
</details>

**9.** Vì sao worker flush của dự án chạy hai lần không làm số liệu tăng gấp đôi?

<details><summary>Đáp án</summary>
Flush ghi đè giá trị tuyệt đối đọc từ Redis (idempotent), không cộng dồn vào giá trị cũ trong PostgreSQL.
</details>

**10.** Khi nào chọn Set, khi nào chọn HyperLogLog để đếm visitor duy nhất?

<details><summary>Đáp án</summary>
Set khi cần số **chính xác** hoặc cần kiểm tra/liệt kê từng visitor; tốn RAM theo số phần tử. HyperLogLog khi chấp nhận sai số khoảng 0,81% để đổi lấy bộ nhớ cố định nhỏ (khoảng 12 KB); không liệt kê được phần tử.
</details>
