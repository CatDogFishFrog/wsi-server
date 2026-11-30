# Розробницьке середовище

## Windows 10

- Версії SDK і runtime .NET визначаються реєстром у `docs/KNOWLEDGE.md` (перевірено 30.11.2026).
- SDK-база: `C:\Program Files\dotnet\sdk\`.

## Інструменти тестів

- PostgreSQL та клієнтські інструменти використовуються тільки в Docker; Windows-сервіс PostgreSQL і Windows-клієнти не встановлюються.
- Перевірено `postgres:17.6`: `pg_dump`, `pg_restore` і `psql` мають версію `17.6` та розташовані в `/usr/bin` усередині контейнера.
- Шлях `/usr/bin/pg_dump` не є виконуваним Windows-процесом. Тести запускають `pg_dump`, `pg_restore` і `pdftotext` як дочірні процеси на хості; якщо інструмент відсутній у PATH, xUnit показує явний статус `Skipped` із причиною. PostgreSQL-сервер і клієнтські утиліти залишаються в Docker; запуск цих перевірок із контейнера розглядається на етапі 4. У runtime-образі застосунку Dockerfile встановлює `postgresql-client-17`.
