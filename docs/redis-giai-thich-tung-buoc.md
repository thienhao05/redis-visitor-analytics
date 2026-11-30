# Redis giải thích từng bước

File này bổ sung cho `redis-kien-thuc-nen-tang.md`. Mỗi khái niệm trừu tượng được **chạy chậm từng bước**, kèm bảng cho thấy **Redis chứa gì sau mỗi bước**. Đọc bảng từ trên xuống, mỗi hàng là một khoảnh khắc.

**Thời gian đọc:** mỗi mục 3 đến 5 phút. Đọc đúng thứ tự: mục 1 là nền cho các mục sau.

| # | Khái niệm | Câu hỏi nó trả lời |
| --- | --- | --- |
| 1 | Redis xử lý lệnh | Vì sao "một lệnh" là an toàn? |
| 2 | Race condition và `INCR` | Vì sao `GET` rồi `SET` mất dữ liệu? |
| 3 | Atomic không có nghĩa là liền nhau | Vì sao `INCR` + `EXPIRE` vẫn có thể hỏng? |
| 4 | Pipeline, transaction, Lua | Ba thứ này khác nhau thế nào? |
| 5 | TTL | Khi nào TTL mất, khi nào giữ? |
| 6 | Sorted Set làm "ai đang online" | Điểm số là thời gian hoạt động ra sao? |
| 7 | Giá trị trả về của `SADD` | Làm sao biết visitor mới hay cũ? |
| 8 | Idempotent và flush sang PostgreSQL | Vì sao chạy flush hai lần không sai? |

---

## 1. Redis xử lý lệnh như thế nào

**Hình dung:** Redis là một **quầy thu ngân chỉ có một nhân viên**. Mọi client (API instance) là khách xếp hàng. Nhân viên phục vụ **trọn vẹn một khách rồi mới sang khách tiếp theo**. Không bao giờ bỏ dở khách này để làm giúp khách kia.

- **Một lệnh = một khách.** Mỗi lệnh chạy từ đầu đến cuối, không ai xen vào giữa.
- Đó là ý nghĩa của **atomic**: không có ai nhìn thấy trạng thái "làm được một nửa".

```mermaid
flowchart LR
    A["Khách A: INCR pv"] --> Q["Hàng đợi"]
    B["Khách B: INCR pv"] --> Q
    C["Khách C: GET pv"] --> Q
    Q --> N["Một nhân viên<br/>làm lần lượt từng lệnh"]
    N --> D[("pv")]
```

**Điều cần nhớ cho các mục sau:** quầy chỉ bảo đảm trọn vẹn **trong phạm vi một lệnh**. Giữa hai lệnh khác nhau của cùng một client, khách khác có thể chen vào.

---

## 2. Race condition và `INCR`

Mục tiêu: hai API instance (A và B) mỗi bên ghi một lượt xem. Đúng thì `pv` tăng thêm **2**.

### Cách sai: đọc rồi ghi

Mỗi instance làm: `GET pv` → cộng 1 ở phía mình → `SET pv <số mới>`. Đây là **ba bước riêng**, và khách khác chen vào được giữa các bước.

Giả sử lúc đầu `pv = 100`.

| Thời điểm | Instance A | Instance B | `pv` trong Redis |
| --- | --- | --- | --- |
| 1 | `GET pv` → nhận `100` | | 100 |
| 2 | | `GET pv` → nhận `100` | 100 |
| 3 | tính `100 + 1 = 101` | tính `100 + 1 = 101` | 100 |
| 4 | `SET pv 101` | | 101 |
| 5 | | `SET pv 101` | **101** |

Kết quả: **101**, đúng ra phải là **102**. Mất một lượt xem, không có lỗi nào được báo.

**Vì sao khó thấy:** nếu A và B làm hết việc của mình trước khi người kia bắt đầu thì kết quả vẫn đúng. Lỗi chỉ lộ ra khi hai bên chạy **chồng lên nhau**, tức là khi tải cao. Test đơn giản không bắt được.

### Cách đúng: một lệnh `INCR`

`INCR pv` đọc, cộng 1, ghi **trong cùng một lệnh**. Nhân viên quầy không bỏ dở giữa chừng.

| Thời điểm | Instance A | Instance B | `pv` trong Redis |
| --- | --- | --- | --- |
| 1 | gửi `INCR pv` | gửi `INCR pv` | 100 |
| 2 | Redis chạy lệnh của A: nhận `101` | (đang xếp hàng) | 101 |
| 3 | | Redis chạy lệnh của B: nhận `102` | **102** |

Kết quả: **102**. Đúng, bất kể A hay B đến trước.

