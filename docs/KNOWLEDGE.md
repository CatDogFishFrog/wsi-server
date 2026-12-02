# База знань розробника

Інженерний довідник: реєстр версій, факти про сервер і його виміри, нюанси, які легко зламати, і рецепти «як додати…».
Тут немає журналу прогресу (`02-SERVER-FIX-TASKS.md`), опису архітектури (`ARCHITECTURE.md`) і боргу (`TECH-DEBT.md`).

## Де що шукати

| Що | Де |
|---|---|
| Вимоги й рішення власника | `02-SERVER-FIX-TZ.md` (що і навіщо) |
| Порядок робіт і прогрес | `02-SERVER-FIX-TASKS.md` (як і в якій послідовності) |
| Алгоритм пошуку й тестові вектори | ТЗ, Додаток A; тести `SearchVectorTests`, `SearchApiVectorTests` |
| Seed (довідники, категорії, одиниці) | код `Seed.cs`, тест `Seed_reference_data_matches_the_specification` |
| Правила, закладені значення й ліміти | ТЗ, розд. 6 (6.4, 6.5) |
| Змінні середовища | ТЗ, Додаток B; `.env.example`; `WsiConfigValidator.KnownKeys` |
| Коди помилок, ендпоінти | ТЗ, Додатки C і D |
| Прийняті припущення щодо Server API, зміни для клієнтів | `CONTRACT-CHANGES.md` (CC-01…CC-29) |
| Повний контракт для клієнтів | `API-CONTRACT.md` з'явиться на етапі 18. До того єдиний повний опис ендпоінтів — `archive/00-API-CONTRACT.md` (без змін CC-01…CC-29); поведінку підтверджують код і тести |
| Як підняти БД і запустити тести | `DEVELOPMENT.md` |
| Архітектура й внутрішні рішення | `ARCHITECTURE.md` |
| Відкритий технічний борг | `TECH-DEBT.md` |
| Докази виконання | `../ACCEPTANCE.md`, `../LIVE_CHECKLIST.md`, `test-runs/` |

## Реєстр версій

