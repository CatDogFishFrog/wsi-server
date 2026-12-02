# Архітектура

## 1. Огляд

```
 Windows / Android застосунки (офлайн-first)
          │  HTTP/JSON (Server API 1.0.0) + SSE
          ▼
┌──────────────────────────── Wsi.Api (ASP.NET Core) ────────────────────────────┐
│ ErrorMiddleware → gzip → RequestContext → Authentication → Authorization         │
│ Endpoints (minimal API) · SSE · OpenAPI з маршрутів                              │
└───────────────┬─────────────────────────────────────────────────────────────────┘
                ▼
┌──────────────────────────── Wsi.Application ───────────────────────────────────┐
│ PushService → UpsertCommand / TrashCommands / StockCommand / PurchaseReceive    │
│ EntityRules (по сутностях) · EntityWriter (rev + history + outbox)              │
│ SyncService · HistoryService · TrashService · SearchService + CatalogModel      │
│ ImportService · ExportService · LabelService · AttachmentService · Seed · Auth  │
│ Порти: IStore/ITx, IFileStorage, IJobQueue, ILabelRenderer, ITokenStore, …      │
└───────────────┬─────────────────────────────────────────────────────────────────┘
                ▼
┌──────────────────────────── Wsi.Infrastructure ─────────────────────────────────┐
│ PgStore (Npgsql) · міграції · OutboxDispatcher + підписники · JobRunner          │
│ FileStorage/BlobGc · мініатюри (NetVips/libvips) · PDF (власний) · pg_dump · Cron     │
└───────────────┬───────────────────────────────┬─────────────────────────────────┘
                ▼                               ▼
          PostgreSQL 17                 файлова система (/data/files, /data/backups)
```

`Wsi.Domain` — чисті типи без залежностей (схеми полів, валідатор, `SearchText`, `Dec`, `Ids`, `ItemQuery`).
Залежності спрямовані в один бік: `Api → Infrastructure → Application → Domain`. Application бачить зовнішній світ
лише через інтерфейси (порти), тож логіку мутацій і пошуку можна виконувати без HTTP.

## 2. Модель даних

Усі синхронізовані сутності лежать в **одній таблиці `entities`** (документна модель): колонки службових полів + `data jsonb`
з полями сутності Server API (розділ 5). Окремі таблиці на тип сутності не потрібні: документна модель спрощує sync, tombstone, кошик і
додавання полів; зміст даних і правила цілісності перевіряє застосунок у транзакції.

| Колонка | Зміст |
|---|---|
| `entity_type`, `id` | Первинний ключ. |
| `rev` | Унікальна, зростаюча ревізія (з `rev_seq`); одна ревізія на кожну зміну кожної сутності. |
| `deleted`, `purged`, `trash_root`, `cascade_group`, `deleted_at`, `deleted_device` | М'яке видалення: tombstone, остаточне видалення, корінь запису в кошику, група каскаду. |
| `short_code` | 8-символьний код (унікальний за типом) для location/project/item. |
| `data` | Поля сутності (без `id/rev/createdAt/updatedAt` — вони додаються при відповіді). |

Інші таблиці: `meta` (instance_id, epoch, seeded), `mutations` (ідемпотентність, результат), `history`, `outbox`, `jobs`,
`tokens`, `backups`. Схема — `src/Wsi.Infrastructure/Migrations/*.sql`, застосовується під advisory-замком при старті.

Чому одна таблиця: sync віддає «усе, що змінилося після rev N» одним запитом `WHERE rev > N ORDER BY rev`, tombstone — той самий
рядок; нові поля сутностей не потребують міграцій; цілісність посилань і бізнес-правила виконує застосунок (розділ 4).
Гарячі запити (за `itemId`, `parentId`, `ownerId`, `categoryId`, `projectId`, `locationId`, `uomId`, `sha256`, `tagIds`,
`attributes`) покриті виразними індексами. Імена полів у фільтрах — з білого списку й підставляються в SQL буквально, щоб
планувальник використовував індекси.

### Каскад і кошик
`delete` позначає корінь (`trash_root = true`, нова `cascade_group`) і каскадом — залежні сутності (ті ж `cascade_group`,
`trash_root = false`). У списку кошика видно лише корені. `restore` повертає всю групу. `purge` ставить `purged = true`,
стирає `data`, **не змінює `rev`** (tombstone у sync лишається). Запис `stockEntry` із нульовою кількістю — tombstone
без `trash_root` (до кошика не потрапляє) і відтворюється з тим самим id (`UUIDv5(item, location|none)`).

## 3. Запис і конкурентність

- Кожен запис — транзакція, що першою бере **глобальний `pg_advisory_xact_lock`** (`PgStore.WriteLockKey`). Записи
  серіалізуються, тому порядок `rev` збігається з порядком коміту (курсор `since` не пропускає записи), а перевірка
  конфліктів не змагається сама з собою. Читання (`ReadAsync`) — `REPEATABLE READ READ ONLY`, без замка.