**Quy tắc rút ra:** thấy mình định viết "đọc, sửa, ghi" thì dừng lại và tìm một lệnh Redis làm cả ba (`INCR`, `SADD`, `ZINCRBY`, `HINCRBY`).

---

## 3. Atomic không có nghĩa là liền nhau

Mục 1 nói mỗi lệnh là trọn vẹn. Nhưng **hai lệnh đứng cạnh nhau thì không phải một khối**.

Mục tiêu: key `pv:2026-12-01` phải tự xoá sau 2 ngày (172.800 giây). Cách làm ngây thơ:

```
INCR pv:2026-12-01
EXPIRE pv:2026-12-01 172800
```

Bây giờ, ứng dụng bị sập (hết điện, bị kill) **giữa hai lệnh**:

| Bước | Điều xảy ra | Giá trị | TTL của key |
| --- | --- | --- | --- |
| 1 | `INCR pv:2026-12-01` chạy xong | 1 | **-1** (không có TTL) |
| 2 | **Ứng dụng sập** | 1 | -1 |
| 3 | `EXPIRE` không bao giờ được gọi | 1 | **-1, mãi mãi** |

`TTL` trả `-1` nghĩa là "key này không bao giờ hết hạn". Mỗi lần sự cố như vậy để lại một key rác sống vĩnh viễn, và RAM đầy dần.

### Cách sửa: Lua script (hai lệnh thành một khối)

```lua
local v = redis.call('INCR', KEYS[1])
if v == 1 then
  redis.call('EXPIRE', KEYS[1], ARGV[1])
end
return v
```

Cả đoạn trên chạy **như một lệnh duy nhất** trên quầy: không ai chen vào, không có chuyện "chạy được nửa đầu". Nhìn từng lần gọi, với `KEYS[1] = pv:2026-12-01`, `ARGV[1] = 172800`:

| Lần gọi | `INCR` trả về | `v == 1`? | `EXPIRE` có chạy? | Giá trị sau | TTL sau |
| --- | --- | --- | --- | --- | --- |
| 1 | 1 | Có (key vừa được tạo) | Có | 1 | 172800 |
| 2 | 2 | Không | Không | 2 | còn khoảng 172800 và đang giảm dần |
| 3 | 3 | Không | Không | 3 | tiếp tục giảm, **không bị đặt lại** |

**Vì sao chỉ đặt TTL khi `v == 1`:** để TTL tính từ lúc key được **tạo**. Nếu lần nào cũng `EXPIRE` thì key hoạt động liên tục sẽ không bao giờ hết hạn.

**Lựa chọn khác (Redis 7.0 trở lên):** `EXPIRE pv:2026-12-01 172800 NX`, nghĩa là "chỉ đặt TTL nếu key chưa có TTL". Vẫn là hai lệnh, nên phải gửi cùng nhau trong một transaction, chưa phải lời giải gọn bằng Lua.

---

## 4. Pipeline, transaction, Lua

Cùng một việc: ghi một lượt xem cần 3 lệnh `INCR a`, `INCR b`, `INCR c` (rút gọn từ 4 lệnh của dự án để dễ nhìn). Cùng lúc, **client Y** gửi một lệnh `DEL b`.

### 4.0. Không dùng gì: 3 lần đi-về

```mermaid
sequenceDiagram
    participant X as Client X
    participant R as Redis
    X->>R: INCR a
    R-->>X: kết quả
    X->>R: INCR b
    R-->>X: kết quả
    X->>R: INCR c
    R-->>X: kết quả
```

Mỗi mũi tên đi-về tốn một lượt mạng (RTT). 3 lệnh = 3 RTT. Chậm vì chờ mạng, không phải vì Redis chậm.

### 4.1. Pipeline: gom lệnh để chỉ đi-về một lần

Client X gửi cả ba lệnh một lượt, rồi đọc cả ba kết quả. **Chỉ 1 RTT.**

Nhưng pipeline **chỉ là cách gửi cho nhanh**, không phải khối bất khả xâm phạm. Lệnh của Y vẫn có thể chen vào giữa:

| Thứ tự Redis chạy | Lệnh | Của ai |
| --- | --- | --- |
| 1 | `INCR a` | X |
| 2 | `DEL b` | **Y chen vào** |
| 3 | `INCR b` | X |
| 4 | `INCR c` | X |

Hệ quả: `INCR b` của X chạy **sau khi** `b` bị xoá, tạo lại `b` từ 0. Với bộ đếm thống kê thì chấp nhận được; với việc cần chính xác thì không.