Підтверджено власником `2026-11-30`. Це **єдине** місце з номерами версій (R-9): інші документи на нього посилаються. Пакет, який
з'являється пізніше, перевіряється за критеріями R-9 і додається сюди в момент появи. `dotnet list Wsi.slnx package --vulnerable
--include-transitive` на момент підтвердження не показав відомих вразливостей.

| Позиція | Версія | Примітка |
|---|---:|---|
| .NET SDK | 10.0.404 | `global.json`, `rollForward: latestPatch`. Образ: `mcr.microsoft.com/dotnet/sdk:10.0.404-noble@sha256:cd28130a4da76d2dc11c360b6d9f18c673d6fe15252f91c073ba358a1318cfb0`. |
| .NET / ASP.NET Core runtime | 10.0.15 | Образ: `mcr.microsoft.com/dotnet/aspnet:10.0.15-noble@sha256:f7b58ba6e8f2cbe11c3cb58e8a5f5f2a077834095e24f21e6eb969ab4f9eb4bf`. .NET 11+ заборонений (E-2). |
| Образ WSI API | 1.0.2 | `wsi-server:1.0.2`; джерело версії — `<Version>` у [`src/Wsi.Api/Wsi.Api.csproj`](../src/Wsi.Api/Wsi.Api.csproj). Збірка `linux/amd64`: 438 345 734 байти (базова лінія для порівняння після етапу 7). |
| Проєкт `Wsi.Api` | 1.0.2 | Версії проєктів незалежні, задаються в їхніх `.csproj`. |
| Проєкт `Wsi.Application` | 1.0.2 | |
| Проєкт `Wsi.Infrastructure` | 1.0.1 | |
| Проєкт `Wsi.Domain` | 1.0.1 | |
| Проєкт `Wsi.Tests` | 1.0.2 | |
| PostgreSQL image (сервер і тести) | 17.6 | `postgres:17.6@sha256:b86568d3e0fe1dfaeff52714f9da36f206a30e4c49131b82bf96982d78627409`. Інструменти `pg_dump`, `pg_restore`, `psql` у ньому теж 17.6. |
| PostgreSQL client у образі API | 17.12 | Пакет `postgresql-client-17` із PGDG (див. «Docker і образ»); `pg_dump --version` у контейнері `api` → 17.12. |
| `Npgsql` | 10.0.4 | Прямий пакет `Wsi.Infrastructure`. |
| `QRCoder` | 1.9.0 | Прямий пакет `Wsi.Infrastructure`. |
| `PdfPig` | 0.1.16 | Лише `Wsi.Tests` (текст PDF); Apache-2.0. |
| `SixLabors.ImageSharp` | 4.1.4 | Прямий пакет; тимчасово за рішенням власника, видалити на етапі 7 (`TECH-DEBT.md`). |
| `Microsoft.NET.Test.Sdk` | 18.12.0 | Тестовий проєкт. |
| `xunit.v3` | 4.0.3 | Тестовий фреймворк. |
| `xunit.runner.visualstudio` | 4.0.1 | `PrivateAssets=all`. |

Образи в `Dockerfile`, `compose.yaml` і `tests/compose.tests.yaml` закріплені як `tag@sha256`, значення збігаються з таблицею.
Лінії `…:10.0` без патча не використовуються.

Транзитивні пакети не пінуються нами; актуальний список — `dotnet list Wsi.slnx package --include-transitive`. Знято 2026-11-30:
`Microsoft.Win32.SystemEvents` 6.0.0, `System.Drawing.Common` 6.0.0, `System.IO.Hashing` 8.0.0 (runtime);
`Microsoft.ApplicationInsights` 2.23.0, `Microsoft.Bcl.AsyncInterfaces` 6.0.0, `Microsoft.CodeCoverage` 18.12.0,
`Microsoft.Extensions.DependencyInjection.Abstractions` 10.0.0, `Microsoft.Extensions.Logging.Abstractions` 10.0.0,
`Microsoft.Testing.Extensions.Telemetry` / `…TrxReport.Abstractions` / `Microsoft.Testing.Platform` / `…Platform.MSBuild` 2.5.2,
`Microsoft.TestPlatform.ObjectModel` / `…TestHost` 18.12.0, `Microsoft.Win32.Registry` 5.0.0, `System.Security.AccessControl` 6.0.1,
`xunit.analyzers` 2.3.0 і компоненти `xunit.v3` 4.0.3 (тести).

## Платформа сервера

Мінімальна підтримувана платформа (ТЗ §2.1). Перевірено 2026-11-30 — 2026-12-01.

- CPU Intel Core 2 Duo T7700 без SSE4/POPCNT; RAM 3.8 GiB; SSD 223,6G, розділ `/` — 219,6G (значення `216 GB` з `df -h /` — розмір файлової системи, не диска). Docker Engine 29.5.3, Compose 5.1.4; на хості працюють ще 10 контейнерів інших служб.
- .NET 10 працює на цьому CPU: у `dotnet/sdk:10.0` `dotnet new console` 3,48 с, restore 0,17 с, `dotnet run` 7,87 с, помилок CPU/JIT немає. .NET 11+ неможливий (E-2).
- Доступ і розкладка: SSH `main@homeserver`; каталог розгортання `/home/main/wsi-server` (не git-репозиторій; образ доставляє власник). Проєкт Compose `wsi`, контейнери `wsi-api-1` і `wsi-db-1`. `WSI_VERSION` задається лише на сеанс SSH (`WSI_VERSION=1.0.2 docker compose …`).
- Власники й права: API працює як `1000:1000`, PostgreSQL — `999:999`. `.env` — `600 1000:1000`; `data/`, `data/files`, `data/backups` — `755 1000:1000`; `data/postgres` — `700 999:0`. Каталог `data/backups` змонтовано в `db` як `/backups` лише для читання.
- Порт `9992` публікується контейнером `wsi-api-1` (`0.0.0.0` і `[::]`); після `docker compose stop` він вільний. База порт не публікує.
- Стан розгортання на 2026-12-01: образ `wsi-server:1.0.2`, `.Id` = `sha256:5048072a8f9d9a32334b150641efe3e77acea02cef69f0edd056c8e55ac72e01`; `restart: unless-stopped` підіймає обидва сервіси після перезавантаження хоста (`LIVE_CHECKLIST.md`, A).
- Seed після першого старту: `attributeDef` 81, `category` 54, `dimension` 14, `measureUnit` 43, `uom` 9.
- На хості немає `rsync` (для копіювання `data/files` використовували `cp -a`).

### Відомі проблеми Docker на цьому сервері

- `Permission denied` на `data/files` — каталоги створені Docker або `sudo` належать `root:root`, а API працює як `APP_UID:APP_GID`. Рішення: `chown` на `APP_UID:APP_GID` (`1000:1000`); `data/` теж має бути доступним для користувача, що розгортає. Повідомлення в журналі API називає шлях і причину.
- Скрипти, що виконуються через SSH, мають бути з LF без BOM і запускатися як `/bin/sh -eu -s` (CRLF дає `set: not found`). Вивід `docker compose ps` через SSH із Windows може містити зайвий `\r`.
- Порти ізольованих Compose-проєктів динамічні: визначати через `docker port` **після** старту API, не до перезапуску (інакше `connection refused`).

## Виміри (ПК, Windows 10)

Дата `2026-11-30`; commit `7ba5895`; runtime .NET 10.0.15; PostgreSQL 17.6 у Docker. Кожен сценарій — три прогони (сирі часи й середнє).

| Сценарій | Прогони (мс) | Середнє (мс) | Методика |
|---|---|---:|---|
| Старт хоста | 7349.1, 3913.9, 3155.2 | 4806.1 | `TestServer.InitializeAsync`; тимчасова БД, старт застосунку й seed до готовності. |
| Паралельні push 8×10 | 2895.2, 1907.9, 1643.1 | 2148.7 | Вісім клієнтів по 10 послідовних stock-мутацій; час включає логін. |
| `changes` на 20k записів | 439.0, 509.1, 497.1 | 481.7 | Після додавання 20 000 локацій; читання всіх сторінок API. |
| Імпорт 1000 рядків | 31168.2, 27561.3, 26288.8 | 28339.4 | Завантаження CSV, створення завдання, час до успішного завершення. |

Пошук на 20 000 предметів (in-memory, `SearchPerformanceTests`): побудова індексу 1139 мс, середній запит 36.8 мс, p95 104.1 мс,
максимум 107.2 мс. Тест вимагає p95 < 100 мс і на цьому ПК падає; поріг не змінюється (`TECH-DEBT.md`, етапи 14–15).

## Виміри на цільовому сервері

`homeserver`, 2026-12-01, API 1.0.2 на наявних контейнерах і даних.

| Показник | Результат |
|---|---|
| Від `compose up` до `healthy` API | 13 071 мс |
| Перший запит з хоста після `healthy` (`GET http://127.0.0.1:9992/healthz`) | HTTP 200, 11,883 мс (TTFB 11,796 мс) |
| Пам'ять API до → після 50 запитів | 47,22 → 53,66 MiB (ліміт 1 GiB) |
| Пам'ять БД до → після 50 запитів | 22,80 → 23,09 MiB (ліміт 768 MiB) |
| CPU у спокої, 180 с, 88 знімків `docker stats` (мін / середнє / макс) | API 1,54 / 2,97 / 41,15 %; БД 0,88 / 3,24 / 13,03 % (100 % = один логічний CPU) |

