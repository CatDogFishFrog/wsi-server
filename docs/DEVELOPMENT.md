# Розробницьке середовище

Версії SDK, runtime, пакетів і образів — лише в `docs/KNOWLEDGE.md` (реєстр). SDK закріплено в `global.json`,
версії пакетів — у `Directory.Packages.props`.

## Windows 10

- SDK: `C:\Program Files\dotnet\sdk\`. Образ Docker збирається на ПК.
- PostgreSQL використовується лише в Docker; Windows-сервіс PostgreSQL і Windows-клієнти не встановлюються.

## База для тестів

Інтеграційні тести піднімають застосунок у процесі (Kestrel на вільному порту) проти справжнього PostgreSQL. Кожен клас
створює власну базу `wsi_test_…` і видаляє її в кінці. Користувач БД має мати право `CREATE DATABASE`.
Тести без БД: `SearchVectorTests`, `SearchPerformanceTests`, `FileStorageTests` (інші — перевірити за кодом).

```bash
docker compose -f tests/compose.tests.yaml up -d      # PostgreSQL на 127.0.0.1:55433 (образ — у файлі)
```

## Змінні середовища тестів

| Змінна | Призначення | За замовчуванням |
|---|---|---|
| `WSI_TEST_PG` | Рядок підключення адміністратора БД для тестів | `Host=localhost;Port=5432;Username=postgres;Password=postgres` |
| `PG_DUMP_PATH` | Шлях до `pg_dump`, який викликає застосунок (бекап) | `pg_dump` із `PATH` |
| `PG_RESTORE_PATH` | Явний шлях до `pg_restore` для перевірки дампа | поруч із `PG_DUMP_PATH`, потім `PATH`; у Windows також PostgreSQL 17 стандартний каталог і Docker launcher |

Для `tests/compose.tests.yaml`: `WSI_TEST_PG="Host=localhost;Port=55433;Username=postgres;Password=postgres"`.

## Запуск тестів

```bash
export WSI_TEST_PG="Host=localhost;Port=55433;Username=postgres;Password=postgres"
dotnet test                                                      # усі тести
```

Rider використовує окремі налаштування: `WSI_TEST_PG` має бути задано в конфігурації запуску тестів Rider (Unit Testing).
Тести виконуються послідовно (`DisableTestParallelization`). Якщо тести не стартують через `Npgsql`, перевірте порт
`55433` і `WSI_TEST_PG`.

## Як запустити окремий клас

```bash
dotnet test tests/Wsi.Tests/Wsi.Tests.csproj --filter "FullyQualifiedName~SearchVectorTests"
```

## Потрібні інструменти для тестів

Тест бекапу потребує клієнтські інструменти PostgreSQL 17 (`pg_dump` і `pg_restore`). На Windows їх не потрібно встановлювати: коли тестовий compose-контейнер запущено, `ToolLocator` використовує Docker launcher. На інших системах задайте шляхи через `PG_DUMP_PATH` і `PG_RESTORE_PATH` або додайте PostgreSQL 17 client tools до `PATH`.

Пошук `pg_dump`: `PG_DUMP_PATH`, `PATH`, стандартний каталог PostgreSQL 17 у Windows, потім Docker launcher. Пошук `pg_restore`: `PG_RESTORE_PATH`, каталог поруч із заданим `PG_DUMP_PATH`, `PATH`, стандартний каталог PostgreSQL 17 у Windows, потім Docker launcher. Усі потрібні значення середовища наведені вище. Текст PDF перевіряє PdfPig 0.1.16 (Apache-2.0), що входить лише до тестового проєкту; зовнішній `pdftotext` не потрібен.

## Що робити, якщо тест падає з "tool not found"

Спочатку підніміть тестову БД командою `docker compose -f tests/compose.tests.yaml up -d`. На Windows Docker launcher запускає інструмент усередині PostgreSQL-контейнера. Якщо Docker недоступний або не стартує, встановіть PostgreSQL 17 client tools або задайте точний шлях у `PG_DUMP_PATH`/`PG_RESTORE_PATH`. Тест завершується явною помилкою з назвою відсутнього інструмента; він не пропускається.

Фікстури можна відтворити вручну командою `dotnet run --project tools/images/make-fixtures.csproj`. Цей Debug-only генератор не входить до `Wsi.sln` і не є частиною release-збірки сервера.

### Реєстр тихих пропусків етапу 4

| Файл:рядок | Що перевірялося | Що бракувало/стало замість пропуску |
|---|---|---|
| `tests/Wsi.Tests/FeatureTests.cs:422` | витяг тексту з PDF | раніше `pdftotext` у `PATH`; замінено на `PdfText.Extract(bytes)` через PdfPig |
| `tests/Wsi.Tests/FeatureTests.cs:479` | створення бекапу та перевірка відновлюваності дампа | раніше `pg_dump`/`pg_restore` у `PATH`; замінено на явний пошук через `ToolLocator` і падіння тесту при відсутності |

Інші знайдені `return;` не є пропусками перевірки: `TestSupport.cs:355` завершує очікування хелпера після виконання умови, а `HealthDatabaseTests.cs:86` завершує очікуване відновлення після перевірки типу події. Вони не приховують відсутність вимірюваного результату тесту.