### 4.2. Transaction (`MULTI` / `EXEC`): khối không bị chen

X gửi `MULTI`, rồi ba lệnh (Redis chỉ **xếp hàng** chúng, chưa chạy), rồi `EXEC`. Lúc `EXEC`, ba lệnh chạy **liền nhau như một khối**:

| Thứ tự Redis chạy | Lệnh | Của ai |
| --- | --- | --- |
| 1 | `INCR a` | X (trong khối) |
| 2 | `INCR b` | X (trong khối) |
| 3 | `INCR c` | X (trong khối) |
| 4 | `DEL b` | Y (phải chờ khối xong) |

`DEL b` của Y chỉ có thể nằm **trước hoặc sau** cả khối, không bao giờ ở giữa.

**Hai điều hay hiểu nhầm:**
1. **Không có rollback.** Nếu lệnh thứ 2 lỗi lúc chạy (ví dụ `INCR` trên một giá trị là chữ), lệnh 1 và 3 **vẫn đã chạy**. Transaction của Redis khác transaction của SQL.
2. **Không dùng kết quả giữa chừng được.** Vì mọi thứ chỉ chạy lúc `EXEC`, bạn không thể viết "nếu `INCR a` ra 1 thì làm thêm việc X".

### 4.3. Lua: khối không bị chen, và có `if`

Lua cho phép **rẽ nhánh dựa trên kết quả giữa chừng** (như ví dụ `v == 1` ở mục 3), và cả đoạn vẫn chạy như một lệnh.

### Bảng chốt

| | Giảm số lần đi-về | Không bị chen | Có `if` theo kết quả giữa chừng |
| --- | :---: | :---: | :---: |
| Không dùng gì | Không | (mỗi lệnh riêng) | Có, ở phía client, nhưng tốn RTT và có thể chen |
| Pipeline | **Có** | Không | Không |
| `MULTI/EXEC` | **Có** | **Có** | Không |
| Lua | **Có** | **Có** | **Có** |

**Chọn nhanh:** chỉ cần nhanh → pipeline. Cần không bị chen → `MULTI/EXEC`. Cần `if` → Lua.

---

## 5. TTL: khi nào mất, khi nào giữ

**Thông điệp:** TTL là một thuộc tính **gắn với key**, không gắn với giá trị. Có lệnh làm nó **mất**, có lệnh **giữ nguyên**. Đây là chỗ hay sai.

Theo dõi một key qua các bước. `TTL` trả về số giây còn lại; `-1` là không có TTL; `-2` là key không tồn tại.

| Bước | Lệnh | Giá trị | `TTL k` sau lệnh |
| --- | --- | --- | --- |
| 1 | `SET k 1 EX 100` | 1 | 100 |
| 2 | (chờ 30 giây) | 1 | 70 |
| 3 | `INCR k` | 2 | **70** (giữ nguyên) |
| 4 | `SET k 5` | 5 | **-1** (TTL bị xoá) |
| 5 | `SET k 5 EX 100` | 5 | 100 (đặt lại) |
| 6 | `SET k 6 KEEPTTL` (Redis 6.0+) | 6 | còn như cũ (giữ nguyên) |

**Quy tắc:**
- Lệnh **sửa giá trị tại chỗ** (`INCR`, `SADD`, `ZINCRBY`, `HINCRBY`): **giữ** TTL.
- Lệnh **ghi đè cả key** (`SET` thường): **xoá** TTL, trừ khi thêm `KEEPTTL`.
- Muốn đặt giá trị **kèm** TTL trong một lệnh atomic: `SET k v EX 100`.

### Key hết hạn thật sự biến mất khi nào?

Redis **không** canh đồng hồ cho từng key. Một key hết hạn mà chưa ai chạm vào vẫn có thể nằm trong RAM thêm một lúc. Nhưng bạn **không bao giờ đọc được** nó:

| Thời điểm | Chuyện gì xảy ra |
| --- | --- |
| t = 0 | `SET k 1 EX 2` |
| t = 5 | Chưa ai truy cập. Key đã quá hạn nhưng có thể còn trong RAM |
| t = 5 | Ai đó chạy `GET k` → Redis thấy quá hạn, **xoá nó ngay**, trả `nil` |
| (cách khác) | Một chu trình nền lấy mẫu ngẫu nhiên các key có TTL và xoá những key đã quá hạn |

**Hệ quả với dự án:** TTL 2 ngày cho key của một ngày là dọn dẹp tự động, không cần job xoá. Chọn 2 ngày (chứ không phải 1) để vẫn đọc được số liệu "hôm qua" ngay sau nửa đêm, kịp cho lần flush cuối.

