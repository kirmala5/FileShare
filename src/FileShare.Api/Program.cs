using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using FileShare.Api.Data;
using FileShare.Api.Extensions;
using FileShare.Api.Models;
using FileShare.Api.Services;
using FileShare.Api.Settings;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// ---------- Логирование (Serilog: консоль + файл logs/) ----------
builder.Host.UseSerilog((ctx, services, cfg) => cfg
    .ReadFrom.Configuration(ctx.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext());

// ---------- Конфигурация ----------
var jwt = config.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwt.Key) || jwt.Key.Length < 32)
    throw new InvalidOperationException("Jwt:Key должен содержать не менее 32 символов (задайте через переменную Jwt__Key).");

var storage = config.GetSection(StorageOptions.Section).Get<StorageOptions>() ?? new StorageOptions();

builder.Services.Configure<JwtOptions>(config.GetSection(JwtOptions.Section));
builder.Services.Configure<StorageOptions>(config.GetSection(StorageOptions.Section));
// Корень хранилища: относительный путь считаем от каталога приложения
builder.Services.PostConfigure<StorageOptions>(o =>
    o.RootPath = Path.GetFullPath(o.RootPath, builder.Environment.ContentRootPath));

// ---------- Лимиты размера запроса ----------
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = storage.MaxRequestBytes);
builder.Services.Configure<FormOptions>(f => f.MultipartBodyLengthLimit = storage.MaxRequestBytes);

// ---------- БД (SQLite + EF Core) ----------
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlite(config.GetConnectionString("Default") ?? "Data Source=fileshare.db"));

// ---------- Сервисы приложения ----------
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddSingleton<FileValidator>();
builder.Services.AddScoped<IFileStorageService, FileStorageService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddSingleton<CleanupService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<CleanupService>());

// ---------- Аутентификация: JWT ----------
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = ClaimTypes.Name,
            RoleClaimType = ClaimTypes.Role,
        };
        o.Events = new JwtBearerEvents
        {
            // Заблокированный или удалённый пользователь теряет доступ сразу, не дожидаясь конца срока токена
            OnTokenValidated = async ctx =>
            {
                if (ctx.Principal is null || !ctx.Principal.TryGetUserId(out var userId))
                {
                    ctx.Fail("Недопустимый токен.");
                    return;
                }
                var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var blocked = await db.Users.AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => (bool?)u.IsBlocked)
                    .FirstOrDefaultAsync();
                if (blocked is null || blocked == true)
                    ctx.Fail("Пользователь заблокирован или не существует.");
            }
        };
    });
builder.Services.AddAuthorization();

// ---------- Rate limiting ----------
var rl = config.GetSection("RateLimiting");
var uploadsPerMin = rl.GetValue("UploadsPerMinute", 20);
var downloadsPerMin = rl.GetValue("DownloadsPerMinute", 60);
var authPerMin = rl.GetValue("AuthPerMinute", 10);

static string PartitionKey(HttpContext ctx) =>
    ctx.User.Identity?.IsAuthenticated == true
        ? "u:" + ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)
        : "ip:" + ctx.GetIp();

static RateLimitPartition<string> Fixed(string key, int permits) =>
    RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = permits,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
    });

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("uploads", ctx => Fixed(PartitionKey(ctx), uploadsPerMin));
    o.AddPolicy("downloads", ctx => Fixed(PartitionKey(ctx), downloadsPerMin));
    o.AddPolicy("auth", ctx => Fixed("ip:" + ctx.GetIp(), authPerMin));
});

// ---------- CORS (для отдельного Web-клиента) ----------
var corsOrigins = config.GetSection("Security:CorsOrigins").Get<string[]>() ?? Array.Empty<string>();
if (corsOrigins.Length > 0)
{
    builder.Services.AddCors(o => o.AddPolicy("Web", p =>
        p.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod()
         .WithExposedHeaders("Content-Disposition", "Content-Range", "Accept-Ranges")));
}

// ---------- MVC (контроллеры API + Razor-страницы), Swagger ----------
builder.Services.AddControllersWithViews();
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "FileShare API", Version = "v1", Description = "Файлообменник на ASP.NET Core" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Вставьте JWT, полученный в POST /api/auth/login",
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
            Array.Empty<string>()
        }
    });
});

var app = builder.Build();

// ---------- Инициализация: БД, каталог хранилища, администратор ----------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();   // для учебного проекта; в production — EF Core Migrations

    var seed = config.GetSection(SeedAdminOptions.Section).Get<SeedAdminOptions>();
    if (seed is not null && !string.IsNullOrWhiteSpace(seed.Username) && !string.IsNullOrWhiteSpace(seed.Password))
        await scope.ServiceProvider.GetRequiredService<IAuthService>().EnsureAdminAsync(seed.Username, seed.Password);
}

// ---------- Конвейер ----------
app.UseExceptionHandler();
app.UseSerilogRequestLogging();

if (config.GetValue<bool>("Security:RequireHttps"))
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseStaticFiles();

if (config.GetValue("Swagger:Enabled", true))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseRouting();
if (corsOrigins.Length > 0) app.UseCors("Web");
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();

app.Run();
