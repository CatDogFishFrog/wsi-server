# Звіт про виконання чек-листа приймання (ТЗ §14)

Кожен пункт — **є** або **немає**. Де повної перевірки неможливо було виконати в середовищі розробки, це сказано прямо.

**Стан на baseline (етап 0.5):** 150 тест-кейсів, 149 `Passed`, 1 `Failed`, `Skipped: 0` у runner-і. Перевірка 0.5.4
виявила 2 пропущені перевірки, які початковий код приховував раннім виходом: вилучення тексту PDF без `pdftotext` і
перевірку backup/restore без host `pg_dump`/`pg_restore`. В актуальному прогоні вони мають явний статус `Skipped`.

## Чек-лист

| # | Пункт | Результат | Чим підтверджено |
|---|---|---|---|
| 1 | `docker compose up -d --build` піднімає все з нуля; `.env.example` повний | **немає** (повний критерій ще не перевірений) | 2026-11-30 власник запустив PostgreSQL 17.6 і API в Docker; БД стала healthy, API стартував у Production і слухав HTTP, Android-клієнт підключився. Збірка образу з нуля, healthcheck саме контейнера API та повнота `.env.example` ще не підтверджені. Деталі — `LIVE_CHECKLIST.md` A. |
| 2 | Усі ендпоінти з §15 працюють за контрактом; невизначені → 501 | **є** | Усі 25 ендпоінтів реалізовано й покрито тестами. Нереалізованих функцій немає, тож `501` не використовується; невідомі маршрути повертають JSON-помилку `404 not_found`. |
| 3 | Seed створено один раз; повторний старт не дублює | **є** | `RestartTests.Seed_runs_once_and_data_survives_a_restart`, `Seed_reference_data_matches_the_specification` |
| 4 | Перезапуск не втрачає дані; відновлення з бекапу змінює `epoch` | **є** | `RestartTests`, `EpochTests` (у т.ч. відкат БД за водяним знаком); вручну: реальні `pg_dump`/`pg_restore` — після відновлення старішого дампа `epoch` змінюється, дані відповідають дампу. Повторити в Docker — `LIVE_CHECKLIST.md` B. |
| 5 | Пошук проходить усі вектори; ≤ 100 мс на 20 000 предметів | **немає** (performance-поріг не пройдено) | Вектори пошуку проходять. На baseline та після оновлення пакетів один і той самий тест `SearchPerformanceTests` фіксує p95 `104.1 ms` при межі `<100 ms`; середнє `36.8 ms`, максимум `107.2 ms`. Baseline і актуальний лог: `docs/test-runs/TEST-RUN-baseline.txt`, `docs/test-runs/TEST-RUN-етап-0.txt`. Потрібні серверний замір і подальша оптимізація. |
| 6 | Завантаження 2 ГБ без росту пам'яті понад кілька десятків МБ | **є** | Виміряно вручну на HTTP-сервері: `PUT` 2 147 483 648 байт → `201` за 6 с; пік RSS 105 МБ при 97 МБ у спокої (≈ +8 МБ); `SHA-256` при повторному завантаженні збігається, `Range` працює. Не автоматизовано (розмір). Потокова обробка (`FileStorage.StageAsync`, буфер 80 КБ) також покрита тестом ліміту. |
| 7 | README і `docs/RESTORE.md` українською, покроково | **є** | `docs/README.md` (користувач), `docs/RESTORE.md`, кореневий `README.md`. Процедуру відновлення перевірено з реальними `pg_dump/pg_restore`; команди через `docker compose exec` — не виконувались у Docker. |
| 8 | У коді немає заглушок, мертвих класів, фейкових відповідей | **є** | Скан невикористаних публічних членів (лишилися лише реалізації інтерфейсів), перегляд коду; тести перевіряють реальну поведінку (БД, файли, PDF, `pg_dump`). |
| 9 | `OPEN_QUESTIONS.md` і `DECISIONS.md` подано з результатом | **є** | У корені репозиторію. Головне відхилення — **Npgsql замість EF Core** (D-1), див. нижче. |

## Обов'язкові тести (ТЗ §14) → де покрито

Усього **151 автоматичний тест**. Останній прогін від 2026-11-30: 148 пройшли, 2 мають явний статус `Skipped` через відсутні
host-tools, 1 відомий baseline performance-тест упав; `tests/compose.tests.yaml` задає PostgreSQL 17.6. Доказ:
`docs/test-runs/TEST-RUN-етап-0.txt`.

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
| Автентифікація: невірний пароль, ліміт, зміна пароля | `AuthAndProtocolTests`, `RateLimitTests`, `PasswordChangeTests` |
| Паралельні клієнти | `ConvergenceTests`, `SyncTests.Parallel_pushes_…` |

## Відхилення від ТЗ

Повний опис — `DECISIONS.md`. Коротко: **EF Core не використано** (Npgsql + SQL вручну; причина — у середовищі розробки неможливо було
відновити/зібрати EF Core, а непротестований код не здається); власний PDF-записувач замість QuestPDF; OpenAPI із маршрутів;
Testcontainers замінено compose + `WSI_TEST_PG`.

## Що не перевірено (чесно)

1. Повна збірка Docker-образу з нуля, API healthcheck і повнота `.env.example`; запуск контейнерів та Android smoke-test уже підтверджені.
2. Усі тести зелені: ні; останній результат 148 passed, 2 skipped, 1 baseline failure. Skips відображаються явно з причинами.
3. Робота клієнта Windows, повна синхронізація/SSE у мережі, фото з телефонів, друк етикеток і повне відновлення в Docker.

Список для живої перевірки — `LIVE_CHECKLIST.md`.
