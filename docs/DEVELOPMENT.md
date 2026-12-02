# Розробницьке середовище

Версії SDK, runtime, пакетів і образів — лише в `KNOWLEDGE.md` (реєстр). SDK закріплено в `global.json`,
версії пакетів — у `Directory.Packages.props`.

## Windows 10

- SDK: `C:\Program Files\dotnet\sdk\`. Образ Docker збирається на ПК.
- PostgreSQL використовується лише в Docker; Windows-сервіс PostgreSQL не встановлюється.

## База для тестів

Інтеграційні тести піднімають застосунок у процесі (Kestrel на вільному порту) проти справжнього PostgreSQL. Кожен клас
створює власну базу `wsi_test_…` і видаляє її в кінці. Користувач БД має мати право `CREATE DATABASE`.
Тести без БД: `SearchVectorTests`, `SearchPerformanceTests`, `FileStorageTests` (інші — перевірити за кодом).

```bash
docker compose -f tests/compose.tests.yaml up -d      # PostgreSQL на 127.0.0.1:55433 (образ — у файлі)
```

Тестова БД піднімається звичайним compose-файлом; Testcontainers не використовується.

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

`WSI_TEST_PG` зручно задати змінною користувача Windows: Rider успадковує її після перезапуску; інакше задайте її в конфігурації Unit Testing у Rider (консоль і Rider мають різні набори змінних).
Тести виконуються послідовно (`DisableTestParallelization`). Якщо тести не стартують через `Npgsql`, перевірте порт `55433` і `WSI_TEST_PG`. `TestServer` вимагає PostgreSQL ≥ 17.

## Як запустити окремий клас

```bash
dotnet test tests/Wsi.Tests/Wsi.Tests.csproj --filter "FullyQualifiedName~SearchVectorTests"
```

## Потрібні інструменти для тестів

Тест бекапу потребує клієнтські інструменти PostgreSQL 17 (`pg_dump` і `pg_restore`). На Windows їх не потрібно встановлювати: коли тестовий compose-контейнер запущено, `ToolLocator` використовує Docker launcher. На інших системах задайте шляхи через `PG_DUMP_PATH` і `PG_RESTORE_PATH` або додайте PostgreSQL 17 client tools до `PATH`.

Пошук `pg_dump`: `PG_DUMP_PATH`, `PATH`, стандартний каталог PostgreSQL 17 у Windows, потім Docker launcher. Пошук `pg_restore`: `PG_RESTORE_PATH`, каталог поруч із заданим `PG_DUMP_PATH`, `PATH`, стандартний каталог PostgreSQL 17 у Windows, потім Docker launcher. Усі потрібні значення середовища наведені вище. Текст PDF перевіряє PdfPig (тільки `Wsi.Tests`); зовнішній `pdftotext` не потрібен.

## Що робити, якщо тест падає з "tool not found"

Спочатку підніміть тестову БД командою `docker compose -f tests/compose.tests.yaml up -d`. На Windows Docker launcher запускає інструмент усередині PostgreSQL-контейнера. Якщо Docker недоступний або не стартує, встановіть PostgreSQL 17 client tools або задайте точний шлях у `PG_DUMP_PATH`/`PG_RESTORE_PATH`. Тест завершується явною помилкою з назвою відсутнього інструмента; він не пропускається.

## Збірка

```bash
dotnet build Wsi.slnx -p:EnforceCodeStyleInBuild=true
```

Попередження — помилки (`TreatWarningsAsErrors`), тож збірка є і lint-бар'єром. Без `EnforceCodeStyleInBuild` правила `IDE0051`,
`IDE0052`, `IDE0060` з `.editorconfig` у CLI не спрацьовують. Рішення — `Wsi.slnx` (файла `Wsi.sln` немає). Образ Docker збирає й
доставляє на сервер власник (`push-image.ps1`).

## Docker-launcher `pg-tool` (Windows)

На Windows клієнтських інструментів PG 17 немає, тому `ToolLocator` запускає їх у тестовому PostgreSQL-контейнері через
`tools/pg-tool/publish/pg-tool.exe`. Тестовий код копіює лише EXE, тож потрібна single-file публікація (звичайний apphost без сусіднього
DLL завершується з кодом `-2147450726`):

```powershell
dotnet publish tools/pg-tool/pg-tool.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o tools/pg-tool/publish
```

## Обробка зображень (NetVips)

Мініатюри робить NetVips 3.2.0 поверх libvips. Windows: пакет `NetVips.Native.win-x64` підтягується сам, додаткових інструментів немає; вбудована libvips, імовірно, не читає HEIC і BMP, тож відповідні перевірки на Windows можуть падати (явно, не пропускаються). Linux: потрібна libvips ≥ 8.18 з libheif (декодер HEVC libde265) і ImageMagick-завантажувачем; пакети Ubuntu Noble застарілі й не підходять — збирайте за стадією `vips` у `Dockerfile` (версії — реєстр у `KNOWLEDGE.md`). Повна перевірка HEIC/BMP — у Docker-образі. Налаштування й обмеження — `KNOWLEDGE.md`, «Обробка зображень (етап 7)».

## Фікстури зображень і R-0-скан

- Фікстури `tests/Wsi.Tests/assets/images` закомічені (походження — `README.md` у тій теці). Відтворення: `dotnet run --project tools/images/make-fixtures.csproj` (NetVips; проєкт не входить до `Wsi.slnx`; після порту з ImageSharp не запускався).
- Скан R-0 у `tests/` знаходить `return;` у polling-хелпері `TestSupport` і в очікуванні відновлення `HealthDatabaseTests`: це вихід після виконаної умови, а не пропуск перевірки. Порожні `catch` лишаються лише в teardown тимчасових ресурсів (`TestSupport.cs`, `AttachmentTests.cs`) — дозволений власником виняток.
- Linux: `start-tests.sh` (поруч із каталогом `wsi-server`) піднімає `tests/compose.tests.yaml` і запускає `dotnet test`; потрібні клієнтські інструменти PG 17 у `PATH`.