**Không đặt TTL được cho một phần tử trong Set hay Sorted Set.** Vì vậy dự án mô phỏng "hết hạn" của người online bằng cách khác, xem mục 6.

---

## 6. Sorted Set làm "ai đang online"

Sorted Set là tập hợp mà mỗi phần tử có một **điểm số**, và Redis luôn giữ chúng **xếp theo điểm tăng dần**.

**Ý tưởng của dự án:** dùng điểm số là **thời điểm hoạt động gần nhất** (giây). Người nào có điểm số càng lớn thì hoạt động càng gần đây. Ai có điểm số quá cũ thì coi là đã rời đi.

**Quy tắc:** online nếu điểm số `>= now - 60`. Vậy cần xoá những phần tử có điểm số `< now - 60`.

Để dễ đọc, ví dụ dưới dùng số giây nhỏ (thay vì 1796112000...). Đồng hồ `now` chạy từ 100.

| `now` | Sự kiện | Lệnh | Sorted Set `online` sau đó |
| --- | --- | --- | --- |
| 100 | v1 mở trang | `ZADD online 100 v1` | `v1:100` |
| 110 | v2 mở trang | `ZADD online 110 v2` | `v1:100, v2:110` |
| 140 | v1 gửi heartbeat | `ZADD online 140 v1` | `v2:110, v1:140` |

Ở bước `now = 140`, `ZADD` thấy `v1` đã có nên **chỉ cập nhật điểm số** từ 100 lên 140 (không tạo phần tử mới). Đó chính là một heartbeat, và `v1` nhảy ra sau `v2` vì điểm số đã lớn hơn.

Bây giờ có người đọc số online ở các thời điểm khác nhau. Mỗi lần đọc làm hai việc: **dọn** (xoá điểm số `< now - 60`), rồi **đếm** (`ZCARD`).

| `now` | Mốc cắt `now - 60` | Dọn: xoá điểm số `<` mốc | Còn lại | `ZCARD` (online) |
| --- | --- | --- | --- | --- |
| 150 | 90 | không ai (100, 110, 140 đều ≥ 90... xem ghi chú) | `v2:110, v1:140` | **2** |
| 175 | 115 | xoá `v2:110` vì 110 < 115 | `v1:140` | **1** |
| 200 | 140 | không ai: `v1:140` có điểm số **bằng** mốc, giữ lại | `v1:140` | **1** |
| 201 | 141 | xoá `v1:140` vì 140 < 141 | (rỗng) | **0** |

Ghi chú dòng `now = 150`: tại thời điểm này `v1` đã có điểm số 140 (bị cập nhật từ 100), nên bảng liệt kê `v2:110, v1:140`; không còn phần tử điểm số 100 nào để xoá.

### Dấu `(`: vì sao dòng `now = 200` giữ `v1`

Lệnh dọn là:

```
ZREMRANGEBYSCORE online -inf (140
```

- `-inf` là âm vô cực (điểm bắt đầu).
- `(140` có dấu `(` nghĩa là **loại trừ chính 140**: chỉ xoá điểm số **nhỏ hơn hẳn** 140.

Bỏ dấu `(` thì lệnh xoá cả điểm số **bằng** 140, và `v1` (hoạt động đúng 60 giây trước) bị xoá nhầm. Dấu `(` là điểm khác biệt giữa "trong vòng 60 giây" và "dưới 60 giây".

```mermaid
flowchart LR
    subgraph ZS["Sorted Set online, xếp theo điểm tăng dần"]
        direction LR
        A["v2<br/>110"] --> B["v1<br/>140"]
    end
    M["Mốc cắt 115<br/>now = 175"]
    A -.->|"110 nhỏ hơn 115: bị xoá"| X["Offline"]
    B -->|"140 lớn hơn hoặc bằng 115: giữ"| K["Online"]
```

---

## 7. Giá trị trả về của `SADD`

`SADD` thêm phần tử vào Set và **trả về số phần tử thực sự mới**. Con số này cho ta biết miễn phí "visitor này mới hay cũ".

| Bước | Lệnh | Trả về | Set `visitors:2026-12-01` sau đó | Ý nghĩa |
| --- | --- | --- | --- | --- |
| 1 | `SADD visitors:2026-12-01 v1` | **1** | `{v1}` | v1 **mới** |
| 2 | `SADD visitors:2026-12-01 v1` | **0** | `{v1}` | v1 **đã có** (không thêm) |
| 3 | `SADD visitors:2026-12-01 v2` | **1** | `{v1, v2}` | v2 mới |
| 4 | `SCARD visitors:2026-12-01` | 2 | `{v1, v2}` | 2 visitor duy nhất |