### Холодний старт на homeserver

- **Холодний старт.** Методика: після `docker compose stop` порт `9992` вільний; `up -d --no-build --no-recreate --pull never`; `healthy` опитувався кожні 250 мс (похибка — інтервал і час команд); кеш ОС не скидали. Звідси `start_period` = 2 × 13 071 = **26 142 мс**: значення `26s142ms` є в локальному `Dockerfile`, а контейнер на сервері досі має `90s` (образ не перезбирали).

### Пам'ять, CPU, healthcheck

- **Healthcheck:** API кожні 60 с (`timeout` 10 с, `retries` 3), БД кожні 5 с; `RestartCount=0`. Піки CPU не відокремлено від клієнтської й фонової активності, тож для зміни інтервалів або лімітів підстав немає — нічого не змінювали.
- **50 запитів:** штатний вхід, 50 послідовних `GET /api/v1/status` через loopback → 50× HTTP 200 за 0,304 с, вихід → 204. Пароль передавали з контейнера через pipe, не виводили й не записували.
- **`free -h`, до → після** (total / used / free / shared / buff-cache / available): 3.8 GiB / 2.2 GiB / 294 MiB / 75 MiB / 1.7 GiB / 1.6 GiB → 3.8 GiB / 2.2 GiB / 273 MiB / 75 MiB / 1.7 GiB / 1.6 GiB; swap 4.0 GiB / 99 MiB / 3.9 GiB в обох знімках. Тиску на пам'ять хоста не видно.

## Вибір бібліотеки зображень (IMG-2): таблиця критеріїв

