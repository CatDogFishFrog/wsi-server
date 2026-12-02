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
| [NetVips](https://www.nuget.org/packages/NetVips) | 3.2.0 | Прямий пакет `Wsi.Infrastructure` (біндинг до libvips). Рівно 3.2.0 за рішенням власника (2026-12-02) до виходу 3.3.0; оновлення — окремою задачею. Відомі вразливості не блокують (рішення власника). [IMG-2](../02-SERVER-FIX-TZ.md#44-обробка-зображень). |
| `PdfPig` | 0.1.16 | Лише `Wsi.Tests` (текст PDF); Apache-2.0. |
| `NetVips.Native.win-x64` | 8.18.8 | Лише `Wsi.Infrastructure`, `tools/images` і лише на Windows-машинах розробника (умова в `csproj`); вбудована libvips тієї ж версії, що й у образі. Декодера HEVC (HEIC) там не очікується — не перевірено. На Linux і в образі пакет не використовується. |
| libvips у образі API | 8.18.8 | Збирається з вихідників у стадії `vips` файлу `Dockerfile` (`vips-8.18.8.tar.xz`, SHA-256 звірено за `.sha256sum` релізу). Свідомо не 8.19.x (останній реліз): NetVips 3.2.0 розрахований на 8.18, 8.19 — після виходу NetVips 3.3.0. Пакети Ubuntu Noble (libvips 8.15.1, libheif 1.17.x) не використовуються. Лише JPEG, PNG, WebP, GIF, HEIF, ImageMagick (BMP); решта необов’язкових бібліотек вимкнена. NetVips 3.2.0 вимагає ≥ 8.15; код вимагає ≥ 8.18 (`MinLibvipsMinor`). |
| libheif у образі API | 1.23.7 | Вихідники в тій самій стадії `vips` (SHA-256 у `Dockerfile`). HEVC-декодер libde265 вбудований у libheif (`WITH_LIBDE265_PLUGIN=OFF`, завантаження плагінів вимкнене), тому окремого плагіна немає й розбіжність версій libheif/плагіна неможлива; сама `libde265.so` усе одно потрібна (libheif підключає її динамічно). У Debian/Ubuntu це окремий пакет `libheif-plugin-libde265`, без якого HEVC не працює. |
| libde265 у образі API | 1.1.3 | Вихідники в тій самій стадії `vips` (SHA-256 у `Dockerfile`). Версія 1.0.x і Noble-пакет `libde265-0` не використовуються. |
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

### Базовий прогін ImageSharp (6.3, історичний: пакет видалено на етапі 7)

2026-12-02, `homeserver`, Intel Core 2 Duo T7700 @ 2,40 ГГц, .NET 10.0.15. `wsi-server:1.0.2`, локальний ID образу `sha256:5048072a8f9d9a32334b150641efe3e77acea02cef69f0edd056c8e55ac72e01`; SHA-256 ImageSharp 4.1.4 збігається зі збіркою репозиторію: `f3df0ff546c4d2ac267eb3f43593e6c6543c8ed600137da3d56dc00c4fe4262c`. `sha256sum -c SHA256SUMS` у `/tmp/imgspike` підтвердив усі 17 файлів; SHA-256 самого списку: `0fd20bc1998c4354e0a73712cc58c6e6cb8ec061d76f70cea9a85fe45ac5bc6b`.

Артефакти на сервері: `/tmp/imgsharp-baseline.xMcFRX/{Probe.cs,Probe.dll,Probe.runtimeconfig.json,SixLabors.ImageSharp.dll,System.IO.Hashing.dll,run.sh,baseline.log,corrected.log}`. `corrected.log` замінює рядки PNG та обрізаного JPEG з першого логу: у початковому стенді бракувало `System.IO.Hashing` 8.0.0. Режим `run` виконує вилучений без зміни алгоритму блок із [Processing.cs](../src/Wsi.Infrastructure/Processing.cs): один кадр, RGBA, `AutoOrient`, Lanczos3, скан альфи, JPEG Q82 або PNG. Це не повний `AttachmentProcessingHandler`: без БД, сховища застосунку та оновлення сутності; коди повернення належать стенду. Режим `limit` є окремою прямою пробою бібліотеки, не поведінкою застосунку.

Один послідовний вимір на файл. Окремі контейнери `docker run --pull never --network none --read-only --memory 384m --memory-swap 384m --cpus 1 --pids-limit 48`, без capabilities, з `no-new-privileges`, входом лише для читання й `/out` у tmpfs 32 МіБ. `timeout -k 1` на 60 с для звичайних файлів і 8 с для великого PNG. Wall включає запуск і вихід контейнера; CPU і peak RSS звітує процес .NET (`TotalProcessorTime`, `PeakWorkingSet64`), з його стартом та перевіркою заголовків виходу. Це не вимір усієї cgroup.

| Файл | Розмір після EXIF | Вихід 256 / 1024 | Wall, мс | CPU, мс | Peak RSS, KiB |
|---|---|---|---:|---:|---:|
| `jpeg-12mp-orient-1.jpg` | 4000×3000 | JPEG 256×192 / 1024×768 | 10579 | 9728 | 107028 |
| `jpeg-12mp-orient-3.jpg` | 4000×3000 | JPEG 256×192 / 1024×768 | 10708 | 9886 | 142848 |
| `jpeg-12mp-orient-6.jpg` | 3000×4000 | JPEG 192×256 / 768×1024 | 11062 | 10248 | 142896 |
| `jpeg-12mp-orient-8.jpg` | 3000×4000 | JPEG 192×256 / 768×1024 | 10738 | 9920 | 142624 |
| `jpeg-50mp.jpg` | 8192×6144 | JPEG 256×192 / 1024×768 | 34580 | 31962 | 263712 |
| `png-alpha.png` | 3000×2000 | PNG 256×171 / 1024×683 | 5150 | 4631 | 89268 |
| `png-opaque.png` | 3000×2000 | JPEG 256×171 / 1024×683 | 5838 | 5183 | 85752 |
| `webp-12mp.webp` | 4000×3000 | JPEG 256×192 / 1024×768 | 12131 | 10992 | 144944 |
| `gif-animated-3-frames.gif` | 640×480 | JPEG 256×192 / 640×480 (без збільшення) | 1321 | 868 | 56528 |
| `bmp-24bit.bmp` | 2000×1500 | JPEG 256×192 / 1024×768 | 3511 | 3017 | 72340 |
| `heic1.heic` | — | `UnknownImageFormatException` | 751 | 247 | 41004 |
| `heic2.heic` | — | `UnknownImageFormatException` | 700 | 239 | 40752 |
| `heic3.heic` | — | `UnknownImageFormatException` | 697 | 225 | 40756 |
| `heic4.heic` | — | `UnknownImageFormatException` | 673 | 226 | 41052 |
| `not-an-image.jpg` | — | `UnknownImageFormatException` | 659 | 222 | 40480 |
| `jpeg-truncated.jpg` | 4000×3000 | PNG 256×192 / 1024×768; декодер прийняв обрізаний файл | 7575 | 6710 | 105496 |
| `png-bomb.png` | — | `137`, `OOMKilled=true`, `wrapper_alive=yes` | 1110 | — | — |

Контроль часу: `timeout -k 1 1` для EXIF-6 → `124`, `OOMKilled=false`, `wrapper_alive=yes`, 1434 мс wall. Окремий ручний `kill -9` не виконувався. Прямий `Image.Identify` і пробний поріг 60 000 000 пікселів: PNG 30 000×30 000 відхилено (`3`, 726 мс wall, 273 мс CPU, 45344 KiB RSS); JPEG 8192×6144 пропущено (`0`, 735 мс wall, 254 мс CPU, 40888 KiB RSS). У поточному процесорі немає такої перевірки; незахищеного запуску поза cgroup не було. Успішні запуски підтверджують сумісність виміряного шляху з цим CPU. Напрям поворотів EXIF і вміст кадру не звіряли попіксельно; метрики для примусово завершених процесів недоступні. libvips не запускали.

Заповнюється по ходу етапу 6 (`02-SERVER-FIX-TASKS.md`, 6.2). Критерії — ТЗ, IMG-2 (усі обов'язкові). Вердикт — лише «проходить» / «не проходить» (без «частково»), з фактом і датою вимірювання. `⏳ N` — ще не виміряно; N — підзадача, яка це заповнює. Кандидат B не досліджується, якщо A проходить усе (6.6.2).

### Пакети libvips (6.3.1)

02.12.2026, `main@homeserver`: чистий одноразовий `docker run --rm` з `debian:13-slim` (Debian 13.8, amd64, digest `sha256:8aa5a7bf5a1955bddbe7d74fcdd0b91ab30e74362a8b73af672b0481b35b44a0`). Після `apt-get update` виконано симуляцію та встановлення `apt-get install -y --no-install-recommends libvips-tools libheif-plugin-libde265`. APT: 133 нові пакети, 0 оновлено, 46.8 MB архівів, 157 MB додаткового дискового простору за оцінкою APT. `du -sx -B1 /usr`: 81 199 104 → 232 378 368 байтів (приріст 151 179 264 байти; не розмір шару Docker). `vips --version`: `vips-8.16.1`; версії пакетів: `libvips-tools` — `8.16.1-1+deb13u2`, `libheif-plugin-libde265:amd64` — `1.23.6-2~deb13u1`. Формати й декодування не перевіряли.

Повний список доданих пакетів із різниці відсортованих знімків `dpkg-query -W` (`comm --check-order -13`; кількість збігається з APT):

```text
adduser, dirmngr, fontconfig, fontconfig-config, fonts-dejavu-core, fonts-dejavu-mono
gnupg, gnupg-l10n, gpg, gpg-agent, gpgconf, gpgsm, imagemagick-7-common
libaec0:amd64, libarchive13t64:amd64, libassuan9:amd64, libatomic1:amd64, libbrotli1:amd64
libcairo-gobject2:amd64, libcairo2:amd64, libcfitsio10t64:amd64, libcgif0:amd64, libcom-err2:amd64
libcurl3t64-gnutls:amd64, libcurl4t64:amd64, libdatrie1:amd64, libdav1d7:amd64, libde265-0:amd64
libdeflate0:amd64, libexif12:amd64, libexpat1:amd64, libffi8:amd64, libfftw3-double3:amd64
libfontconfig1:amd64, libfreetype6:amd64, libfribidi0:amd64, libgcrypt20:amd64, libgdk-pixbuf-2.0-0:amd64
libgdk-pixbuf2.0-common, libglib2.0-0t64:amd64, libgnutls30t64:amd64, libgomp1:amd64, libgpg-error0:amd64
libgpgme11t64:amd64, libgpgmepp6t64:amd64, libgraphite2-3:amd64, libgssapi-krb5-2:amd64, libharfbuzz0b:amd64
libhdf5-310:amd64, libheif-plugin-dav1d:amd64, libheif-plugin-libde265:amd64, libheif1:amd64, libhwy1t64:amd64
libidn2-0:amd64, libimagequant0:amd64, libimath-3-1-29t64:amd64, libjbig0:amd64, libjpeg62-turbo:amd64
libjxl0.11:amd64, libk5crypto3:amd64, libkeyutils1:amd64, libkrb5-3:amd64, libkrb5support0:amd64
libksba8:amd64, liblcms2-2:amd64, libldap2:amd64, liblerc4:amd64, liblqr-1-0:amd64, libltdl7:amd64
libmagickcore-7.q16-10:amd64, libmatio13:amd64, libncursesw6:amd64, libnghttp2-14:amd64, libnghttp3-9:amd64
libngtcp2-16:amd64, libngtcp2-crypto-gnutls8:amd64, libnpth0t64:amd64, libnspr4:amd64, libnss3:amd64
libopenexr-3-1-30:amd64, libopenjp2-7:amd64, libopenslide0, libp11-kit0:amd64, libpango-1.0-0:amd64
libpangocairo-1.0-0:amd64, libpangoft2-1.0-0:amd64, libpixman-1-0:amd64, libpng16-16t64:amd64
libpoppler-glib8t64:amd64, libpoppler147:amd64, libpsl5t64:amd64, libpython3-stdlib:amd64
libpython3.13-minimal:amd64, libpython3.13-stdlib:amd64, libraw23t64:amd64, libreadline8t64:amd64
librsvg2-2:amd64, librtmp1:amd64, libsasl2-2:amd64, libsasl2-modules-db:amd64, libsharpyuv0:amd64
libspng0:amd64, libssh2-1t64:amd64, libsz2:amd64, libtasn1-6:amd64, libthai-data, libthai0:amd64
libtiff6:amd64, libunistring5:amd64, libvips-tools, libvips42t64:amd64, libwebp7:amd64, libwebpdemux2:amd64
libwebpmux3:amd64, libx11-6:amd64, libx11-data, libxau6:amd64, libxcb-render0:amd64, libxcb-shm0:amd64
libxcb1:amd64, libxdmcp6:amd64, libxext6:amd64, libxml2:amd64, libxrender1:amd64, media-types, netbase
pinentry-curses, python3, python3-minimal, python3.13, python3.13-minimal, readline-common, shared-mime-info
```
Корпус для вимірювань: `tools/images/make-corpus.ps1`, опис файлів — `tools/images/README.md`.

Стовпець A нижче описує лише Debian 8.16.1; позначки очікування в стовпці B означають «не перевірено: пропущено за рішенням власника». Ціль міграції визначено в [IMG-2](../02-SERVER-FIX-TZ.md#44-обробка-зображень).

| № | Критерій (поріг) | ImageSharp (базовий) | A: libvips (Debian, процес `vipsthumbnail`/`vipsheader`) | B: Magick.NET (запасний) |
|---|---|---|---|---|
| 1 | Формати: JPEG, PNG, WebP, GIF (1-й кадр), BMP, HEIC/HEIF (у т. ч. iPhone/HEVC) | не проходить: 4 HEIC відхилено, 02.12.2026 | проходить: усі формати корпусу декодовано, 4/4 HEIC, GIF у типовому однокадровому режимі, 02.12.2026 | ⏳ 6.4 (лише якщо A не проходить) |
| 2 | EXIF-орієнтація застосована; `width`/`height` — після орієнтації | ⏳ попіксельна звірка | ⏳ попіксельна звірка; EXIF 6/8 дали 192×256 і 768×1024, 02.12.2026 | ⏳ 6.4 |
| 3 | Мініатюри 256 і 1024: у квадрат, без збільшення, пропорції; JPEG Q≈82 або PNG при прозорості | ⏳ 6.3 | проходить на валідних звичайних файлах: GIF 640×480 при 1024, альфа PNG, непрозорий PNG → JPEG Q82, 02.12.2026 | ⏳ 6.4 |
| 4 | Працює на CPU без SSE4/AVX (запуск на сервері, Core 2 Duo) | проходить: серверний базовий прогін, 02.12.2026 | проходить: T7700, vips-8.16.1, без SIGILL, 02.12.2026 | ⏳ 6.4 |
| 5 | Пам'ять ≤ 300 МіБ на JPEG 50 Мп; 12 Мп ≤ 5 с; пам'ять великого HEIC 50 Мп — окремо | не проходить: JPEG 12 Мп ≥ 10,57 с, 02.12.2026 | проходить: JPEG 50 Мп ≤ 51 780 KiB, JPEG 12 Мп ≤ 1,19 с на мініатюру, HEIC 50 Мп ≤ 274 624 KiB, 02.12.2026 | ⏳ 6.4 |
| 6 | Немає невиправлених відомих вразливостей на дату вибору | проходить у межах перевірки пакета 4.1.4: 0 збігів, 02.12.2026 | не проходить: CVE-2026-6491 відкрита для перевіреної Debian 8.16.1, 02.12.2026; 8.19.0 та її залежності не перевірено | Не перевірено: 6.4 пропущено за рішенням власника |
| 7 | Ліцензія дозволяє закрите приватне використання без платежів | ⏳ 6.5 / 6.6 | ⏳ 6.5 / 6.6 | ⏳ 6.6 |
| 8 | Збій/зависання декодера не валить сервер; таймаут ≈ 60 с і ліміт пам'яті | ⏳ інтеграція | проходить у стенді: SIGKILL 137, таймаут 124, обгортка жива; cgroup 384 МіБ, піксельний поріг перевірено, 02.12.2026. Інтеграцію не перевіряли | ⏳ 6.4 |
| + | Зручність на Windows (тай-брейкер: тести без Docker, `IMAGE_TOOLS_DIR`) | ⏳ 6.6 | ⏳ 6.6 | ⏳ 6.6 |

### Висновок етапу 6 для власника

- Виміряна Debian 8.16.1 працювала на T7700 без SIGILL; декодовано 4/4 HEIC з OnePlus, не iPhone. JPEG 12 Мп — до 1,19 с на мініатюру, HEIC 50 Мп — до 274 624 KiB. Ізоляцію перевірено лише в стенді; критерій 6 для Debian не пройдено.
- Майбутній образ має містити libvips і залежності декодерів. Орієнтир Debian: 133 пакети, 46,8 МБ архівів, +151 179 264 байти в `/usr`. Розмір і склад цільового образу не виміряно.
- Запуск CLI-варіанта на Windows без Docker не перевірено.
- Власник визнав наявний спайк достатнім, прийняв залишковий ризик і погодив подальший перехід до етапу 7. Позначки очікування в матриці означають неперевірені критерії, не блокери; B не застосовується. Історична версія `libde265-0` лишається непідтвердженою. Додатковий аудит та збірку, встановлення й запуск 8.19.0 виключено з етапу 6; IMG-5 після міграції залишається чинним.

### Серверний прогін libvips (6.3.2–6.3.7)

02.12.2026, `main@homeserver`, логи в `/tmp/libvips-run.6ZGJMW/`. Одноразові `debian:13-slim`: 1 CPU, 384 МіБ без додаткового swap, 64 PID, лише читання корпусу, tmpfs 32 МіБ. `VIPS_CONCURRENCY=1`; таймаути заголовка 5 с, мініатюри 45 с, великого PNG 8 с, із додатковою 1 с до SIGKILL.

У стовпцях 256 і 1024: **wall (мс) / CPU (мс) / peak RSS (KiB)**. CPU — сума user і system з GNU `time -v`. Кожна мініатюра має окремий запуск; wall не включає старт контейнера і `vipsheader`. Для приблизного порівняння з одним запуском ImageSharp на файл можна скласти два значення часу та взяти найбільший RSS, але межі заміру різні.

| Файл | Розмір за `vipsheader` | Вихід 256 / 1024 | 256: wall / CPU / RSS | 1024: wall / CPU / RSS |
|---|---|---|---:|---:|
| `jpeg-12mp-orient-1.jpg` | 4000×3000 | JPEG 256×192 / 1024×768 | 250 / 240 / 40212 | 1130 / 1110 / 56548 |
| `jpeg-12mp-orient-3.jpg` | 4000×3000 | JPEG 256×192 / 1024×768 | 240 / 240 / 39960 | 1110 / 1110 / 57508 |
| `jpeg-12mp-orient-6.jpg` | 4000×3000 | JPEG 192×256 / 768×1024 | 240 / 230 / 39680 | 1190 / 1140 / 57300 |
| `jpeg-12mp-orient-8.jpg` | 4000×3000 | JPEG 192×256 / 768×1024 | 240 / 230 / 39908 | 1110 / 1100 / 57260 |
| `jpeg-50mp.jpg` | 8192×6144 | JPEG 256×192 / 1024×768 | 350 / 340 / 47468 | 790 / 780 / 51780 |
| `png-alpha.png` | 3000×2000 | PNG 256×171 / 1024×683 | 560 / 550 / 51440 | 1260 / 1280 / 57168 |
| `png-opaque.png` | 3000×2000 | JPEG 256×171 / 1024×683 | 390 / 390 / 45064 | 920 / 870 / 46272 |
| `webp-12mp.webp` | 4000×3000 | JPEG 256×192 / 1024×768 | 300 / 310 / 36452 | 350 / 370 / 42136 |
| `gif-animated-3-frames.gif` | 640×480 | JPEG 256×192 / 640×480 | 170 / 160 / 39060 | 130 / 120 / 37872 |
| `bmp-24bit.bmp` | 2000×1500 | JPEG 256×192 / 1024×768 | 340 / 330 / 78416 | 700 / 690 / 77468 |
| `heic1.heic` | 8192×6144 | JPEG 256×192 / 1024×768 | 7500 / 7430 / 274624 | 8200 / 8180 / 272248 |
| `heic2.heic` | 8192×6144 | JPEG 256×192 / 1024×768 | 7240 / 7190 / 272736 | 8000 / 7950 / 271556 |
| `heic3.heic` | 4096×3072 | JPEG 256×192 / 1024×768 | 2840 / 2820 / 155360 | 3380 / 3370 / 155376 |
| `heic4.heic` | 4096×3072 | JPEG 256×192 / 1024×768 | 2800 / 2790 / 154540 | 3380 / 3290 / 155136 |
| `not-an-image.jpg` | — (`1`) | `255` / `255` | 170 / 160 / 44904 | 180 / 170 / 44668 |
| `jpeg-truncated.jpg` | 4000×3000 | JPEG 256×192 / 1024×768, із попередженням | 220 / 220 / 39360 | 1170 / 1120 / 55624 |
| `png-bomb.png` | 30000×30000 | Таймаут `124` / `124` | 8010 / 7940 / 179492 | 8020 / 7910 / 194128 |

- `6.3.2.log`: завантажувачі HEIF/JPEG/PNG/WebP/GIF; JPEG 256×192 із чотирьох HEIC власника (два 8192×6144, два 4096×3072).
- `6.3.3.log`: SHA256 корпусу, 17 заголовків/спроб читання, 34 окремі виміри GNU `time -v` (час і RSS процесу, не cgroup). `vipsthumbnail -s '256x256>'` / `'1024x1024>'`, JPEG `[Q=82]`; 4-канальний sRGB або 2 канали в заголовку трактували як альфу для цього корпусу, без сканування пікселів. Псевдо-JPEG: заголовок `1`, мініатюри `255`. Обрізаний JPEG дав обидві мініатюри з попередженням. Попіксельно EXIF та перший кадр GIF не звіряли.
- `6.3.5.log`, `6.3.5-strict.log`: SIGKILL `137`, таймаут `124`, обгортка жива; обрізаний JPEG повернув `0` навіть із суфіксом `[fail-on=truncated]`, тому перший сценарій завершився `1` на перевірці. `vips thumbnail --fail-on warning` відхилив його (`1`), валідний контроль пройшов (`0`).
- `6.3.6.log`: пробний поріг 60 Мп через `vipsheader` відхилив 900 Мп PNG (`3`, 0,29 с, 34 264 KiB) і пропустив 50 Мп JPEG (`0`, 0,24 с, 35 796 KiB). Без піксельного порога PNG не відхилився одразу: обидва запуски зупинив таймаут (`124`, 8,01/8,02 с, 179 492/194 128 KiB, `6.3.3.log`). Вбудований ранній захист у цьому шляху не підтверджено; ліміт контейнера не знімали.
- `6.3.7.log`: Core 2 Duo T7700 без SSE4/AVX; vips 8.16.1, без діагностики `Illegal instruction`.

### Офіційний аудит вразливостей (6.5)

02.12.2026. [Debian Security Tracker JSON](https://security-tracker.debian.org/tracker/data/json): перевірено `releases.trixie` для вихідних пакетів `vips`, `libheif`, `libde265`, включно зі статусами та версіями виправлень. Через SSH на `main@homeserver` у свіжому `debian:13-slim` (`--rm --pull never`, той самий локальний образ) виконано `apt-get update -qq` і `apt-get -s install --no-install-recommends libvips-tools libheif-plugin-libde265`. Симуляція нічого не встановила. Контейнери спайка видалені; симуляція підтверджує поточне розв’язання, а не історичний `dpkg-query`.

| Вихідний пакет | Версія та джерело | Висновок для Trixie |
|---|---|---|
| [`vips`](https://security-tracker.debian.org/tracker/source-package/vips) | `8.16.1-1+deb13u2`: `libvips-tools` за 6.3.1; `libvips42t64` тієї ж версії за симуляцією | 27 записів; [CVE-2026-6491](https://security-tracker.debian.org/tracker/CVE-2026-6491) — `open`, `unimportant`, `local`, без версії виправлення; Tracker показує саме цю версію в stable і stable-security. ТЗ не передбачає винятку за пріоритетом чи локальністю; досяжність через WSI не встановлювали. |
| [`libheif`](https://security-tracker.debian.org/tracker/source-package/libheif) | `1.23.6-2~deb13u1`: `libheif-plugin-libde265` за 6.3.1; `libheif1` і `libheif-plugin-dav1d` тієї ж версії за симуляцією | 93 записи; 17 `open` із тимчасовими ID, без версії виправлення; приклади: `TEMP-0000000-0A1CC5`, `TEMP-0000000-153207`. |
| [`libde265`](https://security-tracker.debian.org/tracker/source-package/libde265) | `libde265-0` `1.0.15-1+deb13u2` за симуляцією; історична версія не підтверджена | 71 запис; для поточного розв’язання відкриті `CVE-2026-88373`, `TEMP-0000000-A338F9`, `TEMP-0000000-FE6BBE`. |

[GitHub Advisory Database API](https://api.github.com/advisories?ecosystem=nuget&affects=SixLabors.ImageSharp%404.1.4&per_page=100): `ecosystem=nuget`, `affects=SixLabors.ImageSharp@4.1.4` → 0 збігів для точної версії базового пакета. Це не аудит усіх транзитивних залежностей і не змінює IMG-1. Magick.NET ще не тестували й не вибрали конкретний NuGet-пакет та версію для аудиту.

Advisory CVE-2026-6491 вказує на уражені версії до 8.18.2 включно й описує застарілу ділянку, видалення якої планувалося у 8.19. У спайку не перевіряли збірку 8.19.0 та її залежності декодерів. Тригер 6.4 спрацював для Debian 8.16.1, але B виключено з обсягу. Історична версія `libde265-0` не підтверджена.

### Обробка зображень (етап 7): NetVips 3.2.0

Фактичні налаштування (`NetVipsImageProcessor`, `AttachmentProcessingHandler`):

- **Бібліотека.** NetVips 3.2.0 у процесі API. На Linux (образ) біндинг завантажує `libvips.so.42` з `/usr/local/lib`, зібрану в `Dockerfile` (стадія `vips`: libvips, libheif, libde265 із вихідників, версії — реєстр вище); пакети `NetVips.Native.linux-*` не підключено, бо HEIC з телефонів потребує декодера HEVC (libde265), якого готові збірки libvips, імовірно, не містять (не перевірялося). Пакети Noble для libvips/libheif не використовувати: на них HEIC з телефона не давав мініатюр (`error in tile`, `unable to call jpegsave_buffer` → `not a supported image`). Імовірна причина (за метаданими apt, на образі не підтверджена): на Noble `libheif1` лише *пропонує* (`Suggests`) `libheif-plugin-libde265`, а образ ставився з `--no-install-recommends` без нього, тож HEVC-декодера в libheif не було; `libde265-0` сам по собі нічого не дає — це лише бібліотека, яку підключає плагін. На Windows розробника — `NetVips.Native.win-x64` (версія — реєстр).
- **Ліміти.** Піксельний ліміт 60 000 000 (ширина × висота; перевіряється за заголовком до декодування; значення обране за вимірами 6.3.6: 50 Мп JPEG/HEIC проходять, PNG 30 000×30 000 відхиляється); таймаут 60 с на виклик; одне зображення за раз (семафор у процесорі); `Concurrency = 1`; кеш операцій libvips вимкнено (`Cache.Max/MaxMem/MaxFiles = 0`).
- **Результат.** Мініатюри 256 і 1024 через `Image.Thumbnail(..., Size.Down)` (EXIF-орієнтація, без збільшення, пропорції). Формат: PNG (стиснення 6), якщо в мініатюри є альфа-канал, інакше JPEG Q82; метадані (EXIF, GPS) не переносяться (`keep = none`). GIF/WebP — перший кадр. Рішення «PNG чи JPEG» залежить від наявності альфа-каналу, а не від реальної прозорості пікселів (старий пошук прозорих пікселів видалено).
- **Файли.** Мініатюри пишуться в `FILES_DIR/tmp` (його чистить `BlobGc`), потім атомарно переносяться в `thumbs/{id:N}_{size}.{jpg|png}`; файл іншого розширення видаляється після перенесення.
- **Блокування завантажувачів.** `BlockUntrusted = true`, далі явно дозволено JPEG, PNG, WebP, GIF, HEIF і ImageMagick (`magickload`; потрібен для BMP, бо власного BMP-завантажувача в libvips немає). PDF, SVG, OpenSlide та інші «недовірені» завантажувачі заблоковані. Назви класів підібрано за вихідним кодом libvips; на практиці не перевірялося.
- **Помилки.** Не зображення, непідтримуваний формат, пошкоджене, понад піксельний ліміт → `UnsupportedImageException` → `hasThumbnail=false` і запис Information. Бібліотеки немає, версія < 8.18, таймаут → `ImageToolException` → завдання падає, повтор до 3 спроб, потім `failed` з текстом. Обрізаний JPEG `corrupt.jpg` libvips за замовчуванням (`fail-on=none`) відновлює, мініатюра створюється (так і очікує `AttachmentTests`).

Обмеження, які не приховуються:

- **Крах нативного коду не ізольовано.** Декодер працює в процесі API; SIGSEGV у libvips/libheif завалить процес (контейнер перезапустить Docker). Вимога N-12/IMG-2 про ізоляцію в цій реалізації виконана лише частково засобами: піксельний ліміт, таймаут, один виклик за раз. Спосіб повної ізоляції (окремий процес) власник не визначив.
- **Таймаут кооперативний.** Скасування спрацьовує між блоками обчислень libvips; одна нативна операція (наприклад, повне декодування HEIC в libheif) не переривається.
- **Не виміряно** на новому стеку: HEIC з телефона на libvips 8.18.8 / libheif 1.23.7 (збій на Noble, імовірно, через відсутній `libheif-plugin-libde265`, див. «Бібліотека» вище), пам'ять і час для 12/50 Мп JPEG та HEIC, склад і розмір образу, робота на CPU без SSE4/AVX (спайк етапу 6 стосувався Debian 8.16.1 і CLI, не цього образу). Усе це — `LIVE_CHECKLIST.md`, розділ D.
- **Windows.** Вбудований libvips, імовірно, не читає HEIC і не має `magickload` (BMP): відповідні тести можуть падати на Windows — це явна відмова, не пропуск. Повна перевірка — у Docker/Linux.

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
- **Стек зображень:** стадія `vips` збирає libde265 → libheif → libvips з вихідників у `/usr/local` (cmake/meson, tarball-и з SHA-256); у `final` копіюється `/usr/local/lib`, а з apt ставляться лише спільні бібліотеки, які вони підключають (glib, expat, libjpeg-turbo, libpng, libwebp, libexif, lcms2, ImageMagick 6 для BMP). `RUN` після копіювання перевіряє `ldd` (немає `not found`, libheif підключає `/usr/local/lib/libde265`). Перша збірка довга (компіляція), далі стадія кешується, поки не змінено її рядки. Нову версію вказують у `ARG` разом із SHA-256 нового tarball-а.
- **Користувач:** базовий образ `aspnet` має `APP_UID=1654`; `compose.yaml` перевизначає користувача на `APP_UID:APP_GID` з `.env`, щоб збігатися з bind-mount-ами. `ENTRYPOINT` в exec-формі, списки apt очищено, образ лише `linux/amd64` (`platform: linux/amd64` у compose).
- **`HEALTHCHECK`:** `dotnet Wsi.Api.dll --healthcheck` → `WsiHost.HealthCheckAsync` робить `GET /healthz` на `localhost:HTTP_PORT` — HTTP без `TLS_CERT_PATH`, HTTPS із непорожнім (рішення власника). Код виходу 0 для HTTP 2xx, 1 для іншої відповіді, помилки з'єднання й таймауту (4 с у клієнті). Параметри: інтервал 60 с, `timeout` 10 с, `retries` 3, `start_period` — див. «Холодний старт».
- **Ресурси:** `mem_limit` `api` 1g, `db` 768m; PostgreSQL: `shared_buffers=128MB`, `effective_cache_size=512MB`, `work_mem=8MB`, `maintenance_work_mem=64MB`, `max_connections=50`; пул API `MaxPoolSize=30` (`WsiHost.BuildConnectionString`). Це значення для мінімальної платформи; виміри не виявили потреби їх змінювати.
- **Тестова БД** (`tests/compose.tests.yaml`): порт лише на loopback `55433`, `fsync=off`, `max_connections=300`, дані в `tmpfs`.

### Тести

- **Інструменти:** PDF-текст читає PdfPig (`PdfText.Extract`) лише в `Wsi.Tests`; `ToolLocator` має детермінований порядок пошуку клієнтських інструментів PG 17 і Docker-launcher для Windows; тест без потрібного інструмента падає, а не пропускається. Деталі й змінні — `DEVELOPMENT.md`.
- **Фікстури зображень** — закомічені файли в `tests/Wsi.Tests/assets/images` (малі згенеровані — ≤ 200 КБ; HEIC від власника — 2,7–7,4 МБ, `heic1`…`heic4`); тести їх не генерують. `corrupt.jpg` — обрізаний JPEG, який libvips у режимі за замовчуванням **відновлює** (мініатюра створюється); `not-an-image.jpg` лишається без мініатюри. HEIC-фікстури (4 файли власника, OnePlus 11; EXIF без GPS) лежать у теці; мініатюри для них створює libvips із HEVC-декодером (образ/Linux), на Windows із вбудованим libvips — не гарантовано.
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