- **Шар даних** (`PgStore`): запити й транзакції написані напряму через Npgsql і керований SQL, без EF Core; міграції застосовує власний
  `MigrationRunner` (`schema_migrations`, advisory-замок). Це дає детермінований порядок ревізій і повний контроль над транзакціями;
  заміна шару йде через порти сховища (`IStore`/`IReadTx`/`ITx`). План переходу на EF Core 10 — розд. 5.4 ТЗ та `EF-CORE-MIGRATION.md`.
- **Одна мутація — одна транзакція.** Помилка мутації відкочує лише її; інші мутації пакета застосовуються.
- `EntityWriter` — єдине місце створення/зміни рядків: виділяє `rev`, пише історію (поле-за-полем; для
  `attributes` — по ключах `attributes.<defId>`), додає до `Changed`. Історію не пишуть `stockEntry`/`stockOperation`.
- **Outbox:** події (`RevCommitted`, `AttachmentCreated`) записуються в `outbox` у тій самій транзакції. Після коміту
  `OutboxDispatcher` одразу доставляє їх підписникам по порядку (на запиті, що закомітив), а фоновий `OutboxWorker`
  кожні 5 с доганяє недоставлене (відновлення після збою). Доставка *at-least-once*, підписники ідемпотентні.

## 4. Мутації

`PushService` перевіряє конверт (≤ 200 мутацій, валідні `mutationId`), далі по одній:

1. `dependsOn`: попередня мутація з пакета або збережена в `mutations` має бути `applied/duplicate`, інакше `skipped`.
2. Ідемпотентність: збережений результат → `duplicate`. Зберігаються лише успішно застосовані.
3. Виконання у транзакції (`upsert`, `delete`, `restore`, `stock`, `purchase.receive`).
4. `MutationException` (статус + код) → елемент результату `rejected/conflict`; інше — 500.

**Upsert** (`UpsertCommand`): схема полів (`SchemaValidator`) → для оновлення перевірка незмінних полів → **виявлення
конфліктів** (поля мутації порівнюються зі списком змінених полів в `history` після `baseRev`) → злиття (характеристики
по ключах; `null` видаляє ключ) → `EntityRules.ValidateAsync` → запис → `AfterSaveAsync` (похідні ефекти).

**Правила сутностей** (`EntityRules` + по класу на тип): перевірка посилань (`reference_not_found`), дерева без циклів,
`not_empty`/`in_use` при видаленні, унікальність тегів, `base` для числових характеристик, симетрія `relatedItemIds`,
статуси закупівель, автоматичні `unit_*` операції та перерахунок рядків проєкту для екземплярів, `startedAt/finishedAt` проєктів.

**Залишки** (`StockJournal`, `StockCommand`): кількісні предмети змінюють `stockEntry` (детермінований id), пишуть
`stockOperation` (id = `mutationId`) і при потребі оновлюють `projectLine.assignedQuantity`. `purchase.receive`
(повний/частковий прийом; для `unit` — створює екземпляри) — `PurchaseReceiveCommand`.

## 5. Синхронізація та epoch

- `GET /sync/changes?since=N`: сутності (будь-якого стану) з `rev > N`, `nextRev` — rev останнього елемента сторінки,
  `latestRev = MAX(rev)`. `since > latestRev` або чужі `epoch`/`instanceId` → `410 resync_required`.
- `epoch` і `instanceId` лежать у `meta`. Копія `epoch` + **водяний знак** (найбільша ревізія) — у файлі
  `FILES_DIR/epoch`, який оновлює `EpochWatermarkService` кожні 3 с. При старті новий `epoch` генерується, якщо БД порожня,
  мітка відсутня/відрізняється **або** в БД ревізій менше, ніж у файлі (відновлено старіший дамп того ж `epoch`).
- SSE (`/sync/stream`): `SseHub` розсилає останню ревізію після кожного коміту; клієнти після події роблять pull. Heartbeat 15 с.

## 6. Пошук

- `CatalogModel` — типізована копія живих даних для пошуку в пам'яті (предмети, категорії, місця, теги, характеристики,
  залишки, екземпляри, вкладення, закупівлі, рядки проєктів). Завантажується зі старту; `CatalogSubscriber` оновлює її за
  подією `RevCommitted` (перечитує змінені сутності з БД).
