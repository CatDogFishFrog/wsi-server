# Журнал змін

Формат: коротко — що змінилося. Версії сервера за [SemVer](https://semver.org/lang/uk/).

## [Unreleased]

### Додано
- Запуск тепер перевіряє конфігурацію до побудови Kestrel, збирає всі помилки, перевіряє каталоги та очікує PostgreSQL із зрозумілим кодом виходу.

### Змінено
- Дефолти конфігурації застосовуються лише до відсутніх ключів; порожні шляхи каталогів і невалідні явні шляхи `PG_DUMP_PATH` відхиляються. Фактичний дефолт `DB_HOST` узгоджено з `db` із Додатка B.
- Відповіді оригіналів вкладень і мініатюр містять `Content-Security-Policy: sandbox; default-src 'none'` (CC-29).
- Обмежувач входу очищає застарілі IP-записи, має межу 10 000 адрес і явно обробляє насичення; зворотний проксі не передає client identity через `X-Forwarded-For`.
- Додано перевірку, що консольний вивід не містить пароля, токена чи заголовка `Authorization`.

## [1.0.2] — 2026-11-30

### Додано
- `.gitattributes` (LF у репозиторії), `.editorconfig`, `global.json`, `Directory.Packages.props` (центральне керування версіями пакетів), `docs/CONTRACT-CHANGES.md`, `docs/archive/README.md`.
- Підтверджено restore і code-style build етапу 1: 0 errors / 0 warnings.
- У реєстрі зафіксовано незалежні версії: Api 1.0.2, Application 1.0.2, Infrastructure 1.0.1, Domain 1.0.1, Tests 1.0.2.
- Тест `Meta_server_version_equals_the_build_version`.
- Серверний Docker/startup proof 2026-11-30: PostgreSQL 17.6 healthy, `.NET 10.0.15`, build 1.0.2, Server API 1.0.0. Прямий `/api/v1/meta` повернув `serverVersion=1.0.2`, `contractVersion=1.0.0`.

### Змінено
- `TreatWarningsAsErrors=true` для всіх проєктів; тимчасово `NU1902;NU1903` не є помилками (ImageSharp, до етапу 7).
- Прибрано спільну версію сервера з `Directory.Build.props`; версії проєктів задаються незалежно в їхніх `.csproj`.
- Dockerfile копіює `global.json` і `Directory.Packages.props`.
- Прибрано невикористану змінну в `WsiHost.HealthCheckAsync`, зайвий параметр `RuleHelpers.RequireRefAsync`, unused IDE0060-параметри у Labels/SearchService/PdfDocument і private IDE0051-helper у TrashSyncTests.
- Підтверджено CPM-граф до/після і чисту code-style збірку п. 1.3.2/1.4 на локальному .NET 10: усі 5 проєктів успішні, 0 warnings/errors.
- Документація: `DECISIONS.md` і `PROJECT-AUDIT.md` переміщено в `docs/archive/` (історія, не джерело вимог); стара документація Server API і ТЗ — там само; `OPEN_QUESTIONS.md` скорочено до питань власника; `ACCEPTANCE.md` переведено на чек-лист ТЗ №2; `docs/DEVELOPMENT.md` — перша версія. `.idea/` вилучено з репозиторію.

## [1.0.1] — 2026-11-30

### Змінено
- Оновлено NuGet-залежності й тестовий стек до підтверджених версій із `docs/KNOWLEDGE.md`; міграцію тестів завершено на xUnit v3.
- Два зовнішні тестові інструменти, недоступні на хості, тепер відображаються як явні xUnit `Skipped` із причинами замість успішного раннього виходу.
- Підтверджено запуск Docker-розгортання на сервері власника з .NET runtime 10.0.15 і PostgreSQL 17.6.
- ImageSharp тимчасово оновлено до 4.1.4 за рішенням власника; видалення заплановано на етапі 7.

## [1.0.0] — 2026-11-28

### Додано
- Сервер на .NET 10 + PostgreSQL; Server API 1.0.0.
- Синхронізація: `GET /sync/changes`, `POST /sync/push`, SSE `GET /sync/stream`; ідемпотентні мутації, `dependsOn`, конфлікти.
- Мутації: upsert, delete, restore, stock, purchase.receive; правила всіх сутностей Server API.
- Облік залишків: stockEntry/stockOperation, проєктні рядки, автоматичні записи для екземплярів (`unit_*`).
- Кошик із каскадом, відновлення, остаточне видалення, автоочищення за терміном.
- Історія змін по сутності; виявлення конфліктів за полями (окремо за ключами характеристик).
- Пошук: нормативний алгоритм (N/T, токени, префікс, нечіткий), фільтри й сортування, `search/global`, розпізнавання QR/short-кодів.
- Вкладення: потокове завантаження (перевірено на 2 ГБ), дедуплікація за SHA-256, Range, мініатюри 256/1024.
- QR-етикетки (PDF): аркуш і рулон, кирилиця, перевірка розкладки.
- Імпорт CSV (кодування/роздільник автоматично, мапінг, характеристики) і експорт CSV/JSON.
- Бекапи `pg_dump` (за cron і вручну), ротація; фонові завдання з повторами.
- Авторизація спільним паролем, токени, обмеження спроб входу, перевірка версії Server API (426).
- `epoch`/`instanceId` і виявлення відновлення бази зі старішого дампа.
- Початкові довідкові дані (14 величин, одиниці виміру, дерево категорій з характеристиками) — один раз.
- Docker (amd64/arm64), compose, healthcheck, `.env.example`.
- Документація: README, RESTORE, ARCHITECTURE, KNOWLEDGE, PROJECT; DECISIONS, OPEN_QUESTIONS, ACCEPTANCE, LIVE_CHECKLIST.
- Автоматичні тести (юніт та інтеграційні).
