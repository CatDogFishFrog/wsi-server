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
| 13 | Конфігурація валідується (fail-fast, код 78). | **є** | `dotnet test tests/Wsi.Tests/Wsi.Tests.csproj --no-restore --filter "FullyQualifiedName~ConfigurationTests"` → 34 passed, 0 skipped; перевірено правила, дефолти, каталоги й збір усіх помилок. `Program.Main` друкує всі помилки конфігурації та повертає 78; сам process exit code і реальний Docker-запуск лишаються неперевіреними (`LIVE_CHECKLIST.md`). Недоступна БД перевірена типованим тестом коду 70. |
| 14 | `docs/API-CONTRACT.md`, `docs/openapi.v1.json`, тест відповідності — є й узгоджені. | **немає** | |
| 15 | Документація оновлена (DOC-1…DOC-5); застарілі файли закрито; `LIVE_CHECKLIST.md` виконано на сервері. | **немає** | |
| 16 | **Скан R-0:** у `src/` немає заглушок, мертвих класів/членів, порожніх `catch`, «тимчасових» значень, фейкових відповідей; у `tests/` немає тестів із тихим `return`/порожніми асертами; mock/fake лише в `tests/`. | **немає** | |
| 17 | Після завершення плану збережено фінальний повний лог `dotnet test`; `Skipped = 0`, або кожен виняток окремо пояснений і прийнятий власником. | **немає** | Stage 4 має остаточний повний лог PostgreSQL 17 із `215 passed, 0 failed, 0 skipped` у `docs/test-runs/TEST-RUN-stage-4.txt`; фінальний лог усього плану буде створено на етапі 20. |
| DEV-3 | Жодного тихого пропуску тестів інструментів. | **є** | `ToolLocator` замінює пропуски Docker wrapper-ом всередині PostgreSQL-контейнера; без Docker/шляху відсутній `pg_dump` завершує exact `InvalidOperationException`, `Skipped = 0` у locator/backup прогоні. |
| DEV-4 | PDF-текст перевіряється керованою бібліотекою Apache-2.0. | **є** | PdfPig 0.1.16 лише в тестовому проєкті; ліцензію Apache-2.0 звірено з NuGet, занесено в `THIRD-PARTY-NOTICES.md`; текстовий тест проходить без `pdftotext`. |
| DEV-5 | Фікстури зображень готові й тестові перевірки не залежать від генерації. | **немає** | Локальні фікстури для JPEG/PNG/WebP/GIF/BMP та пошкоджених файлів використовуються інтеграційними тестами; HEIC відсутній за планом до отримання файлу власника на етапі 6. |
| DEV-6 | Документація описує інструменти, окремий запуск і реакцію на tool-not-found. | **є** | Оновлено `docs/DEVELOPMENT.md`; точні команди й змінні описано в розділах тестового середовища. |

## Відкриті пункти

Стан кожного пункту — у таблиці вище. Датовані технічні виміри — `docs/KNOWLEDGE.md`; серверні та клієнтські перевірки — `LIVE_CHECKLIST.md`.

## Baseline-докази, зібрані до плану (для повторення на етапах приймання)

- **Seed один раз:** `RestartTests.Seed_runs_once_and_data_survives_a_restart`, `Seed_reference_data_matches_the_specification`.
- **Перезапуск і `epoch`:** `RestartTests`, `EpochTests` (у т.ч. відкат БД за водяним знаком); вручну з реальними `pg_dump`/`pg_restore` — після відновлення старішого дампа `epoch` змінюється. Повторити в Docker — `LIVE_CHECKLIST.md` B.
- **Файл 2 ГБ:** виміряно вручну на HTTP-сервері: `PUT` 2 147 483 648 байт → `201` за 6 с; пік RSS 105 МБ при 97 МБ у спокої (≈ +8 МБ); `SHA-256` при повторному завантаженні збігається, `Range` працює. Потокова обробка (`FileStorage.StageAsync`, буфер 80 КБ) покрита тестом ліміту.
- **Документація користувача:** `docs/README.md`, `docs/RESTORE.md`, кореневий `README.md`; команди `docker compose exec` у Docker не виконувались.

## Покриття тестами (baseline, етап 0)

Збірка і тести: прогрес — `02-SERVER-FIX-TASKS.md`, первинні логи — `docs/test-runs/`. Тестове покриття за вимогами:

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
| Етикетки (PDF не порожній, кирилиця) | Структурні перевірки `LabelAndBackupTests`, `PdfTests`; витяг тексту PdfPig — 1 passed, 0 skipped у етапі 4. |
| Бекап | `LabelAndBackupTests.Manual_backup_…`; відсутній `pg_dump` тепер не Skip, а явний tool-not-found fail через `ToolLocator`; Docker-прогін через PG17 пройшов у stage-4: 1 passed, 0 skipped. |
| Seed рівно один раз | `RestartTests` |
| Автентифікація: secure-by-default, заголовки, секрети в логах, ліміт, зміна пароля | `AuthAndProtocolTests`, `RateLimitTests`, `RateLimitUnitTests`, `PasswordChangeTests` |
| Паралельні клієнти | `ConvergenceTests`, `SyncTests.Parallel_pushes_…` |
