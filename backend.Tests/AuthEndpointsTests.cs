using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Reservas.Api.Data;
using Reservas.Api.Extensions;
using Reservas.Api.Models;

namespace Reservas.Api.Tests;

/// <summary>
/// Testes de integração da segurança do login pela API: respostas 401 que não revelam que nomes existem,
/// bloqueio da conta (423 com Retry-After), logout que invalida o cookie no servidor e validação do carimbo
/// da sessão em cada pedido (cookies sem carimbo, com carimbo errado ou de uma base de dados recriada).
/// </summary>
public class AuthEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string LoginUrl = "/api/auth/login";

    /// <summary>Lê o corpo como ProblemDetails, confirmando o tipo de conteúdo.</summary>
    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>Extrai do Set-Cookie do login o par "reservas.auth=…", para o reenviar à mão noutro pedido.</summary>
    private static string AuthCookie(HttpResponseMessage login)
    {
        Assert.True(login.Headers.TryGetValues("Set-Cookie", out var cookies), "O login deve devolver o cookie.");
        var cookie = cookies.Single(c => c.StartsWith("reservas.auth=", StringComparison.Ordinal));
        return cookie.Split(';')[0];
    }

    /// <summary>
    /// Cliente que não guarda cookies sozinho (o da fábrica, por omissão, guarda): assim cada teste controla
    /// exatamente que cookie é enviado.
    /// </summary>
    private HttpClient NewClientWithoutCookies() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    /// <summary>Faz um pedido com um cookie escolhido pelo teste.</summary>
    private Task<HttpResponseMessage> SendWithCookieAsync(HttpMethod method, string url, string cookie) =>
        SendWithCookieAsync(factory, method, url, cookie);

    /// <summary>Faz um pedido com um cookie escolhido pelo teste, numa fábrica (API) à escolha.</summary>
    private static async Task<HttpResponseMessage> SendWithCookieAsync(
        WebApplicationFactory<Program> api, HttpMethod method, string url, string cookie)
    {
        var client = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Add("Cookie", cookie);
        return await client.SendAsync(request);
    }

    /// <summary>
    /// Cria um cookie de sessão "forjado" com os claims escolhidos, cifrado com as mesmas chaves da API
    /// (como faria quem tivesse acesso às chaves ou um cookie de uma versão antiga do site).
    /// </summary>
    private string ForgeCookie(params Claim[] claims)
    {
        var options = factory.Services
            .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        var ticket = new AuthenticationTicket(
            principal,
            new AuthenticationProperties { IsPersistent = true },
            CookieAuthenticationDefaults.AuthenticationScheme);
        return $"{options.Cookie.Name}={options.TicketDataFormat.Protect(ticket)}";
    }

    /// <summary>Faz login com um cliente sem cookies e devolve o cookie de sessão e o id do utilizador (via /me).</summary>
    private static async Task<(string Cookie, int UserId)> LoginAndGetIdAsync(
        WebApplicationFactory<Program> api, string username)
    {
        var client = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var login = await client.PostAsJsonAsync(LoginUrl, new { username, pin = "1234" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = AuthCookie(login);

        var me = await SendWithCookieAsync(api, HttpMethod.Get, "/api/auth/me", cookie);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var id = (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        return (cookie, id);
    }

    // Privacidade: um nome sem conta (fora da lista) e um PIN errado de uma conta existente dão exatamente
    // a mesma resposta (status, title, detail e mais nenhum campo), para não revelar que nomes existem.
    [Fact]
    public async Task Login_UnknownNameAndWrongPin_ReturnIndistinguishable401()
    {
        var client = NewClientWithoutCookies();
        // Cria a conta "outro" (nome autorizado) para depois falhar o PIN numa conta que existe.
        var created = await client.PostAsJsonAsync(LoginUrl, new { username = "outro", pin = "1234" });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var unknown = await client.PostAsJsonAsync(LoginUrl, new { username = "intruso", pin = "1234" });
        var wrongPin = await client.PostAsJsonAsync(LoginUrl, new { username = "outro", pin = "9999" });

        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPin.StatusCode);

        var a = await ReadProblemAsync(unknown);
        var b = await ReadProblemAsync(wrongPin);
        Assert.Equal("Credenciais inválidas", a.GetProperty("title").GetString());
        Assert.Equal("Nome de utilizador ou PIN incorretos.", a.GetProperty("detail").GetString());

        // Compara todos os campos menos o traceId (que muda em cada pedido): nada pode distinguir os dois casos,
        // nem por exemplo um campo com as tentativas restantes.
        static Dictionary<string, string> Fields(JsonElement json) => json.EnumerateObject()
            .Where(p => p.Name != "traceId")
            .ToDictionary(p => p.Name, p => p.Value.ToString());
        Assert.Equal(Fields(a), Fields(b));

        // Nenhum dos dois cria sessão nem indica quando tentar de novo.
        Assert.False(unknown.Headers.Contains("Set-Cookie"));
        Assert.False(wrongPin.Headers.Contains("Set-Cookie"));
        Assert.False(unknown.Headers.Contains("Retry-After"));
        Assert.False(wrongPin.Headers.Contains("Retry-After"));
    }

    // Logout no servidor: depois do logout, um cookie copiado antes (o mesmo valor) deixa de dar acesso (401),
    // e um login novo volta a funcionar.
    [Fact]
    public async Task Logout_InvalidatesOldCookie()
    {
        var client = NewClientWithoutCookies();
        var login = await client.PostAsJsonAsync(LoginUrl, new { username = "sessao", pin = "1234" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var oldCookie = AuthCookie(login);

        // Antes do logout o cookie é aceite.
        Assert.Equal(HttpStatusCode.OK, (await SendWithCookieAsync(HttpMethod.Get, "/api/auth/me", oldCookie)).StatusCode);

        var logout = await SendWithCookieAsync(HttpMethod.Post, "/api/auth/logout", oldCookie);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        // O mesmo cookie, reenviado depois do logout, é recusado em qualquer endpoint autenticado.
        var me = await SendWithCookieAsync(HttpMethod.Get, "/api/auth/me", oldCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal("Não autenticado", (await ReadProblemAsync(me)).GetProperty("title").GetString());
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await SendWithCookieAsync(HttpMethod.Get, "/api/reservations/mine", oldCookie)).StatusCode);

        // Um login novo recebe um cookie com a versão nova da sessão, que já é aceite.
        var again = await client.PostAsJsonAsync(LoginUrl, new { username = "sessao", pin = "1234" });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await SendWithCookieAsync(HttpMethod.Get, "/api/auth/me", AuthCookie(again))).StatusCode);
    }

    // Bloqueio da conta: o 5.º PIN errado bloqueia (423 com Retry-After de 5 min) e, durante o bloqueio,
    // nem o PIN certo entra.
    [Fact]
    public async Task Login_AfterMaxWrongPins_Returns423WithRetryAfter()
    {
        var client = NewClientWithoutCookies();
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync(LoginUrl, new { username = "bloqueado", pin = "1234" })).StatusCode);

        // As 4 primeiras falhas dão o 401 genérico; a 5.ª bloqueia.
        for (var i = 0; i < 4; i++)
        {
            var wrong = await client.PostAsJsonAsync(LoginUrl, new { username = "bloqueado", pin = "9999" });
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        var locked = await client.PostAsJsonAsync(LoginUrl, new { username = "bloqueado", pin = "9999" });

        Assert.Equal((HttpStatusCode)423, locked.StatusCode);
        Assert.Equal(TimeSpan.FromMinutes(5), locked.Headers.RetryAfter?.Delta);
        var problem = await ReadProblemAsync(locked);
        Assert.Equal("Conta bloqueada", problem.GetProperty("title").GetString());
        Assert.Equal(
            "Demasiadas tentativas falhadas. Tenta novamente daqui a 5 minuto(s).",
            problem.GetProperty("detail").GetString());

        var correctWhileLocked = await client.PostAsJsonAsync(LoginUrl, new { username = "bloqueado", pin = "1234" });
        Assert.Equal((HttpStatusCode)423, correctWhileLocked.StatusCode);
        Assert.NotNull(correctWhileLocked.Headers.RetryAfter?.Delta);
    }

    // Validação do carimbo em cada pedido: um cookie bem cifrado mas sem o claim do carimbo (como os cookies
    // antigos, que só tinham a "versão" da sessão) ou com um carimbo errado é recusado com 401. O mesmo
    // cookie forjado com o carimbo certo é aceite, o que prova que a recusa vem só do carimbo.
    [Fact]
    public async Task Cookie_WithoutOrWithWrongSessionStamp_Returns401()
    {
        var (_, userId) = await LoginAndGetIdAsync(factory, "teste");
        string currentStamp;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            currentStamp = await db.Users.Where(u => u.Id == userId).Select(u => u.SessionStamp).SingleAsync();
        }

        var id = new Claim(ClaimTypes.NameIdentifier, userId.ToString());
        var name = new Claim(ClaimTypes.Name, "teste");

        // Sem carimbo; com o claim antigo da versão (v=0); com carimbo vazio; com carimbo errado.
        string[] rejected =
        [
            ForgeCookie(id, name),
            ForgeCookie(id, name, new Claim("reservas:session_version", "0")),
            ForgeCookie(id, name, new Claim(ClaimsPrincipalExtensions.SessionStampClaim, "")),
            ForgeCookie(id, name, new Claim(ClaimsPrincipalExtensions.SessionStampClaim, User.NewSessionStamp())),
        ];
        foreach (var cookie in rejected)
        {
            var me = await SendWithCookieAsync(HttpMethod.Get, "/api/auth/me", cookie);
            Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        }

        var accepted = ForgeCookie(id, name, new Claim(ClaimsPrincipalExtensions.SessionStampClaim, currentStamp));
        Assert.Equal(HttpStatusCode.OK, (await SendWithCookieAsync(HttpMethod.Get, "/api/auth/me", accepted)).StatusCode);
    }

    // Base de dados recriada (ponto que motivou o carimbo aleatório): o cookie de um utilizador da base antiga
    // continua decifrável (as chaves não mudam), mas não dá acesso ao utilizador novo que recebeu o mesmo id,
    // porque o carimbo do novo é outro. Com o contador antigo (id + versão 0) este cookie entrava.
    [Fact]
    public async Task OldCookie_AfterDatabaseRecreated_DoesNotGrantAccessToNewUserWithSameId()
    {
        // Fábrica própria: apagar a base de dados não pode afetar os outros testes desta classe.
        using var isolated = new ApiFactory();
        var (oldCookie, oldId) = await LoginAndGetIdAsync(isolated, "teste");

        using (var scope = isolated.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Database.EnsureDeleted();
            db.Database.Migrate();
        }

        // Outra pessoa entra primeiro na base nova e fica com o mesmo id.
        var (newCookie, newId) = await LoginAndGetIdAsync(isolated, "producao");
        Assert.Equal(oldId, newId);

        var withOldCookie = await SendWithCookieAsync(isolated, HttpMethod.Get, "/api/auth/me", oldCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, withOldCookie.StatusCode);

        var withNewCookie = await SendWithCookieAsync(isolated, HttpMethod.Get, "/api/auth/me", newCookie);
        Assert.Equal(HttpStatusCode.OK, withNewCookie.StatusCode);
        Assert.Equal("producao", (await withNewCookie.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("username").GetString());
    }

    // A validade do cookie vem de Auth:SessionHours (12 h por omissão), com renovação enquanto o site é usado.
    [Fact]
    public void CookieOptions_UseSessionHoursAndSlidingExpiration()
    {
        var options = factory.Services
            .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);

        Assert.Equal(TimeSpan.FromHours(12), options.ExpireTimeSpan);
        Assert.True(options.SlidingExpiration);
    }
}

