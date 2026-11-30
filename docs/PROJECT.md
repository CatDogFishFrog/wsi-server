# Workshop Inventory Server — загальні відомості про проєкт

Цей файл — для розробників, які підхоплюють проєкт: що це, навіщо, у якому стані й де що лежить.

## Призначення

Особистий (домашній) сервер обліку речей майстерні: електроніка, плати, BMS, батареї, ESP, інструменти, дроти, витратники,
3D-друк. Користувач один (або кілька людей з одним спільним паролем), мережа локальна. Клієнти — застосунки на Windows
і Android, що працюють **офлайн-first** і синхронізуються із сервером за єдиним Server API.

Сервер: зберігає дані (PostgreSQL), файли (диск), віддає зміни для синхронізації, приймає пакети мутацій, шукає,
друкує QR-етикетки (PDF), імпортує/експортує, робить бекапи, веде історію й кошик.

## Джерела істини

| Документ | Що визначає |
|---|---|
| [`../02-SERVER-FIX-TZ.md`](../02-SERVER-FIX-TZ.md) | ТЗ №2: що і навіщо (вимоги, рішення, Додатки A–F). |
| [`../02-SERVER-FIX-TASKS.md`](../02-SERVER-FIX-TASKS.md) | Таск-лист: як і в якій послідовності виконується ТЗ. |
| [`CONTRACT-CHANGES.md`](CONTRACT-CHANGES.md) | Прийняті припущення та зміни щодо Server API 1.0.0 для виконавців клієнтів. |
| [`archive/`](archive/) | Історія: Server API 1.0.0 і перше ТЗ. До етапу 18 — єдиний повний опис ендпоінтів і сутностей. |
| [`../OPEN_QUESTIONS.md`](../OPEN_QUESTIONS.md) | Питання до власника та їхні рішення. |
| [`../ACCEPTANCE.md`](../ACCEPTANCE.md) | Чек-лист приймання з результатом перевірки. |
| [`../LIVE_CHECKLIST.md`](../LIVE_CHECKLIST.md) | Що потребує перевірки на живому залізі/Docker. |

## Стан

Версія Server API — **1.0.0**. Реалізовано всі ендпоінти API (sync, мутації, пошук, вкладення,
історія, кошик, імпорт CSV, експорт, бекапи, етикетки, jobs, SSE, OpenAPI). Підтверджений прогін етапу 1: 150 passed, 2 skipped,
з 0 errors/0 warnings у build. Сервер успішно запущено в Docker на цільовому CPU; подробиці й поточний реєстр версій — у `KNOWLEDGE.md`.

## Стек

.NET 10 / ASP.NET Core (minimal APIs), PostgreSQL 17 через Npgsql (SQL вручну), QRCoder, тимчасовий ImageSharp,
власний PDF-записувач із вбудованим Noto Sans, xUnit v3. Docker для linux/amd64, Docker Compose. Точні версії — у
`KNOWLEDGE.md`.

## Структура репозиторію

```
src/Wsi.Domain          чиста логіка без залежностей: схеми сутностей, валідація, пошукові примітиви (N/T/OSA), decimal, id
src/Wsi.Application     сценарії: мутації, правила сутностей, пошук, імпорт/експорт, мітки, авторизація; порти (інтерфейси)
src/Wsi.Infrastructure  Npgsql-сховище, міграції, outbox, jobs, файли, мініатюри, PDF, бекап, фонові сервіси, DI
src/Wsi.Api             HTTP: middleware, ендпоінти, SSE, OpenAPI, Program
tests/Wsi.Tests         юніт-тести та інтеграційні (піднімають справжній застосунок + PostgreSQL)
assets/fonts            Noto Sans (OFL)
docs/                   документація (цей каталог); docs/archive — історія
compose.yaml, Dockerfile, .env.example   розгортання
```

Залежності шарів: `Api → Infrastructure → Application → Domain` (стрілки лише в один бік).

## Версії

- Версія Server API повертається в `/meta` (`contractVersion`); клієнт із іншою **major** версією отримує `426`.
- Версії проєктів незалежні: Api 1.0.2, Application 1.0.2, Infrastructure 1.0.1, Domain 1.0.1, Tests 1.0.2. Факти й відтворення версій — у [`KNOWLEDGE.md`](KNOWLEDGE.md). Журнал змін — [`CHANGELOG.md`](CHANGELOG.md).

## Відомий технічний борг і плани

Див. розділ «Технічний борг» у [`KNOWLEDGE.md`](KNOWLEDGE.md).
