# Інструменти зображень

Одноразові інструменти розробника, **не частина продукту** (вимога R-0: у продукті їх немає).

| Файл | Призначення |
|---|---|
| `Program.cs` + `make-fixtures.csproj` | Малі фікстури для тестів (`tests/Wsi.Tests/assets/images`), залежить від ImageSharp (борг — `docs/TECH-DEBT.md`). |
| `make-corpus.sh` | Корпус для спайку етапу 6 (IMG-2, завдання 6.1): великі файли, **не в git** (`tools/images/corpus/` в `.gitignore`). |

## Корпус: запуск

Потрібні: bash (Linux, WSL або Git Bash), ImageMagick (`magick` v7 або `convert` v6 з підтримкою png/jpeg/webp/gif/bmp), GNU `gzip`, `od`, `sha256sum`.
Windows: `winget install ImageMagick.ImageMagick`, далі з Git Bash:

```
bash tools/images/make-corpus.sh [ВИХІДНА_ТЕКА]
```

Триває ≈ 40 с, займає ≈ 250 МБ. Вихід детермінований для однієї збірки ImageMagick (фіксований `-seed`); кожен файл після запису перевіряється, скрипт зупиняється на першій розбіжності.
HEIC беруться з `tests/Wsi.Tests/assets/images` (`HEIC_DIR`), розмір «бомби» — `BOMB_SIDE` (типово 30000).

## Корпус: вміст

| Файл | Що перевіряє |
|---|---|
| `jpeg-12mp-orient-{1,3,6,8}.jpg` | 4000×3000 (12 Мп), EXIF-орієнтація 1/3/6/8. Пікселі підготовлені так, що **після правильного автоповороту всі чотири однакові** (прямий білий «F» зліва вгорі); для 6 і 8 очікуваний розмір після орієнтації — 3000×4000. |
| `jpeg-50mp.jpg` | 8192×6144 (50 Мп): пам'ять і час (критерій 5). |
| `png-alpha.png` / `png-opaque.png` | 3000×2000; RGBA (п'ять смуг альфи 100/75/50/25/0 %) і RGB: вибір PNG чи JPEG для мініатюри. |
| `webp-12mp.webp`, `bmp-24bit.bmp` | WebP 4000×3000; BMP 2000×1500. |
| `gif-animated-3-frames.gif` | 640×480, 3 кадри (береться перший). |
| `heic1…4.heic` | Копії файлів власника: два по 50 Мп, два по 12,6 Мп. |
| `jpeg-truncated.jpg` | Половина 12-Мп JPEG: заголовок цілий, дані обірвані. |
| `not-an-image.jpg` | Текст з розширенням `.jpg`. |
| `png-bomb.png` | 30000×30000 RGB, однотонний, ≈ 2,6 МБ; розпаковано ≈ 2,7 ГБ («бомба декомпресії»). Збирається вручну, бо ImageMagick такий розмір не тримає. |

`manifest.tsv` — таблиця очікувань (розмір збережений/після орієнтації, альфа, кадри, байти). `SHA256SUMS` — для перевірки після копіювання.

## Копіювання на сервер (завдання 6.1.2)

```
ssh USER@SERVER "mkdir -p /tmp/imgspike"
scp -r tools/images/corpus/. USER@SERVER:/tmp/imgspike/
ssh USER@SERVER "cd /tmp/imgspike && sha256sum -c SHA256SUMS"
```
