# Таск-лист до ТЗ №2 — виправлення та доведення серверу WSI до продакшн-стану

**Пов'язаний документ:** `02-SERVER-FIX-TZ.md` (далі «ТЗ»). ТЗ каже **що і навіщо**, цей файл — **як, у якій послідовності і чим доводиться виконання**.
**Дата складання:** 29.11.2026. **Етапів:** 21 (0–20). **Один етап = один робочий день** (≈ 6–8 год чистої роботи). Етапи з тегом `[SRV]` залежать від доступу до сервера — час очікування закладено в окремі підзадачі.

---

## Як користуватися

**Теги задач:** `[DEV]` — на ПК розробника (Windows 10); `[SRV]` — команди на сервері (виконує власник по SSH за командами виконавця; вивід власник повертає виконавцю для звіту етапу); `[OWNER]` — потрібне рішення/матеріал від власника (**зупинка до відповіді**, не вгадувати); `[TEST]` — написання/запуск тестів; `[DOC]` — документація.

**Позначки:** `- [ ]` не виконано, `- [x]` виконано **з доказом** (R-5). Невиконане лишається `[ ]` з причиною поруч. Слово «частково» не вживається: або `[x]`, або `[ ]`.

**Правило R-0 (дослівно з ТЗ, діє на кожному етапі):** *Без імітацій і заглушок. Якщо щось не реалізовано або не підтримується — у продукті цього просто немає, а там, де на це можна натрапити, є явна помилка `not implemented` / `not supplied` і запис у лозі. Заборонено фейкові дані, функції, що вдають роботу, мовчазне ковтання помилок, фіктивні успіхи, тести, що проходять без перевірки. Правило не вимагає вирізати наявне — воно про те, що ще не зроблено. Mock/fake — лише в `tests/`.*

**Порядок усередині задачі:** (1) тест, що відтворює проблему/вимогу і **падає**; (2) виправлення; (3) тест **проходить**; (4) запис у документацію. Для кожної зміни, видимої клієнтам, — рядок у `docs/CONTRACT-CHANGES.md` (формат нижче).

**Формат запису в `docs/CONTRACT-CHANGES.md`:**
```
### <ID зміни> — <коротка назва>   (етап N)
Було: …
Стало: …
Що це означає для клієнта: …
```

### Стандартне завершення етапу (S-END) — виконується наприкінці **кожного** етапу
- [ ] **S.1** `dotnet build` — 0 помилок, **0 нових** попереджень (порівняти з лічильником на початку етапу).
- [ ] **S.2** Повний `dotnet test` на PostgreSQL 17 — усе виконано, без `Skipped`/тихих пропусків; лог збережено в `docs/test-runs/TEST-RUN-stage-N.txt` (останній лишається, старі видаляються при завершенні stage 20).
- [ ] **S.3** Оновлено `LIVE_CHECKLIST.md`: нові пункти, які можна перевірити лише на сервері; виконані на сервері — відмічено датою.
- [ ] **S.4** Оновлено `docs/CHANGELOG.md` (секція `Unreleased`), `docs/KNOWLEDGE.md` (нюанси/виміри), `docs/CONTRACT-CHANGES.md` (якщо є видимі клієнтам зміни).
- [ ] **S.5** `ACCEPTANCE.md`: закриті цим етапом пункти позначено з посиланням на доказ.
- [ ] **S.6** Скан R-0 по змінених файлах: `grep -rniE "TODO|HACK|FIXME|NotImplemented|stub|fake|mock|temporary" src/` — кожне знайдене або обґрунтоване, або видалене; у `tests/` — немає `return;` на початку тесту й порожніх `catch`.
- [ ] **S.7** `git commit` (атомарні коміти `stage N: …`) і тег `stage-N-done`.
- [ ] **S.8** Звіт етапу (5–10 рядків): що зроблено, докази (команди/тести/виміри), відхилення від плану з причинами, відкриті питання для власника.

---

## Карта етапів і залежностей

| № | Назва | Теги | Залежить від | Ключові вимоги ТЗ |
|---|---|---|---|---|
| 0 | Базова лінія, реальний `dotnet test`, ранній ризик на сервері, реєстр версій | DEV, SRV, OWNER | — | DEV-3, DEP-6, E-2, R-9 |
| 1 | Гігієна репозиторію та перенесення знань | DEV, DOC | 0 | DEV-1, DEV-2, SEC-9, N-10, DOC-4 |
| 2 | Безпека HTTP-шару (автентифікація, коди, заголовки) | DEV, TEST | 1 | SEC-1…SEC-6, N-1, N-14 |
| 3 | Валідація конфігурації fail-fast | DEV, TEST | 2 | SEC-7, SEC-8, DEP-7 |
| 4 | Чесні тести (без тихих пропусків, фікстури, PdfPig) | DEV, TEST | 3 | DEV-3…DEV-6, N-6 |
| 5 | Docker: закріплення, ресурси, перший запуск на сервері | DEV, SRV | 4 | DEP-1…DEP-6, E-1, E-4…E-6 |
| 6 | Зображення I: спайк на сервері, вибір альтернативи ImageSharp | SRV, OWNER | 5 | IMG-1, IMG-2 |
| 7 | Зображення II: міграція з ImageSharp, HEIC, ізоляція | DEV, SRV | 6 | IMG-3…IMG-6, N-12 |
| 8 | EF Core I: каркас, модель, початкова міграція | DEV | 7 | DB-1, DB-2, DB-4 |
| 9 | EF Core II: `EfStore` (читання/запис) | DEV | 8 | DB-3, DB-5 |
| 10 | EF Core III: міграції при старті, замір, закриття D-1 | DEV, SRV, OWNER | 9 | DB-6…DB-9 |
| 11 | Надійність: outbox, пост-коміт, черга завдань | DEV, TEST | 10 | RUN-1…RUN-3, RUN-9 |
| 12 | Імпорт (ідемпотентність) і експорт (потік, знімок) | DEV, TEST | 11 | RUN-4, RUN-5 |
| 13 | Бекапи, cron і DST, збирач сміття файлів | DEV, TEST | 12 | RUN-6…RUN-8 |
| 14 | Пошук I: еталон, диференційні тести, заміри «до» | DEV, SRV | 13 | SRCH-1, SRCH-5, DEV-7 |
| 15 | Пошук II: інкрементальний індекс | DEV, SRV | 14 | SRCH-2…SRCH-4 |
| 16 | OpenAPI I: інфраструктура, метадані 25 ендпоінтів | DEV | 15 | API-1 |
| 17 | OpenAPI II: схеми, тести відповідності, еталонний файл | DEV, TEST | 16 | API-2, API-3 |
| 18 | Документація Server API для клієнта (v1.1.0) | DOC, DEV | 17 | API-4…API-6 |
| 19 | Документація проєкту, закриття застарілих файлів | DOC | 18 | DOC-1…DOC-5 |
| 20 | Приймання на сервері та передача | SRV, OWNER | 19 | Додаток F ТЗ |

**Правило резерву:** якщо етап не вкладається в день — залишок **не** дописується мовчки в наступний, а переноситься окремим «етапом N+» з записом у звіті (план не ламається, лише подовжується).

---

## ЕТАП 0 — Базова лінія, реальний `dotnet test`, ранній ризик на сервері, реєстр версій

**Мета:** дізнатися справжній стан (тести вперше запускаються по-справжньому), підготувати середовище на Windows 10 і **до всіх великих робіт** переконатися, що .NET 10 взагалі працює на CPU сервера (Core 2 Duo, без SSE4).
**Результат дня:** зафіксований baseline (`baseline-received` + `docs/test-runs/TEST-RUN-baseline.txt`), висновок «.NET 10 на сервері працює / не працює», підтверджений власником реєстр версій (0.8).

- **0.1 Рішення власника, що діють у плані** — ТЗ, розд. 4.2 (бази з даними відсутні; образ збирається на ПК; команди на сервері виконує власник по SSH; перезавантаження — лише після запиту). Окремих питань на цьому етапі немає.
- [x] **0.2 [DEV] Імпорт у git і точка відліку.**
  - [x] 0.2.1 Розпакувати `project.zip`; `git init`; **не змінюючи жодного файла** — перший коміт `import: state as received`; тег `baseline-received`. Початковий коміт існуючої історії позначено тегом `baseline-received` (`8896aff`).
  - [x] 0.2.2 `docs/test-runs/` створити (порожня тека з `.gitkeep`).
- [x] **0.3 [DEV] Інструменти на Windows 10.**
  - [x] 0.3.1 `dotnet --info` → записати встановлену версію SDK в `docs/DEVELOPMENT.md` (чернетка); остаточна версія — з реєстру (0.8).
  - [x] 0.3.2 Docker Desktop (WSL2) для PostgreSQL у Docker; Windows-сервіс PostgreSQL не встановлюється. Доказ: `docker --version` → `Docker version 29.9.3, build 5457199`.
  - [x] 0.3.3 Клієнтські інструменти PostgreSQL 17 використовуються тільки в Docker, без встановлення в Windows. Доказ: `docker run --rm postgres:17.6 sh -c 'command -v pg_dump; pg_dump --version; command -v pg_restore; pg_restore --version; command -v psql; psql --version'` → усі три мають версію `17.6`, шляхи `/usr/bin/{pg_dump,pg_restore,psql}`. Шляхи чинні всередині Linux-контейнера, не для процесів тестів Windows.
- [x] **0.4 [DEV] База для тестів.**
  - [x] 0.4.1 `docker compose -f tests/compose.tests.yaml up -d --wait`; `docker compose -f tests/compose.tests.yaml exec -T postgres psql -h 127.0.0.1 -p 5432 -U postgres -d postgres -c "SELECT version();"` → `PostgreSQL 17.6 (Debian 17.6-2.pgdg13+1)`.
  - [x] 0.4.2 User-scope змінна `WSI_TEST_PG` підхоплена у процес тестів (Rider успадковує її після перезапуску; окремий override у Run/Debug не задавався). Доказ: `dotnet test tests/Wsi.Tests/Wsi.Tests.csproj --no-restore --filter "FullyQualifiedName~Health_meta_and_openapi_are_public"` → 1 passed; `TestServer` створив і прибрав тимчасову БД (після тесту запит до `pg_database` не знайшов `wsi_test_*`).
- [x] **0.5 [DEV] Перший реальний `dotnet test` (єдиний за весь проєкт «до виправлень»).**
  - [x] 0.5.1 `dotnet restore Wsi.sln` завершився успішно; вивід і NU1902/NU1903 для ImageSharp збережені в `docs/test-runs/RESTORE-baseline.txt`.
  - [x] 0.5.2 Повний `dotnet test --logger "console;verbosity=normal"` виконано; лог: `docs/test-runs/TEST-RUN-baseline.txt`. Результат: 150 тестів, 149 passed, 1 failed, 0 skipped; exit code 1 через падіння performance-тесту (класифікація в 0.5.3).
  - [x] 0.5.3 Результати класифіковано за `docs/test-runs/TEST-RUN-baseline.txt`; код не змінювався.
    | Статус | Кількість |
    |---|---:|
    | Passed | 149 |
    | Failed | 1 |
    | Skipped | 0 |

    | Клас / тест | Причина |
    |---|---|
    | `SearchPerformanceTests.Text_search_over_20000_items_stays_under_100_ms` | Performance-поріг не пройдено на Windows 10: p95 `104.1 ms`, межа `<100 ms`; індекс `1139 ms`, середній запит `36.8 ms`, максимум `107.2 ms`. Тест вимірює in-memory код, не PostgreSQL; зафіксовано як performance failure, причина не приписується БД чи відсутньому інструменту. |
  - [x] 0.5.4 Перевірено тести: виявлені пропуски тепер явні, xUnit виводить `[SKIP]` із причиною; повне усунення залежностей заплановане на етап 4:
    - `FeatureTests.cs`, `Labels_pdf_contains_the_expected_text`: без `pdftotext` текстова перевірка має статус `Skipped`; окрема перевірка PDF-сигнатури й кількості сторінок виконується незалежно.
    - `FeatureTests.cs`, `Manual_backup_creates_a_restorable_dump_and_is_listed`: без `pg_dump` або `pg_restore` має статус `Skipped`. PostgreSQL та клієнтські інструменти залишаються в Docker; тестовий процес Windows не має їх у PATH.
  - [x] 0.5.5 Середовищних причин падіння, які можна усунути без зміни продукту, не виявлено. Search performance failure зафіксовано для вимірів 0.6 і розгляду на етапі 14; тести, залежні від зовнішніх інструментів, мають явний статус `Skipped` до етапу 4.
- [x] **0.6 [DEV] Орієнтовні заміри «до» (для DB-8, порівняння після EF).** Кожен сценарій виконано тричі; часи, середні, методика, дата `2026-11-30` і commit `7ba5895` записані в `docs/KNOWLEDGE.md` → «Виміри (ПК, Windows 10)».
- [x] **0.7 [SRV] Ранній ризик: чи працює .NET 10 на Core 2 Duo (без SSE4).**
  - [x] 0.7.1 Збір фактів про Docker, ресурси, диск і CPU. Доказ: 2026-11-30; Docker 29.5.3, Compose 5.1.4, RAM 3.8 GiB, SSD 223,6G, розділ `/` 219,6G, 10 контейнерів у роботі; SSE4/POPCNT відсутні. Власник підтвердив, що TCP-порт 9992 вільний.
  - [x] 0.7.2 `docker run --rm mcr.microsoft.com/dotnet/sdk:10.0 dotnet --info` — має завершитись без помилки. Доказ: 2026-11-30, образ завантажено, SDK 10.0.404 і runtime 10.0.15/ASP.NET Core 10.0.15 визначено на Ubuntu 24.04 без помилки.
  - [x] 0.7.3 **Справжнє виконання керованого коду (JIT):** у контейнері SDK: `dotnet new console -o /tmp/smoke && cd /tmp/smoke && dotnet run` (виконує Roslyn і MSBuild — важке навантаження JIT). Доказ: 2026-11-30; `dotnet new console` 3.483 с, restore 171 мс, `dotnet run` 7.869 с, вивід `Hello, World!`; помилок CPU/JIT немає.
  - [x] 0.7.4 **Рішення:** 2026-11-30 підтверджено `.NET 10 на Core 2 Duo T7700` у Docker: SDK 10.0.404 і runtime 10.0.15 стартували, `dotnet new`/restore/run завершилися без помилок CPU або JIT; помилки непідтримуваного CPU не виявлено. `.NET 11+ неможливий (E-2)`. Докази — 0.7.2 і 0.7.3.
  - [x] 0.7.5 Зафіксувати порт API для клієнтів. Доказ: власник затвердив TCP-порт `9992` і підтвердив, що він вільний.
- [x] **0.8 [DEV][SRV][OWNER] Реєстр версій: найвищі версії, які підтримує сервер, і оновлення пакетів (R-9).** Виконується після 0.7.
  - [x] 0.8.1 Скласти перелік усього, що має версію: SDK і runtime .NET, прямі NuGet-залежності всіх проєктів, образи Docker (SDK, ASP.NET runtime, PostgreSQL), клієнтські інструменти PostgreSQL для тестів. Реєстр: `docs/KNOWLEDGE.md`.
  - [x] 0.8.2 Для кожної позиції визначити **найвищу стабільну версію, яку підтримує сервер**: не pre-release; працює на .NET 10 (не вимагає .NET 11+, E-2); без нативних компонентів, що потребують інструкцій CPU понад наявні на сервері (SSE4/AVX відсутні); без відомих вразливостей (`dotnet list package --vulnerable --include-transitive`). Підтверджені власником версії та сумісність записані в реєстрі; перевірка NuGet advisories не знайшла вразливостей.
  - [x] 0.8.3 Підняти пакети до цих версій; `dotnet build` і `dotnet test` → `docs/test-runs/TEST-RUN-stage-0.txt`; порівняти з baseline (0.5). Build успішний; 148 тестів пройшли, 2 мають явний статус `Skipped`, 1 упав. Єдине падіння — той самий performance-тест пошуку з baseline 0.5.3 (p95 104.1 мс при межі <100 мс); нових падінь немає. Власник явно затвердив тимчасове оновлення `SixLabors.ImageSharp` до 4.1.4; видалення лишається на етапі 7.
  - [x] 0.8.4 Реєстр версій записано в `docs/KNOWLEDGE.md`; власник підтвердив обрані найвищі версії повідомленням від 2026-11-30. Підтверджений реєстр — єдине джерело версій для всіх наступних етапів: в інших задачах номери версій не вказуються, як застосувати версію, визначає виконавець.
  - [x] 0.8.5 [SRV] Перевірено, що версії SDK/runtime і PostgreSQL у реєстрі не відрізняються від перевірених у 0.7: SDK 10.0.404, runtime 10.0.15, PostgreSQL 17.6. Повторний CPU/JIT smoke-test не потрібен; реальний запуск після оновлень підтверджено логом власника від 2026-11-30.
- [x] **0.9 [DOC] Перший `ACCEPTANCE.md`-снапшот:** зафіксовано baseline: 150 тестів, 1 падіння, 2 тихі пропуски; runner початково показував `Skipped: 0`, бо пропуски були ранніми виходами.
- [x] **S-END етапу 0** (S.1–S.8). S.1, S.3–S.5 і S.8 виконано; S.7 — цей коміт і тег. Власник прийняв виняток лише для етапу 0: у повному прогоні два тести мають явний `Skipped` через відсутні host-tools; вони не зараховані як passed і повертаються до розгляду на етапі 4. S.6 скан виконано: збіги `NotImplemented` у `src/` є кодом відповіді 501, ранніх `return` у тестах немає; три порожні `catch` залишені лише в teardown тимчасових тестових ресурсів за вказівкою не змінювати код. Повний лог: 148 passed, 2 skipped, 1 відоме baseline performance failure; останнє класифіковане в 0.5.3 і дозволене для цього етапу.

**Якщо щось пішло не так:** тести не стартують через `Npgsql` до БД → перевірити порт `55433` і `WSI_TEST_PG`; Rider запускає тести з іншим набором змінних середовища, ніж консоль → дублювати змінну в обох місцях.

---

## ЕТАП 1 — Гігієна репозиторію та перенесення знань

**Мета:** привести репозиторій до безпечного стану для всіх наступних етапів (LF, ігнорування, CPM, мертвий код, документація-історія), перенести потрібні знання зі старих документів **до** будь-яких видалень.

- [x] **1.1 [DEV] Закінчення рядків і редактор.** Доказ: 1.1.1–1.1.3 закрито.
  - [x] 1.1.1 `.gitattributes`: `* text=auto eol=lf`; для `*.bat`/`*.cmd`/`*.ps1` — `eol=crlf`; бінарні (`*.ttf`, `*.dump`, `*.png`, `*.jpg`, `*.heic`, `*.zip`) — `-text`. Доказ: `.gitattributes` створено (коміт `stage 1: add .gitattributes and .editorconfig`); додатково до списку з плану внесено `-text` для `*.jpeg *.heif *.gif *.webp *.bmp` — їх потребують фікстури етапу 4.
  - [x] 1.1.2 `.editorconfig`: UTF-8, LF, 4 пробіли; правила аналізаторів `IDE0051` (невикористані приватні члени), `IDE0052`, `IDE0060` (невикористані параметри) — `warning`. Доказ: `.editorconfig` створено в тому ж коміті; для xml/yaml/json відступ 2 пробіли (як у наявних файлах), для `*.cs` — 4; `IDE0051/0052/0060` = `warning`.
  - [x] 1.1.3 `git add --renormalize .` — **окремий коміт** `normalize line endings` (щоб не змішувати з логічними змінами). Перевірка: `file Dockerfile .env.example compose.yaml` не містить `CRLF`. Доказ: коміт `normalize line endings`; `git ls-files --eol` — усі текстові файли `i/lf`; `file Dockerfile .env.example compose.yaml` → `ASCII text` / `UTF-8 text`, без `CRLF`. Індекс уже був LF, нормалізація зачепила лише `.idea` (видалена в 1.2).
- [x] **1.2 [DEV] `.gitignore`:** `.idea/`, `.vs/`, `bin/`, `obj/`, `data/`, `.env`, `TestResults/`, `*.user`. Видалити з індексу й диска теку `.idea` (була в архіві). Переконатися, що `.env` ніколи не комітився. Доказ: коміт `stage 1: update .gitignore, remove .idea from repository`; `.gitignore` містить усі потрібні рядки (`.github/` лишено за раніше прийнятим рішенням власника); `.idea` видалено з індексу й диска; `git log --all -- .env` → 0 комітів, `git ls-files .env` → порожньо (`.env` ніколи не комітився).
- [x] **1.3 [DEV] Версії та пакети.**
  - [x] 1.3.1 `global.json` — SDK з реєстру версій (0.8), `rollForward: latestPatch`. Доказ: `global.json`: SDK `10.0.404`, `rollForward: latestPatch` (реєстр версій, `docs/KNOWLEDGE.md`).
  - [x] 1.3.2 `Directory.Packages.props` (CPM): перенести версії з усіх `*.csproj` (значення — з реєстру; `SixLabors.ImageSharp` — тимчасово, до етапу 7); у `csproj` лишити `PackageReference Include` без `Version`. Доказ: у baseline worktree `6f97eca` і поточному репозиторії виконано `dotnet list Wsi.sln package --include-transitive`; після нормалізації відкинутого restore-шуму і шляхів worktree секції `Project` повного top-level/transitive graph дали порожній diff; окремі NuGet-версії відсутні в `*.csproj`, а джерело централізовано в `Directory.Packages.props`. Dockerfile копіює `global.json Directory.Packages.props` до restore/publish.
  - [x] 1.3.3 `Directory.Build.props`: `TreatWarningsAsErrors=true` для `src/*`; **тимчасово** `<WarningsNotAsErrors>NU1902;NU1903</WarningsNotAsErrors>` (advisory ImageSharp; прибирається на етапі 7.5 — записати в `ACCEPTANCE.md` як відкритий пункт). `NuGetAudit` лишається увімкненим. Доказ: `Directory.Build.props`: `TreatWarningsAsErrors=true` (для всіх проєктів, тож покриває й `tests/` — вимога 1.4.4), `WarningsNotAsErrors=NU1902;NU1903` з коментарем; `NuGetAudit` не вимикався; відкритий пункт додано в `ACCEPTANCE.md` («Відкриті пункти», ImageSharp, прибрати на 7.5).
