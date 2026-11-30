# Приймання плану виправлень сервера (ТЗ №2, Додаток F)

**Правило R-0 (дослівно з ТЗ):**

*Без імітацій і заглушок. Якщо щось не реалізовано або не підтримується — у продукті цього просто немає, а там, де на це можна натрапити, є явна помилка `not implemented` / `not supplied` і запис у лозі. Заборонено фейкові дані, функції, що вдають роботу, мовчазне ковтання помилок, фіктивні успіхи, тести, що проходять без перевірки. Правило не вимагає вирізати наявне — воно про те, що ще не зроблено. Mock/fake — лише в `tests/`.*

**Скан R-0: не виконано.**

Кожен пункт — **є** або **немає**; «є» лише з доказом (команда, тест, вимір, дата). Заповнюється по етапах; підсумкове приймання — етап 20.

## Чек-лист

| # | Пункт | Результат | Чим підтверджено |
|---|---|---|---|
| 1 | `docker compose up -d` (з образу `wsi-server:<версія>`, образи закріплені за digest) піднімає все з нуля на сервері; `.env.example` повний і збігається з кодом. | **немає** | |
| 2 | Усі 25 ендпоінтів працюють; автотест перебирає **всі** ендпоінти й підтверджує авторизацію (SEC-1); невизначене → `501`. | **немає** | |
| 3 | Seed створено один раз; повторний старт не дублює. | **немає** | |
| 4 | Перезапуск не втрачає дані; відновлення з бекапу змінює `epoch`; список бекапів після відновлення коректний. | **немає** | |
| 5 | Пошук проходить вектори й диференційний тест; бюджети SRCH-4 виміряні **на сервері**. | **немає** | |
| 6 | Завантаження файлу 2 ГБ — ріст пам'яті ≤ кількох десятків МіБ (повторити на сервері). | **немає** | |
| 7 | Мініатюри: JPEG/PNG/WebP/GIF/BMP/**HEIC**; 50 Мп не вичерпує пам'ять; крах декодера не завалює сервер. | **немає** | |
| 8 | `dotnet list package --vulnerable --include-transitive` — нуль; пакети й образи закріплені. | **немає** | |
| 9 | EF Core 10 у `Infrastructure`; схема еквівалентна; усі тести зелені; `HasPendingModelChanges` = false. | **немає** | |
| 10 | Експорт на 100 000 предметів: пам'ять ≤ +100 МіБ; знімок консистентний. | **немає** | |
| 11 | Імпорт ідемпотентний при перезапуску. | **немає** | |
| 12 | Outbox не блокується; черга завдань не зациклюється; cron коректний на межах DST. | **немає** | |
| 13 | Конфігурація валідується (fail-fast, код 78). | **немає** | |
| 14 | `docs/API-CONTRACT.md`, `docs/openapi.v1.json`, тест відповідності — є й узгоджені. | **немає** | |
| 15 | Документація оновлена (DOC-1…DOC-5); застарілі файли закрито; `LIVE_CHECKLIST.md` виконано на сервері. | **немає** | |
| 16 | **Скан R-0:** у `src/` немає заглушок, мертвих класів/членів, порожніх `catch`, «тимчасових» значень, фейкових відповідей; у `tests/` немає тестів із тихим `return`/порожніми асертами; mock/fake лише в `tests/`. | **немає** | |
| 17 | Збережено логи `dotnet test` (усі тести виконано, пропущених немає, або кожен пропуск пояснено). | **є** | `docs/test-runs/TEST-RUN-stage-1.txt`: 149 passed, 1 machine-specific performance failure, 2 explicit skipped; власник прийняв відхилення як non-blocking для етапу 1. |

## Відкриті пункти, перенесені з baseline (етап 0)

- **Пункти 1 і 5:** підтверджено: PostgreSQL 17.6 і API стартували в Docker, Android-клієнт підключився; не підтверджено: збірка образу з нуля, `HEALTHCHECK`, повнота `.env.example` (див. `LIVE_CHECKLIST.md` A). Пошук: вектори проходять, але `SearchPerformanceTests` дає p95 `104.1 ms` при межі `<100 ms` (середнє `36.8 ms`, максимум `107.2 ms`) — потрібні серверний замір і оптимізація (етапи 14–15). Логи: `docs/test-runs/TEST-RUN-baseline.txt`, `docs/test-runs/TEST-RUN-stage-0.txt`.
- **Пункт 17:** повний прогін на PostgreSQL 17 виконано 2026-11-30; звіт `docs/test-runs/TEST-RUN-stage-1.txt`: 149 passed, 1 machine-specific performance failure та 2 explicit skipped. Власник прийняв відхилення як non-blocking для етапу 1; вони не приховуються й не називаються успішними тестами.
- **Повторний прогін етапу 2:** PostgreSQL 17, 2026-11-30, `docs/test-runs/TEST-RUN-stage-2.txt`: 163 passed, 2 explicit skipped (`pdftotext`, `pg_dump` недоступні в PATH процесу Windows), 0 failed. Performance-тест пошуку пройшов. Це не є прогоном без пропусків; для DEV-3/DEV-4 потрібне усунення host-tool залежностей на етапі 4.
- **Пункт 8:** ImageSharp 4.1.4 лишається тимчасово за рішенням власника; видалення — етап 7. До цього в `Directory.Build.props` стоїть тимчасове `WarningsNotAsErrors=NU1902;NU1903`, яке **прибирається на етапі 7.5**.

## Baseline-докази, зібрані до плану (для повторення на етапах приймання)

- **Seed один раз:** `RestartTests.Seed_runs_once_and_data_survives_a_restart`, `Seed_reference_data_matches_the_specification`.
- **Перезапуск і `epoch`:** `RestartTests`, `EpochTests` (у т.ч. відкат БД за водяним знаком); вручну з реальними `pg_dump`/`pg_restore` — після відновлення старішого дампа `epoch` змінюється. Повторити в Docker — `LIVE_CHECKLIST.md` B.
- **Файл 2 ГБ:** виміряно вручну на HTTP-сервері: `PUT` 2 147 483 648 байт → `201` за 6 с; пік RSS 105 МБ при 97 МБ у спокої (≈ +8 МБ); `SHA-256` при повторному завантаженні збігається, `Range` працює. Потокова обробка (`FileStorage.StageAsync`, буфер 80 КБ) покрита тестом ліміту.
- **Документація користувача:** `docs/README.md`, `docs/RESTORE.md`, кореневий `README.md`; команди `docker compose exec` у Docker не виконувались.

## Покриття тестами (baseline, етап 0)

Підтверджено локально: `dotnet build Wsi.sln --no-restore -p:EnforceCodeStyleInBuild=true` — 0 errors/0 warnings; CPM-граф до/після у baseline worktree і поточному репозиторії не змінився після нормалізації секцій `dotnet list package --include-transitive`. Серверний test run на PostgreSQL 17 завершився: 149 passed, 1 відомий p95-поріг performance-тесту не витримано на слабкому сервері, 2 тести мають explicit `Skipped` через організацію тестів. Власник підтвердив, що ці відхилення не блокують етап 1; повний результат наведено в `docs/test-runs/TEST-RUN-stage-1.txt`.

| Вимога | Тести |
|---|---|
| Домен: інваріанти, правила §6 | `SchemaTests`, `ItemQueryTests`, `LabelLayoutTests`, `MutationTests` (правила всіх сутностей) |
| Алгоритм пошуку, вектори Додатка A | `SearchVectorTests`, `SearchApiVectorTests` |
| Перерахунок `stockEntry`, `assignedQuantity`, конвертація одиниць | `StockTests`, `DecimalTests`, `SearchFilterTests.Attribute_range_…` |
| Повний цикл sync: створення → зміна → видалення → відновлення → purge, tombstone | `MutationTests`, `TrashTests`, `SyncTests.Tombstones_carry_no_data` |
| Ідемпотентність `mutationId` | `MutationTests.Same_mutation_id_…`, `SyncTests.The_same_mutation_sent_concurrently_…`, `StockTests.Receiving_twice_…` |
| Конфлікти по полях і по ключах `attributes` | `MutationTests.Disjoint_concurrent_edits_…`, `Attributes_merge_per_key_…` |
| `dependsOn`/`skipped` | `MutationTests.Failed_dependency_…`, `Dependency_on_an_earlier_…` |
| `resync_required` (курсор уперед, інший `epoch`) | `SyncTests.Resync_is_demanded_…`, `EpochTests` |
| Операції руху, від'ємні залишки | `StockTests` |
| `purchase.receive` (повне, часткове, `unit`, `item_required`) | `StockTests.Receiving_…` |
| Каскади видалення й відновлення | `TrashTests`, `AttachmentTests.Deleting_the_owner_…` |
| Вкладення: sha256, ідемпотентність, `Range`, мініатюри | `AttachmentTests` |
| Історія | `SyncTests.History_pages_newest_first`, `MutationTests.Create_assigns_…` |
| Кошик і очищення | `TrashTests` (у т.ч. `Retention_cleanup_…`, пагінація) |
| Імпорт CSV | `ImportExportTests` |
| Етикетки (PDF не порожній, кирилиця) | Структурні перевірки `LabelAndBackupTests`, `PdfTests`; вилучення тексту `pdftotext` у прогоні 2026-11-30 має явний статус `Skipped` (host tool відсутній). |
| Бекап | `LabelAndBackupTests.Manual_backup_…`; у прогоні 2026-11-30 має явний статус `Skipped` (`pg_dump` відсутній у PATH тестового процесу Windows; PostgreSQL лишається в Docker). |
| Seed рівно один раз | `RestartTests` |
| Автентифікація: secure-by-default, заголовки, секрети в логах, ліміт, зміна пароля | `AuthAndProtocolTests`, `RateLimitTests`, `RateLimitUnitTests`, `PasswordChangeTests` |
| Паралельні клієнти | `ConvergenceTests`, `SyncTests.Parallel_pushes_…` |
