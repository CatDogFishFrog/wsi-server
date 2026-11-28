# Перехід на EF Core: довідка по цій реалізації

Для досвідченого розробника. Описано лише те, що специфічне для цього проєкту: де закінчується Npgsql, які поведінки
треба зберегти, на чому легко зламатися. Назви типів і файлів — як у поточному коді (`src/Wsi.*`).

## 1. Межа заміни

Вся робота з БД в основних сценаріях проходить через три порти з `Wsi.Application/Ports.cs`:

- `IStore` — `WriteAsync(Func<ITx,…>)`, `ReadAsync(Func<IReadTx,…>)`;
- `IReadTx` — читання сутностей, історії, кошика, `changes`, мутацій, `meta`;
- `ITx : IReadTx` — запис (`NextRevAsync`, `SaveAsync`, `AddHistoryAsync`, `Emit`, `SaveMutationAsync`, `SetMetaAsync`, `Changed`, `Now`).

Реалізація: `Wsi.Infrastructure/PgStore.cs` (`PgStore`, `PgReadTx`, `PgWriteTx`). **Domain, Application, Api (окрім двох місць
нижче) про Npgsql не знають.** Головний обсяг роботи — написати `EfStore`/`EfReadTx`/`EfWriteTx` з тими самими сигнатурами,
перемкнути DI в `ServiceRegistration.AddWsi` і прогнати наявні тести без змін.

Інші місця, де є прямий Npgsql (їх можна лишити як є — див. п. 7):

