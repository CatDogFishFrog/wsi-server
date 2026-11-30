# Workshop Inventory Server

Домашній сервер обліку речей майстерні (електроніка, плати, BMS, батареї, ESP, інструменти, дроти, 3D-друк).
Працює в локальній мережі, у Docker. Застосунки (Windows, Android) синхронізуються з ним за контрактом API 1.0.0.

- **Користувачам** — запуск, налаштування, бекап, оновлення: [`docs/README.md`](docs/README.md)
- **Відновлення з бекапу:** [`docs/RESTORE.md`](docs/RESTORE.md)
- **Розробникам:** [`docs/PROJECT.md`](docs/PROJECT.md), [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md), [`docs/KNOWLEDGE.md`](docs/KNOWLEDGE.md), [`docs/DEVELOPMENT.md`](docs/DEVELOPMENT.md), [`docs/CHANGELOG.md`](docs/CHANGELOG.md)
- **Вимоги та план робіт:** [`02-SERVER-FIX-TZ.md`](02-SERVER-FIX-TZ.md), [`02-SERVER-FIX-TASKS.md`](02-SERVER-FIX-TASKS.md); зміни контракту для клієнтів — [`docs/CONTRACT-CHANGES.md`](docs/CONTRACT-CHANGES.md)

Швидкий запуск:

```bash
cp .env.example .env          # заповніть APP_PASSWORD і POSTGRES_PASSWORD
mkdir -p data/postgres data/files data/backups
docker compose up -d --build
curl http://localhost:8080/healthz
```