/// <summary>Testes do prazo do cookie emitido, com a hora da API controlada por um <see cref="FakeTimeProvider"/>.</summary>
public class SessionCookieExpiryTests(FakeTimeApiFactory factory) : IClassFixture<FakeTimeApiFactory>
{
    // O Set-Cookie do login é persistente e expira exatamente Auth:SessionHours (12 h) depois da hora atual
    // da API (lida do TimeProvider), e o cookie mantém as proteções HttpOnly e SameSite=Strict.
    [Fact]
    public async Task LoginCookie_ExpiresAfterSessionHours()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

        var login = await client.PostAsJsonAsync("/api/auth/login", new { username = "teste", pin = "1234" });

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True(login.Headers.TryGetValues("Set-Cookie", out var values));
        var cookie = SetCookieHeaderValue.ParseList(values.ToList())
            .Single(c => c.Name.Equals("reservas.auth", StringComparison.Ordinal));
        Assert.Equal(factory.Time.GetUtcNow() + TimeSpan.FromHours(12), cookie.Expires);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Strict, cookie.SameSite);
    }
}

/// <summary>Testes de integração do limite de pedidos de login por IP (fábrica com 3 pedidos por minuto).</summary>
public class LoginRateLimitTests(RateLimitedApiFactory factory) : IClassFixture<RateLimitedApiFactory>
{
    // Limite por IP: depois de esgotados os pedidos da janela, o login seguinte é recusado com 429 em
    // ProblemDetails (português) e Retry-After, antes de chegar a verificar nome ou PIN.
    [Fact]
    public async Task Login_OverRateLimit_Returns429WithRetryAfter()
    {
        var client = factory.CreateClient();

        for (var i = 0; i < RateLimitedApiFactory.Permits; i++)
        {
            var allowed = await client.PostAsJsonAsync("/api/auth/login", new { username = "intruso", pin = "1234" });
            Assert.Equal(HttpStatusCode.Unauthorized, allowed.StatusCode);
        }

        var limited = await client.PostAsJsonAsync("/api/auth/login", new { username = "teste", pin = "1234" });

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("application/problem+json", limited.Content.Headers.ContentType?.MediaType);
        var problem = await limited.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Demasiados pedidos", problem.GetProperty("title").GetString());
        Assert.Equal("Demasiadas tentativas. Tenta novamente daqui a pouco.", problem.GetProperty("detail").GetString());

        // Retry-After em segundos, dentro da janela de 60 s configurada na fábrica.
        var retryAfter = limited.Headers.RetryAfter?.Delta;
        Assert.NotNull(retryAfter);
        Assert.InRange(retryAfter.Value, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(60));

        // Um nome autorizado com o PIN certo também é recusado: o limite não cria conta nem sessão.
        Assert.False(limited.Headers.Contains("Set-Cookie"));
    }
}