| Файл | Що |
|---|---|
| `Bootstrap.cs` | `MigrationRunner` (власні `.sql` + `schema_migrations`) |
| `Storage.cs` | `PgTokenStore`, `PgStatusProvider` (агрегати, `FILTER`, `DISTINCT sha`) |
| `Events.cs` | `OutboxDispatcher` (`NpgsqlDataSource`, окремі з'єднання) |
| `JobsInfra.cs` | `PgJobQueue`, `JobRunner` (`FOR UPDATE SKIP LOCKED`, `RETURNING`) |
| `Processing.cs` | `BackupHandler` (парсить рядок підключення для `pg_dump`), `PgBackupCatalog`, `MaintenanceService` (сирий SQL очищення) |
| `ServiceRegistration.cs` | реєстрація `NpgsqlDataSource` |
| `Wsi.Api/WsiHost.cs`, `Endpoints.cs` | `BuildConnectionString` (`NpgsqlConnectionStringBuilder`), `/healthz` (`NpgsqlDataSource`) |
| `tests/…/TestSupport.cs`, `TrashSyncTests.cs` | створення/видалення тестових БД; один тест правки `deleted_at` сирим SQL |

## 2. Схема, яку треба відтворити 1:1

Джерело істини — `Infrastructure/Migrations/001_init.sql`. Таблиці: `meta`, `entities`, `mutations`, `history`, `outbox`,
`jobs`, `tokens`, `backups`; послідовність `rev_seq`.

`entities` (одна таблиця на всі сутності): PK `(entity_type, id)`; `rev bigint` **унікальний** (`ux_entities_rev`);
`deleted, purged, trash_root bool`; `cascade_group uuid`; `deleted_at timestamptz`; `deleted_device text`;
`created_at, updated_at timestamptz`; `short_code text`; `data jsonb NOT NULL DEFAULT '{}'`.

Індекси, які **не виражаються** стандартним `HasIndex` — писати `migrationBuilder.Sql(...)`:

- виразні: `(entity_type, (data->>'itemId'))`, і так само для `parentId`, `ownerId`, `categoryId`, `projectId`, `locationId`, `uomId`, `sha256`;
- GIN: `((data->'tagIds'))`, `((data->'attributes'))`.

Виражаються через `HasIndex`/`HasFilter`: унікальний `(entity_type, short_code) WHERE short_code IS NOT NULL`;
`cascade_group WHERE cascade_group IS NOT NULL`; `deleted_at WHERE trash_root AND deleted AND NOT purged`; `mutations(created_at)`;
`history(entity_type, entity_id, id DESC)`; `outbox(id) WHERE dispatched_at IS NULL`; `jobs(status, next_attempt_at)`.

Дрібниці, що відрізняються від дефолтів EF:

- `history.id` і `outbox.id` — **`bigserial`**. Дефолт Npgsql EF — identity; або `UseSerialColumns()`, або свідомо прийняти identity (для нових БД
  байдуже, для відновлених із старих дампів — перевірити).
- `rev_seq` — `HasSequence<long>("rev_seq")` зі стартом 1. **Не** робити `ValueGeneratedOnAdd` для `Rev` (див. п. 3.3).
- Імена колонок — `snake_case`, задавати явно (`HasColumnName`), без сторонніх naming-конвенцій.
- Усі часові колонки — `timestamptz`, у коді завжди `DateTimeKind.Utc`.
- Після генерації перевірте еквівалентність: `pg_dump --schema-only` БД зі старого `001_init.sql` проти БД з EF-міграції.

## 3. Поведінки `PgStore`, які обов'язково зберегти

### 3.1. Глобальний замок запису
Кожен `WriteAsync` першим виконує `SELECT pg_advisory_xact_lock(0x5753_4900_0001)` (`PgStore.WriteLockKey`) у транзакції.
Саме він гарантує, що порядок `rev` = порядку коміту (курсор `since` не пропускає записи) і що перевірка конфліктів не змагається.
З EF: `BeginTransactionAsync` → `ExecuteSqlRawAsync` з замком → робота → `CommitAsync`. Не вмикайте
`EnableRetryOnFailure` (або обгорніть усе в `CreateExecutionStrategy().ExecuteAsync`): делегат `work` має побічні ефекти
(події, переміщення blob-файла в `AttachmentService`, номери ревізій), повторювати його небезпечно.

### 3.2. Ізоляція
- Запис: `READ COMMITTED` під замком.
- `ReadAsync`: `REPEATABLE READ` + `SET TRANSACTION READ ONLY` — потрібен одним знімком для `ChangesAfterAsync` разом із `LatestRevAsync`
  (`SyncService.ChangesAsync` читає обидва в одній транзакції).

### 3.3. Ревізії
`NextRevAsync` = `SELECT nextval('rev_seq')`, викликається **перед** кожним `SaveAsync` (по одній ревізії на кожну зміну кожної сутності,
навіть якщо в одній мутації їх кілька). Ревізія призначається в коді (`EntityWriter`), не колонкою за замовчуванням. Прогалини в нумерації допустимі.

### 3.4. `SaveAsync` має торкатися БД одразу
Правила читають щойно записане в тій самій транзакції (приклад: після збереження екземпляра `RecomputeUnitLineAsync`
викликає `ListAsync(instance, itemId=…)` і очікує побачити нову версію; `StockJournal.ChangeEntryAsync` → `EnsureLineAsync` тощо).
Тому в EF кожен `SaveAsync` — це негайний `INSERT`/`UPDATE` (`SaveChangesAsync` одразу, або `ExecuteUpdate`/сирий SQL), а не накопичення
змін до коміту. Читання — окремі запити на тому ж з'єднанні/транзакції.

### 3.5. Без трекінгу та identity map
`GetAsync` зараз щоразу повертає **новий** об'єкт `Entity`; код покладається на це: `UpsertCommand` бере `existing`, робить `Clone()` як
«before», мутує `existing.Data` на місці, потім `EntityWriter.UpdateAsync(before, after)`. Якщо ввімкнути tracking/identity resolution, два `GetAsync` одного id
повернуть той самий екземпляр, і «before» стане аліасом «after». Усі запити — `AsNoTracking`; зміни — лише явні.
Також `JsonObject` мутується на місці — change tracker цього не бачить, ще одна причина не покладатися на нього.

### 3.6. Purge не змінює `rev`
`TrashService.PurgeGroupAsync` ставить `Purged = true`, `Data = {}` і викликає `SaveAsync(x, false)` **з тією самою `Rev`**. `UPDATE` має записувати
`rev` як є; жодних «bump» на рівні контексту. `ListAsync`/`GetManyAsync` ніколи не повертають purged-сутності у списках (але `GetAsync` за PK повертає будь-який стан — його використовує
`UpsertCommand`, `AttachmentService`, відновлення).

### 3.7. Outbox у тій самій транзакції + пост-коміт хуки
`PgWriteTx.FlushEventsAsync` (викликається **до** коміту) вставляє в `outbox`: перша подія `RevCommitted` з `latestRev` і списком
`changed` (унікальні за `(type,id)`, остання ревізія), далі буферизовані події (`AttachmentCreated`). Після коміту, **коли з'єднання вже повернуто в пул**,
`PgStore` викликає `IPostCommitHook` (`OutboxDispatcher`) — лише якщо були зміни/події. Хуки розв'язуються через `IServiceProvider` у момент виклику,
щоб уникнути циклу DI (`IStore → хуки → OutboxDispatcher → підписники → IStore`). Зберігайте обидва моменти: flush до коміту, хуки — після закриття контексту.

### 3.7a. Виняток усередині `work`
Будь-який виняток (зокрема `MutationException`, яку `PushService` перехоплює ззовні) має відкотити транзакцію й пройти нагору без обгорток.
З EF: не ловіть/не перетворюйте винятки в `EfStore`.

### 3.8. `Now` транзакції
`PgWriteTx.Now` = `DateTime.UtcNow`, **обрізаний до мілісекунд** (відповіді форматуються з точністю до мс; БД зберігає мкс; без обрізання `updatedAt`
у відповіді і в БД розійдуться).

## 4. Мапінг типів

- `Wsi.Domain.Entity` не робіть EF-сутністю (Domain без залежностей; `required`/`init`, `JsonObject Data`). Введіть internal `EntityRow` у Infrastructure
  і мапте в обидва боки (або `ConvertToProvider`). Поля: `Type, Id, Rev, Deleted, Purged, TrashRoot, CascadeGroup, DeletedAt, DeletedDevice, CreatedAt, UpdatedAt, ShortCode, Data`.
- `Data` (`System.Text.Json.Nodes.JsonObject`) ↔ `jsonb`: надійно — value converter у `string` + `HasColumnType("jsonb")`. Зараз читається `data::text` і
  парситься `JsonNode.Parse`, пишеться як `jsonb`-параметр зі `ToJsonString()`. Не покладайтеся на авто-мапінг JSON-типів провайдера для `JsonNode`.
- `HistoryEntry.Changes` (`JsonArray`) ↔ `jsonb`; `mutations.result` (`JsonObject`) ↔ `jsonb`; `outbox.payload`, `jobs.payload/result` — так само.
- Усі ідентифікаторові й decimal-значення живуть **усередині `data` як рядки** — окремих колонок для них немає й не треба.

## 5. Запити, які не варто «перекладати» на LINQ наосліп

`PgReadTx.ListAsync(type, EntityFilter, includeDeleted)` будує три види фільтрів по полю JSON:

| `FilterOp` | SQL зараз |
|---|---|
| `Eq` | `data->>'<field>' = $v` |
| `ArrayContains` | `data->'<field>' @> to_jsonb($v::text)` |
| `HasKey` | `jsonb_exists(data->'<field>', $v)` |

Ім'я поля — з білого списку (`^[A-Za-z][A-Za-z0-9]*$`) і **підставляється в SQL буквально**, не параметром: тільки так планувальник використовує виразні
індекси з п. 2. Якщо переписувати на `EF.Functions.JsonContains`/`->>`, перевірте `EXPLAIN` (параметризована ключова назва ламає використання індексу).
Найпростіше — лишити ці три фільтри через `FromSqlRaw`/`SqlQuery` з тим самим білим списком. Додатково: `WHERE entity_type = $1 AND NOT purged [AND NOT deleted] … ORDER BY rev`.

Решта запитів `PgReadTx`:

- `GetManyAsync` — `id = ANY(@ids)` (`Contains` у EF дає те саме).
- `ListByCascadeGroupAsync` — `cascade_group = $g AND deleted AND NOT purged ORDER BY rev`.
- `ChangesAfterAsync(since, take)` — **усі стани** (включно з deleted і purged): `WHERE rev > $1 ORDER BY rev LIMIT $2`. Tombstone-и в sync — це ті самі рядки.
- `LatestRevAsync` — `COALESCE(MAX(rev),0)` по всій таблиці.
- `HistoryAfterAsync(type,id,afterRev)` — `rev > $r ORDER BY id` (для виявлення конфліктів за полями); `HistoryPageAsync` — `ORDER BY id DESC`, курсор — `id` (`id < $before`).
- `TrashPageAsync` — keyset-пагінація **row-value порівнянням** `(deleted_at, entity_type, id) < ($1,$2,$3)` з `ORDER BY deleted_at DESC, entity_type DESC, id DESC`;
  у LINQ це розгортається в `OR`-ланцюжок — лишіть сирим SQL, збережіть однаковий порядок і collation. `TrashOlderThanAsync` — старіші за межу, `ORDER BY deleted_at` зростаючи.
- `FindByShortCodeAsync` — за `(entity_type, short_code)` без фільтра `purged`.
- `meta`: upsert `INSERT … ON CONFLICT (key) DO UPDATE`. `mutations`: вставка в тій самій транзакції; читання — `GetMutationAsync` (ідемпотентність у `PushService`, у т.ч. перевірка `dependsOn`).

Генерація `short_code` (`RuleHelpers.NewShortCodeAsync`) робить «перевірити → вставити» без обробки порушення унікальності — це безпечно лише завдяки глобальному замку (п. 3.1).

## 6. Міграції та вже існуючі бази

1. Створіть початкову EF-міграцію, еквівалентну `001_init.sql` (п. 2; виразні/GIN індекси — `Sql(...)`).
2. **Базова лінія для чинних БД.** У розгорнутих базах є `schema_migrations` з рядком `001_init.sql` і немає `__EFMigrationsHistory`. До `MigrateAsync()`
   додайте крок: якщо існує `schema_migrations` і немає історії EF — вставити запис початкової міграції в `__EFMigrationsHistory` (її `Up` на таких БД не виконується).
   Свіжі БД проходять повний `Up`. Дампи з `pg_dump` (формат custom) містять `schema_migrations`, тож відновлення старого бекапу з новою версією сервера має працювати тим самим кроком.
3. `MigrationRunner` тримав `pg_advisory_lock(0x5753_4900_0002)` (ключ міграцій, **відмінний** від ключа запису). Збережіть серіалізацію запусків (EF 9+ для Npgsql має власне блокування — перевірте
   на вашій версії; інакше залиште свій замок навколо `MigrateAsync`).
4. Порядок старту (`StartupService`) не змінювати: міграції → `InstanceBootstrap` → `SeedService` → видалення застарілих токенів → `CatalogModel.LoadAllAsync` → `OutboxDispatcher`. Seed — це код через `EntityWriter`
   (ревізії, історія, події), **не** `HasData`.

## 7. Що можна не чіпати

`OutboxDispatcher`, `PgJobQueue`/`JobRunner` (claim через `UPDATE … WHERE id = (SELECT … FOR UPDATE SKIP LOCKED LIMIT 1) RETURNING`, повернення `running → queued` при старті,
повтори з `make_interval`), `PgTokenStore`, `PgStatusProvider`, `PgBackupCatalog`, `MaintenanceService`, `BackupHandler`. Це окремі короткі запити на власних з'єднаннях, а не частина доменних транзакцій; їхній
сирий SQL зручніший за LINQ. Якщо все ж переводити — лише після заміни `PgStore`, окремим кроком. `BlobGc` працює **всередині `WriteAsync`** (тримає замок запису, поки видаляє файли) і читає всі attachment-и,
включно з видаленими, — це збережеться автоматично, якщо збережеться п. 3.1.

`BackupHandler` бере хост/порт/користувача/БД/пароль з рядка підключення (`NpgsqlConnectionStringBuilder`) і передає в `pg_dump` — залишайте джерело рядка спільним з EF.

## 8. DI та пакети

- `PgStore` зареєстровано singleton-ом, тому `DbContext` не може бути scoped: використовуйте `IDbContextFactory<WsiDbContext>` (або створюйте контекст усередині `WriteAsync`/`ReadAsync`, на один виклик).
- Один `NpgsqlDataSource` (`AddNpgsqlDataSource`/`UseNpgsql(dataSource)`) для EF і для решти сирого SQL — пул один. Зараз `MaxPoolSize=30`
  (див. `WsiHost.BuildConnectionString`).
- Пакети в `Wsi.Infrastructure.csproj`: зараз `Npgsql 9.0.3` напряму. Додайте `Microsoft.EntityFrameworkCore` і `Npgsql.EntityFrameworkCore.PostgreSQL` (версії 10.x) і узгодьте версію `Npgsql`
  (провайдер тягне свою).
- Підключати EF лише в `Wsi.Infrastructure`; Domain/Application залишаються без залежності.

## 9. Рекомендований порядок

1. `WsiDbContext` + `EntityRow`/`HistoryRow`/решта рядків, мапінг із п. 2 і 4; початкова міграція; перевірка схеми `pg_dump --schema-only`.
2. `EfStore`/`EfReadTx`/`EfWriteTx` з тією ж семантикою (п. 3, 5). Тимчасово можна лишити `PgReadTx` для складних запитів (`TrashPageAsync`, `ListAsync`).
3. Перемкнути реєстрацію `IStore`; **прогнати весь набір тестів без правок** (він і є специфікацією поведінки).
4. Базова лінія та заміна `MigrationRunner` (п. 6).
5. За бажанням — решту п. 7, оновити `docs/ARCHITECTURE.md` (§2–3), `docs/KNOWLEDGE.md`, закрити `DECISIONS.md` D-1, запис у `docs/CHANGELOG.md`.

## 10. Які тести ловитимуть регресії

Вони запускають реальний застосунок проти реального PostgreSQL, тому ідеально підходять як приймання заміни:

- послідовність і замок запису: `SyncTests.Parallel_pushes_serialise_…` (8×10 паралельних записів, унікальні ревізії), `The_same_mutation_sent_concurrently_…` (рівно одне `applied`), `ConvergenceTests`;
- read-your-writes і похідні ефекти: `StockTests` (екземпляри, рядки проєкту, часткове прийняття);
- tombstone/purge/каскад: `TrashTests`, `AttachmentTests.Deleting_the_owner_…` (GC під замком);
- конфлікти за історією: `MutationTests.Disjoint_concurrent_edits_…`, `Attributes_merge_per_key_…`;
- пагінація й `since`: `SyncTests.Changes_are_paged_…`, `Resync_is_demanded_…`, `TrashTests.Trash_list_pages_with_a_cursor`, `History_pages_newest_first`;
- старт/епоха/seed: `RestartTests`, `EpochTests`, `PasswordChangeTests`;
- пошук після змін (подія `RevCommitted` → `CatalogSubscriber`): `SearchApiVectorTests.Changes_are_visible_to_search_immediately`.

Продуктивність перевірте окремо: старт завантажує кожен тип цілком через `ListAsync(type)` (`CatalogModel.LoadAllAsync`), а експорт — усі сутності; потрібні `AsNoTracking` і без зайвого матеріалізованого трекінгу
на десятках тисяч рядків.
