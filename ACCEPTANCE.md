# Звіт про виконання чек-листа приймання (ТЗ §14)

Кожен пункт — **є** або **немає**. Де повної перевірки неможливо було виконати в середовищі розробки, це сказано прямо.

## Чек-лист

| # | Пункт | Результат | Чим підтверджено |
|---|---|---|---|
| 1 | `docker compose up -d --build` піднімає все з нуля; `.env.example` повний | **немає** (не перевірено в Docker) | `Dockerfile`, `compose.yaml`, `.env.example` написано; але Docker у середовищі розробки відсутній, образ не збирався. Перевірено еквівалент: застосунок стартує з тими ж змінними середовища проти PostgreSQL (міграції, seed, `/healthz`), у режимі `ASPNETCORE_HTTP_PORTS` (як у базовому образі) і з TLS; прапорець `--healthcheck` повертає 0/1; порожній `APP_PASSWORD` → зрозуміла помилка й код виходу 78. Далі — `LIVE_CHECKLIST.md` розділ A. |
| 2 | Усі ендпоінти з §15 працюють за контрактом; невизначені → 501 | **є** | Усі 25 ендпоінтів реалізовано й покрито тестами. Нереалізованих функцій немає, тож `501` не використовується; невідомі маршрути повертають JSON-помилку `404 not_found`. |
| 3 | Seed створено один раз; повторний старт не дублює | **є** | `RestartTests.Seed_runs_once_and_data_survives_a_restart`, `Seed_reference_data_matches_the_specification` |
| 4 | Перезапуск не втрачає дані; відновлення з бекапу змінює `epoch` | **є** | `RestartTests`, `EpochTests` (у т.ч. відкат БД за водяним знаком); вручну: реальні `pg_dump`/`pg_restore` — після відновлення старішого дампа `epoch` змінюється, дані відповідають дампу. Повторити в Docker — `LIVE_CHECKLIST.md` B. |
| 5 | Пошук проходить усі вектори; ≤ 100 мс на 20 000 предметів | **є** | `SearchVectorTests` (11 векторів Додатка A + нормалізація/токени/транслітерація/OSA), `SearchApiVectorTests` (ті самі через HTTP); `SearchPerformanceTests`: 20 000 предметів — середнє ≈ 20 мс, p95 ≈ 55 мс, перший запит після зміни ≈ 140 мс (x86-64). На цільовому пристрої перемірити. |
| 6 | Завантаження 2 ГБ без росту пам'яті понад кілька десятків МБ | **є** | Виміряно вручну на HTTP-сервері: `PUT` 2 147 483 648 байт → `201` за 6 с; пік RSS 105 МБ при 97 МБ у спокої (≈ +8 МБ); `SHA-256` при повторному завантаженні збігається, `Range` працює. Не автоматизовано (розмір). Потокова обробка (`FileStorage.StageAsync`, буфер 80 КБ) також покрита тестом ліміту. |
| 7 | README і `docs/RESTORE.md` українською, покроково | **є** | `docs/README.md` (користувач), `docs/RESTORE.md`, кореневий `README.md`. Процедуру відновлення перевірено з реальними `pg_dump/pg_restore`; команди через `docker compose exec` — не виконувались у Docker. |
| 8 | У коді немає заглушок, мертвих класів, фейкових відповідей | **є** | Скан невикористаних публічних членів (лишилися лише реалізації інтерфейсів), перегляд коду; тести перевіряють реальну поведінку (БД, файли, PDF, `pg_dump`). |
| 9 | `OPEN_QUESTIONS.md` і `DECISIONS.md` подано з результатом | **є** | У корені репозиторію. Головне відхилення — **Npgsql замість EF Core** (D-1), див. нижче. |

## Обов'язкові тести (ТЗ §14) → де покрито

Усього **150 автоматичних тестів**, усі проходять (виконувались проти PostgreSQL 16; compose для тестів — PostgreSQL 17).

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
| Етикетки (PDF не порожній, кирилиця) | `LabelAndBackupTests`, `PdfTests` (текст витягується `pdftotext`) |
| Бекап | `LabelAndBackupTests.Manual_backup_…` (реальний `pg_dump`, `pg_restore --list`) |
| Seed рівно один раз | `RestartTests` |
| Автентифікація: невірний пароль, ліміт, зміна пароля | `AuthAndProtocolTests`, `RateLimitTests`, `PasswordChangeTests` |
| Паралельні клієнти | `ConvergenceTests`, `SyncTests.Parallel_pushes_…` |

## Відхилення від ТЗ

Повний опис — `DECISIONS.md`. Коротко: **EF Core не використано** (Npgsql + SQL вручну; причина — у середовищі розробки неможливо було
відновити/зібрати EF Core, а непротестований код не здається); власний PDF-записувач замість QuestPDF; OpenAPI із маршрутів;
Testcontainers замінено compose + `WSI_TEST_PG`.

## Що не перевірено (чесно)

1. Збірка Docker-образу (amd64/arm64) і `docker compose up` — немає Docker.
2. `dotnet restore/test` із реальним NuGet та справжнім xUnit: бібліотеки Npgsql/QRCoder/ImageSharp збирались із відкритих вихідників тих
   самих версій, а xUnit підмінявся мінімальним шимом; код тестів використовує лише сумісну з xUnit 2.9 підмножину API.
3. Робота з реальними клієнтами, мережею, Raspberry, фото з телефонів, друк етикеток.

Список для живої перевірки — `LIVE_CHECKLIST.md`.
