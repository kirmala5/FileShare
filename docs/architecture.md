# Архитектура FileShare

```
Браузер (Razor-страницы + JS)  ──┐
Внешние клиенты (curl, Postman) ─┴─► ASP.NET Core (Kestrel)
                                     │
        Middleware: Serilog → HTTPS/HSTS → StaticFiles → Routing → CORS
                    → Authentication (JWT) → Authorization → RateLimiter
                                     │
              Controllers: Auth │ Files │ Share │ Admin │ Pages
                                     │
   Services: AuthService │ FileStorageService │ FileValidator │ CleanupService (BackgroundService)
                         │                         │
                  EF Core (AppDbContext)    Файловая система
                         │                  uploads/{userId}/{guid}.ext
                      SQLite                uploads/tmp/*.part
```

## Структура решения

```
FileShare/
├── FileShare.sln
├── src/
│   ├── FileShare.Api/
│   │   ├── Controllers/   AuthController, FilesController, ShareController, AdminController, PagesController
│   │   ├── Models/        User, FileMetadata, ShareLink, DownloadLog
│   │   ├── Services/      IFileStorageService, FileStorageService, FileValidator,
│   │   │                  IAuthService, AuthService, CleanupService
│   │   ├── Data/          AppDbContext
│   │   ├── Dtos/          запросы и ответы API
│   │   ├── Settings/      StorageOptions, JwtOptions, SeedAdminOptions
│   │   ├── Extensions/    claims, IP клиента, учёт Range-запросов
│   │   ├── Views/         Razor-страницы
│   │   ├── wwwroot/       css, js
│   │   ├── Program.cs
│   │   └── appsettings.json
│   └── FileShare.Tests/   модульные тесты (xUnit)
├── docs/
├── Dockerfile, docker-compose.yml
└── README.md
```

## Ключевые решения

- **Имя на диске** — `Guid + расширение`; оригинальное имя хранится только в БД и санитизируется.
- **Загрузка** — потоковая запись во временный файл `uploads/tmp`, подсчёт SHA-256 «на лету»,
  проверка магических байтов по первым 512 байтам, затем атомарное перемещение в `uploads/{userId}/`.
- **Публичные ссылки** — токен 24 случайных байта (Base64Url); счётчик скачиваний увеличивается
  атомарным `UPDATE ... WHERE DownloadCount < MaxDownloads`, Range-продолжения не считаются новыми скачиваниями.
- **Блокировка** — проверяется при входе и при каждой валидации JWT, поэтому действует сразу.
- **Очистка** — просроченные ссылки и файлы без активных ссылок, мягко удалённые файлы старше 7 дней,
  «осиротевшие» записи и файлы, временные файлы загрузки.
