# FileShare — файлообменник на ASP.NET Core (.NET 10)

Веб-приложение для загрузки, хранения и обмена файлами: Web-интерфейс (Razor + JS) и REST API
с JWT-аутентификацией, ролями User/Admin, публичными ссылками, журналом скачиваний
и фоновой очисткой.

## Возможности

| Модуль | Реализация |
|---|---|
| Аутентификация | регистрация/вход, пароли — PBKDF2 (`PasswordHasher<T>` из ASP.NET Core Identity), JWT (1 час), роли User/Admin, мгновенная блокировка пользователей |
| Загрузка | форма + drag-and-drop, `POST /api/files`, лимит 100 МБ, белый список расширений, проверка MIME и магических байтов, SHA-256, защита от path traversal |
| Хранение | `uploads/{userId}/{guid}.ext`, оригинальное имя только в БД, HTTP Range (частичное скачивание/докачка), ETag = SHA-256 |
| Управление | список с пагинацией, сортировкой и поиском, переименование, мягкое/физическое удаление |
| Обмен | публичная ссылка с токеном, срок действия и/или лимит скачиваний, журнал скачиваний (кто, когда, IP) |
| Администрирование | пользователи, статистика, блокировка, ручной запуск очистки |
| Фоновая задача | `CleanupService` (BackgroundService) раз в час |
| Безопасность | rate limiting, CORS, HTTPS/HSTS (настройка), логирование операций с IP |
| Дополнительно | загрузка нескольких файлов одновременно, Docker |

## Быстрый старт

Требуется [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
dotnet restore
dotnet run --project src/FileShare.Api
```

Откройте адрес из консоли (по умолчанию `http://localhost:5000`; точный порт — в выводе `dotnet run`):

- Web-интерфейс: `/` (перенаправляет на `/files`)
- Swagger UI: `/swagger`
- Администратор по умолчанию: `admin` / `Admin12345!` (**смените в production**, см. `SeedAdmin` в `appsettings.json`)

База данных SQLite (`fileshare.db`) и каталог `uploads/` создаются автоматически при первом запуске.

### Тесты

```bash
dotnet test
```

### Docker

```bash
docker compose up --build
# приложение: http://localhost:8080
```

Секреты задаются переменными окружения: `JWT_KEY` (не менее 32 символов), `ADMIN_PASSWORD`.

## Конфигурация (`appsettings.json`)

| Параметр | Назначение |
|---|---|
| `ConnectionStrings:Default` | строка подключения SQLite |
| `Jwt:Key / Issuer / Audience / ExpiresMinutes` | параметры JWT (ключ ≥ 32 символов; в production — через `Jwt__Key`) |
| `Storage:RootPath` | корень хранилища |
| `Storage:MaxFileSizeBytes` | максимальный размер файла (100 МБ) |
| `Storage:MaxRequestBytes` | максимальный размер запроса (500 МБ — для загрузки нескольких файлов) |
| `Storage:AllowedExtensions` | белый список расширений |
| `Storage:CleanupIntervalMinutes` | период фоновой очистки (60) |
| `Storage:DeleteFilesWithExpiredLinks` | удалять файлы, у которых истекли все публичные ссылки |
| `RateLimiting:*` | лимиты запросов в минуту (загрузка / скачивание / вход) |
| `Security:RequireHttps` | включить HTTPS-редирект и HSTS (в production — `true`) |
| `Security:CorsOrigins` | список origin отдельного Web-клиента |
| `Serilog` | логирование в консоль и `logs/fileshare-*.log` |

## REST API

| Метод | Путь | Описание |
|---|---|---|
| POST | `/api/auth/register` | Регистрация |
| POST | `/api/auth/login` | Вход, выдача JWT |
| GET | `/api/files` | Список файлов (`page`, `pageSize`, `sort=name\|size\|date`, `desc`, `search`, `all` — только Admin) |
| POST | `/api/files` | Загрузка (multipart, поле `file`; один файл → 201 + объект, несколько → 200 + `{uploaded, failed}`) |
| GET | `/api/files/{id}` | Метаданные и публичные ссылки |
| GET | `/api/files/{id}/download` | Скачивание (Range) |
| DELETE | `/api/files/{id}` | Мягкое удаление (`?permanent=true` — физическое) |
| PATCH | `/api/files/{id}` | Переименование `{ "name": "..." }` |
| POST | `/api/files/{id}/share` | Создать публичную ссылку `{ "expiresInMinutes": 60, "maxDownloads": 5 }` |
| DELETE | `/api/files/{id}/share` | Отозвать все ссылки |
| GET | `/api/files/{id}/downloads` | Журнал скачиваний |
| GET | `/api/share/{token}` | Скачать по публичной ссылке (без авторизации) |
| GET | `/api/share/{token}/info` | Информация о файле по ссылке |
| GET | `/api/admin/users` | Пользователи (Admin) |
| GET | `/api/admin/stats` | Статистика (Admin) |
| POST | `/api/admin/users/{id}/block`, `/unblock` | Блокировка (Admin) |
| POST | `/api/admin/cleanup` | Запустить очистку немедленно (Admin) |

### Примеры (curl)

```bash
# вход
TOKEN=$(curl -s -X POST http://localhost:5000/api/auth/login \
  -H "Content-Type: application/json" \
  -d '{"username":"admin","password":"Admin12345!"}' | jq -r .token)

# загрузка
curl -X POST http://localhost:5000/api/files \
  -H "Authorization: Bearer $TOKEN" -F "file=@report.pdf"

# частичное скачивание (Range)
curl -H "Authorization: Bearer $TOKEN" -H "Range: bytes=0-99" \
  http://localhost:5000/api/files/<id>/download -o part.bin -i
```

## Web-интерфейс

| Страница | Назначение |
|---|---|
| `/register`, `/login` | регистрация и вход |
| `/files` | личный кабинет: список, поиск, сортировка, пагинация |
| `/files/upload` | drag-and-drop, прогресс-бар, несколько файлов |
| `/files/{id}` | детали, превью изображений, «Поделиться», журнал скачиваний |
| `/share/{token}` | публичная страница скачивания |
| `/admin` | пользователи, статистика, блокировка, запуск очистки |

## Структура проекта

См. [docs/architecture.md](docs/architecture.md).

## Заметки

- Схема БД создаётся через `EnsureCreated()`. Для production рекомендуется перейти на EF Core Migrations.
- Для работы за reverse proxy добавьте `UseForwardedHeaders`, чтобы в журнале сохранялся реальный IP клиента.
- Антивирусная проверка (ClamAV) и S3/MinIO в проект не входят.