Заповнюється по ходу етапу 6 (`02-SERVER-FIX-TASKS.md`, 6.2). Критерії — ТЗ, IMG-2 (усі обов'язкові). Вердикт — лише «проходить» / «не проходить» (без «частково»), з фактом і датою вимірювання. `⏳ N` — ще не виміряно; N — підзадача, яка це заповнює. Кандидат B не досліджується, якщо A проходить усе (6.6.2).
Корпус для вимірювань: `tools/images/make-corpus.ps1`, опис файлів — `tools/images/README.md`.

| № | Критерій (поріг) | A: libvips (Debian, процес `vipsthumbnail`/`vipsheader`) | B: Magick.NET (запасний) |
|---|---|---|---|
| 1 | Формати: JPEG, PNG, WebP, GIF (1-й кадр), BMP, HEIC/HEIF (у т. ч. iPhone/HEVC) | ⏳ 6.3.2, 6.3.3 | ⏳ 6.4 (лише якщо A не проходить) |
| 2 | EXIF-орієнтація застосована; `width`/`height` — після орієнтації | ⏳ 6.3.3 | ⏳ 6.4 |
| 3 | Мініатюри 256 і 1024: у квадрат, без збільшення, пропорції; JPEG Q≈82 або PNG при прозорості | ⏳ 6.3.3 | ⏳ 6.4 |
| 4 | Працює на CPU без SSE4/AVX (запуск на сервері, Core 2 Duo) | ⏳ 6.3.7 | ⏳ 6.4 |
| 5 | Пам'ять ≤ 300 МіБ на JPEG 50 Мп; 12 Мп ≤ 5 с; пам'ять великого HEIC 50 Мп — окремо | ⏳ 6.3.4 | ⏳ 6.4 |
| 6 | Немає невиправлених відомих вразливостей на дату вибору | ⏳ 6.5 | ⏳ 6.5 |
| 7 | Ліцензія дозволяє закрите приватне використання без платежів | ⏳ 6.5 / 6.6 | ⏳ 6.6 |
| 8 | Збій/зависання декодера не валить сервер; таймаут ≈ 60 с і ліміт пам'яті | ⏳ 6.3.5, 6.3.6 | ⏳ 6.4 |
| + | Зручність на Windows (тай-брейкер: тести без Docker, `IMAGE_TOOLS_DIR`) | ⏳ 6.6 | ⏳ 6.6 |

## Нюанси, які легко зламати

### Дані й синхронізація

- **`JsonNode` і числа.** Значення, створене в коді з `int`, не читається через `TryGetValue<long>` без перетворення; `JsonX.Long` це враховує. Ідентифікатори й decimal зберігаються рядками (`JsonValue.Create(string)`), не `Guid`. Не кладіть у `JsonObject` вузол, що вже має батька — `DeepClone()`.
- **Npgsql позиційні параметри** (`$1…`): у запиті не змішуйте їх з іменованими. Тип `null` визначається контекстом SQL.
- **`rev` унікальний** (`ux_entities_rev`) і виділяється лише під глобальним замком записів. Не додавайте запис у обхід `EntityWriter`/`ITx`.
- **Purge не змінює `rev`**; tombstone лишається, `data` стає `{}`, `purged = true`; усі `ListAsync` виключають purged.
- **Детерміновані id:** `stockEntry` = `UUIDv5(NS, "stockEntry:<item>:<location|none>")`; `projectLine`, створений сервером, = `UUIDv5(NS, "projectLine:<project>:<item>")`; рядки й екземпляри від `purchase.receive` — від `mutationId`. Простір імен — `Ids.Namespace`.
- **Історія для змін-наслідків** пишеться для всіх типів, крім `stockEntry` і `stockOperation`. Конфлікти для оновлення визначаються за історією, тож нове поле, яке змінює сервер, потрапить у можливі конфлікти.
- **Пошуковий індекс** будується ліниво: перший пошук після зміни платить за перебудову (виміри — вище).
- **Природне сортування** (`NaturalComparer`): NFKC + нижній регістр, числа порівнюються як числа, решта — за кодом символа.
- **Довжини полів:** див. CC-02…CC-04 у `CONTRACT-CHANGES.md`.

### HTTP і безпека

Дизайн (secure-by-default, заголовки, обмежувач входу, CSP) — `ARCHITECTURE.md`, розд. 9–10. Що легко зламати:

- **Не перевіряйте шлях рядком.** Маршрутизація ASP.NET Core нечутлива до регістру: перевірка `StartsWith("/api/v1/")` (так працював старий `AuthMiddleware`) обходиться запитом `/API/V1/…`. Авторизація лишається лише за метаданими ендпоінта.
- **Сторожові тести** в `AuthAndProtocolTests` перебирають усі маршрути з `EndpointDataSource` у трьох формах шляху. `Protected_api_route_count_is_complete` очікує 22 захищені маршрути (25 мінус 3 публічні): новий ендпоінт без явного рішення «публічний чи ні» його ламає.
- **Час у тестах обмежувача входу** задає `IClock`/`ManualClock`; реального очікування немає.
- **Тест `/healthz`** (`HealthDatabaseTests`) має власні хост і БД: він вимикає з'єднання через `ALTER DATABASE … ALLOW_CONNECTIONS false` і завершення сесій; пул відновлюється до 5 с. Не переносьте його в клас із спільною БД.
- **Секрети в логах:** тест перехоплює консольний вивід (`Console.SetOut`) у сценарії «логін → запит → logout → невдалий логін» і шукає пароль, токен і заголовок `Authorization`.

### Конфігурація і старт

Дизайн (fail-fast, порядок старту) — `ARCHITECTURE.md`, розд. 11. Що легко зламати:

- **Версія сервера** — одна: `<Version>` у `src/Wsi.Api/Wsi.Api.csproj` (не `Directory.Build.props`). `WsiHost.ServerVersion` читає `AssemblyInformationalVersion` без `+commit`; тест `Meta_server_version_equals_the_build_version` звіряє `/meta.serverVersion` з цим значенням і для пошуку каталогу піднімається до файла `Wsi.slnx`. Версія Server API — константа `WsiHost.ServerApiVersion`.
- **Коди виходу:** `78` — недійсна конфігурація (`ConfigurationException`, `Program.Main` друкує всі помилки в `stderr`); `70` — БД недосяжна до вичерпання `DB_STARTUP_TIMEOUT_SECONDS` (`DatabaseUnavailableException`; спроби виводяться як `WARN`).
- **Дефолти застосовуються лише до відсутніх ключів**, не до порожніх чи недійсних значень. Дефолт `DB_HOST` — `db`; `PG_DUMP_PATH` — команда `pg_dump` із `PATH`, а явно заданий шлях має бути наявним виконуваним файлом; `FILES_DIR`/`BACKUPS_DIR` — `/data/files`, `/data/backups`; їх перевіряють створенням і записом тимчасового файла.
- **Ключі:** канонічний ключ порту — `HTTP_PORT` (`PORT` видалено). `DB_CONNECTION_STRING` і тестові override не входять до Додатка B: поза compose вони дозволені лише в тестах або для сумісних запусків із явним рядком підключення. Перелік ключів — `WsiConfigValidator.KnownKeys`; тест `EnvExample_matches_validator_known_keys` звіряє його з `.env.example`.
- **Cron:** `MaintenanceService` не вимикає розклад мовчки й не підставляє UTC для невідомого `TZ` — недійсні значення зупиняє валідатор. Розклад у місцевому часі: на переході літній/зимовий час «пропущена» хвилина може пропустити запуск (`TECH-DEBT.md`, етап 13).
- **Docker:** базовий образ задає `HTTP_PORT=9992` і `ASPNETCORE_HTTP_PORTS=9992`; `WsiHost` читає `HTTP_PORT`, коли немає зовнішньої конфігурації адрес (у тестах це може бути порт `0`).

### Docker і образ

- **Клієнт PostgreSQL:** на Ubuntu Noble amd64 штатні джерела пропонують `postgresql-client-16`, а `apt-get -s install postgresql-client-17` повертає `Unable to locate package`. Для бекапів потрібен `pg_dump` 17, тому `Dockerfile` підключає `noble-pgdg` із `signed-by` і перевіряє SHA-256 ключа `ACCC4CF8.asc`; при ротації ключа нову суму треба перевірити перед оновленням. Базові образи — Ubuntu Noble замість Debian 13 (рішення власника, ТЗ §4.4).
- **Користувач:** базовий образ `aspnet` має `APP_UID=1654`; `compose.yaml` перевизначає користувача на `APP_UID:APP_GID` з `.env`, щоб збігатися з bind-mount-ами. `ENTRYPOINT` в exec-формі, списки apt очищено, образ лише `linux/amd64` (`platform: linux/amd64` у compose).
- **`HEALTHCHECK`:** `dotnet Wsi.Api.dll --healthcheck` → `WsiHost.HealthCheckAsync` робить `GET /healthz` на `localhost:HTTP_PORT` — HTTP без `TLS_CERT_PATH`, HTTPS із непорожнім (рішення власника). Код виходу 0 для HTTP 2xx, 1 для іншої відповіді, помилки з'єднання й таймауту (4 с у клієнті). Параметри: інтервал 60 с, `timeout` 10 с, `retries` 3, `start_period` — див. «Холодний старт».
- **Ресурси:** `mem_limit` `api` 1g, `db` 768m; PostgreSQL: `shared_buffers=128MB`, `effective_cache_size=512MB`, `work_mem=8MB`, `maintenance_work_mem=64MB`, `max_connections=50`; пул API `MaxPoolSize=30` (`WsiHost.BuildConnectionString`). Це значення для мінімальної платформи; виміри не виявили потреби їх змінювати.
- **Тестова БД** (`tests/compose.tests.yaml`): порт лише на loopback `55433`, `fsync=off`, `max_connections=300`, дані в `tmpfs`.

### Тести

- **Інструменти:** PDF-текст читає PdfPig (`PdfText.Extract`) лише в `Wsi.Tests`; `ToolLocator` має детермінований порядок пошуку клієнтських інструментів PG 17 і Docker-launcher для Windows; тест без потрібного інструмента падає, а не пропускається. Деталі й змінні — `DEVELOPMENT.md`.
- **Фікстури зображень** — закомічені файли в `tests/Wsi.Tests/assets/images` (малі згенеровані — ≤ 200 КБ; HEIC від власника — 2,7–7,4 МБ, `heic1`…`heic4`); тести їх не генерують. `corrupt.jpg` — обрізаний JPEG, який поточний декодер ImageSharp **відновлює** (мініатюра створюється); `not-an-image.jpg` лишається без мініатюри. Після заміни декодера на етапі 7 очікування для `corrupt.jpg` слід звірити з поведінкою нового декодера, не припускаючи `hasThumbnail=false`. HEIC-фікстури (4 файли власника, OnePlus 11; EXIF без GPS) уже в теці, мініатюри для них з'являться на етапі 7.
- **`TestServer.InitializeAsync`** вимагає PostgreSQL ≥ 17 (`SHOW server_version_num` ≥ `170000`).

## Відомі обмеження

Свідомі рішення власника (ТЗ, розд. 9 і 4.2); користувачам вони описані в `README.md`.

- Облік спроб входу — за IP TCP-з'єднання, не за `X-Forwarded-For` (N-11, CC-21): за зворотним проксі клієнти ділять ліміт.
- Експорт CSV не екранує клітинки, що починаються з `=`, `+`, `-`, `@` (Excel сприймає їх як формули; N-13) — це зберігає round-trip імпорту.
- Лише `linux/amd64` (E-1); .NET 11+ і EF 11 на мінімальній платформі неможливі (E-2).
- Ручні бекапи за терміном не видаляються; `BACKUP_KEEP` діє лише на автоматичні.
- Етикетки: звичайний текст без складного шейпінгу й кернінгу.
- Один екземпляр сервера (`ARCHITECTURE.md`, розд. 14).

## Як додати…

- **Поле сутності:** `Schemas.cs` (специфікація поля) → за потреби правило в `EntityRules.cs` → тест. Міграція не потрібна (дані в `jsonb`), клієнти бачать поле після синхронізації; нові nullable-поля `ApplyDefaults` виставляє лише для нових записів — для старих додайте міграцію даних.
- **Тип сутності:** `EntityTypes`, схема в `Schemas.cs`, клас правил, реєстрація в `ServiceRegistration`, за потреби — у `CatalogModel.TrackedTypes`. Узгодьте з Server API.
- **Ендпоінт:** `Endpoints.cs` (з `.Op("опис")` — потрапить в OpenAPI), бізнес-логіка — сервіс у Application. Без `.AllowAnonymous()` маршрут автоматично захищений; кількість захищених маршрутів у тесті `Protected_api_route_count_is_complete` оновіть. Зміна форми API — запис у `CONTRACT-CHANGES.md`.
- **Змінна середовища:** запис у `WsiConfigValidator.KnownKeys` (ключ, дефолт, правило, опис), `.env.example`, ТЗ Додаток B, таблиця в `docs/README.md`, за потреби `compose.yaml`.
- **Міграція:** новий `NNN_назва.sql` у `Migrations/` (вбудовується автоматично; застосовані не редагуйте).
- **Фонове завдання:** `IJobHandler` + реєстрація в DI; постановка — `IJobQueue.EnqueueAsync`.
- **Подія:** `ITx.Emit(...)` + `IEventSubscriber` (ідемпотентний).