**Vì sao cách này tốt hơn "kiểm tra rồi thêm":** nếu viết `SISMEMBER` (có chưa?) rồi `SADD` (thêm), hai bước đó là hai lệnh riêng, lại dính race condition (mục 2). Dùng giá trị trả về của **một** lệnh `SADD` thì "kiểm tra và thêm" là một khối.

Số lượt xem `pv` đếm **mọi** lượt, còn `SCARD` chỉ đếm người **khác nhau**:

| Sự kiện | `pv` | `SCARD visitors` |
| --- | --- | --- |
| v1 xem trang | 1 | 1 |
| v1 xem lại | 2 | 1 |
| v2 xem trang | 3 | 2 |

---

## 8. Idempotent và flush sang PostgreSQL

**Idempotent** nghĩa là làm một thao tác **nhiều lần cho kết quả giống làm một lần**.

| Thao tác | Gọi 1 lần | Gọi 3 lần | Idempotent? |
| --- | --- | --- | --- |
| `SADD visitors v1` | Set có `v1` | Set vẫn chỉ có `v1` | **Có** |
| `ZADD online 100 v1` | `v1:100` | `v1:100` | **Có** |
| `INCR pv` | pv tăng 1 | pv tăng 3 | **Không** |

**Vì sao quan trọng:** worker flush có thể chạy hai lần liên tiếp (lỗi rồi chạy lại, hoặc hai API instance cùng chạy). Ta muốn kết quả trong PostgreSQL **vẫn đúng**.

Giả sử `pv:2026-12-01 = 3` trong Redis. Hai cách viết flush:

### Cách sai: cộng dồn vào PostgreSQL

`UPDATE DailyStat SET PageViews = PageViews + 3`

| Lần flush | `DailyStat.PageViews` sau đó | Đúng không? |
| --- | --- | --- |
| Trước khi flush | 0 | |
| Lần 1 | 3 | Đúng |
| Lần 2 (chạy lại, không có view mới) | **6** | **Sai** |

### Cách đúng: ghi đè bằng giá trị tuyệt đối

`UPDATE DailyStat SET PageViews = 3` (giá trị đọc từ Redis, không phải "cộng thêm")

| Sự kiện | `pv` trong Redis | `DailyStat.PageViews` sau đó | Đúng không? |
| --- | --- | --- | --- |
| Flush lần 1 | 3 | 3 | Đúng |
| Flush lần 2 (chạy lại) | 3 | 3 | Đúng |
| Có thêm 2 lượt xem, flush lần 3 | 5 | 5 | Đúng |
| Hai instance cùng flush lúc đó | 5 | 5 | Đúng |

Vì Redis đang giữ **tổng tích luỹ của cả ngày**, "ghi đè bằng tổng đó" luôn đúng dù chạy bao nhiêu lần. Đây là lý do thiết kế của dự án chọn ghi đè thay vì cộng dồn, và cũng là lý do chưa cần khóa phân tán cho worker flush.

---

## Kiểm tra nhanh: trả lời không nhìn lại

1. Ở mục 2, vì sao `INCR` an toàn mà `GET`+`SET` thì không? (Gợi ý: nhân viên quầy.)
2. Ở mục 3, nếu ứng dụng sập sau `INCR`, `TTL` của key là gì?
3. Pipeline và `MULTI/EXEC` khác nhau ở một điểm. Điểm đó là gì?
4. Ở mục 5, sau `SET k 5` thay vì `INCR k`, TTL còn bao nhiêu?
5. Ở mục 6, tại `now = 200`, vì sao `v1` vẫn online? Nếu bỏ dấu `(` thì sao?
6. Ở mục 8, vì sao ghi đè an toàn khi chạy lại còn cộng dồn thì không?

<details><summary>Đáp án</summary>

1. `INCR` là một lệnh trọn vẹn; `GET`+`SET` là hai lệnh, khách khác chen vào giữa.
2. `-1`: key không có TTL, sống mãi.
3. `MULTI/EXEC` bảo đảm không bị lệnh khác chen vào giữa; pipeline thì không.
4. `-1`: `SET` thường xoá TTL.
5. Điểm số `v1` bằng mốc `140`; `(140` chỉ xoá điểm số nhỏ hơn hẳn nên giữ `v1`. Bỏ `(` sẽ xoá `v1` nhầm.
6. Ghi đè đặt giá trị bằng tổng hiện tại của Redis, chạy lại vẫn ra cùng một số. Cộng dồn thêm lại phần cũ mỗi lần chạy.

</details>
