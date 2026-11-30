# Розробницьке середовище

Версії SDK, runtime, пакетів і образів — лише в реєстрі `docs/KNOWLEDGE.md` (R-9). SDK закріплено в `global.json`, версії пакетів — у `Directory.Packages.props`. Версії проєктів незалежні й задаються в їхніх `.csproj`: Api 1.0.2, Application 1.0.2, Infrastructure 1.0.1, Domain 1.0.1, Tests 1.0.2.

## Windows 10

- SDK-база: `C:\Program Files\dotnet\sdk\`. Збірка образу Docker — на ПК.
- PostgreSQL і його клієнтські утиліти використовуються лише в Docker: Windows-сервіс PostgreSQL і Windows-клієнти не встановлюються.

## База для тестів

Інтеграційні тести піднімають справжній застосунок у процесі (Kestrel на вільному порту) проти справжнього PostgreSQL; кожен клас створює власну базу `wsi_test_…` і видаляє її в кінці. Користувачеві БД потрібне право `CREATE DATABASE`. Юніт-тести (`DomainTests`, `SearchTests`, `SearchPerformanceTests`, `FileStorageTests`) БД не потребують.

```bash
docker compose -f tests/compose.tests.yaml up -d      # PostgreSQL 17.6 на 127.0.0.1:55433
```

## Змінні середовища тестів

| Змінна | Призначення | За замовчуванням |
|---|---|---|
| `WSI_TEST_PG` | Рядок підключення адміністратора БД для тестів | `Host=localhost;Port=5432;Username=postgres;Password=postgres` |
| `PG_DUMP_PATH` | Шлях до `pg_dump`, який викликає застосунок (бекап) | `pg_dump` із `PATH` |

Для `tests/compose.tests.yaml`: `WSI_TEST_PG="Host=localhost;Port=55433;Username=postgres;Password=postgres"`.

## Запуск тестів

Консоль:

```bash
export WSI_TEST_PG="Host=localhost;Port=55433;Username=postgres;Password=postgres"
dotnet test                                                      # усі тести
dotnet test --filter "FullyQualifiedName~SearchVectorTests"      # окремий клас
```

Rider запускає тести з іншим набором змінних середовища, ніж консоль: `WSI_TEST_PG` треба задати **окремо** в налаштуваннях запуску тестів Rider (Unit Testing). Тести виконуються послідовно (`DisableTestParallelization`): кожен клас тримає власний застосунок і пул з'єднань. Якщо тести не стартують через `Npgsql`, перевірте порт `55433` і `WSI_TEST_PG`.

## Інструменти, потрібні тестам на хості

Тест бекапу запускає `pg_dump` і `pg_restore`, текстова перевірка PDF — `pdftotext`, як дочірні процеси тестового процесу; шукаються лише в `PATH`. Клієнтські утиліти `postgres:17.6` лежать у контейнері (`/usr/bin`) і з Windows недоступні, тому при їх відсутності xUnit показує явний `Skipped`. Прибирається на етапі 4 (`ToolLocator`, керована бібліотека для тексту PDF). У runtime-образі застосунку Dockerfile встановлює `postgresql-client-17`.