- `SnapshotBuilder` будує незмінний `SearchSnapshot`: документ на предмет (токени з вагами за полями, похідні значення:
  сума залишків, «мало», «від'ємний», місця, проєкти, фото/файли…) та інвертований індекс `Postings`. Документи
  перераховуються лише для змінених предметів (при зміні категорій/місць/тегів/характеристик — усіх); індекс перебудовується
  ліниво при першому пошуку після змін, тому зміни одразу видимі.
- Алгоритм (Server API 7.3): `N()` → токени → частини на межі літера/цифра → форми `t` і `T(t)`; запит: AND по токенах,
  найкращий збіг із множниками 1.0/0.7/0.4 (точний/префікс/нечіткий OSA), +5 за префікс імені, сортування за
  `score ↓`, природним порядком імені. Фільтри й сортування `ItemQuery` виконуються по документах.
- `codeMatch` — розпізнавання `WSI1:K:CODE` або «голого» short-коду; перевірка у порядку L, P, I для голих кодів.

## 7. Файли та вкладення

- `FileStorage`: потоковий прийом у `tmp/` з обчисленням SHA-256 (буфер 80 КБ, пам'ять не росте з розміром), далі
  `blobs/ab/cd/<sha256>` (content-addressed, один файл на однаковий вміст).
- Завантаження (`AttachmentService`): перевірка власника → staging → **у транзакції під замком**: ідемпотентність
  (той самий id + вміст → 200), `Commit` blob, створення сутності. `isMain` для першого зображення, `sortOrder`.
- `BlobGc` видаляє blob-и й мініатюри, на які не посилається жоден (навіть видалений) запис; працює під тим самим замком,
  тож не змагається із завантаженням. Викликається після `purge` та автоочищення кошика.
- Мініатюри: job `attachment_processing` (після `AttachmentCreated`) — через порт `IImageProcessor` (NetVips/libvips), EXIF-орієнтація,
  256/1024 px без збільшення, JPEG Q82 (з альфа-каналом — PNG); оновлює `width/height/hasThumbnail` (нова ревізія → клієнти дізнаються).

### Обробка зображень (етап 7)

- **Порт.** `IImageProcessor` (`Wsi.Application/Images.cs`): `ProbeAsync` (розміри після EXIF-орієнтації та альфа за заголовком, піксельний ліміт до декодування) і `MakeThumbnailsAsync` (файли у робочому каталозі). Помилки: `UnsupportedImageException` (вхідний файл: не зображення, формат, пошкоджене, завелике) і `ImageToolException` (бібліотека, версія, таймаут).
- **Реалізація.** `NetVipsImageProcessor` (`Wsi.Infrastructure/ImageProcessing.cs`) — NetVips 3.2.0 у процесі API; один виклик за раз; ліміти й налаштування — `KNOWLEDGE.md`, «Обробка зображень (етап 7)». `ImageToolchainCheck` при старті пише в лог, чи libvips доступна; її відсутність не зупиняє сервер, а завдання обробки падають з явною помилкою (IMG-6: `PUT` оригіналу не залежить від обробки).
- **Обробник.** `AttachmentProcessingHandler`: Probe → мініатюри в `FILES_DIR/tmp` → атомарне перенесення в `thumbs/` → нова ревізія з `width/height/hasThumbnail`. `UnsupportedImageException` → `hasThumbnail=false`; `ImageToolException` → завдання падає й повторюється.
- **Ізоляція.** Декодер у процесі API: крах нативного коду не ізольовано (див. обмеження в `KNOWLEDGE.md`). Рішення про окремий процес не ухвалено.
- **Образ.** libvips, libheif і libde265 (декодер HEVC, вбудований у libheif) збираються з вихідників у стадії `vips` файлу `Dockerfile` і копіюються в `/usr/local/lib`; NetVips.Native на Linux не використовується.

## 8. Фонові завдання

`jobs` у PostgreSQL; `JobRunner` (2 воркери) бере завдання `FOR UPDATE SKIP LOCKED`, до 3 спроб із експоненційною
паузою, при старті повертає `running → queued` (відновлення після збою). Обробники: `import`, `attachment_processing`,
`backup` (`pg_dump -Fc`, ротація лише запланованих копій). `MaintenanceService` (цикл раз на 20 с): розклад бекапів (cron у `TZ`), щогодини —
очищення кошика, старих мутацій (200 днів), outbox, jobs, імпортів.

## 9. Авторизація

Один спільний пароль (`APP_PASSWORD`). `POST /auth/login` → випадковий токен 256 біт; у БД зберігається SHA-256 токена
та відбиток пароля. Зміна пароля змінює відбиток → усі старі токени недійсні. Порівняння пароля сталочасове. Порт
`IAuthenticator` дозволяє замінити схему.

**Secure-by-default.** Авторизація визначається метаданими ендпоінта, а не шляхом: схема `Bearer` (`BearerHandler`) читає
`Authorization: Bearer`, перевіряє токен через `IAuthenticator` і кладе його в `HttpContext.Items["token"]` (для `logout`);
`FallbackPolicy` вимагає автентифікованого користувача для всього, що явно не позначено `.AllowAnonymous()`. Публічні лише
`GET /healthz`, `GET /api/v1/meta`, `POST /api/v1/auth/login`. Відсутній або недійсний токен → `401 unauthorized`
(`application/problem+json`); невідомий шлях без токена теж `401`, з токеном — `404 not_found`. Перевірки за рядком шляху немає, тож
регістр шляху (`/API/V1/…`) і завершальний `/` на авторизацію не впливають.

**Обмеження спроб входу:** 5 невдалих за хвилину з IP TCP-з'єднання → `429` + `Retry-After`. Застарілі записи чистяться при
кожному вході; словник обмежений 10 000 адрес, а при заповненні новий невдалий вхід явно отримує `429`. `X-Forwarded-For` не
враховується (за зворотним проксі клієнти ділять ліміт).

## 10. HTTP-шар

Конвеєр: `ErrorMiddleware` → стиснення → `RequestContextMiddleware` → `UseAuthentication` → `UseAuthorization` → ендпоінти.

- Помилки — `application/problem+json` з `code` (ТЗ, Додаток C); помилки пишуть через спільний `Problem.WriteAsync` (його ж
  використовують `BearerHandler` і `/healthz`: `503 service_unavailable` при недоступній БД).
- `RequestContextMiddleware`: `X-Contract-Version` (необов'язковий; якщо є — `MAJOR.MINOR.PATCH`, інакше `400`; інший major →
  `426` із `serverContractVersion`), `X-Client-Id` (необов'язковий; якщо є — UUID, інакше `400`), `X-Device-Name`
  (percent-encoded UTF-8). `clientId`, `deviceName`, `X-Client-Platform`, `X-Client-Version` і `traceId` потрапляють у
  структурований scope логу й історію (керуючі символи видаляються, довжина платформи й версії — до 64).
- Відповіді з вмістом вкладень мають `Content-Security-Policy: sandbox; default-src 'none'`, `nosniff`, `Cache-Control`, `ETag`.
- JSON віддається без екранування кирилиці; gzip для JSON/CSV; CORS вимкнено (нативні клієнти).
- OpenAPI (`/openapi/v1.json`) будується з маршрутів у рантаймі й вимагає Bearer.

## 11. Конфігурація і старт

Типізовані налаштування `WsiOptions` читаються один раз із змінних середовища (`WsiHost.LoadOptions`) після валідації
`WsiConfigValidator` (правила — ТЗ, Додаток B): усі помилки збираються разом, процес завершується кодом `78`. Далі `Program.Main`
чекає на PostgreSQL до `DB_STARTUP_TIMEOUT_SECONDS` (код `70`, якщо БД недосяжна) і лише потім будує хост. Послідовність старту
(`StartupService`, до того як Kestrel почне слухати): міграції → `instanceId`/`epoch` → seed (один раз) → очищення застарілих
токенів → завантаження `CatalogModel` → доставка недоставлених подій. Логи — JSON у stdout (`traceId`, `clientId`, `deviceName`).
Секрети (пароль, токени, `Authorization`) у лог не потрапляють.

## 12. Етикетки (PDF)

`LabelPdfRenderer` (порт `ILabelRenderer`) формує PDF 1.4 власним записувачем (`PdfDocument`, `TrueTypeFont`): шрифт Noto Sans
вбудовується повністю, QR — векторний (матриця з QRCoder). Так немає системної залежності від нативного рендера (QuestPDF/Skia
свідомо не використовуються). Обмеження: звичайний текст без складного шейпінгу й кернінгу; PDF ≈ 0.5 МБ через повний шрифт.

## 13. Розгортання (Docker)

- `compose.yaml`: сервіси `db` (PostgreSQL) і `api`; `api` стартує після `db` у стані `healthy`; обидва `restart: unless-stopped`
  і мають `mem_limit`; платформа `linux/amd64`. База назовні не публікується; клієнти ходять на `HTTP_PORT` сервісу `api`.
- Дані — bind-mount-и `./data/postgres`, `./data/files`, `./data/backups`. Контейнер `api` працює від `APP_UID:APP_GID` (власник
  `data/files` і `data/backups`); `data/backups` змонтовано в `db` лише для читання (процедура `RESTORE.md`).
- Образ `api` — `wsi-server:<Version з Wsi.Api.csproj>`: SDK-етап збирає `linux-x64`, runtime-етап містить `postgresql-client-17`
  (`pg_dump`). Базові образи й PostgreSQL закріплені за digest. Healthcheck — `dotnet Wsi.Api.dll --healthcheck`.
- Ліміти пам'яті, тюнінг PostgreSQL, `start_period` і їхні виміри — `KNOWLEDGE.md`; крок за кроком запуск — `README.md`.

## 14. Обмеження

Один екземпляр сервера (глобальний замок запису, in-memory пошук і SSE-хаб). Це свідомий вибір для домашнього сценарію.
