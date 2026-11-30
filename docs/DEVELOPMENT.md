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

Для `tests/compose.tests.yaml`: `WSI_TEST_PG="Host=localhost;Port=55433;Username=postgres;Password=postgres"`.

## Запуск тестів

```bash
export WSI_TEST_PG="Host=localhost;Port=55433;Username=postgres;Password=postgres"
dotnet test                                                      # усі тести
dotnet test --filter "FullyQualifiedName~SearchVectorTests"      # окремий клас
```

Rider використовує окремі налаштування: `WSI_TEST_PG` треба задати в конфігурації запуску тестів Rider (Unit Testing).
Тести виконуються послідовно (`DisableTestParallelization`). Якщо тести не стартують через `Npgsql`, перевірте порт
`55433` і `WSI_TEST_PG`.

## Інструменти, потрібні тестам на хості

Тест бекапу запускає `pg_dump`/`pg_restore`, текстова перевірка PDF — `pdftotext`; шукаються лише в `PATH`.
Наразі за їх відсутності тест отримує `Skipped`. Це буде замінено на падіння з інструкцією (етап 4, див. ТЗ DEV-4).
