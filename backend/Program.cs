using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Reservas.Api.Data;
using Reservas.Api.Endpoints;
using Reservas.Api.Extensions;
using Reservas.Api.Models;
using Reservas.Api.Options;
using Reservas.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Default")));

builder.Services.AddOptions<BookingOptions>()
    .Bind(builder.Configuration.GetSection(BookingOptions.SectionName))
    .Validate(o => o.IsValid(), "Configuração 'Booking' inválida.")
    .ValidateOnStart();

// Regras de segurança do login e da sessão; validadas no arranque, tal como as do "Booking".
builder.Services.AddOptions<AuthOptions>()
    .Bind(builder.Configuration.GetSection(AuthOptions.SectionName))
    .Validate(o => o.IsValid(), "Configuração 'Auth' inválida.")
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<OpeningHoursService>();
builder.Services.AddScoped<ReservationService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();

// Os erros genéricos da framework (pedido mal formado, 500, 401 sem corpo...) passam a ter título
// e detalhe em português; os ProblemDetails criados pelos endpoints ficam como estão.
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ProblemDetailsLocalization.Localize);

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "reservas.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        // A validade (Auth:SessionHours) é aplicada mais abaixo, a partir das AuthOptions. Com sliding expiration
        // o prazo renova-se enquanto o site é usado; uma sessão esquecida expira sozinha.
        options.SlidingExpiration = true;

        // É uma API: responde 401/403 em vez de redirecionar para uma página de login.
        options.Events.OnRedirectToLogin = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };

        // Rejeita cookies de utilizadores que já não existem, cookies de sessões terminadas por um logout e
        // cookies de uma base de dados recriada (carimbo diferente do guardado: é aleatório, por isso um
        // utilizador novo com o mesmo id tem outro carimbo). Cookies sem carimbo (ex.: os antigos, com a
        // "versão" da sessão) também são rejeitados: basta voltar a entrar.
        options.Events.OnValidatePrincipal = async ctx =>
        {
            var userId = ctx.Principal?.FindUserId();
            var sessionStamp = ctx.Principal?.FindSessionStamp();
            var auth = ctx.HttpContext.RequestServices.GetRequiredService<AuthService>();
            if (userId is null
                || sessionStamp is null
                || !await auth.IsSessionValidAsync(userId.Value, sessionStamp, ctx.HttpContext.RequestAborted))
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });

// Validade do cookie lida da configuração "Auth" (por omissão 12 horas).
builder.Services
    .AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
    .Configure<IOptions<AuthOptions>>((cookie, auth) => cookie.ExpireTimeSpan = TimeSpan.FromHours(auth.Value.SessionHours));

// Limite de pedidos de login por IP (janela fixa). Trava quem tenta muitos nomes/PINs seguidos, mesmo
// espalhando as tentativas por várias contas (o bloqueio por conta não apanha esse caso).
builder.Services.AddRateLimiter(limiter =>
{
    // Por omissão a framework responde 503 (serviço indisponível); 429 é o código certo para "demasiados pedidos"
    // e fica garantido mesmo que o OnRejected abaixo não chegue a escrever a resposta.
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    limiter.AddPolicy(AuthEndpoints.LoginRateLimitPolicy, http =>
    {
        var auth = http.RequestServices.GetRequiredService<IOptions<AuthOptions>>().Value;
        if (!auth.LoginRateLimitEnabled)
            return RateLimitPartition.GetNoLimiter("sem-limite");

        // Uma partição (contador) por IP. Sem IP conhecido, todos esses pedidos partilham o mesmo contador.
        var ip = http.Connection.RemoteIpAddress?.ToString() ?? "desconhecido";
        return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = auth.LoginRateLimitPermits,
            Window = TimeSpan.FromSeconds(auth.LoginRateLimitWindowSeconds),
            QueueLimit = 0,
        });
    });

    // Pedido recusado: 429 em ProblemDetails (português) e, quando o limitador o indica, o cabeçalho Retry-After
    // em segundos. Atenção: o FixedWindowRateLimiter indica sempre a duração da janela inteira (não o tempo que
    // falta até ela abrir), por isso o valor é um máximo: esperar esse tempo chega sempre, mas pode sobrar.
    limiter.OnRejected = async (ctx, ct) =>
    {
        if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            ctx.HttpContext.Response.Headers.RetryAfter =
                ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        await Results.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: "Demasiados pedidos",
                detail: "Demasiadas tentativas. Tenta novamente daqui a pouco.")
            .ExecuteAsync(ctx.HttpContext);
    };
});

builder.Services.AddAuthorization();

var app = builder.Build();

app.UseExceptionHandler(new ExceptionHandlerOptions
{
    // Um parâmetro ou JSON que não se consegue ler é erro do cliente: usa o status da exceção (400, 415...)
    // em vez de 500. As restantes exceções continuam a ser erros do servidor.
    StatusCodeSelector = ex => ex is BadHttpRequestException bad
        ? bad.StatusCode
        : StatusCodes.Status500InternalServerError,
    // Pedidos mal formados não são falhas do servidor: não os registar como erros não tratados.
    SuppressDiagnosticsCallback = ctx => ctx.Exception is BadHttpRequestException,
});
app.UseStatusCodePages();

// Antes da autenticação: um pedido de login recusado pelo limite nem chega a tocar na base de dados.
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();
    SeedData.Initialize(db);
}

app.MapAuthEndpoints();
app.MapResourceEndpoints();
app.MapReservationEndpoints();

app.Run();
