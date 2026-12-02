
# Third-party components

Versions are pinned in `docs/KNOWLEDGE.md` (version registry) and `Directory.Packages.props`.

| Component | Use | License |
|---|---|---|
| Npgsql | PostgreSQL driver | PostgreSQL License |
| QRCoder | QR code matrix for labels | MIT |
| PdfPig | PDF text extraction (tests only) | Apache-2.0 ([NuGet license](https://licenses.nuget.org/Apache-2.0)) |
| NetVips 3.2.0 | .NET binding to libvips: image metadata and thumbnails | MIT |
| NetVips.Native.win-x64 8.18.0 | Bundled libvips for Windows development machines only (not in the Docker image) | LGPL-2.1-or-later for libvips; bundled libraries have their own licenses — see the package |
| libvips (`libvips42t64`), libheif (`libheif1`), libde265 (`libde265-0`) | Image decoding in the Docker image (Ubuntu Noble packages) | LGPL-2.1-or-later (libvips), LGPL-3.0 (libheif, libde265); HEVC patents are the owner's responsibility (IMG-2) |
| Noto Sans (Regular, Bold), `assets/fonts` | Embedded into label PDFs | SIL Open Font License 1.1 (https://openfontlicense.org) |
| PostgreSQL 17 / pg_dump | Database and backups (Docker images) | PostgreSQL License |
| xUnit, Microsoft.NET.Test.Sdk | Tests only | Apache 2.0 / MIT |