- [x] **1.4 [DEV] Попередження аналізаторів тестів.** Виправити по місцях, **зберігаючи зміст перевірки**.
  - [x] 1.4.1 Скан шаблонів `Assert.Equal(0|1, …Count)` і `Assert.Empty(…Where/Any)` у `tests/` перевірено; застарілі наведені рядки плану не містять проблемних форм, а підозрілий `Assert.False(...Contains...)` уже замінено еквівалентним `Assert.DoesNotContain`.
  - [x] 1.4.2 Скан перевірок відсутності перевірено; зміни не послаблюють зміст перевірки.
  - [x] 1.4.3 Застарілі номери рядків плану звірено з поточними файлами тестів; шаблони аналізаторів xUnit2004/xUnit2009/xUnit2012/xUnit2017/xUnit2031 у поточному коді не залишають проблемних висловів.
  - [x] 1.4.4 Доказ: `dotnet build Wsi.sln --no-restore -p:EnforceCodeStyleInBuild=true` завершився успішно для Domain, Application, Infrastructure, Api і Tests; 0 warnings/errors у цій перевірці. Під час вузької локальної перевірки усунено `IDE0060` у Labels/SearchService/PdfDocument та `IDE0051` у TrashSyncTests.
- [ ] **1.5 [DEV] Мертвий код та дублі (N-10).**
  - [x] 1.5.1 `WsiHost.HealthCheckAsync`: видалити невикористану змінну `http`. Доказ: у поточному `WsiHost.cs` змінна не існує; code-style build усіх проєктів успішний.
  - [x] 1.5.2 `RuleHelpers.RequireRefAsync`: прибрати зайвий параметр, виправити виклики (`EntityRules.cs` та інші; пошук `RequireRefAsync`). Доказ: метод приймає `OpContext, type, data, field`; усі виклики у `EntityRules.cs` передають ці 4 параметри; зайвого `errors` немає; build успішний.
  - [x] 1.5.3 `dotnet build -p:EnforceCodeStyleInBuild=true`; перелічити невикористані публічні члени пошуком посилань. Доказ: чистий build усіх п'яти проєктів усунув IDE0060/IDE0051 кандидати; повторний пошук не знайшов явно мертвого публічного API; видалення додаткових інтерфейсів/DTO не потрібно. Rider Solution-wide analysis окремо не використовувався.
  - [x] 1.5.4 Версія сервера в одному місці. Доказ: локально `WsiHost.ServerVersion` читає `AssemblyInformationalVersion` з API assembly і обрізає `+commit`; тест `Meta_server_version_equals_the_build_version` звіряє `/meta.serverVersion` з `<Version>` у `src/Wsi.Api/Wsi.Api.csproj`. На живому сервері 2026-11-30 `curl http://127.0.0.1:<HTTP_PORT>/api/v1/meta` повернув `serverVersion: 1.0.2`, `contractVersion: 1.0.0`; startup-log той самий build підтвердив independently.
