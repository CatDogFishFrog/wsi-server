
# Third-party components

Versions are pinned in `docs/KNOWLEDGE.md` (version registry) and `Directory.Packages.props`.

| Component | Use | License |
|---|---|---|
| Npgsql | PostgreSQL driver | PostgreSQL License |
| QRCoder | QR code matrix for labels | MIT |
| PdfPig | PDF text extraction (tests only) | Apache-2.0 ([NuGet license](https://licenses.nuget.org/Apache-2.0)) |
| SixLabors.ImageSharp | Image decoding and thumbnails (temporary, see `docs/TECH-DEBT.md`) | Six Labors Split License (Apache 2.0 for qualifying use; a commercial license may be required otherwise — check https://sixlabors.com/pricing/ for your situation) |

Ціль міграції описано в [IMG-2](02-SERVER-FIX-TZ.md#44-обробка-зображень). Фактичні залежності й ліцензії декодерів фіксуються за складом образу після міграції.
| Noto Sans (Regular, Bold), `assets/fonts` | Embedded into label PDFs | SIL Open Font License 1.1 (https://openfontlicense.org) |
| PostgreSQL 17 / pg_dump | Database and backups (Docker images) | PostgreSQL License |
| xUnit, Microsoft.NET.Test.Sdk | Tests only | Apache 2.0 / MIT |