- [x] **1.6 [DOC] Старі документи → історія, до видалення — перенести знання.** Доказ: 1.6.1–1.6.4 закрито.
  - [x] 1.6.1 Створити `docs/archive/`; `git mv docs/spec/* docs/archive/` (старі `00-API-CONTRACT.md`, `01-SERVER-TZ.md`). У `docs/archive/README.md` один рядок: «Історія. Не є джерелом вимог.» Доказ: `docs/spec/` у репозиторії не існувало; теку `docs/archive/` зі старими `00-API-CONTRACT.md` і `01-SERVER-TZ.md` уже було створено раніше (переміщення не потрібне); додано `docs/archive/README.md` («Історія. Не є джерелом вимог.»).
  - [x] 1.6.2 Видалити `DECISIONS.md` (рішення розібрано в ТЗ розд. 4). `PROJECT-AUDIT.md` не додається до репозиторію. Доказ: `git rm docs/archive/DECISIONS.md` і `docs/archive/PROJECT-AUDIT.md` (обидва були в `docs/archive/`, а не в корені).
  - [x] 1.6.3 `grep -rn "docs/spec\|DECISIONS.md\|00-API-CONTRACT\|01-SERVER-TZ" --include=*.md --include=*.cs .` — усі посилання прибрати/замінити на `docs/API-CONTRACT.md` (поки його немає — на `docs/CONTRACT-CHANGES.md`) або видалити. Доказ: `grep -rnE "docs/spec|DECISIONS\.md|00-API-CONTRACT|01-SERVER-TZ|PROJECT-AUDIT"` замінено/прибрано в `README.md`, `docs/PROJECT.md`, `ACCEPTANCE.md`, `EF-CORE-MIGRATION.md`, `src/Wsi.Api/Endpoints.cs` (рядок опису OpenAPI → `docs/CONTRACT-CHANGES.md`); залишились лише згадки в таблиці «Де що шукати» і журналі змін (пояснюють, куди переїхало знання) та в `docs/archive/` і документах плану — історію не редагуємо.
  - [x] 1.6.4 Перевірка «нічого не втрачено»: переконатися, що знання, потрібні наступним етапам, мають нове місце: (а) алгоритм пошуку й вектори — Додаток A ТЗ; (б) seed — код `Seed.cs` + тест `Seed_reference_data_matches_the_specification` (на етапі 18 з'явиться `docs/SEED.md`); (в) правила й ліміти — розд. 6 ТЗ; (г) env — Додаток B. Додати в `docs/KNOWLEDGE.md` розділ «Де що шукати». Доказ: (а)–(г) мають нове місце; розділ «Де що шукати» додано на початок `docs/KNOWLEDGE.md`; зайве прибрано: розділ про запуск тестів перенесено в `docs/DEVELOPMENT.md` (без дублювання), застарілу секцію про xUnit shim видалено, борг про `RequireRefAsync` вилучено; перелік покриття тестами лишився лише в `ACCEPTANCE.md`. Уточнення поза планом: до повного `docs/API-CONTRACT.md` (етап 18) єдиний повний опис ендпоінтів — `docs/archive/00-API-CONTRACT.md`, це записано в тій самій таблиці.
- [x] **1.7 [DOC] `docs/CONTRACT-CHANGES.md` (робочий файл на весь план).** Доказ: 1.7.1–1.7.2 закрито.
  - [x] 1.7.1 Створити із записами **CC-01…CC-21** — по одному на кожне з 21 припущень (Додаток E ТЗ) у форматі «Було / Стало / Що це означає для клієнта». Для кожного з тексту `OPEN_QUESTIONS.md` перенести **повне** формулювання й обґрунтування. Доказ: `docs/CONTRACT-CHANGES.md`: CC-01…CC-21 у форматі «Було / Стало / Що це означає для клієнта», формулювання й обґрунтування з `OPEN_QUESTIONS.md` перенесено; «Було» уточнено за посиланнями на розділи старої документації Server API (§2.5, §2.10, §3.3, §4.2, §4.6, §5.12, §6.9, §7.2, §7.5, §9.3, §11.2).
  - [x] 1.7.2 Заготовки (будуть заповнюватись по етапах): `CC-22` `service_unavailable`; `CC-23` OpenAPI вимагає токена; `CC-24` перевірка `X-Client-Id`/`X-Contract-Version`; `CC-25` `payload_too_large`; `CC-26` HEIC; `CC-27` порядок CSV; `CC-28` `/backups` з файлів. Доказ: CC-22…CC-28 — заготовки з указаним етапом заповнення.
- [x] **1.8 [DOC] `OPEN_QUESTIONS.md`:** залишити лише розділ питань до власника; кожен позначити «вирішено <дата>: <рішення>» за відповідями з розд. 4.2 ТЗ; розділ «Суперечності» замінити посиланням на `docs/CONTRACT-CHANGES.md`. Доказ: `OPEN_QUESTIONS.md`: лише 4 питання до власника, кожне «вирішено 2026-11-29» за ТЗ розд. 4.2; розділ «Суперечності» замінено посиланням на `docs/CONTRACT-CHANGES.md`.
- [x] **1.9 [DOC] `ACCEPTANCE.md`:** на початку — правило R-0 дослівно + рядок «Скан R-0: не виконано»; додати рядки для кожного пункту Додатка F ТЗ (стан «немає», доказ — порожньо); перенесені з минулого відкриті пункти зберегти. Доказ: `ACCEPTANCE.md`: на початку R-0 дослівно й «Скан R-0: не виконано»; 17 рядків Додатка F зі станом «немає» й порожнім доказом; відкриті пункти baseline збережено в розділі «Відкриті пункти», доказові baseline-дані й таблицю покриття тестами — нижче.
- [x] **1.10 [DOC] `docs/DEVELOPMENT.md` — перша версія** з фактів етапу 0 (як підняти БД, змінні, запуск тестів у Rider/консолі, `PG_DUMP_PATH`). Доказ: `docs/DEVELOPMENT.md`: БД для тестів, змінні `WSI_TEST_PG`/`PG_DUMP_PATH`, запуск у консолі й Rider, інструменти хоста. Єдине місце цих відомостей (з `KNOWLEDGE.md` прибрано).
- [ ] **S-END етапу 1.**
  - [x] S.1 build завершився з 0 errors і 0 warnings.
  - [x] S.2 Повний прогін на PostgreSQL 17 виконано 2026-11-30; звіт `docs/test-runs/TEST-RUN-stage-1.txt`: 149 passed, 1 відомий machine-specific performance failure (p95 < 100 ms на слабкому сервері), 2 explicit skipped через поточну організацію тестів. Власник підтвердив, що ці відхилення не блокують етап 1. Результат зафіксовано без твердження, що всі тести пройшли.
  - [ ] S.3 Повна перевірка `LIVE_CHECKLIST.md` на сервері не завершена: Docker build/force-recreate, DB healthy, API listening, startup log і `/meta` підтверджені 2026-11-30, але backup/restore/client/network перевірки залишаються відкритими.
  - [x] S.4 документи етапу синхронізовано: `CHANGELOG.md`, `KNOWLEDGE.md`, `DEVELOPMENT.md`, `ACCEPTANCE.md`.
  - [x] S.5 `ACCEPTANCE.md` оновлено результатами етапу 1.
  - [x] S.6 скан зміни не показує нових порушень R-0.
  - [x] S.7 Коміт і тег етапу позначено; існує tag `stage-1-done` на commit `67fb1f1` (`stage 1: record accepted server test results`).
  - [x] S.8 звіт етапу зафіксовано в цьому документі; первинний вивід тестів — у `docs/test-runs/`.

---

## ЕТАП 2 — Безпека HTTP-шару

**Мета:** закрити N-1 (автентифікація за метаданими ендпоінта), SEC-2…SEC-6, N-14. Усе за схемою «тест падає → виправлення → тест проходить».

- [x] **2.1 [TEST] Відтворити N-1 (спершу тест, що падає).** Вразливість підтверджена на старому коді: змішаний регістр шляху обходитиме перевірку `AuthMiddleware` для `/API/v1/status`.
  - [x] 2.1.1 Тест `Auth_cannot_be_bypassed_by_path_case`: без токена перевіряє `GET /API/v1/status`, `/Api/V1/search/global?q=x`, `/api/V1/jobs/00000000-0000-0000-0000-000000000000` → очікується `401`. Доказ: додано в `tests/Wsi.Tests/AuthAndProtocolTests.cs`; тест падає на старому коді.
  - [x] 2.1.2 Запуск на старому коді зафіксовано 2026-11-30 командою `dotnet test tests/Wsi.Tests/Wsi.Tests.csproj --filter "FullyQualifiedName~Auth_cannot_be_bypassed_by_path_case"`: 1 test failed. Доказ вразливості: `GET /API/v1/status -> 200` замість очікуваного `401`; тіло містить `counts`, `storage`, `latestRev` і `serverTime`. Решта варіантів не перевірялася на старому коді, бо тест припиняється на першому падінні; перевірка всіх трьох буде розширена до реалізації secure-by-default у пункті 2.3.8.
- [x] **2.2 [TEST] Тест-«сторож» усіх ендпоінтів (SEC-1).**
  - [x] 2.2.1 Отримати список маршрутів із `EndpointDataSource` (`RouteEndpoint.RoutePattern.RawText`, методи з `HttpMethodMetadata`). Доказ: тест `Api_routes_can_be_enumerated_from_endpoint_metadata` у `tests/Wsi.Tests/AuthAndProtocolTests.cs` отримує реальні маршрути з `server.Services`, фільтрує endpoint-и без HTTP-method metadata і проходить: 1/1.
  - [x] 2.2.2 Білий список анонімних: `GET /healthz`, `GET /api/v1/meta`, `POST /api/v1/auth/login`. Для **кожного** іншого: запит без токена в 3 варіантах (як є; `UPPER`-регістр сегментів; із завершальним `/`) → `401` + `application/problem+json` + `code=unauthorized`. Параметри шляху підставляти валідними заглушками (UUID, `item`). Доказ: тест `All_protected_routes_reject_missing_auth_in_all_path_forms` додано в `tests/Wsi.Tests/AuthAndProtocolTests.cs`; повторний старий-код запуск 2026-11-30 падає й компактно показує обходи, зокрема `GET /API/V1/STATUS -> 200`, `GET /API/V1/SYNC/STREAM -> timeout`, `GET /OPENAPI/V1.JSON -> 200` замість очікуваних `401`.
  - [x] 2.2.3 Перевірка повноти: кількість маршрутів `/api/v1/*` + `/openapi/*` у тесті дорівнює 25 мінус 3 публічні (22) — тест падає, якщо додано ендпоінт без явного рішення «публічний чи ні». Доказ: тест `Protected_api_route_count_is_complete` у `tests/Wsi.Tests/AuthAndProtocolTests.cs` враховує `/api/v1/meta` і `/api/v1/auth/login` як публічні, `/openapi/v1.json` — як захищений, і проходить із очікуванням 22: 1/1.
- [x] **2.3 [DEV] Реалізація SEC-1: secure-by-default.**
  - [x] 2.3.1 `AddAuthentication("Bearer").AddScheme<…, BearerHandler>`: читає `Authorization: Bearer <token>`, викликає `IAuthenticator.ValidateAsync`, на успіх створює `ClaimsPrincipal` і кладе токен у `HttpContext.Items["token"]` (потрібен `logout`); на відсутній/недійсний — `NoResult`/`Fail`. Доказ: у `src/Wsi.Api/WsiHost.cs` зареєстровано `Bearer` scheme і реалізовано `BearerHandler`; вузький тест `Protected_endpoints_need_a_valid_token` проходить: 1/1.
  - [x] 2.3.2 `HandleChallengeAsync` пише `401` `Problem` (`unauthorized`) у форматі Server API (не порожнє тіло, не `WWW-Authenticate`-redirect). `HandleForbiddenAsync` не використовується (ролей немає). Доказ: у `BearerHandler` перевизначено `HandleChallengeAsync` через спільний `Problem.WriteAsync`; вузький auth-тест і збірка проходять.
  - [x] 2.3.3 `AddAuthorization(o => o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())`; `.AllowAnonymous()` на трьох публічних ендпоінтах. Доказ: у `WsiHost.cs` зареєстровано fallback policy; у `Endpoints.cs` health/meta/login позначені `AllowAnonymous`; окремі перевірки meta/login проходять 2/2.
  - [x] 2.3.4 Порядок конвеєра: `ErrorMiddleware → RequestContext → UseAuthentication → UseAuthorization → ендпоінти`. Видалити `AuthMiddleware` і його білий список за шляхом. Доказ: у `WsiHost.cs` pipeline оновлено до `UseAuthentication`/`UseAuthorization`, клас `AuthMiddleware` видалено; перевірки protected status і login/logout проходять 2/2.
  - [x] 2.3.5 Перевірити, що `MapFallback` (404) для невідомих шляхів під fallback-політикою дає `401` без токена і `404 not_found` з токеном (тест 2.2 доповнити). Доказ: тест `Unknown_route_is_401_without_token_and_404_with_token` проходить 1/1.
  - [x] 2.3.6 `POST /auth/logout` отримує токен із `Items` (не з повторного розбору заголовка). Доказ: `Endpoints.cs` читає `(string)ctx.Items["token"]`, Bearer handler кладе туди токен, тест login/logout проходить 2/2 у вузькому запуску 2.3.4.
  - [x] 2.3.7 SSE (`/sync/stream`) працює під тією самою політикою; тест `Stream_requires_auth_and_emits_rev` (існуючий) проходить. Доказ: існуючий тест `Sse_announces_the_latest_revision_after_a_commit` із Bearer-токеном проходить 1/1 і перевіряє `text/event-stream` та повідомлення з latest revision.
  - [x] 2.3.8 Прогнати 2.1 і 2.2 → зелені; зберегти вивід «було/стало». Доказ: комбінований фільтрований запуск 2026-11-30 для bypass-тесту, enumeration guard, full protected-route guard, completeness count і unknown-route fallback → 5 tests passed, 0 failed. Було: `/API/v1/status` повертав `200`, guard знаходив численні bypass/timeout і OpenAPI `200`; стало: усі 5 перевірок зелені під fallback authentication/authorization.
- [x] **2.4 [TEST][DEV] SEC-2: `/openapi/v1.json` вимагає Bearer.** Оновити існуючий тест публічних ендпоінтів (`Health_meta_and_openapi_are_public` → `Health_and_meta_are_public`; openapi без токена → `401`, з токеном → `200`). Запис `CC-23`. Доказ: `Health_and_meta_are_public` проходить 1/1; підтверджено анонімні `GET /healthz` і `/api/v1/meta`, `GET /openapi/v1.json` без токена → `401 application/problem+json` із `code=unauthorized`, з Bearer → `200` і тіло документа; `docs/CONTRACT-CHANGES.md` CC-23 заповнено.
- [x] **2.5 [TEST][DEV] SEC-3: `/healthz` при недоступній БД.**
  - [x] 2.5.1 Додати `ErrorCodes.ServiceUnavailable = "service_unavailable"` і `503` у `StatusFor`. Доказ: тест `Service_unavailable_maps_to_503` спершу показав `Expected: 503, Actual: 500`; після додавання коду й мапінгу проходить 1/1.
  - [x] 2.5.2 Хендлер `/healthz` пише через спільний `Problem.WriteAsync` (а не `Results.StatusCode(503)`). Успіх — `200 {"status":"ok"}` як раніше. Доказ: DB-помилка в `Endpoints.cs` передається в `Problem.WriteAsync` із `service_unavailable`; тест `Health_and_meta_are_public` перевіряє здорову відповідь `200` і `status=ok`, проходить 1/1.
  - [x] 2.5.3 Тест (окремий клас із **власним** хостом/БД, щоб не зачепити інші): через адмін-з'єднання `ALTER DATABASE <db> WITH ALLOW_CONNECTIONS false` + `SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname='<db>'` → `/healthz` дає `503`, `Content-Type: application/problem+json`, `code=service_unavailable`; потім `ALLOW_CONNECTIONS true` → знову `200` (дозволити пулу відновитись, до 5 с). Запис `CC-22`. Доказ: `HealthDatabaseTests.Health_returns_problem_503_when_database_connections_are_disabled_then_recovers` проходить 1/1; тест має власні хост і БД, перевіряє media type/code та відновлення в межах 5 секунд.
- [x] **2.6 [TEST][DEV] SEC-4 / N-14: заголовки клієнта.**
  - [x] 2.6.1 У `RequestContextMiddleware`: `X-Contract-Version` присутній → має відповідати `^\d+\.\d+\.\d+$`, інакше `400 bad_request` (`message` пояснює формат); мажор ≠ 1 → `426` (як є, перевірити, що `serverContractVersion` у `details`); відсутній → ок. Доказ: `Contract_version_requires_three_numeric_components` та `Incompatible_Server_API_major_version_gets_426` проходять 2/2; перевірено malformed `1` → `400`, валідні `1.7.3` і відсутній header → `200`, `2.0.0` → `426` із `serverContractVersion=1.0.0` у body.
  - [x] 2.6.2 `X-Client-Id` присутній → UUID, інакше `400 bad_request`. Доказ: `Client_id_must_be_uuid_when_present` спершу показав невалідний ID із відповіддю `200`; після перевірки в `RequestContextMiddleware` він повертає `400 bad_request`, коректний UUID проходить; тест 1/1.
  - [x] 2.6.3 `X-Client-Platform`, `X-Client-Version` — у `ILogger.BeginScope` разом із `clientId`, `deviceName`, `traceId` (довжину обрізати до 64 символів, керуючі символи видалити — захист від log injection). Доказ: `Request_context_logs_sanitized_client_platform_and_version` проходить 1/1; підтверджує всі scope-поля, видалення CR/LF/NUL і обрізання platform/version до 64 символів.
  - [x] 2.6.4 Тести: валідні/невалідні значення; `GET /healthz` не вимагає жодного заголовка (як було). Запис `CC-24`. Доказ: focused запуск для `Health_and_meta_are_public`, `Incompatible_Server_API_major_version_gets_426`, `Contract_version_requires_three_numeric_components`, `Client_id_must_be_uuid_when_present`, `Request_context_logs_sanitized_client_platform_and_version` → 5 passed, 0 failed; CC-24 заповнено.
- [x] **2.7 [TEST][DEV] SEC-5: CSP на вмісті вкладень.** Відповіді `GET /attachments/{id}/content` і `/thumb` додатково мають `Content-Security-Policy: sandbox; default-src 'none'`; решта заголовків (`nosniff`, `Cache-Control`, `ETag`) без змін; тест. Доказ: `dotnet test tests/Wsi.Tests/Wsi.Tests.csproj --filter "FullyQualifiedName~Content_is_served_with_etag_disposition_and_ranges|FullyQualifiedName~Thumbnails_are_generated_without_upscaling_and_keep_transparency"` спершу впав на відсутньому CSP для обох маршрутів (2 failed); після зміни пройшов (2 passed, 0 skipped). Тести перевіряють CSP, `nosniff`, Cache-Control і ETag; CC-29 додано.
- [x] **2.8 [TEST][DEV] SEC-6: обмежувач спроб логіну.** Доказ: `dotnet test tests/Wsi.Tests/Wsi.Tests.csproj --filter "FullyQualifiedName~RateLimit"` → 3 passed, 0 failed, 0 skipped; до виправлення `Login_failure_tracking_is_bounded_and_expires_after_the_window` впав: 10 001-й IP отримав `unauthorized` замість явного `rate_limited`.
  - [x] 2.8.1 Абстракція часу `IClock` уже була в `SharedPasswordAuthenticator`; `ManualClock` дає детерміновану перевірку вікна без очікування реального часу.
  - [x] 2.8.2 При кожному вході очищаються застарілі записи; словник обмежено 10 000 IP. Досягнення межі логується; новий невдалий вхід при повному словнику явно отримує `429` з `Retry-After`, не губиться мовчки.
  - [x] 2.8.3 Тести підтверджують 5 невдалих → 6-й `429` з `Retry-After: 60`, вхід із тим самим IP після 61 с, відмову при 10 001-й активній IP-адресі та очищення всіх застарілих записів після вікна.
- [x] **2.9 [TEST] SEC-8: секрети не в логах.** Перехопити консольний вивід хоста під час сценарію «логін → запит → logout → невдалий логін»; перевірити, що в виводі немає `APP_PASSWORD`, значення токена, заголовка `Authorization`. (Для перехоплення дозволено `Console.SetOut` на час тесту; зміни продукту заради тесту не потрібні.) Доказ: `dotnet test tests/Wsi.Tests/Wsi.Tests.csproj --filter "FullyQualifiedName~Console_output_does_not_contain_password_token_or_authorization_header"` → 1 passed, 0 failed, 0 skipped; сценарій перевірив статуси login/status/logout/невдалого login і відсутність назви змінної, пароля, токена та заголовка у захопленому stdout.
- [x] **2.10 [DOC]** Заповнити `CC-22`, `CC-23`, `CC-24`; `docs/KNOWLEDGE.md`: «Автентифікація — за метаданими ендпоінта; новий ендпоінт без `AllowAnonymous` захищений автоматично». Доказ: `docs/CONTRACT-CHANGES.md` містить завершені CC-22 (health 503), CC-23 (OpenAPI Bearer) і CC-24 (клієнтські заголовки); правило secure-by-default додано до `docs/KNOWLEDGE.md`, CC-реєстр оновлено до CC-29.
- [ ] **S-END етапу 2.**
  - [x] S.1 `dotnet build Wsi.sln --no-restore -p:EnforceCodeStyleInBuild=true` після останньої зміни: 0 errors, 0 warnings.
  - [ ] S.2 Повний прогін PostgreSQL 17 завершився: `docs/test-runs/TEST-RUN-stage-2.txt`, 165 total, 163 passed, 2 skipped, 0 failed. Не зараховано як виконаний: критерій вимагає `Skipped = 0`; причини — відсутні `pdftotext` і `pg_dump` у PATH Windows.
  - [x] S.3 `LIVE_CHECKLIST.md` оновлено: поведінку спільної TCP-адреси за зворотним проксі залишено як неперевірений на сервері пункт із точним поясненням; `X-Forwarded-For` не враховується.
  - [x] S.4 Оновлено `docs/CHANGELOG.md` (Unreleased), `docs/KNOWLEDGE.md`, `docs/CONTRACT-CHANGES.md` (CC-29) і документаційні докази в `ACCEPTANCE.md`.
  - [x] S.5 `ACCEPTANCE.md` доповнено звітом етапу 2 й покриттям auth/rate-limit; критерії, що ще не повністю підтверджені, залишено «немає».
  - [x] S.6 R-0 scan: у `src/` лише `ErrorCodes.NotImplemented`/501; у змінених тестах немає порожніх `catch` або раннього `return`. Загальний пошук знайшов `return` лише в тілі recovery-тесту та в polling helper, не на початку тесту.
  - [x] S.7 Коміт і tag створено за прямим дозволом власника: commit `HEAD`, annotated tag `stage-2-done` (`git tag --points-at HEAD`).
  - [x] S.8 Звіт етапу додано сюди; первинний вивід тестів — у `docs/test-runs/`.

**Якщо щось пішло не так:** після переходу на fallback-політику `401` на невідомі маршрути ламає старий тест «невідомий шлях → 404 без токена» → це зміна поведінки, а не помилка: оновити тест (404 лише з токеном) і зафіксувати в `CC-23`.

---

## ЕТАП 3 — Валідація конфігурації (fail-fast)

**Мета:** жодних тихих значень за замовчуванням для **недійсних** налаштувань (N-9), звести перелік змінних до одного джерела (ТЗ, Додаток B).

- [x] **3.1 [DEV] Інвентар.**
  - [x] 3.1.1 Пошук усіх зчитувань конфігурації виконано; інвентар ключів зафіксовано в `docs/KNOWLEDGE.md`: ключ → точка читання → поточний fallback.
  - [x] 3.1.2 З Додатком B і `.env.example` звірено; legacy-ключ `PORT` прибрано на користь `HTTP_PORT`, Docker/healthcheck і тестові хости переведено на канонічне ім’я; `DB_CONNECTION_STRING` і тестові override позначено не публічними, решта DB compose-ключів узгоджено.
- [x] **3.2 [TEST] Тести валідатора спершу.** Доказ: `dotnet test tests/Wsi.Tests/Wsi.Tests.csproj --no-restore --filter "FullyQualifiedName~ConfigurationTests"` → 34 passed, 0 failed, 0 skipped. Перевірено відсутні обов'язкові ключі й задекларовані дефолти, фактичний `DB_HOST=db`, валідні й невалідні значення з діагностикою key/value/expected, обидва TLS-шляхи, обидва каталоги даних, явний шлях до `pg_dump` та повернення всіх одночасних помилок. Регресійні перевірки до виправлення падали для порожніх значень, `DB_HOST` і неіснуючого executable path; після виправлень проходять.
- [x] **3.3 [DEV] Реалізація валідатора.** Доказ: `WsiConfigValidator` перевіряє правила Додатка B й повертає всі помилки; `ConfigurationTests` 19/19 проходять.
- [x] **3.4 [DEV] Інтеграція у старт.**
  - [x] 3.4.1 `WsiHost.LoadOptions` викликає валідатор до побудови Kestrel і кидає `ConfigurationException` зі всіма помилками.
  - [x] 3.4.2 `Program.Main` ловить `ConfigurationException`, друкує кожну помилку в `stderr` і повертає код 78 без стеку.
  - [x] 3.4.3 Тест `LoadOptions_throws_one_exception_with_all_configuration_errors` перевіряє одночасні помилки TRASH_RETENTION_DAYS і BACKUP_KEEP.
  - [x] 3.4.4 У `MaintenanceService` прибрано fallback-вимикання cron і UTC для невідомого TZ; тепер починаються захисні exceptions після fail-fast валідації.
- [x] **3.5 [DEV] Перевірка каталогів і БД при старті. Доказ: два вузькі теста 3.5 проходять, 0 failed/0 skipped.**
  - [x] 3.5.1 `FILES_DIR`, `BACKUPS_DIR`: каталог створюється й перевіряється тимчасовим файлом; помилка містить ключ, конкретний шлях і причину.
  - [x] 3.5.2 Очікування БД циклується до `DB_STARTUP_TIMEOUT_SECONDS`; на помилці друкується коротке `WARN`, по таймауту — `DatabaseUnavailableException`, а в Program — код виходу 70.
- [x] **3.6 [DEV] `.env.example` з одного джерела (DEP-7). Доказ: `EnvExample_matches_validator_known_keys` проходить після синхронізації `.env.example` з `WsiConfigValidator.KnownKeys`.
  - [x] 3.6.1 Валідатор експортує `KnownKeys` із ключем, дефолтом і описом.
  - [x] 3.6.2 Тест `EnvExample_matches_validator_known_keys` перевіряє відповідність ключів `.env.example` і валідатора.
  - [x] 3.6.3 `.env.example` доповнено українськими коментарями про призначення ключів і допустимі значення.
- [x] **3.7 [DOC]** `docs/README.md` узгоджено з Додатком B; `CONTRACT-CHANGES` не змінюється, бо конфігурація не є частиною Server API; у `KNOWLEDGE.md` записано коди виходу 78/70.
- [x] **S-END етапу 3.**
  - [x] S.1 `dotnet build Wsi.sln --no-restore -p:EnforceCodeStyleInBuild=true` завершився успішно: 0 помилок, 0 попереджень.
  - [x] S.2 Повний прогін PostgreSQL 17 збережено в `docs/test-runs/TEST-RUN-stage-3.txt`: 199 total, 196 passed, 1 failed, 2 skipped. Власник прийняв винятки етапу 3: падіння `SearchPerformanceTests.Text_search_over_20000_items_stays_under_100_ms` є некритичним тестом на час відгуку, а 2 explicit skipped через відсутні `pdftotext` і `pg_dump` у PATH Windows неможливо коректно використати в поточному налаштуванні. Критичні й вузькі перевірки етапу виконані; реєстрація пропусків і machine-specific performance failure лишаються відкритими для наступних етапів.
  - [x] S.3 `LIVE_CHECKLIST.md` містить перевірки fail-fast кодів 78/70, каталогів `FILES_DIR`/`BACKUPS_DIR` та явного неіснуючого `PG_DUMP_PATH`; усі лишаються неперевіреними на сервері.
  - [x] S.4 `CHANGELOG.md`, `KNOWLEDGE.md` і `docs/README.md` узгоджено з фактичною валідацією; Server API не змінювався, тому `CONTRACT-CHANGES.md` не потребує запису.
  - [x] S.5 `ACCEPTANCE.md` оновлено: п. 13 підтверджено focused ConfigurationTests і розмежовано локальні/серверні докази; п. 17 містить результат повного stage-3 прогону та лишається «немає».
  - [x] S.6 R-0 scan: у `src/` лише очікувані `NotImplemented`/501 і `temporary write test` (реальна перевірка каталогу); у зміненому `ConfigurationTests.cs` немає раннього `return;` чи порожнього `catch`.
  - [x] S.7 Атомарний коміт етапу 3 створено; annotated-тег `stage-3-done` поставлено на фінальний commit із закриттям цього блоку. Сторонні зміни worktree до коміту не включені.
  - [x] S.8 Звіт етапу зафіксовано в цьому документі: реалізація fail-fast конфігурації завершена; доводи — successful build, 34/34 focused ConfigurationTests і повний прогін із прийнятим власником винятком.

---

## ЕТАП 4 — Чесні тести (без тихих пропусків)

**Мета:** після цього етапу зелений тест означає, що перевірку виконано (N-6, R-0, DEV-3…DEV-6). Тут же готуємо фікстури зображень — **до** видалення ImageSharp.

- [x] **4.1 [TEST] Реєстр тихих пропусків** (з 0.5.4): реєстр записано в `docs/DEVELOPMENT.md`: PDF-перевірку переведено на PdfPig, backup-перевірку — на `ToolLocator`; `return;` у polling/recovery helper-ах класифіковано як контрольний вихід після перевірки умови.
- [x] **4.2 [TEST] Допоміжник `ToolLocator`.**
  - [x] 4.2.1 `ToolLocator.Require("pg_dump")`: пошук через `PG_DUMP_PATH`, `PATH`, Windows-каталог PostgreSQL 17 і Docker launcher; exact-message та Docker-fallback покриті тестами.
  - [x] 4.2.2 `pg_restore`: порядок `PG_RESTORE_PATH` → каталог поруч із `PG_DUMP_PATH` → `PATH` → Windows-каталог PostgreSQL 17 → Docker; окремий тест перевіряє пріоритет сусіднього інструмента над `PATH`.
  - [x] 4.2.3 Тихі пропуски бекапу замінено на `Require`; backup-тест перевіряє дамп через `pg_restore`, відсутній інструмент завершується явним `InvalidOperationException`.
- [x] **4.3 [TEST] PDF без `pdftotext` (D-2).**
  - [x] 4.3.1 Ліцензію Apache-2.0 звірено з NuGet metadata; `PdfPig 0.1.16` додано лише до тестового проєкту через центральний реєстр і внесено в `THIRD-PARTY-NOTICES.md`.
  - [x] 4.3.2 Спайк-тест витягує кирилицю з PDF записувача через PdfPig; вузький прогін `Labels_pdf_contains_the_expected_text` — 1 passed, 0 skipped.
  - [x] 4.3.3 Виклик `pdftotext` замінено на `PdfText.Extract(bytes)`; тести відкривають/перевіряють PDF, кількість сторінок і текстовий код етикетки. Незалежного декодування QR-зображення немає.
- [x] **4.4 [TEST] Фікстури зображень (DEV-5).**
  - [x] 4.4.1 Створено всі фікстури, доступні без матеріалу власника: JPEG з EXIF orientation 1/3/6/8, PNG, WebP, GIF, BMP і пошкоджені файли; кожен файл ≤ 200 КБ. HEIC відкладається до етапу 6 за планом (файл має надати власник). Розміри звірено через `Get-ChildItem`.
  - [x] 4.4.2 Додано README походження й генератор `tools/images/Program.cs` поза `src/`; локальні файли позначено CC0. Генератор запускається окремо в Debug і не є release-збіркою; за рішенням власника ліцензійний ключ для нього не додається.
  - [x] 4.4.3 `AttachmentTests` використовує fixture-файли в upload та перевіряє формати, PNG alpha, перший кадр GIF і EXIF auto-orient (400×300 / 300×400); прямого `ImageSharp` посилання в тестах немає.
  - [x] 4.4.4 `Fixtures_exist` перевіряє наявність файлів; окремі інтеграційні тести проходять доступні фікстури через `attachment_processing`. Тестом підтверджено: обрізаний JPEG декодер відновлює; не-зображення лишається без thumbnail.
- [x] **4.5 [TEST] PostgreSQL 17 як умова.** `TestServer.InitializeAsync` перевіряє `SHOW server_version_num` ≥ `170000` і fails з інструкцією `tests/compose.tests.yaml`; compose має `postgres:17.6`, digest переноситься на етап 5.
- [x] **4.6 [TEST] Скан порожніх перевірок.** Скан `tests/**/*.cs` не знайшов `Assert.True(true)`, `Assert.Skip`/`SkipException` чи catch без фільтра, що перехоплює `Exception`. Знайдені три порожні catch — лише teardown тимчасових ресурсів у `TestSupport.cs` і `AttachmentTests.cs`; це раніше дозволений виняток, не пропуск assertion. Docker locator має фільтрований catch для недоступного launcher.
- [x] **4.7 [DOC]** `docs/DEVELOPMENT.md` має розділи «Потрібні інструменти для тестів», «Як запустити окремий клас», «Що робити, якщо тест падає з "tool not found"»; `ACCEPTANCE.md` містить статус DEV-3…DEV-6.
- [x] **4.8 [TEST] Повний прогін:** 2026-12-01 виконано повторний повний прогін після виправлення очікування для recoverable truncated JPEG; `215 passed, 0 failed, 0 skipped`, Duration `2 m 29 s`, лог `docs/test-runs/TEST-RUN-stage-4.txt`. Попередній історичний прогін 203/203 та проміжний fixture-прогін 214 passed/1 failed зафіксовано в тому самому логовому файлі для аудиту очікування.
- [x] **S-END етапу 4** (усі S.1–S.8 синхронізовано з успішним повним прогоном і atom-комітом етапу).
  - [x] S.1 `dotnet build Wsi.sln --no-restore` 2026-12-01: 6 solution-проєктів успішні, 0 помилок і 0 попереджень. Debug-only `make-fixtures` не входить до solution, щоб його ImageSharp license notice не потрапляв у збірку сервера.
  - [x] S.2 Повний прогін на PostgreSQL 17 виконано 2026-12-01 у `docs/test-runs/TEST-RUN-stage-4.txt`: `215 passed, 0 failed, 0 skipped`, Duration `2 m 29 s`. Проміжні історичні результати 203/203 і 214/215 з one fixture expectation failure збережені в тому самому логові для прозорості.
  - [x] S.3 `LIVE_CHECKLIST.md` перевірено й оновлено; нових stage-4 перевірок, які потребують живого сервера, немає.
  - [x] S.4 `CHANGELOG.md`, `KNOWLEDGE.md`, `DEVELOPMENT.md`, `THIRD-PARTY-NOTICES.md` оновлено; видимих клієнтам змін Server API немає.
  - [x] S.5 `ACCEPTANCE.md` оновлено. DEV-5 лишається «немає» до надання HEIC-фікстури власником на етапі 6.
  - [x] S.6 R-0 скан: тихих пропусків немає; три порожні teardown-catch явно класифіковані як раніше дозволений виняток.
  - [x] S.7 Атомарний коміт етапу 4 та annotated-тег `stage-4-done` створюються для явного набору змін етапу; сторонній файл `All tests from Solution.testsession` не включається.
  - [x] S.8 Звіт етапу й посилання на докази зафіксовано в цьому блоці та `docs/test-runs/TEST-RUN-stage-4.txt`.

---

## ЕТАП 5 — Docker: закріплення, ресурси, перший запуск на сервері

**Мета:** образ збирається й працює на реальному сервері (amd64), версії закріплені, пам'ять під контролем. Дві частини: `[DEV]` до обіду, `[SRV]` після.

**Докази [DEV], 2026-12-01.** Локальна збірка `wsi-server:1.0.2` для `linux/amd64` із закріпленими базовими образами успішна; розмір — 438345734 байти, digest маніфесту amd64 — `sha256:ca52cd9d31dc70e536cc6c93a76af330f3a2c39f29ace35472d4e9153e3a7bef`. Це digest локально перевіреного артефакту, не підтвердження його доставки. Окремий Linux baseline: 208/215 тестів пройшли; це не результат димового тесту або серверного приймання етапу 5.

Попередні перевірки цієї ж сесії (не повторювалися під час звірки документації):

- `docker buildx imagetools inspect --raw` окремо для `mcr.microsoft.com/dotnet/sdk:10.0.404-noble`, `mcr.microsoft.com/dotnet/aspnet:10.0.15-noble` і `postgres:17.6` підтвердив наявність `linux/amd64` у кожному маніфесті. Поточні `tag@sha256` збігаються з реєстром: обидва Noble-образи в `Dockerfile`, той самий PostgreSQL 17.6 в `compose.yaml` і `tests/compose.tests.yaml`.
- `docker compose config --quiet` завершився без помилок і попереджень. У розгорнутій конфігурації збірки перевірено локальний `build`, ліміти API 1g / БД 768m, відсутність опублікованого порту БД, залежність API від `service_healthy` і параметри PostgreSQL: `shared_buffers=128MB`, `effective_cache_size=512MB`, `work_mem=8MB`, `maintenance_work_mem=64MB`, `max_connections=50`.
- Після локального smoke `docker compose down -v` видалив контейнери й мережу проєкту; тимчасові дані видалено, контейнерів smoke-проєкту залишилося 0.

- [x] **5.1 [DEV] Закріплення образів (DEP-1).**
  - [x] 5.1.1 Три точні теги з `docs/KNOWLEDGE.md` окремо перевірено в реєстрах через `docker buildx imagetools inspect --raw`; доказ вище, незалежно від локальної збірки.
  - [x] 5.1.2 Піни `image:tag@sha256:…` звірено з реєстром версій у `Dockerfile`, `compose.yaml`, `tests/compose.tests.yaml`.
  - [x] 5.1.3 В образі додатка: тег `wsi-server:<Version з src/Wsi.Api/Wsi.Api.csproj>`, без `latest`. `push-image.ps1` читає `Version` через MSBuild; Compose вимагає відповідний `WSI_VERSION`.
- [x] **5.2 [DEV] Dockerfile (DEP-2, E-1).**
  - [x] 5.2.1 Прибрати `--platform=$BUILDPLATFORM` і коментарі про arm64; ціль — `linux-x64` (`-r linux-x64` у `dotnet publish`, `--self-contained false`).
  - [x] 5.2.2 На погодженому Ubuntu Noble штатні джерела не надають `postgresql-client-17`; залишено `noble-pgdg` із `signed-by` та перевіркою SHA-256 ключа. Доказ перевірки пакета — `docs/KNOWLEDGE.md`; результат у зібраному контейнері — 5.4.3.
  - [x] 5.2.3 Після `apt-get install`: `rm -rf /var/lib/apt/lists/*`; користувач — непривілейований (`APP_UID`/`APP_GID` за `.env.example`); перевірити, що `USER` у Dockerfile не посилається на невизначену build-змінну (runtime-користувача вже задає `compose.yaml`); `ENTRYPOINT` без оболонки (exec-форма).
  - [x] 5.2.4 `HEALTHCHECK`: `dotnet Wsi.Api.dll --healthcheck` викликає `HealthCheckAsync`, що виконує `GET /healthz` на `localhost` (`HTTP_PORT`, типово 9992): HTTP без `TLS_CERT_PATH`, HTTPS із непорожнім `TLS_CERT_PATH` (рішення власника, ТЗ §4). Код виходу 0 для HTTP 2xx, 1 для неуспішної відповіді, помилки з’єднання або таймауту. Підтвердити виконання команди в налаштованому режимі. Інтервал 60 с, `timeout` 10 с, `retries` 3, `start_period` 90 с; навантаження й холодний старт виміряти в 5.6.
  - Звірка 5.2.3 (2026-12-01): очищення apt, exec-форма `ENTRYPOINT` і перевизначення UID/GID у Compose є; `docker image inspect` закріпленого `aspnet:10.0.15-noble@sha256:f7b58ba6e8f2cbe11c3cb58e8a5f5f2a077834095e24f21e6eb969ab4f9eb4bf` підтвердив `APP_UID=1654` у `.Config.Env`.
  - Статична звірка 5.2.4: `Program.cs` викликає `WsiHost.HealthCheckAsync`; GET до `/healthz`, вибір схеми, коди 0/1 і параметри Docker 60/10/3/90 відповідають погодженому критерію.
  - Перевірка 5.2.4 на сервері (2026-12-01): через `ssh -o BatchMode=yes -o ConnectTimeout=8 main@homeserver` команда `docker exec wsi-api-1 dotnet Wsi.Api.dll --healthcheck` повернула 0. Вибірковий `docker inspect` повернув 0: `HTTP_PORT=9992`, `TLS_configured=false`, `healthy`, останні 5 перевірок із кодом 0; `Test=["CMD","dotnet","Wsi.Api.dll","--healthcheck"]`, інтервал 60 с, таймаут 10 с, початковий період 90 с, 3 спроби. SSH повернув 0. Підтверджено чинний HTTP-режим; HTTPS звірено лише за кодом. Пункт 5.5 не перевірявся.
- [x] **5.3 [DEV] compose.yaml (DEP-3, DEP-4, DEP-5).**
  - [x] 5.3.1 `image: wsi-server:${WSI_VERSION}` (+ `build:` для збірки локально); `restart: unless-stopped`; `depends_on: db: condition: service_healthy`.
  - [x] 5.3.2 `mem_limit` на рівні сервісу: `api` 1g, `db` 768m (початкові значення; перегляд у 5.6).
  - [x] 5.3.3 П'ять параметрів PostgreSQL підтверджено розгорнутою конфігурацією вище; `src/Wsi.Api/WsiHost.cs` задає `MaxPoolSize = 30` при `max_connections=50`.
  - [x] 5.3.4 База **не** публікує порт назовні; `POSTGRES_PASSWORD` — обов'язкова підстановка з оточення Compose (штатно `.env`); `./data/files`, `./data/backups`, `./data/postgres` — bind-mount. Тестова БД окремо публікує порт лише на loopback.
  - [x] 5.3.5 `docker compose config --quiet` — без помилок і попереджень про невизначені змінні.
- [x] **5.4 [DEV] Збірка і локальний димовий тест (Docker Desktop).**
  - [x] 5.4.1 Локальна збірка образу успішна; тег, розмір і digest маніфесту наведені в доказах [DEV] вище.
  - [x] 5.4.2 Ізольований локальний Compose-стек досяг `healthy`; `GET /healthz`, `GET /api/v1/meta`, `POST /api/v1/auth/login` і `GET /api/v1/status` з токеном повернули HTTP 200. API працював із UID 1654.
  - [x] 5.4.3 `docker compose exec api pg_dump --version` → `17.12` (у контейнері застосунку).
  - [x] 5.4.4 Відкат smoke: `docker compose down -v` видалив контейнери й мережу; тимчасові дані видалено, контейнерів проєкту залишилося 0.
- [x] **5.5 [OWNER] Доставка образу на сервер.** Образ збирається на ПК (5.4); доставку виконує власник, у плані вона не описується. Виконавець повідомляє власнику тег і digest образу.
  - Доказ (2026-12-01): власник підтвердив доставку. Через `ssh -o BatchMode=yes -o ConnectTimeout=8 main@homeserver` вибірковий `docker inspect` підтвердив: `wsi-api-1` запущений, його фактичне поле `.Image` дорівнює `.Id` локального тегу `wsi-server:1.0.2`: `sha256:5048072a8f9d9a32334b150641efe3e77acea02cef69f0edd056c8e55ac72e01`. Серверний `.RepoDigests` містить `wsi-server@` із тим самим хешем. Це окремі поля; digest маніфесту amd64 з 5.4 (`sha256:ca52cd9d31dc70e536cc6c93a76af330f3a2c39f29ace35472d4e9153e3a7bef`) не використовувався для порівняння ID.

  Історична примітка (до підтвердження доставки в 5.5): локальний тест `push-image.ps1` із підміною Docker перевірив повідомлення про тривале завантаження, обробку успіху/помилки та очищення job, але сам по собі не підтверджував доставку.
- [x] **5.6 [SRV] Перший запуск на реальному сервері (DEP-6).**
  - [x] 5.6.1 Каталог проєкту, `.env` (секрети **не** в git; `chmod 600 .env`), `APP_UID/APP_GID` = `id -u`/`id -g` користувача, що володіє `data/`; створити `data/files`, `data/backups`, `data/postgres` з правильними правами.
    - 2026-12-01, `main@homeserver`, `/home/main/wsi-server`: `id` → `1000:1000`; `stat` (режим, UID:GID) → `.env` `600 1000:1000`, `data` `755 0:0`, `data/files` і `data/backups` `755 1000:1000`, `data/postgres` `700 999:0`. Каталог розгортання не є Git-репозиторієм; вміст `.env` не читали, значення змінних у ньому окремо не перевіряли.
    - `docker inspect` підтвердив обидва запущені контейнери з цього каталогу. PID 1 API має UID:GID `1000:1000` (також `.Config.User`), PostgreSQL — `999:999`. Bind-монтування API `data/files` → `/data/files` та `data/backups` → `/data/backups` і БД `data/postgres` → `/var/lib/postgresql/data` мають `rw=true`; `test -r/-w/-x` від відповідних користувачів контейнерів пройшов. Монтування БД `data/backups` → `/backups` має `rw=false`: читання та прохід доступні, запис недоступний.
    - Повторна перевірка після виправлення власником: `data/` тепер `755 1000:1000`; `main` проходить `test -r/-w/-x` для `data/`, `data/files`, `data/backups`. `.env` лишився `600 1000:1000`; перевірено лише `APP_UID=1000` і `APP_GID=1000`, які збігаються з користувачем API. `data/postgres` лишився `700 999:0`.
  - [x] 5.6.2 Перевірити власника порту `9992` на чинному розгортанні.
    - 2026-12-01: `docker port wsi-api-1` → `9992/tcp` на `0.0.0.0:9992` і `[::]:9992`; `docker ps --filter publish=9992` показав лише `wsi-api-1`, `ss` підтвердив `LISTEN` на обох адресах. Порт зайнятий цільовим сервісом, а не вільний; перед холодним запуском потрібна окрема перевірка в 5.6.3.
  - [x] 5.6.3 Перед холодним запуском, після погодженої зупинки чинного API, перевірити, що TCP-порт `9992` вільний. `docker compose up -d`; `docker compose logs -f api` — спостерігати старт; **виміряти час від `up` до `healthy`** (холодний старт E-6) і час першого запиту; записати. Підібрати `start_period` = виміряний час × 2.
    - 2026-12-01: preflight `config --quiet` пройшов, після `stop` порт був вільний, після `up` обидва сервіси `healthy` на незмінних образах. [Виміри й область застосування `start_period`](docs/KNOWLEDGE.md#холодний-старт-на-homeserver).
  - [x] 5.6.4 `docker stats --no-stream` у спокої і після 50 запитів до `/api/v1/status` — пам'ять `api` і `db`; порівняти з `mem_limit`; скоригувати. Записати `free -h` до/після (вплив на інші служби).
    - 2026-12-01: 50/50 HTTP 200 після штатного входу; [заміри до/після й обґрунтування незмінних лімітів](docs/KNOWLEDGE.md#виміри-на-цільовому-сервері).
  - [x] 5.6.5 Навантаження healthcheck: `docker stats` у спокої протягом 3 хв (CPU%); якщо healthcheck помітно навантажує CPU — збільшити інтервал.
    - 2026-12-01: трихвилинний замір у [KNOWLEDGE](docs/KNOWLEDGE.md#виміри-на-цільовому-сервері); доказів для збільшення інтервалу немає, інтервали не змінено.
  - [x] 5.6.6 Закрити розділи A (збірка/старт) і B (бекап/відновлення) `LIVE_CHECKLIST.md` у погодженому власником обсязі одного хоста (ТЗ §4).
    - Підтверджена частина DEP-6 (2026-12-01, ізольований Compose-проєкт на homeserver): ротація резервних копій за розкладом (4 дампи, залишилися 3), ручний `POST /api/v1/backups` і повне Docker-відновлення зі зміною `epoch`. [Докази та межі вправи](LIVE_CHECKLIST.md#b-резервні-копії-та-відновлення).
    - A: ліцензійні умови ImageSharp зафіксовано; fail-fast конфігурації, БД та шляхів підтверджено на homeserver. [Докази](LIVE_CHECKLIST.md#a-збірка-та-запуск).
    - B: логічне перенесення в ізольовану ціль на homeserver зараховано за відновленням дампа й копії `data/files`, HTTP `200` цільового API, новим `epoch` і збігом SHA-256 вкладення. Фізичний переїзд: N/A, не пройдений. [Докази](LIVE_CHECKLIST.md#b-резервні-копії-та-відновлення).
  - [x] 5.6.7 Автозапуск після перезавантаження хоста: **спершу запитати власника**, чи можна перезавантажити сервер і коли (на ньому працюють інші служби); без явної згоди не виконувати. Після згоди — `sudo reboot`; після старту `docker compose ps` — обидва сервіси `Up (healthy)` без ручного втручання.
    - 2026-12-01: [зміна boot ID, час старту й стан обох наявних контейнерів без ручного `up`](LIVE_CHECKLIST.md#a-збірка-та-запуск).
  - [ ] 5.6.8 Якщо щось не працює — **не підганяти тест/чек-лист**; записати помилку в `KNOWLEDGE.md` («Відомі проблеми Docker на цьому сервері») і виправити причину.
- [x] **5.7 [DOC]** `docs/README.md`: встановлення на сервері (кроки з 5.6), обмеження платформи (**лише amd64**, без обіцянок щодо ARM), «Як оновити сервер»; `KNOWLEDGE.md`: таблиця «Виміри на цільовому сервері» (старт, пам'ять); `ACCEPTANCE.md`: DEP-1…DEP-6.
- [x] **S-END етапу 5** (S.3: розділи A і B на сервері в погодженому обсязі; S.2: виняток власника за ТЗ §4; S.7: цей коміт і тег `stage-5-done`).
  - [x] S.1 `dotnet build Wsi.slnx`: 6 проєктів, 0 помилок, 0 попереджень (отже, 0 нових).
  - [x] S.2 Закрито за явним винятком власника (ТЗ §4), не як зелений прогін. Початковий повний прогін на ізольованому локальному PostgreSQL 17.6 (образ за digest): `docs/test-runs/TEST-RUN-stage-5.txt`; 215 виконано, 211 пройшли, 4 впали, 0 пропущено, код виходу 1.
    - `ConfigurationTests.ToolLocator_uses_postgres_from_docker` і `LabelAndBackupTests.Manual_backup_creates_a_restorable_dump_and_is_listed`: launcher завершився з кодом `-2147450726`; для `pg_dump` лог прямо вказує на відсутній `pg-tool.dll` поруч із тимчасовим launcher.
    - `AuthAndProtocolTests.Meta_server_version_equals_the_build_version`: `BuildVersion()` отримав `null` там, де очікувалося ненульове значення.
    - `SearchPerformanceTests.Text_search_over_20000_items_stays_under_100_ms`: не виконано вимогу `p95 < 100 ms`.
    - Повторна вузька перевірка (2026-12-01): `BuildVersion()` шукає `Wsi.slnx`. Перед запуском у Windows: `dotnet publish tools/pg-tool/pg-tool.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o tools/pg-tool/publish` (успішно). `TestSupport` копіює лише EXE, тому потрібен single-file publish, а не звичайний apphost із сусіднім DLL.
    - `dotnet test tests/Wsi.Tests/Wsi.Tests.csproj --no-build --filter 'FullyQualifiedName~Meta_server_version_equals_the_build_version|FullyQualifiedName~ToolLocator_uses_postgres_from_docker|FullyQualifiedName~Manual_backup_creates_a_restorable_dump_and_is_listed'`: 3 пройшли, 0 впали, 0 пропущено (23,2 с).
    - Повторний повний прогін (2026-12-01): `dotnet test Wsi.slnx --no-build` без фільтра, той самий ізольований PostgreSQL 17.6 (`127.0.0.1:55433`) та опублікований single-file `pg-tool`. Доказ: `docs/test-runs/TEST-RUN-stage-5-rerun.txt`. 215 виконано, 214 пройшли, 1 впав, 0 пропущено; код виходу 1, `Total time: 1,2293 Minutes`.
    - Усі три виправлені тести пройшли. Єдиний збій: `SearchPerformanceTests.Text_search_over_20000_items_stays_under_100_ms`, повідомлення `p95 query time must stay below 100 ms`; числового p95 не виведено. Поріг `p95 < 100 ms` не змінено; подальша перевірка продуктивності на етапах 14–15.
  - S.3 виконано в погодженому обсязі одного хоста; S.4–S.5 задокументовано, клієнтський контракт не змінено.
  - [x] S.6 Скан R-0 в межах змін етапу: у `src/` змін немає; у `tests/Wsi.Tests/AuthAndProtocolTests.cs`, `tests/compose.tests.yaml`, `Dockerfile`, `compose.yaml` і `push-image.ps1` маркерів R-0 не знайдено. У зміненому тестовому файлі немає `return;` чи порожніх `catch`. Це не повний скан репозиторію.
  - [x] S.7 Закрито цим атомарним комітом `stage 5: …` та анотованим тегом `stage-5-done` на ньому.
  - [x] S.8 Звіт етапу:
    - Підготовлено зміни Docker-розгортання, публікації образу та ізольованого тестового PostgreSQL.
    - Live-перевірки A і B виконано на одному хості за погодженим обсягом; докази в `LIVE_CHECKLIST.md` і `ACCEPTANCE.md`.
    - `dotnet build Wsi.slnx`: 6 проєктів, 0 помилок і попереджень; вузька перевірка: 3 із 3 тестів пройшли.
    - Повні прогони: `docs/test-runs/TEST-RUN-stage-5.txt` та `docs/test-runs/TEST-RUN-stage-5-rerun.txt`; після виправлень залишився один збій продуктивності пошуку.
    - Відхилення: S.2 закрито за винятком власника (ТЗ §4), не як зелений прогін; відкритий пункт на етапи 14–15: повторно перевірити поріг `p95 < 100 ms`.

**Якщо щось пішло не так:** `permission denied` на `data/…` → `APP_UID` не збігається з власником каталогу; `healthy` не настає → дивитись лог `api` (помилка конфігурації з етапу 3 тепер має бути зрозумілою); зайнятий порт → змінити `HTTP_PORT`.

---

## ЕТАП 6 — Зображення I: спайк на сервері, вибір альтернативи ImageSharp

**Мета:** від ImageSharp відмовляємося (рішення власника). Вибрати заміну **за вимірами на цьому CPU**, а не за припущенням. Робоча гіпотеза — libvips із пакетів Debian зовнішнім процесом (A); запасний варіант — Magick.NET (B). Код продукту на цьому етапі **не змінюється** (спайк-код — поза `src/`).

- [x] **6.0 [OWNER] Матеріали від власника (зупинка до отримання).** 2–3 файли HEIC з телефона (бажано один великий) і дозвіл зберегти їх у `tests/Wsi.Tests/assets/images/`. Доказ: 4 файли HEIC у `tests/Wsi.Tests/assets/images` (`heic1–2` 8192×6144 = 50 Мп, `heic3–4` 4096×3072; OnePlus 11 5G, EXIF без GPS), прочитано pillow-heif 2026-12-02; походження — README тієї теки.
- [x] **6.1 [DEV] Корпус тестових зображень.** Доказ: генерацію й локальні перевірки зафіксовано в 6.1.1; усі 17 контрольних сум на сервері збіглися за виводом власника (6.1.2).
  - [x] 6.1.1 Скрипт `tools/images/make-corpus` (shell/PowerShell; поза продуктом) створює: JPEG 12 Мп із EXIF orientation 1/3/6/8; JPEG **50 Мп**; PNG з прозорістю; PNG без; WebP; GIF анімований (3 кадри); BMP; HEIC (від власника, 6.0); обрізаний JPEG; текстовий файл `.jpg`; PNG із малим розміром файлу, але величезними розмірами пікселів (наприклад 30 000×30 000 однотонний — перевірка «бомби декомпресії»). Доказ: PowerShell 7 скрипт `tools/images/make-corpus.ps1`. `pwsh tools/images/make-corpus.ps1 -OutDir /tmp/p1` (pwsh 7.5.4, Linux, ImageMagick 6.9.12): 17 файлів, 35 с, самоперевірки скрипта пройдені; незалежно (Pillow): EXIF 1/3/6/8, після автоповороту файли збігаються (різниця ≈ 0,3/255), PNG-бомба 30000×30000 = 2,6 МБ, CRC чанків і zlib-потік коректні (2 700 030 000 байт), `sha256sum -c SHA256SUMS` без помилок; два запуски дають однаковий `SHA256SUMS`. Не перевірено: Windows і ImageMagick 7.
  - [x] 6.1.2 Корпус копіюється на сервер у `/tmp/imgspike/` (великі файли — **не** в git). Доказ: за наданим власником виводом `cd /tmp/imgspike && sha256sum -c SHA256SUMS` на сервері всі 17 файлів отримали статус «Гаразд».
- [x] **6.2 [DOC] Таблиця критеріїв (IMG-2) у `docs/KNOWLEDGE.md`** (рядки — кандидати A і B, стовпці — критерії 1–8 з ТЗ + «зручність на Windows» як додатковий тай-брейкер). Заповнюється по ходу. Доказ: розділ «Вибір бібліотеки зображень (IMG-2): таблиця критеріїв» у `docs/KNOWLEDGE.md` (A і B × критерії 1–8 + Windows, перед «Нюанси»); комірки `⏳ N` заповнюються підзадачами 6.3–6.6, вердикти — у 6.6.1.
- [x] **6.3 [SRV] Спершу базовий прогін ImageSharp; потім кандидат A: libvips із пакетів Debian.** Доказ: 6.3.1–6.3.7 закрито; [виміри й матриця IMG-2](docs/KNOWLEDGE.md#вибір-бібліотеки-зображень-img-2-таблиця-критеріїв).
  - [x] 6.3.1 У чистому контейнері `debian:13-slim`: `apt-get update && apt-get install -y --no-install-recommends libvips-tools libheif-plugin-libde265`; записати **список підтягнутих пакетів і розмір** (`apt-get install -s` / `du`). Версія: `vips --version`. Доказ: `main@homeserver`, 02.12.2026: 133 нові пакети, 46.8 MB архівів, +151 179 264 байти в `/usr` за `du`, `vips --version` → `vips-8.16.1`; [повний список](docs/KNOWLEDGE.md#пакети-libvips-631).
  - [x] 6.3.2 Підтримувані формати: `vips -l | grep -i -E "heif|jpeg|png|webp|gif"` — підтвердити, що HEIC-завантаження доступне й **HEIC з iPhone (HEVC) декодується** на файлах власника. Доказ: 02.12.2026, `/tmp/libvips.tJfdbZ/6.3.2.log` на `homeserver` (ім’я має кінцевий CR): усі п’ять завантажувачів; чотири `heic-owner` декодовано в JPEG 256×192.
  - [x] 6.3.3 Прогін `vipsheader` і мініатюр 256/1024 на кожному файлі, з EXIF-автоповоротом, без збільшення, JPEG Q82 або PNG при альфі. Доказ: 02.12.2026, `homeserver:/tmp/libvips-run.6ZGJMW/6.3.3.log`: 17 файлів, суфікс `>` у `-s`, GIF 640×480 при 1024; PNG для 4-канального sRGB, JPEG для непрозорого PNG; псевдо-JPEG `255`, великий PNG `124` для обох розмірів.
  - [x] 6.3.4 Для кожного запуску мініатюри: час і **пікова пам'ять** (`/usr/bin/time -v`). Доказ: `homeserver:/tmp/libvips-run.6ZGJMW/6.3.3.log`, 34/34 виміри; JPEG 12 Мп до 1,19 с, JPEG 50 Мп до 51 780 KiB, HEIC 50 Мп до 274 624 KiB.
  - [x] 6.3.5 **Процесна ізоляція:** `kill -9`, таймаут і пошкоджений вхід, shell-обгортка. Доказ: `homeserver:/tmp/libvips-run.6ZGJMW/6.3.5*.log`: SIGKILL `137`, таймаут `124`, псевдо-JPEG `255`, обгортка жива; обрізаний JPEG `0` з попередженням, `vips thumbnail --fail-on warning` → `1`, валідний контроль → `0`.
  - [x] 6.3.6 **Захист від «бомби».** Доказ: `homeserver:/tmp/libvips-run.6ZGJMW/{6.3.3,6.3.6}.log`: вбудованого раннього відхилення PNG 30 000×30 000 не спостерігали (`124`, 8,01/8,02 с, 179 492/194 128 KiB без піксельного порога); `vipsheader` із порогом 60 Мп відхилив PNG (`3`, 0,29 с, 34 264 KiB), пропустив JPEG 50 Мп (`0`).
  - [x] 6.3.7 Усі запуски на сервері. Доказ: `homeserver:/tmp/libvips-run.6ZGJMW/6.3.7.log`: Core 2 Duo T7700 без SSE4/AVX, `vips-8.16.1`, `no-SIGILL-diagnostic`.
- [ ] **6.4 [SRV] Кандидат B: Magick.NET.** Пропущено за явним рішенням власника (ТЗ §4.4, IMG-2), не виконувалося; це виняток, а не проходження всіх критеріїв кандидатом A.
- [x] **6.5 [DOC] Перевірка вразливостей у погодженому обсязі.** Доказ: аудит Debian та ImageSharp у `docs/KNOWLEDGE.md` і рішення власника в ТЗ §4.4. Критерій 6 для Debian 8.16.1 не пройдено; історичну версію `libde265-0` не підтверджено. Додатковий аудит виключено, залишковий ризик прийнято.
  - [x] 6.6.1 Зафіксувати факти в таблиці 6.2 у погодженому обсязі. Доказ: матриця IMG-2 та висновок у `docs/KNOWLEDGE.md`; відсутні виміри не зараховано як проходження.
  - 6.6.2 Не застосовується: A не пройшов усе, B виключено рішенням власника (6.4, ТЗ §4.4).
  - [x] 6.6.3 Висновок і підтвердження власника. Доказ: «Висновок етапу 6 для власника» у `docs/KNOWLEDGE.md` (вибір, образ, Windows); у ТЗ §4.4 зафіксовано згоду на закриття й подальший перехід.
  - 6.6.4 Замінено остаточним рішенням власника (ТЗ §4.4): зупинка більше не потрібна; критерії 8.19.0 не підтверджено.
- [x] **6.6 [OWNER] Рішення.** Доказ етапу 6: застосовні 6.6.1 і 6.6.3 виконано, власник прийняв залишковий ризик спайку. Чинна ціль: [IMG-2](02-SERVER-FIX-TZ.md#44-обробка-зображень).
- [x] **6.7 [DOC] Документація рішення.** Доказ: чернетка в `docs/ARCHITECTURE.md`, цільова версія й ліцензія в `THIRD-PARTY-NOTICES.md`, виміри в `docs/KNOWLEDGE.md`, призначення інструментів у `tools/images/README.md`.

**Звіт етапу 6**
- Збережено базовий прогін ImageSharp і серверний спайк Debian libvips 8.16.1 (6.3).
- Debian 8.16.1 не пройшла критерій 6; висновки не перенесено на 8.19.0.
- Власник прийняв залишковий ризик; Magick.NET, збірку й запуск 8.19.0 та додатковий аудит виключено.
- Поточний продукт не змінено; етап 7 не розпочато, live-перевірки відкладено до міграції.
- Відкритих питань до власника для закриття етапу немає; IMG-5 залишається чинним.

- [x] **S-END етапу 6.** Доказ: виконано застосовні S.3, S.4, S.8; винятки наведено нижче.
  - S.1–S.2: не запускали за погодженим обсягом; код і тести не змінено.
  - [x] **S.3** Доказ: майбутні серверні перевірки додано до `LIVE_CHECKLIST.md`, як виконані їх не позначено.
  - [x] **S.4** Доказ: `docs/CHANGELOG.md` (`Unreleased`) та `docs/KNOWLEDGE.md` оновлено; змін контракту немає.
  - S.5: приймання міграції не проводили, нових результатів тестів для `ACCEPTANCE.md` немає.
  - S.6: не застосовується, `src/` і `tests/` не змінено.
  - S.7: коміт і тег не створювали за вказівкою власника.
  - [x] **S.8** Доказ: звіт етапу вище.

---

## ЕТАП 7 — Зображення II: міграція з ImageSharp, HEIC, ізоляція

**Мета:** виконати міграцію за [IMG-2](02-SERVER-FIX-TZ.md#44-обробка-зображень) і видалити ImageSharp. CLI-приписи в 7.1.4–7.1.5, 7.3.1–7.3.3, 7.6–7.7 та 7.8 нечинні; застосовні вимоги наведено нижче. Спосіб ізоляції збоїв декодера від API ще не визначено. **Стан (2026-12-02):** реалізація виконана через NetVips 3.2.0 у процесі API за рішенням власника (ТЗ §4.4). За вказівкою власника збірки, тести та будь-які запуски в цьому проході не виконувалися: усе, що їх потребує, лишається `[ ]` із причиною; закриті пункти підтверджені лише наявністю коду/документа, а не запуском.

- [ ] **7.1 [TEST] Тести спершу (мають падати).** Не виконано: за вказівкою власника тести не писалися й не запускалися. Чинні `AttachmentTests` (EXIF 1/3/6/8, PNG, WebP, GIF, BMP, `not-an-image.jpg`, `corrupt.jpg` → мініатюра створюється) уже покривають частину 7.1.2–7.1.3; розбіжність: 7.1.3 вимагає `hasThumbnail=false` для `corrupt.jpg`, а тест очікує `true` (libvips відновлює обрізаний JPEG) — за правилом «тести визначають поведінку» реалізація слідує тесту.
  - [ ] 7.1.1 HEIC: завантаження `heic-*.heic` → `hasThumbnail=true`, мініатюри 256/1024 існують, `width/height` коректні (за фікстурою).
  - [ ] 7.1.2 Усі формати з 4.4: розміри після EXIF-орієнтації (orient 6/8 → 300×400), прозорість → PNG-мініатюра, непрозорий → JPEG; мініатюра **не збільшує** `tiny-1x1.png`; пропорції збережені.
  - [ ] 7.1.3 Помилки: `not-an-image.jpg` і `corrupt.jpg` → `hasThumbnail=false`, **немає** падіння завдання, є запис у лозі рівня Information (розрізнення помилок IMG-3).
  - [ ] 7.1.4 Недоступна обробка → явна помилка завдання; після вичерпання спроб `status=failed`, `error` не порожній; сервер живий, PUT оригіналу успішний (IMG-6).
  - [ ] 7.1.5 Таймаут: зависла обробка припиняється, завдання падає з поясненням, API лишається доступним.
  - [ ] 7.1.6 «Бомба»: зображення з розмірами понад ліміт → `hasThumbnail=false` + лог «too large», без виділення пам'яті на декодування.
- [x] **7.2 [DEV] Порт і опції.** Доказ: 7.2.1 і 7.2.2 закриті.
  - [x] 7.2.1 Порт `IImageProcessor` (Application): `ProbeAsync(path)` → `(width,height,hasAlpha)` після орієнтації; `MakeThumbnailsAsync(path, outDir, id)` → шляхи; тип помилок: `UnsupportedImageException` (формат/пошкоджений/завеликий) і `ImageToolException` (збій/таймаут/нема інструмента). Доказ: `src/Wsi.Application/Images.cs` (`IImageProcessor`, `ImageInfo`, `ThumbnailFile`, обидва винятки); сигнатура `MakeThumbnailsAsync(path, workDir, id, sizes, ct)` повертає список файлів у робочому каталозі, перенесення в `thumbs/` робить обробник. Не збирано (вказівка власника).
  - [x] 7.2.2 Константи: таймаут 60 с на виклик, максимум пікселів (наприклад 250 Мп; значення обґрунтувати виміром 6.3.6), паралелізм обробки 1. Доказ: `NetVipsImageProcessor.CallTimeout` = 60 с, `MaxPixels` = 60 000 000 (обґрунтування: виміри 6.3.3/6.3.6 — 50 Мп JPEG/HEIC проходять, PNG-бомба 900 Мп відхиляється із заголовка; 250 Мп з прикладу не обрано, бо HEIC 50 Мп уже давав 274 624 KiB), паралелізм — `SemaphoreSlim(1,1)` у процесорі. Не збирано.
- [ ] **7.3 [DEV] Реалізація за IMG-2.**
  - [ ] 7.3.1 Ізолювати збої декодера від API й обмежити час та пам’ять обробки. Спосіб реалізації не визначено. Не закрито: у процесі API реалізовано піксельний ліміт із заголовка, таймаут 60 с через скасування обчислень libvips (кооперативне: одна нативна операція, напр. декод HEIC, не переривається) і один виклик за раз; **крах нативного коду не ізольовано**, ліміту пам'яті на виклик немає (лише `mem_limit` контейнера). Потрібне рішення власника: окремий процес чи прийняти ризик.
  - [x] 7.3.2 Спершу `Probe` (розміри/орієнтація/альфа; перевірка ліміту пікселів **до** декодування), далі генерація мініатюр у `thumbs/…tmp`, атомарне перейменування на `{id:N}_{size}.{jpg|png}`; прибирання тимчасових файлів у `finally`. Доказ: `NetVipsImageProcessor.ProbeCore/MakeCore/Describe` (ліміт за заголовком до декодування) і `AttachmentProcessingHandler.RunAsync` (тимчасові файли в `FILES_DIR/tmp`, а не в `thumbs/` — щоб їх чистив `BlobGc`; перенесення `File.Move(..., true)`, `finally` видаляє залишки). Не збирано.
  - [x] 7.3.3 Розрізняти помилки вхідного файлу та збої обробки за IMG-3. Доказ: `VipsException` на читанні/обробці → `UnsupportedImageException`; відсутня бібліотека, версія < 8.18, таймаут → `ImageToolException` (`ImageProcessing.cs`). Не збирано.
  - [x] 7.3.4 Обробник `attachment_processing` переписано на `IImageProcessor`: ті самі кроки (оновлення `width/height/hasThumbnail`, нова ревізія, подія), помилки за 7.1.3/7.1.4; семафор 1 на обробку зображень. Доказ: `Processing.cs` (`AttachmentProcessingHandler` приймає `IImageProcessor`; оновлення `width/height/hasThumbnail` через `EntityWriter.ModifyAsync` без змін), реєстрація в `ServiceRegistration.cs`; семафор — у `NetVipsImageProcessor`. Не збирано.
  - [x] 7.3.5 Видалити код ImageSharp із `Processing.cs`; стара функція «`HasTransparency` по пікселях» зникає. Доказ: у `Processing.cs` немає `SixLabors`/`HasTransparency`; пошук `sixlabors|imagesharp` у `src/` порожній. Не збирано.
- [ ] **7.4 [TEST][DEV] Прогін 7.1 → усі зелені.** Зберегти «було (падали) / стало (проходять)». Не виконано: тести не запускалися (вказівка власника).
- [ ] **7.5 [DEV] Видалення залежності (IMG-5).**
  - [x] 7.5.1 Прибрати пакет `SixLabors.ImageSharp` з усіх `csproj` і `Directory.Packages.props`; видалити з `THIRD-PARTY-NOTICES.md`. Доказ: пакет відсутній у `Directory.Packages.props`, `Wsi.Infrastructure.csproj`, `tools/images/make-fixtures.csproj` (генератор фікстур перенесено на NetVips); `THIRD-PARTY-NOTICES.md` оновлено. Додано `NetVips` 3.2.0 і `NetVips.Native.win-x64` (версія — реєстр `docs/KNOWLEDGE.md`; лише для Windows-розробки).
  - [x] 7.5.2 Прибрати `<WarningsNotAsErrors>NU1902;NU1903</WarningsNotAsErrors>` (1.3.3). Доказ: рядок видалено з `Directory.Build.props`.
  - [ ] 7.5.3 `dotnet list package --vulnerable --include-transitive` → **порожньо** (вивід у звіт). `dotnet build` → 0 попереджень NU19xx. Не виконано: збірка й `dotnet list` не запускалися (вказівка власника); чи є advisories для NetVips 3.2.0 — не перевірялося.
- [ ] **7.6 [DEV] Dockerfile.** Укомплектувати образ залежностями для обробки; перебудувати, звірити склад і записати розмір образу. Не закрито: `Dockerfile` має стадію `vips`, що збирає libde265, libheif і libvips з вихідників за версіями реєстру (SHA-256 tarball-ів; HEVC-декодер вбудований у libheif; у `final` лише спільні бібліотеки з apt і перевірка `ldd`). Стек libde265/libheif/libvips зібрано з цих вихідників в Ubuntu 24.04: `ldd` чистий, список apt у `final` покриває всі залежності, HEIC (одне зображення) і BMP дають мініатюри, імена класів завантажувачів збігаються з `AllowedLoaders`; `docker build`, HEIC з телефона (тайли), склад і розмір образу не перевірені.
- [ ] **7.7 [SRV] Перевірка на сервері.**
  - [ ] 7.7.1 Власник доставляє новий образ на сервер (як у 5.5); `docker compose up -d`.
  - [ ] 7.7.2 Завантажити корпус через API (скрипт `tools/upload-corpus`, поза `src/`); для кожного — статус обробки, `hasThumbnail`, `width/height`, мініатюри відкриваються.
  - [ ] 7.7.3 **Пам'ять:** `docker stats` під час обробки 50 Мп JPEG і під час черги з 20 завантажень; сумарний пік API й обробки нижче обмеження; інші служби сервера не постраждали (`free -h`).
  - [ ] 7.7.4 Збій декодера під час обробки → завдання повторюється/падає за правилами, API лишається доступним (логи).
  - [ ] 7.7.5 **HEIC власника:** [OWNER] візуально підтверджує мініатюри. На попередньому образі (пакети Noble) HEIC-мініатюри не створювалися (`error in tile`, `unable to call jpegsave_buffer`); PNG працював; перевірити на образі зі стадією `vips`.
- [ ] **7.8 [DOC]** Не закрито. Виконано: `ARCHITECTURE.md` (§ зображення), `docs/README.md` (HEIC), `CONTRACT-CHANGES` CC-26, `KNOWLEDGE.md` (реєстр і «Обробка зображень (етап 7)»), `DEVELOPMENT.md`, `THIRD-PARTY-NOTICES.md`, `CHANGELOG.md`, `TECH-DEBT.md`, `LIVE_CHECKLIST.md`. Не виконано: виміри 12/50 Мп і HEIC на новому стеку (залежать від 7.7). `ARCHITECTURE.md` (§ зображення — остаточно), `README.md` (формати, HEIC), `CONTRACT-CHANGES` `CC-26` (HEIC: `hasThumbnail=true`), `KNOWLEDGE.md` (виміри 12/50 Мп, HEIC), `DEVELOPMENT.md` (інструменти для тестів); документувати лише фактичні налаштування реалізації.
- [ ] **S-END етапу 7.**

---

## ЕТАП 8 — EF Core I: каркас, модель, початкова міграція

**Мета:** підготувати модель EF Core, **еквівалентну** чинній схемі, не змінюючи поведінки (EF ще не підключений до `IStore`). Основа — `EF-CORE-MIGRATION.md` (прочитати **повністю**).

- [ ] **8.1 [DEV] Гілка й сторожові тести.**
  - [ ] 8.1.1 `git switch -c ef-core` (від `stage-7-done`).
  - [ ] 8.1.2 Таблиця «інваріант DB-3.1…12 → тест, що це перевіряє»; для інваріантів без тесту (імовірно: 3.4 read-your-writes, 3.5 новий об'єкт на кожен `GetAsync`, 3.6 purge не змінює `rev`, 3.9 `Now` у мс, 3.7 порядок «події до коміту / хуки після», 3.8 виняток відкочує) **написати тести проти чинної Npgsql-реалізації** — вони мають проходити зараз і після міграції. Це головна страховка етапів 9–10.
- [ ] **8.2 [DEV] Пакети.**
  - [ ] 8.2.1 Взяти версії `Microsoft.EntityFrameworkCore`, `Npgsql.EntityFrameworkCore.PostgreSQL`, `Microsoft.EntityFrameworkCore.Design` (`PrivateAssets=all`) з реєстру (R-9; якщо ще немає — визначити за критеріями 0.8.2 і додати). Гілка 11.x заборонена (E-2).
  - [ ] 8.2.2 Додати до `Directory.Packages.props`; узгодити пряму версію `Npgsql` з тією, що вимагає провайдер (`dotnet list package --include-transitive`, без конфліктів NU1605).
  - [ ] 8.2.3 `dotnet-tools.json` з `dotnet-ef` версії, узгодженої з EF Core (за реєстром).
  - [ ] 8.2.4 `dotnet list package --vulnerable --include-transitive` — порожньо.
- [ ] **8.3 [DEV] Модель (`Wsi.Infrastructure/Persistence/`).**
  - [ ] 8.3.1 Рядкові класи: `EntityRow`, `HistoryRow`, `MutationRow`, `OutboxRow`, `JobRow`, `TokenRow`, `BackupRow` (тимчасово — зникне на етапі 13), `MetaRow`. `Wsi.Domain.Entity` у моделі **не** фігурує (DB-4).
  - [ ] 8.3.2 `WsiDbContext`: `ToTable` з явними snake_case іменами таблиць і колонок; `jsonb` — `HasColumnType("jsonb")` + конвертер `JsonObject↔string`; `timestamptz`; `HasSequence<long>("rev_seq")`; PK/унікальні/частинні індекси з **тими самими іменами**, що в `001_init.sql` (`HasName`).
  - [ ] 8.3.3 Увесь схематичний вміст `001_init.sql` має відповідник у моделі або в `migrationBuilder.Sql` (виразні індекси `((data->>'itemId'))`, GIN по `data->'tagIds'`, частинні індекси за `deleted`, `purged`, `dispatched_at` — переписати **буквально**).
  - [ ] 8.3.4 Рішення щодо `bigserial`/identity: перевірити в документації Npgsql EF 10 актуальний спосіб (`UseSerialColumn`/identity) і вибрати той, що дає **ту саму** поведінку; записати вибір і причину.
- [ ] **8.4 [DEV] Початкова міграція.**
  - [ ] 8.4.1 `dotnet ef migrations add Initial -p src/Wsi.Infrastructure -s src/Wsi.Api -o Persistence/Migrations`.
  - [ ] 8.4.2 Додати/виправити в міграції `Sql(...)` для індексів 8.3.3; переконатися, що **немає** `CREATE EXTENSION` та інших побічних ефектів поза схемою.
  - [ ] 8.4.3 Design-time фабрика контексту (щоб `dotnet ef` не запускав весь хост): `IDesignTimeDbContextFactory` з рядком підключення з змінної середовища.
- [ ] **8.5 [DEV] Доказ еквівалентності схеми (DB-2).**
  - [ ] 8.5.1 Скрипт `tools/schema-diff` (shell/PowerShell): створити БД «A» застосуванням `001_init.sql` і БД «B» через `dotnet ef database update`; `pg_dump --schema-only --no-owner --no-privileges --no-comments` обох; відфільтрувати `__EFMigrationsHistory` і `schema_migrations`; `diff`.
  - [ ] 8.5.2 Розбір кожної різниці: **усунути** (змінити модель) або **вписати в перелік допустимих** з поясненням (наприклад, `bigserial` ↔ identity — лише якщо поведінка `nextval`/`INSERT` однакова). Результат — `docs/ARCHITECTURE.md` розділ «Еквівалентність схеми EF/001_init» (діф і висновок).
  - [ ] 8.5.3 Те саме для даних за замовчуванням: seq `rev_seq` стартує з 1, `meta` порожня.
- [ ] **8.6 [TEST]** Тест `Model_has_no_pending_changes` (`HasPendingModelChanges()` — EF 10 API; уточнити назву в документації пакета) — для міграції `Initial`.
- [ ] **8.7 [DOC]** `KNOWLEDGE.md`: як додавати міграцію, чому `Wsi.Domain.Entity` не в моделі.
- [ ] **S-END етапу 8** (поведінка не змінилась: усі 150+ тестів — як після етапу 7; нові сторожові тести 8.1.2 — зелені проти старої реалізації).

---

## ЕТАП 9 — EF Core II: `EfStore`

**Мета:** повна реалізація `IStore` на EF Core з тією самою поведінкою. Після етапу всі тести зелені на EF.

- [ ] **9.1 [DEV] Каркас `EfStore : IStore`.**
  - [ ] 9.1.1 `AddPooledDbContextFactory<WsiDbContext>(o => o.UseNpgsql(dataSource))` — **той самий** `NpgsqlDataSource`, що й у сирого SQL (DB-5); без `EnableRetryOnFailure`; `AutoDetectChangesEnabled=false`, `QueryTrackingBehavior.NoTracking` за замовчуванням.
  - [ ] 9.1.2 `WriteAsync<T>`: контекст на виклик → `BeginTransaction(ReadCommitted)` → `SELECT pg_advisory_xact_lock(0x5753_4900_0001)` (сирий SQL) → `work(EfWriteTx)` → `FlushEventsAsync` (INSERT у `outbox` у тій самій транзакції) → `Commit` → **закрити контекст/з'єднання** → пост-коміт хуки. Виняток у `work` → відкіт, пробросити як є.
  - [ ] 9.1.3 `ReadAsync<T>`: `RepeatableRead` + `SET TRANSACTION READ ONLY`; один знімок на всі операції `EfReadTx`.
  - [ ] 9.1.4 Перемикач реєстрації в DI (один рядок: `PgStore` ↔ `EfStore`), щоб можна було запускати набір тестів проти обох на час розробки.
- [ ] **9.2 [DEV] `EfReadTx` — по одному методу (кожен: реалізація → тест(и) → `EXPLAIN` для індексних запитів).**
  - [ ] 9.2.1 `GetAsync`, `GetManyAsync` (`AsNoTracking`, мапінг `EntityRow → Entity`, **новий об'єкт** щоразу).
  - [ ] 9.2.2 `ListAsync(type, filter, includeDeleted)` — три фільтри (`Eq`, `ArrayContains`, `HasKey`) **сирим SQL** (`FromSqlRaw`; ім'я поля — з білого списку й підстановка в текст запиту; значення — параметрами); `EXPLAIN` підтверджує використання виразних/GIN-індексів. Увага: EF обгортає `FromSqlRaw` у підзапит — сортування застосовувати **після** композиції (`OrderBy`), не всередині сирого SQL.
  - [ ] 9.2.3 `ListByCascadeGroupAsync`, `FindByShortCodeAsync`.
  - [ ] 9.2.4 `ChangesAfterAsync(sinceRev, limit)` (включно з tombstone: `deleted || purged`), `LatestRevAsync`.
  - [ ] 9.2.5 `HistoryAfterAsync`, `HistoryPageAsync` (keyset), `GetMutationAsync`, `GetMetaAsync`.
  - [ ] 9.2.6 `TrashPageAsync` — **сирий SQL** з порівнянням кортежів `(deleted_at, entity_type, id) < (…)` (DB-3.11); `TrashOlderThanAsync`.
- [ ] **9.3 [DEV] `EfWriteTx`.**
  - [ ] 9.3.1 `NextRevAsync` (`nextval('rev_seq')` перед кожним `SaveAsync`), `Now` (UTC, обрізано до мс).
  - [ ] 9.3.2 `SaveAsync`: створення/оновлення рядка **без трекінгу довгої дії**: `Entry(row).State = Added/Modified` → `SaveChangesAsync` одразу → `Detach` (DB-3.4 read-your-writes, DB-3.5).
  - [ ] 9.3.3 `AddHistory`, `Emit`/`FlushEventsAsync`, `SaveMutation`, `SetMeta` (`INSERT … ON CONFLICT DO UPDATE` сирим SQL), `MarkPurged` (без зміни `rev`, `Data={}`).
  - [ ] 9.3.4 Списки `Changed` для хуків заповнюються так само, як у `PgStore`.
- [ ] **9.4 [DEV] Підводні камені (перевірити кожен явно):**
  - [ ] 9.4.1 `DateTime`: Npgsql для `timestamptz` приймає лише `Kind=Utc`; усі значення з доменом — UTC; читання повертає UTC.
  - [ ] 9.4.2 Конвертер `JsonObject↔string`: при запису серіалізувати **без форматування**, при читанні створювати **новий** `JsonNode` (не кешувати).
  - [ ] 9.4.3 `Guid` ↔ `uuid`, `long` ↔ `bigint`, `decimal` — не використовується (рядки в `data`).
  - [ ] 9.4.4 Пакетні вставки EF не мають змінювати порядок видимості ревізій (SaveChanges у межах одного замка — ок).
  - [ ] 9.4.5 `FromSqlRaw` параметри: використовувати `{0}`-плейсхолдери EF, а **не** конкатенацію значень; ім'я поля — лише з білого списку (перевірено тестом на підстановку `'; DROP TABLE …`).
- [ ] **9.5 [TEST] Перемкнути DI на `EfStore`; повний `dotnet test`.** Для кожного падіння: класифікувати (різниця семантики/помилка мапінгу/тест залежав від деталі Npgsql) → виправити **реалізацію**, а не послаблювати тест. Таблиця «падіння → причина → виправлення» — у звіті.
- [ ] **9.6 [TEST] Паралельність:** сценарій «8 клієнтів × 10 push одночасно» — послідовність `rev` без розривів видимості, відсутність `deadlock`/`40001`; 3 прогони підряд.
- [ ] **9.7 [DOC]** `KNOWLEDGE.md`: «Нюанси EF у цьому проєкті» (9.2.2, 9.4); `PgStore` ще не видаляється (до етапу 10).
- [ ] **S-END етапу 9.**

**Якщо щось пішло не так:** значна частина тестів падає з тим самим винятком → це майже завжди конвертер JSON або `Kind` дати; не лікувати окремі тести — виправити мапінг один раз.

---

## ЕТАП 10 — EF Core III: міграції при старті, заміри, закриття D-1

- [ ] **10.1 [TEST] Стабільність.** Три послідовні повні прогони `dotnet test` на EF — однаковий результат (виявлення нестабільних тестів); для нестабільних — розслідувати причину (гонки в тесті чи в коді).
- [ ] **10.2 [DEV] Порівняння швидкодії з baseline 0.6.** Ті самі заміри; таблиця «Npgsql → EF» у `KNOWLEDGE.md`; регрес > 25% розібрати письмово (профіль/`EXPLAIN`/кількість запитів), виправити або обґрунтувати (DB-8).
- [ ] **10.3 [DEV] Міграції при старті (DB-6).**
  - [ ] 10.3.1 Замінити власний `MigrationRunner` на `Database.MigrateAsync()`; перевірити в документації EF 10, чи вбудоване блокування міграцій достатнє; якщо ні — власний advisory-замок з ключем `0x5753_4900_0002` на тому самому з'єднанні.
  - [ ] 10.3.2 Порядок старту незмінний (міграції → `InstanceBootstrap` → `SeedService` → очищення токенів → пошукова модель → `OutboxDispatcher`); тест `Startup_order` (існуючий) зелений.
  - [ ] 10.3.3 Лог при старті: перелік застосованих міграцій і поточна.
  - [ ] 10.3.4 Тест: порожня БД → міграція застосована; повторний старт → нічого не робить; **два хости одночасно** на одній порожній БД → міграція застосована один раз, обидва стартували.
- [ ] **10.4 [DEV] DB-6: без базової лінії** (баз з даними немає — ТЗ, розд. 4.2; R-3). Видалити логіку `schema_migrations`, ресурс `001_init.sql` і `MigrationRunner`; у `KNOWLEDGE.md`: «Серверу ще не розгортали на даних; дев-бази перестворюються».
- [ ] **10.5 [DEV] Прибирання.** Видалити `PgStore` (після підтвердження 10.1–10.4 і того, що **немає** посилань); залишок Npgsql-коду — за переліком DB-7 з коментарем «чому сирий SQL» біля кожного класу; перевірка `grep -rn "Npgsql" src/Wsi.Application src/Wsi.Domain src/Wsi.Api` → порожньо (шари не знають про провайдера).
- [ ] **10.6 [TEST]** `Model_has_no_pending_changes` зелений; `dotnet ef migrations list` у документації.
- [ ] **10.7 [DEV→SRV] Перерозгортання.** Збірка образу; передача; `docker compose up -d` **на новій порожній базі** (каталог даних перейменувати, не видаляти без згоди власника); час холодного старту порівняти з 5.6.3 (EF будує модель при старті); `docker stats`; `LIVE_CHECKLIST` розділи A/B перевіряються швидко (старт, бекап).
- [ ] **10.8 [DOC]** `ARCHITECTURE.md` (шар даних: EF + сирий SQL, чому; схема міграцій), `KNOWLEDGE.md`, `EF-CORE-MIGRATION.md` — позначка «виконано <дата>» (файл видаляється на етапі 19), `CHANGELOG`, `ACCEPTANCE` (DB-1…DB-9).
- [ ] **S-END етапу 10.** Тег `stage-10-done`; гілку `ef-core` злити в основну.

---

## ЕТАП 11 — Надійність: outbox, пост-коміт, черга завдань

**Мета:** RUN-1, RUN-2, RUN-3, RUN-9. Помилки підсистем більше не блокують систему, не «ламають» застосовані мутації й не зациклюють сервер.

- [ ] **11.1 [DEV] Тестові шви (не мок у продукті).**
  - [ ] 11.1.1 Додати до `WsiHost.Build` необов'язковий параметр `Action<IServiceCollection>? configureServices` (шов для тестів: реєстрація додаткових підписників/хуків). Продукт без параметра поводиться як раніше.
  - [ ] 11.1.2 У `tests/` — тестові `IOutboxSubscriber` («падає N разів, потім ок», «завжди падає») і `IPostCommitHook` («завжди кидає»).
- [ ] **11.2 [TEST] Тести спершу (мають падати).**
  - [ ] 11.2.1 Хук після коміту кидає виняток → `POST /sync/push` повертає **200** із `applied`, мутація видима в `/sync/changes`; у лозі — Error.
  - [ ] 11.2.2 Підписник «завжди падає» на події №1 → після 5 спроб подія `failed`, події №2…№10 доставлені; пошук і SSE працюють.
  - [ ] 11.2.3 Збій `RevCommitted`-обробки пошукової моделі → самолікування: пошукова модель повністю перезавантажена, результат пошуку збігається зі станом БД.
  - [ ] 11.2.4 Завдання з `attempts ≥ MaxAttempts` не береться воркером; після «перезапуску» (повторний `RunAsync` старту) переходить у `failed` з текстом `exceeded attempts after restart`.
  - [ ] 11.2.5 Обмеження за видами: поставити в чергу 5 завдань `attachment_processing` → одночасно `running` ≤ 1; `backup` ≤ 1; `import` ≤ 1 (перевірка через лічильник паралелізму в тестовому обробнику).
- [ ] **11.3 [DEV] Міграція EF №2 для outbox.** Колонки `attempts int not null default 0`, `last_error text`, `failed_at timestamptz`, `next_attempt_at timestamptz`; індекс очікуючих — `WHERE dispatched_at IS NULL AND failed_at IS NULL`. `dotnet ef migrations add OutboxDeadLetter`; діф схеми переглянути; `HasPendingModelChanges` зелений.
- [ ] **11.4 [DEV] Диспетчер outbox (RUN-2).**
  - [ ] 11.4.1 Обробка **по одній події**: `try { усі підписники } catch → attempts++, last_error=…, next_attempt_at = now + backoff(attempts) }`; після 5-ї невдачі — `failed_at = now`, лог Error з id/типом/помилкою; цикл **іде далі** до наступної події (не `return`).
  - [ ] 11.4.2 Вибірка очікуючих: `dispatched_at IS NULL AND failed_at IS NULL AND (next_attempt_at IS NULL OR next_attempt_at <= now) ORDER BY id`.
  - [ ] 11.4.3 Самолікування: невдала подія типу `RevCommitted` → `CatalogModel.ReloadAllAsync` (повне перезавантаження з БД під блокуванням моделі) + лог Warning «search model reloaded after failed event».
  - [ ] 11.4.4 Підписники ідемпотентні: перевірити кожного (`CatalogSubscriber`, `SseSubscriber`, `AttachmentJobSubscriber`) і записати в `KNOWLEDGE.md` (at-least-once).
  - [ ] 11.4.5 Лог при старті: кількість очікуючих/невдалих подій; раз на годину Warning, якщо невдалі є.
- [ ] **11.5 [DEV] Пост-коміт (RUN-1).**
  - [ ] 11.5.1 У `EfStore.WriteAsync` кожен хук викликається в `try/catch`; виняток → лог Error з `traceId`; **ніколи** не пробрасується; `CancellationToken` запиту хукам **не** передається (використовувати токен зупинки застосунку).
  - [ ] 11.5.2 **Замір пакета push на сервері-подібних умовах:** тест/бенч «200 мутацій `upsert item`» → час. Поріг ТЗ: ≤ 3 с на сервері (на ПК орієнтир — на порядок менше).
  - [ ] 11.5.3 Якщо на сервері (етап 20 або раніше за можливості) поріг перевищено — реалізувати «одна диспетчеризація на пакет»: `IStore.DeferPostCommit()` (область через `AsyncLocal`), `PushService` обгортає цикл; після циклу — один виклик хуків із накопиченим списком `Changed`. Якщо поріг витримується — **не реалізовувати** (R-3), запис «не потрібно, виміри: …» у `KNOWLEDGE.md`. Тест `Changes_are_visible_to_search_immediately` має лишитися зеленим.
- [ ] **11.6 [DEV] Черга завдань (RUN-3).**
  - [ ] 11.6.1 `ClaimAsync` (сирий SQL з `FOR UPDATE SKIP LOCKED`): додати умову `attempts < max_attempts`; завдання з перевищенням при старті переводити в `failed` (`error = 'exceeded attempts after restart'`), а не повертати в `queued`.
  - [ ] 11.6.2 Старт-відновлення: `running → queued` лише якщо `attempts < max_attempts`.
  - [ ] 11.6.3 Обмеження одночасності за видами (таблиця у коді: `attachment_processing=1, backup=1, import=1`): перевірка під `pg_advisory_xact_lock` (ключ `0x5753_4900_0003`) у транзакції claim, щоб два воркери не пройшли перевірку одночасно.
  - [ ] 11.6.4 Текст помилки завдання, що йде клієнту через `GET /jobs/{id}`, — короткий (`ex.Message`, обрізаний до 500 символів); повний стек — лише в лозі.
- [ ] **11.7 [TEST] Прогін 11.2 → усі зелені;** окремий тест «крах воркера»: імітація — завдання у `running`, виклик логіки старт-відновлення 4 рази → після 3-го `failed`.
- [ ] **11.8 [DOC]** `ARCHITECTURE.md` (outbox: стани, dead-letter, самолікування; черга: правила), `KNOWLEDGE.md`, `CHANGELOG`, `ACCEPTANCE` (RUN-1…RUN-3, RUN-9); `LIVE_CHECKLIST` — «подія в `failed` не блокує» (SQL для перегляду).
- [ ] **S-END етапу 11.**

---

## ЕТАП 12 — Імпорт (ідемпотентність) і експорт (потік, знімок)

**Мета:** RUN-4, RUN-5. Підготувати генератор великих наборів (потрібен і для етапів 14–15, 20).

- [ ] **12.0 [DEV] `tests/Wsi.Bench` — каркас і генератор даних (DEV-7).**
  - [ ] 12.0.1 Консольний проєкт (не входить у `Dockerfile`/образ); залежності — лише потрібні.
  - [ ] 12.0.2 Генератор детермінованого набору (seed → однакові дані): N предметів (20 000/50 000/100 000), дерево категорій (~120), дерево місць (~1000), теги (~80), одиниці з seed, характеристики (числові з одиницями, текстові, enum), залишки в 1–3 місцях, екземпляри для `serialized`, реалістичні назви (суміш латиниці/кирилиці, `ESP32`, `10 кОм 0603`, `BMS 4S 30A` тощо).
  - [ ] 12.0.3 Режим «через HTTP» (`bench load --url … --items 20000`): створює дані пакетами по 200 мутацій через `POST /sync/push` — також замір пропускної здатності push (11.5.2).
- [ ] **12.1 [TEST] Тести експорту спершу (мають падати/бути відсутні).**
  - [ ] 12.1.1 Консистентність знімка: потік A експортує `snapshot.json`, паралельно потік B у циклі видаляє предмети й змінює залишки; у виході не повинно бути `stockEntry`, що посилається на предмет, якого немає **в цьому ж виході**; повторити 20 разів.
  - [ ] 12.1.2 Пам'ять: 100 000 предметів → приріст `GC.GetTotalMemory(false)`/RSS під час експорту CSV і JSON ≤ 100 МіБ (прогін у `Wsi.Bench` або в тесті з відміткою категорії `Slow`; запуск `Slow` — обов'язковий на етапі 20 і в цьому етапі локально).
  - [ ] 12.1.3 Формат CSV незмінний (заголовок, роздільник `;`, BOM, форматування списків) — існуючі тести зелені, **крім** порядку рядків (нове правило RUN-5).
- [ ] **12.2 [DEV] Порт потокового читання.**
  - [ ] 12.2.1 `IReadTx.StreamAsync(string entityType, EntityFilter? filter, EntityOrder order, bool includeDeleted)` → `IAsyncEnumerable<Entity>`; `EntityOrder`: `ByRev`, `ByCreatedAtThenId`.
  - [ ] 12.2.2 `EfReadTx`: `AsAsyncEnumerable()` над `AsNoTracking`-запитом (читання без буферизації), ті самі фільтри, що в `ListAsync`.
  - [ ] 12.2.3 Тест: потік не матеріалізує весь результат (на 100 000 рядків пік пам'яті ≪ розміру результату).
- [ ] **12.3 [DEV] Експорт `snapshot.json` (RUN-5).** Один `ReadAsync` (єдиний `REPEATABLE READ`), типи в детермінованому порядку; запис `Utf8JsonWriter` у `Response.BodyWriter` із періодичним `FlushAsync` (кожні N сутностей); заголовки як раніше; помилка посеред потоку → переривання відповіді + лог Error (клієнт побачить обрив, а не «успішний» неповний файл — це поведінка, яку треба явно описати в `API-CONTRACT`).
- [ ] **12.4 [DEV] Експорт `items.csv` (RUN-5).**
  - [ ] 12.4.1 Малі довідники — у пам'ять (категорії, місця, теги, одиниці, визначення характеристик).
  - [ ] 12.4.2 Залишки й екземпляри — потоком у **компактні структури** (`itemId → список (locationId, quantity)` / активні екземпляри) без збереження повних `Entity`.
  - [ ] 12.4.3 Предмети — потоком у порядку `ByCreatedAtThenId`; рядок формується й пишеться одразу.
  - [ ] 12.4.4 Обмеження одночасності: `SemaphoreSlim(1)` на експорти (черга; скасування запиту скасовує очікування). Поведінка записується в документації.
  - [ ] 12.4.5 `CC-27` у `CONTRACT-CHANGES`: порядок рядків CSV — за датою створення, потім `id`.
- [ ] **12.5 [TEST] Прогін 12.1 → зелені;** заміри пам'яті — у `KNOWLEDGE.md` (ПК; на сервері — етап 20).
- [ ] **12.6 [TEST] Тести імпорту спершу.**
  - [ ] 12.6.1 Відновлення посеред завдання: імпорт 300 рядків; `CancellationToken` скасовується після ~100 рядків (обробник повертає помилку/зупиняється як при падінні); завдання запускається повторно з тим самим `importId` → у БД **рівно 300** предметів (без дублікатів), `created` у результаті = 300, категорії/теги/місця створені один раз.
  - [ ] 12.6.2 Рядок, що зафейлився в першій спробі (помилка валідації), після повтору дає ту саму помилку з тим самим номером рядка (результат стабільний).
  - [ ] 12.6.3 5000 рядків із 500 місцями/100 категоріями — час (орієнтир на ПК фіксується; бюджет сервера — етап 20: ≤ 60 с).
- [ ] **12.7 [DEV] Реалізація RUN-4.**
  - [ ] 12.7.1 Детерміновані ідентифікатори: `ImportKeys.ItemId(importId, rowNo)` та `ImportKeys.MutationId(importId, rowNo, role)` через UUIDv5 (використати наявний хелпер `Ids`). Простір імен (namespace UUID) — константа в коді з коментарем.
  - [ ] 12.7.2 `ImportRowAsync`: створення предмета з детермінованим `id`; `OpContext.MutationId` для операції `in` — детермінований. Якщо `already_exists` для `id` — рядок вважається вже імпортованим (рахується в `created`; операцію `in` **не** повторювати).
  - [ ] 12.7.3 Кеш довідників на час завдання (`ImportLookup`): категорії за шляхом, місця за шляхом, теги за назвою без регістру, одиниці за символом. Нові записи (створені під час рядка) додаються до кешу **лише після успішного коміту** рядка; при відкоті рядка кеш скидається й перечитується з БД при наступному зверненні (простота замість відкату окремих елементів кешу).
  - [ ] 12.7.4 `ResolvePathAsync` більше не читає всі категорії/місця з БД на кожен рядок.
  - [ ] 12.7.5 Формат результату (`created`, `skipped`, `errors[]`) і правила Додатка E ТЗ (пп. 17–18) без змін.
- [ ] **12.8 [TEST] Прогін 12.6 → зелені.**
- [ ] **12.9 [DOC]** `CONTRACT-CHANGES` (`CC-27`; потік обриву), `ARCHITECTURE.md` (експорт/імпорт), `KNOWLEDGE.md` (ідентифікатори UUIDv5, пам'ять), `LIVE_CHECKLIST` (експорт 100 000 предметів — пам'ять; перезапуск контейнера посеред імпорту), `ACCEPTANCE` (RUN-4, RUN-5).
- [ ] **S-END етапу 12.**

---

## ЕТАП 13 — Бекапи, cron і DST, збирач сміття файлів

**Мета:** RUN-6, RUN-7, RUN-8.

- [ ] **13.1 [TEST] Cron і перехід часу (RUN-7) — спершу тести чистої функції.**
  - [ ] 13.1.1 Інтерфейс: `CronScheduler.DueMinutes(DateTimeOffset lastCheckedUtc, DateTimeOffset nowUtc, TimeZoneInfo tz, CronExpression cron, ref LastProcessedLocalMinute) → IReadOnlyList<DateTime localMinute>` (форма підпису — на розсуд виконавця; важлива семантика).
  - [ ] 13.1.2 Семантика (записати в `ARCHITECTURE.md`): кожна **унікальна локальна хвилина** (дата+час на настінному годиннику) обробляється не більше одного разу; при пропущеній годині (стрибок уперед) усі пропущені хвилини перевіряються разом одразу після стрибка, завдання запускається **один раз**; при повторюваній годині (стрибок назад) друге проходження хвилин ігнорується.
  - [ ] 13.1.3 Тести на реальних датах Києва: 28.03.2027 (03:00→04:00) і 31.10.2027 (04:00→03:00); вирази `0 3 * * *`, `30 3 * * *`, `*/30 * * * *`, `0 4 * * *`; також «звичайний день»; пропуск тика (затримка воркера на 90 с) — не губить хвилину.
  - [ ] 13.1.4 Очікування для `0 3 * * *`: весна — рівно 1 запуск о 04:00 локального; осінь — рівно 1 запуск о першій 03:00. Для `*/30 * * * *` восени — кожна настінна хвилина `:00/:30` рівно один раз.
- [ ] **13.2 [DEV] Реалізація планувальника;** `MaintenanceService` використовує `CronScheduler`; цикл раз на 20 с; `TimeProvider` для тестів.
- [ ] **13.3 [TEST] Каталог бекапів (RUN-6) — тести спершу.**
  - [ ] 13.3.1 Файл `wsi-<yyyyMMdd-HHmmss>-<kind>-<4hex>.dump`, покладений у `BACKUPS_DIR` **поза API**, з'являється в `GET /backups` (імітація «нова копія є на диску, але відсутня в БД після відновлення старішого дампа»).
  - [ ] 13.3.2 `*.part`, сторонні файли, файли з неправильним іменем ігноруються (лог Warning один раз на старті за наявності).
  - [ ] 13.3.3 Два бекапи в одну секунду → різні файли (4 hex), жоден не перезаписано.
  - [ ] 13.3.4 Ротація: `BACKUP_KEEP=2`, 5 `scheduled` + 3 `manual` → лишаються 2 найновіші `scheduled` і всі 3 `manual`.
  - [ ] 13.3.5 `id` — детермінований UUIDv5 від імені файлу (стабільний між запитами/перезапусками); `createdAt` з імені; `sizeBytes` = розмір файлу; `lastBackupAt` у `/status` береться з файлів.
- [ ] **13.4 [DEV] Реалізація каталогу.**
  - [ ] 13.4.1 `BackupCatalog` (скан каталогу; парсинг імені; без запитів до БД). `BackupHandler`: запис у `*.part`, атомарне перейменування на кінцеве ім'я; kind з параметра завдання.
  - [ ] 13.4.2 Міграція EF №3: видалення таблиці `backups` (`dotnet ef migrations add DropBackupsTable`); `BackupRow` видалено з моделі; діф схеми.
  - [ ] 13.4.3 `GET /backups`, `POST /backups`, `/status` — на новому каталозі; формат відповіді **не змінюється** (лише джерело даних), але `id` тепер UUIDv5 від імені: `CC-28`.
  - [ ] 13.4.4 `BACKUP_KEEP ≥ 1` — перевірка в валідаторі (етап 3) + захисна перевірка в коді ротації.
- [ ] **13.5 [TEST][DEV] Міцність `pg_dump` (RUN-6.3, 6.4).**
  - [ ] 13.5.1 Тестова утиліта-підміна `fake-pgdump` (у `tests/`, маленький консольний проєкт): режими `sleep` (зависає), `fail` (код 1 + stderr), `write` (створює файл). `PG_DUMP_PATH` вказує на неї в тестах.
  - [ ] 13.5.2 Перевірка вільного місця: при дефіциті місця (обчислення за ін'єктованим `IDiskInfo` у тесті) завдання падає з `not enough disk space: need X, have Y`.
  - [ ] 13.5.3 Скасування/таймаут: процес і дерево процесів вбито, `*.part` видалено, статус завдання — `failed`/`cancelled` із поясненням.
  - [ ] 13.5.4 Реальний `pg_dump` (існуючий тест) зелений: файл відновлюється `pg_restore --list` без помилок.
- [ ] **13.6 [TEST] Збирач сміття файлів (RUN-8) — тести спершу.**
  - [ ] 13.6.1 Purge вкладення з унікальним вмістом → блоб і мініатюри видалені; з вмістом, на який посилається інше живе/кошикове вкладення → **блоб лишається**.
  - [ ] 13.6.2 Осиротілий файл (без посилань, старший за 24 год за `mtime`) видаляється добовим обходом; новіший за 24 год — лишається.
  - [ ] 13.6.3 **Гонка:** цикл ≥ 200 ітерацій — потік A purge-ить вкладення X (sha S), потік B паралельно завантажує **нове** вкладення Y з **тим самим** вмістом; після кожної ітерації інваріант: якщо Y живе — файл S існує й читається. Тест має проходити стабільно 5 запусків підряд.
  - [ ] 13.6.4 Тест не тримає глобальний замок записів на час обходу: паралельний `push` під час добового обходу завершується в межах секунд (обхід короткими транзакціями).
- [ ] **13.7 [DEV] Реалізація.**
  - [ ] 13.7.1 `BlobCollector.ReleaseAsync(IEnumerable<string> sha256)`: для кожного sha — коротка транзакція під замком записів: `exists(not purged attachment with sha)` (індекс `ix_entities_sha256`) → якщо ні, видалити блоб і мініатюри цього вкладення.
  - [ ] 13.7.2 `SweepAsync()` у `MaintenanceService` раз на добу: обхід дерева файлів **поза** замком, кандидати (mtime > 24 год, немає посилань за першою перевіркою) — пачками по 100 з повторною перевіркою й видаленням під замком.
  - [ ] 13.7.3 `TrashService.PurgeAsync` викликає `ReleaseAsync` лише для sha вилучених вкладень; повного сканування після кожного purge більше немає.
- [ ] **13.8 [DOC]** `docs/RESTORE.md`: перевірити кроки; підтвердити, що після відновлення дампа список бекапів не змінюється (береться з файлів) — додати як перевірку в `LIVE_CHECKLIST`; `ARCHITECTURE.md` (бекапи/GC/cron), `CONTRACT-CHANGES` `CC-28`, `README.md` (ручні бекапи не видаляються — слідкувати за місцем; формат імен), `ACCEPTANCE` (RUN-6…RUN-8).
- [ ] **S-END етапу 13.**

---

## ЕТАП 14 — Пошук I: еталон, диференційні тести, заміри «до»

**Мета:** без змін алгоритму зафіксувати правильність (еталон за Додатком A ТЗ) і виміряти поточну швидкодію **на сервері**.

- [ ] **14.1 [TEST] Еталонна реалізація `ReferenceSearch` (у `tests/`).**
  - [ ] 14.1.1 Написана **за Додатком A**, а не копіюванням промислового коду: нормалізація N, токенізація (+частини), транслітерація T, вагові коефіцієнти полів, збіг exact/prefix/fuzzy (OSA, пороги за довжиною), AND, бонус +5 за префікс назви, сортування (очки ↓, `N(name)` природно, `id`).
  - [ ] 14.1.2 Працює повним перебором (без індексу) над списком документів (поля й ваги з Додатка A).
  - [ ] 14.1.3 Перевірка еталона на 11 векторах Додатка A (набір I1–I5) — **усі проходять**; невідповідність → помилка в еталоні або неоднозначність ТЗ (розібрати, виправити еталон/уточнити Додаток A в ТЗ з пояснень і записати в `KNOWLEDGE.md`).
- [ ] **14.2 [TEST] Диференційний тест (SRCH-1).**
  - [ ] 14.2.1 Генератор корпусу: ≥ 5000 документів з словника ~500 слів (латиниця, кирилиця, коди `ESP32`, номінали `4.7uF`, `10 кОм`), поля name/aliases/mpn/manufacturer/tags/category/locations/customFields/notes.
  - [ ] 14.2.2 ≥ 2000 запитів: слова з корпусу, префікси, одруківки (заміна/пропуск/вставка/перестановка 1–2 символи), транслітерація в обидва боки, багатотокенні, числа з одиницями, порожні/пробільні, дуже короткі.
  - [ ] 14.2.3 Порівняння з поточною промисловою реалізацією: склад видачі, **порядок**, очки (допуск 1e-9). Усі розбіжності — розібрати: помилка еталона, помилка промислового коду чи неоднозначність Додатка A; рішення й обґрунтування записати. Виправлення промислового коду, якщо знайдено **помилку** (не оптимізацію), — окремий коміт з тестом (R-4).
- [ ] **14.3 [DEV] `Wsi.Bench`: режим пошуку (in-process).**
  - [ ] 14.3.1 `bench search --items 20000 --queries 500 --seed 1`: будує `CatalogModel` напряму з згенерованих даних (без HTTP/БД), виводить: час повного завантаження/першої побудови, пошук avg/p50/p95/p99/max, **перший запит після зміни одного предмета** (avg по 50 змін), перебудова після зміни довідника (перейменування категорії з 1000 предметів), пам'ять (`GC.GetTotalMemory(true)` і RSS).
  - [ ] 14.3.2 Набір запитів: однотокенні, багатотокенні, з одруківками (fuzzy), числові діапазони, фільтри.
  - [ ] 14.3.3 Режим `--publish`: `dotnet publish -r linux-x64 --self-contained` для запуску **безпосередньо на сервері** (без Docker) — також перевіряє .NET на Core 2 (повторний доказ E-2).
- [ ] **14.4 [DEV][SRV] Заміри «до».**
  - [ ] 14.4.1 ПК (Windows 10): 20 000 і 50 000 предметів. Записати в `KNOWLEDGE.md` (дата, коміт, команда).
  - [ ] 14.4.2 `[SRV]` скопіювати опублікований бенч, запустити ті самі команди **на сервері** (за умови мінімального навантаження: зафіксувати `uptime`/`free -h` до запуску, щоб заміри були порівнянні). Записати.
  - [ ] 14.4.3 Режим HTTP (`bench load` + `bench http-search`) проти розгорнутого сервера — наскрізний час із ПК через LAN (орієнтир, не бюджет).
- [ ] **14.5 [DEV] Профілювання гарячих місць** (на ПК: `dotnet-trace`/Rider Profiler або `Stopwatch` у бенчі): частка часу у (а) нечіткому порівнянні (OSA по токенах заданої довжини), (б) побудові постингів (`Add/Seal`), (в) `ToLookup` по всьому каталогу при кожній зміні, (г) блокуванні. Висновок із цифрами — у `KNOWLEDGE.md`.
- [ ] **14.6 [DOC] Рішення про бюджети.**
  - [ ] 14.6.1 Порівняти виміри сервера із SRCH-4. Якщо **до** оптимізацій p95 ≤ 100 мс — етап 15 лише усуває лінивий перебудовник; якщо > 100 мс — етап 15 включає умовні оптимізації 15.8.
  - [ ] 14.6.2 [OWNER] Якщо вже зараз видно, що бюджет на цьому CPU недосяжний навіть теоретично (наприклад, `fuzzy` сам по собі > 100 мс) — подати власнику заміри й варіанти до початку етапу 15.
- [ ] **14.7 [TEST]** Оновити `SearchPerformanceTests`: явні числові пороги для ПК з коментарем «бюджети сервера — у `docs/KNOWLEDGE.md`, перевіряються `Wsi.Bench`»; **не** робити порогів «еластичними» без запису.
- [ ] **S-END етапу 14.**

---

## ЕТАП 15 — Пошук II: інкрементальний індекс

**Мета:** SRCH-2, SRCH-3, SRCH-4. Результати (склад, порядок, очки) **не змінюються** — це доводять тести етапу 14.

- [ ] **15.1 [DOC] Нотатка про дизайн** (1 сторінка в `ARCHITECTURE.md`, перед кодом): структури даних, блокування, що де оновлюється при якій події. Розглянути й записати вибір:
  - [ ] 15.1.1 Документи предметів у масиві зі стабільними слотами (вільний список для видалених).
  - [ ] 15.1.2 Постинги: `Dictionary<string, Posting[]/List>` з видаленням/додаванням токенів **одного** документа (документ зберігає власний список токенів для видалення); порожні списки видаляються.
  - [ ] 15.1.3 Структура для префіксного пошуку: відсортований набір ключів із діапазонним перебором (`SortedSet<string>.GetViewBetween` або відсортований масив з двійковим пошуком і відкладеним злиттям) — обґрунтувати вибір замірами в 15.8 за потреби.
  - [ ] 15.1.4 Кошики за довжиною токена для нечіткого пошуку — інкрементальні.
  - [ ] 15.1.5 Блокування: `ReaderWriterLockSlim` (запити читають паралельно, застосування події — коротке ексклюзивне) або незмінний знімок із атомарною підміною — вибір обґрунтувати.
- [ ] **15.2 [TEST] Тести спершу (мають падати/бути відсутні):**
  - [ ] 15.2.1 Після події зміни предмета перший запит **не** запускає побудову (лічильник/мітка в тесті; або замір ≤ p95 + 20 мс на 20 000).
  - [ ] 15.2.2 Властивісний тест: випадкова послідовність add/update/delete (≥ 200 послідовностей по 50 операцій) → після кожної послідовності результати промислового індексу = `ReferenceSearch` над тим самим набором.
  - [ ] 15.2.3 Зміни довідників і їх вплив (кожна — окремий тест із перевіркою токенів **і** порядку): перейменування категорії (предмети цієї категорії; сортування за `CategoryKey` для піддерева), перейменування місця (предмети з залишками/екземплярами в піддереві), перейменування тега, зміна label опції `enum`, зміна символу одиниці, перейменування проєкту.
  - [ ] 15.2.4 Конкурентність: 4 потоки запитів + 1 потік, що застосовує 1000 змін → без винятків; кожен запит бачить документ або у старому, або в новому стані, ніколи в «напівоновленому» (перевірка за версіями в назвах).
- [ ] **15.3 [DEV] Похідні списки по предмету.** У `CatalogModel` замість `ToLookup` по всьому каталогу при кожній зміні — словники `itemId → (stock, instances, attachmentsCounts, purchaseLines, projectLines)`, які оновлюються подією відповідної сутності.
- [ ] **15.4 [DEV] Інкрементальний `SearchIndex`.** Реалізація за 15.1; операції `UpsertItem(doc)`, `RemoveItem(id)`, `UpsertLocation/Project/...` (для глобального пошуку) — для кожної видима зміна документа оновлює постинги **синхронно** при обробці події (у `CatalogSubscriber`).
- [ ] **15.5 [DEV] Зачеплені предмети при зміні довідника.** Функція `AffectedItems(change)` скануванням документів у пам'яті (O(n) без токенізації): за категорією (власна й піддерево — для `CategoryKey`), за місцем (піддерево), за тегом, за визначенням характеристики/одиницею, за проєктом. Перерахунок лише цих документів. Прапорець `DirtyAll` видаляється або лишається лише для повного перезавантаження (RUN-2).
- [ ] **15.6 [DEV] Блокування за 15.1.5;** запит не тримає блокування під час сортування/формування відповіді (копіюються лише потрібні дані).
- [ ] **15.7 [TEST] Прогін 15.2 + диференційний тест етапу 14 → усі зелені.** Окремо: вектори Додатка A (11) і `Changes_are_visible_to_search_immediately`.
- [ ] **15.8 [DEV] Умовні оптимізації (лише якщо за 14.6 бюджет не досягається; кожна — окремо, з диференційним тестом і замірами «до/після»; **послаблення результатів заборонено**):**
  - [ ] 15.8.1 Нечіткий пошук: ранній вихід OSA за порогом; відсів за різницею довжин і за множиною символів (дешеві необхідні умови відстані ≤ k).
  - [ ] 15.8.2 Попереднє відсівання кошиків за першим/останнім символом **лише** якщо доведено еквівалентність (OSA ≤ k не гарантує збіг першого символу — тому цей пункт дозволено тільки як евристику з гарантією, що не втрачає результатів; інакше — відхилити).
  - [ ] 15.8.3 Індекс «видалень» (symmetric delete) для k ≤ 2 — лише якщо пам'ять на 50 000 предметів лишається в бюджеті E-4.
  - [ ] 15.8.4 Для кожної застосованої — запис у `KNOWLEDGE.md`: що, чому, виміри, доказ еквівалентності.
- [ ] **15.9 [DEV][SRV] Заміри «після».**
  - [ ] 15.9.1 ПК і сервер (публікація бенча, 14.3.3): ті самі команди, що в 14.4; таблиця «до/після» у `KNOWLEDGE.md`.
  - [ ] 15.9.2 Перевірка бюджетів SRCH-4 для 20 000 предметів **на сервері**: p95 ≤ 100 мс; перший після зміни ≤ p95 + 20 мс; подія зміни предмета ≤ 20 мс; перейменування категорії з 1000 предметів ≤ 1 с; пам'ять при 20 000 і 50 000.
  - [ ] 15.9.3 Час готовності сервера (старт контейнера → `healthy` → пошук працює) на 20 000 предметів: ≤ 60 с. Якщо ні — [OWNER] заміри + пропозиція (наприклад, фонове завантаження моделі з відповіддю `503 service_unavailable` до готовності — **лише за згодою власника**, бо це зміна Server API).
  - [ ] 15.9.4 Бюджет не досягнуто → **не послаблювати тести**; подати власнику заміри й пропозицію; до рішення — пункт у `ACCEPTANCE` як «немає» з причиною.
- [ ] **15.10 [DOC]** `ARCHITECTURE.md` (пошук — остаточний дизайн), `KNOWLEDGE.md` (таблиця «до/після»), `CHANGELOG`, `ACCEPTANCE` (SRCH-1…SRCH-5), `LIVE_CHECKLIST` (пошук на 20 000 предметів на сервері).
- [ ] **S-END етапу 15.**

---

## ЕТАП 16 — OpenAPI I: інфраструктура та метадані 25 ендпоінтів

**Мета:** API-1. Перейти на офіційний генератор і описати **кожну операцію** (параметри, заголовки, статуси). Схеми тіл — етап 17.

- [ ] **16.1 [DEV] Пакет і реєстрація.**
  - [ ] 16.1.1 `Microsoft.AspNetCore.OpenApi` у CPM (версія — за реєстром, R-9); `AddOpenApi("v1")`, `MapOpenApi("/openapi/{documentName}.json")` → шлях `/openapi/v1.json`.
  - [ ] 16.1.2 Видалити власний мінімальний генератор документа; ендпоінт під fallback-політикою вимагає Bearer (SEC-2) — тест етапу 2 зелений.
  - [ ] 16.1.3 Версія специфікації (3.1 за замовчуванням у .NET 10 — перевірити) записується в `KNOWLEDGE.md`; `info.version` = версія Server API (константа `ContractVersion`), `info.title`, `servers` (відносний `/`), `securitySchemes.bearer`.
- [ ] **16.2 [DEV] Метадані в одному місці.**
  - [ ] 16.2.1 Розширення `.ApiDoc(op => …)` (метод-розширення над `RouteHandlerBuilder`), що кладе `ApiOperationMetadata` в endpoint metadata: `OperationId`, `Summary`, `Description`, `Tag`, `Headers[]`, `Query[]`, `PathParams[]`, `RequestBodyRef`, `Responses[(status, schemaRef|none, description)]`, `RequiresAuth`.
  - [ ] 16.2.2 `IOpenApiOperationTransformer` читає метадані й заповнює операцію; операція **без** метаданих → тест падає (див. 16.5).
  - [ ] 16.2.3 Загальні заголовки (X-Client-Id, X-Device-Name, X-Client-Platform, X-Client-Version, X-Contract-Version) оголошуються **один раз** як компоненти-параметри й підключаються до всіх `/api/v1/*` операцій; специфічні (`X-Owner-Type`, `X-Owner-Id`, `X-File-Name`, `X-Content-SHA256`) — лише у `PUT /attachments/{id}`.
- [ ] **16.3 [DEV] Описати всі 25 ендпоінтів** (по групах; кожна група — коміт і перевірка в Swagger-перегляді/`jq` по `paths`):
  - [ ] 16.3.1 Службові: `/healthz`, `/meta`, `/auth/login`, `/auth/logout`, `/status`.
  - [ ] 16.3.2 Синхронізація: `/sync/changes` (query `since`, `limit`; відповіді 200/410/400), `/sync/push` (200/400/413?/426), `/sync/stream` (`text/event-stream`, опис подій `rev`/`ping` у `description`).
  - [ ] 16.3.3 Вкладення: `PUT /attachments/{id}` (заголовки, тіло `application/octet-stream`, 201/200/400/404/409/413), `GET …/content`, `GET …/thumb` (`size` 256/1024, 404 `thumbnail_not_available`, 304 за `ETag`).
  - [ ] 16.3.4 Пошук і довідники: `/search/items`, `/search/global`, `/history`, `/trash`, `DELETE /trash/{entityType}/{id}`.
  - [ ] 16.3.5 Етикетки, імпорт/експорт, бекапи, завдання: `/labels/pdf`, `/imports`, `/imports/{importId}/commit`, `/jobs/{id}`, `/export/items.csv`, `/export/snapshot.json`, `/backups` (GET/POST), `/openapi/v1.json`.
  - [ ] 16.3.6 Для кожної операції: усі **реально можливі** статуси (з коду та тестів): 400/401/404/409/410/413/426/429/500/503 за застосовністю; `application/problem+json` схема `Problem` для всіх помилок.
- [ ] **16.4 [TEST] Тести інфраструктури.**
  - [ ] 16.4.1 Документ читається `Microsoft.OpenApi` без помилок валідації (`OpenApiDocument.Load`/Reader — уточнити API у пакеті).
  - [ ] 16.4.2 **Повнота метаданих:** кожен маршрут із `EndpointDataSource` (крім самого `/openapi`) має операцію з `operationId`, `summary`, `tags`, `responses` (≥ 1 успішна + `401` для захищених); кількість операцій = 25 (з урахуванням `openapi`); дублів `operationId` немає.
  - [ ] 16.4.3 Усі `securitySchemes` присутні; публічні ендпоінти мають `security: []`.
- [ ] **16.5 [DOC]** `KNOWLEDGE.md` (як додати ендпоінт: хендлер + `.ApiDoc(...)` + схема + тест), `CHANGELOG`; `ACCEPTANCE` (API-1 — позначка «операції описані; схеми тіл — етап 17»: **ця позначка стає `[x]` лише після етапу 17**, не раніше).
- [ ] **S-END етапу 16.**

---

## ЕТАП 17 — OpenAPI II: схеми, тести відповідності, еталонний файл

**Мета:** API-2, API-3. Схеми генеруються з коду (`Schemas.cs`) і **перевіряються** реальними відповідями.

- [ ] **17.1 [DEV] Інструменти схем.**
  - [ ] 17.1.1 Невеликий DSL у `Wsi.Api` (`Sch.Obj`, `Sch.Str(format)`, `Sch.Int`, `Sch.Arr`, `Sch.OneOf`, `Sch.Ref`) → `OpenApiSchema`.
  - [ ] 17.1.2 Реєстрація компонентів через `IOpenApiDocumentTransformer` (`components.schemas`).
- [ ] **17.2 [DEV] Схеми сутностей з `Schemas.cs` (API-2).**
  - [ ] 17.2.1 Вивчити `FieldSpec` (тип, обов'язковість, незмінність, ліміти довжини, enum, формат); таблиця відповідності «тип поля → фрагмент JSON Schema» (uuid → `format: uuid`; timestamp → `format: date-time`; decimal-рядок → `type: string, pattern: ^-?\d+(\.\d+)?$`; тощо). Усі 16 типів генеруються **циклом**, без ручного переписування полів.
  - [ ] 17.2.2 Поля, що пише лише сервер, позначаються `readOnly: true`; незмінні після створення — в `description` (`x-immutable: true`).
  - [ ] 17.2.3 `AttrValue`: `oneOf` за `dataType` атрибута (опис, що вибір залежить від `attributeDef.dataType`, у `description`).
  - [ ] 17.2.4 `Change` (`/sync/changes`): `{entityType, id, rev, deleted, data}`; `data` — `oneOf` усіх 16 схем (або посилання за `entityType` у `description`), `data: null` для tombstone.
- [ ] **17.3 [DEV] Схеми запитів/відповідей.**
  - [ ] 17.3.1 `Mutation` (за `type`: `upsert`, `delete`, `stock.in/out/adjust/move`, `purchase.receive`, `instance.*`, … — повний перелік із `Commands.cs`), `MutationResult` (`status`, `code`, `message`, `details`, `rev`).
  - [ ] 17.3.2 `ItemQuery`, `SearchResult`, `GlobalSearchResult` (+`codeMatch`), `Status`, `Meta`, `Job` (+ результати `import`/`backup`), `ImportPreview`, `ImportCommitRequest`, `LabelsRequest`, `BackupInfo`, `HistoryPage`, `TrashPage`, `Problem`.
  - [ ] 17.3.3 Приклади (`examples`) для `Problem`, `MutationResult`, `Change` — з реальних відповідей (одержати з тесту й вставити).
- [ ] **17.4 [TEST] Тест відповідності (API-3б).**
  - [ ] 17.4.1 Вибір бібліотеки валідації JSON Schema для тестів (`JsonSchema.Net` — перевірити ліцензію й актуальність; версія — за реєстром (R-9); лише `Wsi.Tests`).
  - [ ] 17.4.2 Сценарій на всі 25 ендпоінтів (`Conformance_scenario`): логін; створення даних через push (різні типи); `changes`; пошук; історія; кошик (видалення → список → purge); вкладення (PUT → content → thumb); етикетки; імпорт (preview → commit → job); експорт CSV/JSON (CSV — перевірка заголовка, JSON — схема); бекап (завдання); `status`; `meta`.
  - [ ] 17.4.3 Кожна відповідь (200-ві **та** помилки: 400/401/404/409/410/426) валідується проти схеми з **того самого** `/openapi/v1.json` (розв'язання `$ref`); порушення → тест падає з JSON-pointer.
  - [ ] 17.4.4 Для `Change.data` кожної з 16 сутностей — хоча б один екземпляр у сценарії, перевірений за схемою відповідного типу.
- [ ] **17.5 [DEV][TEST] Еталонний файл і охоронний тест (API-3в).**
  - [ ] 17.5.1 `docs/openapi.v1.json` — згенерований документ (стабільне форматування, відсортовані ключі).
  - [ ] 17.5.2 Тест `OpenApi_matches_committed_file`: порівняння; при розбіжності падає з інструкцією «запустіть `WSI_UPDATE_OPENAPI=1 dotnet test --filter OpenApi_matches_committed_file`, перегляньте діф і закомітьте» (режим оновлення — явний, не за замовчуванням).
  - [ ] 17.5.3 `info.version` у файлі = `ContractVersion`.
- [ ] **17.6 [TEST] Усі тести — зелені;** якщо тест відповідності знайшов розбіжності «код ↔ схема» — виправляти **схему або код з обґрунтуванням**, не ослаблювати перевірку (`additionalProperties`, `nullable` — лише обґрунтовано).
- [ ] **17.7 [DOC]** `KNOWLEDGE.md` (де схеми, як регенерувати), `ACCEPTANCE` (API-1, API-2, API-3 → `[x]` з доказами), `CHANGELOG`.
- [ ] **S-END етапу 17.**

---

## ЕТАП 18 — Документація Server API «клієнт ↔ сервер» (v1.1.0)

**Мета:** API-4, API-5, API-6. Один файл `docs/API-CONTRACT.md` для виконавців клієнтів. Не абстракція, а технічна документація.

- [ ] **18.1 [DEV] Інструмент генерації таблиць сутностей (проти розходжень).** `Wsi.Bench docs entities` → Markdown-таблиці полів для 16 типів із `Schemas.cs` (поле, тип, обов'язкове, хто пише, незмінне, обмеження, приклад); `Wsi.Bench docs seed` → `docs/SEED.md` (довідники seed із `Seed.cs`: одиниці, величини, категорії, місця, теги — для збереження знань зі старого ТЗ).
- [ ] **18.2 [DOC] Скелет `docs/API-CONTRACT.md` (українською; ідентифікатори англійською).** Розділи:
  - [ ] 18.2.1 Вступ: призначення, версія Server API `1.1.0`, відмінність від `serverVersion`, правила версіювання (MAJOR ламає, MINOR додає), що робити клієнтові при `426`.
  - [ ] 18.2.2 Загальні угоди: заголовки (обов'язкові для клієнтів / поблажливість сервера), формат ідентифікаторів, часу, десяткових чисел (рядки; `factor` — до 12 знаків), `application/json; charset=utf-8`, gzip, `Cache-Control`, формат помилки `problem+json`, таблиця кодів (Додаток C ТЗ) з поясненням «коли виникає/що робити клієнту».
  - [ ] 18.2.3 Автентифікація: логін, токен без терміну дії, `401` → повторний логін, ліміт спроб (`429`/`Retry-After`), що відбувається при зміні `APP_PASSWORD`.
  - [ ] 18.2.4 Модель даних: таблиці 16 сутностей (із 18.1), `AttrValue`, похідні значення (S-6 ТЗ), що пише сервер, а що клієнт.
  - [ ] 18.2.5 Синхронізація: `epoch`/`instanceId`; алгоритм першого запуску (`changes` з `since=0` посторінково); `limit` за замовчуванням/максимум; `410 resync_required` і порядок дій клієнта; `push` (до 200 мутацій, ідемпотентність за `mutationId`, `dependsOn`, статуси `applied/duplicate/rejected`, коди відмов, конфлікти по полях і по ключах `attributes`); SSE (`rev`, серцебиття, перепідключення); tombstone-и й purge; наскрізний приклад «створити предмет офлайн → push → pull».
  - [ ] 18.2.6 Правила предметної області для клієнта: трекінг `quantity/serialized`, `stock` операції (`in/out/adjust/move`), екземпляри, проєкти й рядки, закупівлі (`purchase.receive` — Додаток E п. 7), кошик і каскад, історія (`action`).
  - [ ] 18.2.7 Вкладення: `PUT` (заголовки, SHA-256, дедуплікація, `201/200/409`), `content`/`thumb`, `ETag`/`304`, мініатюри (256/1024; HEIC; `hasThumbnail`), обмеження.
  - [ ] 18.2.8 Пошук: `ItemQuery` (усі умови), глобальний пошук, `codeMatch`, **алгоритм і ваги** (Додаток A ТЗ — перенести дослівно), вектори.
  - [ ] 18.2.9 Імпорт/експорт/етикетки/бекапи/завдання: формати CSV (заголовок, роздільник, BOM, порядок), preview→commit→job, `snapshot.json` (поведінка при обриві), PDF-етикети (формат коду `WSI1:K:CODE`, ліміти), каталог бекапів, `status`.
  - [ ] 18.2.10 `curl`-приклади для кожного ендпоінта (реальні, виконані проти запущеного сервера; вивід скопійовано); три наскрізні сценарії.
  - [ ] 18.2.11 Нефункціональне: ліміти, `MAX_UPLOAD_BYTES`/`413`, CORS вимкнено (нативні клієнти), TLS опційно, обмеження входу за IP.
- [ ] **18.3 [DOC] Розділ «Зміни та уточнення в документації Server API 1.0.0 (для виконавців клієнтів)».** Злити `docs/CONTRACT-CHANGES.md`: `CC-01…CC-28` у форматі «було/стало/що робити клієнту», згруповано: «Обов'язково врахувати» (змінює поведінку: `X-Client-Id` UUID, OpenAPI з токеном, порядок CSV, `id` бекапів, `503 service_unavailable`), «Уточнення» (21 припущення), «Нове» (HEIC-мініатюри). Після злиття `CONTRACT-CHANGES.md` видаляється.
- [ ] **18.4 [DEV] Підняти версію Server API до 1.1.0.** `ContractVersion = "1.1.0"` (єдине місце); `<Version>` у `src/Wsi.Api/Wsi.Api.csproj` — `1.1.0` (версія сервера); `/meta`, OpenAPI `info.version`, `docs/openapi.v1.json` (регенерація) — узгоджені; тест `ContractVersion_matches_docs` читає версію з `docs/API-CONTRACT.md` (рядок `**Версія Server API:** 1.1.0`) і порівнює.
- [ ] **18.5 [TEST][DOC] Перевірка «документ ↔ код» (API-6).**
  - [ ] 18.5.1 Скрипт/тест звіряє: кожен `operationId`/шлях з `docs/openapi.v1.json` згадано в `API-CONTRACT.md`; кожен код помилки з `ErrorCodes` згадано; кожна сутність має таблицю; жодна таблиця не згадує поля, відсутнього в схемі.
  - [ ] 18.5.2 Ручний прохід: [OWNER] читає розділ 18.2.5 (синхронізація) і «Зміни» — зрозуміло, чи виконавцю клієнта без доступу до коду; зауваження виправити.
  - [ ] 18.5.3 Перевірити приклади `curl` на запущеному сервері ще раз після останніх змін коду.
- [ ] **18.6 [DOC]** `ACCEPTANCE` (API-4…API-6); у `README` корінь: «Документація Server API для клієнтів — `docs/API-CONTRACT.md`».
- [ ] **S-END етапу 18.**

---

## ЕТАП 19 — Документація проєкту, закриття застарілих файлів

**Мета:** DOC-1…DOC-5. Уся інша документація актуальна, неактуальне прибрано, закриті питання не висять.

- [ ] **19.1 [DOC] Оновити документи (перевірити **кожне твердження** проти фактичного стану; нове — додати, застаріле — видалити):**
  - [ ] 19.1.1 `README.md` (корінь): що це, швидкий старт (з перевірених на сервері команд), посилання на `docs/`.
  - [ ] 19.1.2 `docs/README.md` (користувач): встановлення на сервері, налаштування (Додаток B), оновлення, бекап/відновлення, обмеження (DOC-3: вхід за IP; CORS вимкнено; CSV і формули Excel — як відкривати без обчислення; ARM не підтримується; .NET 11+ неможливий на мінімальній платформі; ручні бекапи не чистяться; HEIC), діагностика (логи, коди виходу 78/70, `docker compose ps`).
  - [ ] 19.1.3 `docs/RESTORE.md`: перевірити кожен крок проти виконаного на сервері; додати «що робити з клієнтами після зміни `epoch`».
  - [ ] 19.1.4 `docs/ARCHITECTURE.md`: перепис за фактичним станом: шари, EF + сирий SQL (DB-7), outbox/dead-letter, черга, зображення, пошук (дизайн), експорт/імпорт, бекапи/каталог, cron/DST, безпека (secure-by-default), Docker/ресурси, еквівалентність схеми. Видалити розділи про Npgsql-міграції та ImageSharp.
  - [ ] 19.1.5 `docs/KNOWLEDGE.md`: розділи «Де що шукати», «Нюанси EF», «Нюанси зображень», «Виміри на цільовому сервері» (остаточна таблиця), «Відомі обмеження» (облік входів за IP, CSV-формули, ARM/.NET 11, ручні бекапи); технічний борг живе окремо в `docs/TECH-DEBT.md` — лише справжній, усе виправлене видалити (у т. ч. застарілі пункти з документа виконавця: «імпорт читає довідники…», «експорт читає все в пам'ять», «індекс перебудовується повністю», «подія блокує наступні» — **усі виправлені, мають зникнути**).
  - [ ] 19.1.6 `docs/PROJECT.md`, `docs/CHANGELOG.md` (секцію `Unreleased` → `1.1.0` з датою; групи: Security, Data, Performance, Docs), `THIRD-PARTY-NOTICES.md` (актуальні залежності, ліцензії; ImageSharp відсутній), `.env.example` (звірено тестом 3.6), `docs/DEVELOPMENT.md` (остаточно).
- [ ] **19.2 [DOC] Закрити застарілі файли.**
  - [ ] 19.2.1 `OPEN_QUESTIONS.md`: усі питання «вирішено» → видалити файл (зміни Server API вже в `API-CONTRACT.md`); якщо лишилось незакрите — файл залишається з **лише** незакритим.
  - [ ] 19.2.2 `EF-CORE-MIGRATION.md` — видалити (виконано, етап 10); посилання прибрати.
  - [ ] 19.2.3 `ACCEPTANCE.md`: кожен пункт «є»/«немає» з доказом (посилання на лог тестів, виміри, пункти LIVE_CHECKLIST); пункти, що вимагають сервера, — позначено як закриті на етапі 20; якщо всі закриті на етапі 20 — файл архівується на етапі 20.
  - [ ] 19.2.4 `docs/archive/` (старі `00-API-CONTRACT.md`, `01-SERVER-TZ.md`) — видалити з репозиторію (історія збережена в git); [OWNER] може попросити залишити.
  - [ ] 19.2.5 `docs/test-runs/` — залишити лише останній лог (етапу 19), старі видалити.
- [ ] **19.3 [DOC] Перевірки документації (скрипти в `tools/doclint`, поза продуктом):**
  - [ ] 19.3.1 Заборонене слово: `grep -rniE "частково" README.md docs/ *.md` — лише в правилах R-1 (цитата) або нуль входжень.
  - [ ] 19.3.2 Мертві посилання: усі відносні посилання `.md` → існуючі файли; жодних згадок `DECISIONS.md`, `docs/spec`, `00-API-CONTRACT`, `01-SERVER-TZ`, `PROJECT-AUDIT`, `ImageSharp`, `arm64` як підтримуваного (окрім історичних записів у `CHANGELOG`).
  - [ ] 19.3.3 Числа: кількість тестів, версія, кількість ендпоінтів у документах = фактичні (звірити командами).
  - [ ] 19.3.4 Мова: користувацькі документи — українською; терміни/ідентифікатори англійською.
- [ ] **19.4 [DOC] `LIVE_CHECKLIST.md` — остаточна редакція для тестувальників** (виконується на етапі 20 і далі незалежними тестувальниками): розділи A (збірка/старт), B (бекап/відновлення), C (безпека: авторизація всіх ендпоінтів у різних регістрах, `/healthz` при вимкненій БД, секрети в логах), D (дані: імпорт 5000 рядків, перезапуск контейнера посеред імпорту, експорт 100 000 предметів — пам'ять), E (файли: завантаження 2 ГБ, 50 Мп, HEIC, крах інструмента), F (пошук: 20 000 предметів — бюджети, одруківки, кирилиця/латиниця), G (черги/outbox: подія в `failed`, перегляд SQL), H (cron на межі DST — за допомогою тимчасового розкладу та симуляції; або посилання на тести), I (оновлення версії без втрати даних), J (перезавантаження хоста). Для кожного пункту: **кроки (команди), очікуваний результат, хто, дата, статус «є/немає», коментар**.
- [ ] **S-END етапу 19.**

---

## ЕТАП 20 — Приймання на сервері та передача

**Мета:** Додаток F ТЗ — кожен пункт «є»/«немає» з доказом **на реальному сервері**.

- [ ] **20.1 [DEV] Релізна збірка.** Версія `1.1.0`; чисте клонування; `dotnet build -c Release` — 0 попереджень; повний `dotnet test` (включно з категорією `Slow`) — лог `docs/test-runs/TEST-RUN-final.txt`; `dotnet list package --vulnerable --include-transitive` — порожньо; збірка образу; digest образу записано; тег `v1.1.0`.
- [ ] **20.2 [SRV] Свіже розгортання.** Нова порожня директорія даних (старі — не видаляти без згоди власника); передача образу; `.env`; `docker compose up -d`; час до `healthy`; `docker stats`.
- [ ] **20.3 [SRV] Набір даних 20 000 предметів.** `Wsi.Bench load --items 20000` проти сервера; час; пам'ять; `docker stats` під навантаженням; пошук p95 (SRCH-4, режим in-process і HTTP).
- [ ] **20.4 [SRV] Виконати `LIVE_CHECKLIST.md` повністю** (A–J з 19.4), результати — у файл; кожен «немає» — окрема дефект-картка (опис, кроки, очікуване/фактичне, серйозність).
  - [ ] 20.4.1 Особливо: безпека (регістр шляху, `/healthz` 503, секрети в логах), 2 ГБ завантаження, 50 Мп, HEIC власника (візуально), експорт 100 000 (пам'ять ≤ +100 МіБ), перезапуск посеред імпорту (рівно N предметів), крах інструмента зображень, `kill -9` контейнера під час запису (перезапуск без втрати зафіксованих мутацій), бекап за розкладом + повне відновлення зі зміною `epoch`, перезавантаження хоста.
  - [ ] 20.4.2 Вплив на інші служби сервера: порівняти `free -h`/навантаження до і під час тестів; записати.
- [ ] **20.5 [DEV] Тріаж дефектів:** критичні/високі — виправити в цьому ж етапі (R-4: тест → виправлення → повторна перевірка на сервері); середні/низькі — або виправити, або записати у `OPEN_QUESTIONS.md`/`KNOWLEDGE.md` «Відомі обмеження» з рішенням власника. **Не закривати дефект позначкою без повторної перевірки.**
- [ ] **20.6 [DEV] Скан R-0 (Додаток F ТЗ, п. 16):**
  - [ ] 20.6.1 `grep -rniE "TODO|HACK|FIXME|NotImplemented|stub|fake|mock|temporary|placeholder" src/` — кожен збіг або обґрунтований у коментарі, або видалений.
  - [ ] 20.6.2 Невикористані класи/члени (аналізатори + пошук посилань) — немає; порожні `catch` у `src/` — немає (кожен `catch` або логує, або пробрасує, або має явний коментар «ігнорується тому що…» і лог рівня Debug).
  - [ ] 20.6.3 `grep -rnE "^\s*return;" tests/` (ранні виходи) — жодного, що обходить перевірку; `Skipped = 0` у логу.
  - [ ] 20.6.4 Mock/fake — лише `tests/`: `grep -rn "Fake\|Mock" src/` порожньо.
  - [ ] 20.6.5 Результат скану — розділ у `ACCEPTANCE.md` (дата, команди, висновок).
- [ ] **20.7 [DOC] Фінальне закриття:** `ACCEPTANCE.md` — усі пункти Додатка F: «є» з доказом або «немає» з рішенням власника; якщо всі «є» — файл переміщується в `docs/archive/` (або видаляється) з записом у `CHANGELOG`; `LIVE_CHECKLIST.md` лишається як живий документ для тестувальників.
- [ ] **20.8 [OWNER] Передача.**
  - [ ] 20.8.1 Пакет: джерела (zip/git), образ (digest, спосіб завантаження), `docs/API-CONTRACT.md` + `docs/openapi.v1.json` **для виконавців клієнтів**, `LIVE_CHECKLIST.md` для тестувальників, `docs/README.md`, `docs/RESTORE.md`.
  - [ ] 20.8.2 Власник підтверджує приймання (або повертає з переліком). Після підтвердження — тег `v1.1.0-accepted`.
- [ ] **S-END етапу 20** (без S.7 тегу `stage-20-done`: замінено 20.8.2).

---

## Додаток 1. Підсумок «що з чим закривається»

| Блок ТЗ | Етапи | Закриває |
|---|---|---|
| Репозиторій, тести | 0, 1, 4 | N-6, N-10, B-8, C-1…C-3, DEV-1…DEV-7 |
| Безпека, конфігурація | 2, 3 | N-1, N-9, N-11, N-14, D-2/D-3 аудиту, B-3 |
| Docker | 5 | D-1 аудиту, R-5, DEP-1…DEP-8 |
| Зображення | 6, 7 | R-1, R-4, N-12, D-6h, IMG-1…IMG-6 |
| EF Core | 8, 9, 10 | D-1/B-1, DB-1…DB-9 |
| Надійність | 11, 12, 13 | R-2, R-3, N-2…N-5, N-7, N-8, B-4, D-6f, RUN-1…RUN-9 |
| Пошук | 14, 15 | B-5, SRCH-1…SRCH-5 |
| Server API | 16, 17, 18 | B-2, API-1…API-6, зміни з `OPEN_QUESTIONS` |
| Документація, приймання | 19, 20 | DOC-1…DOC-5, Додаток F |

## Додаток 2. Питання до власника, що лишаються (зведено)

1. (6.0) 2–3 файли HEIC і дозвіл зберегти їх у репозиторії — на початку етапу 6.
2. (0.8.4) Підтвердження реєстру версій.
4. (6.6) Підтвердження вибору альтернативи ImageSharp.
5. (14.6.2 / 15.9.3–15.9.4) Рішення, якщо бюджети пошуку/старту недосяжні на цьому CPU.
6. (19.2.4) Чи лишати `docs/archive/`.
7. (20.8) Підтвердження приймання.
