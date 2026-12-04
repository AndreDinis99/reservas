using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Reservas.Api.Tests;

/// <summary>
/// Testes de integração do tratamento de erros: pedidos mal formados dão 400 (não 500) e os ProblemDetails
/// genéricos da framework chegam ao cliente em português, sem estragar os que os endpoints já criam.
/// </summary>
public class ErrorHandlingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    /// <summary>Cria um cliente com cookies e inicia sessão pela API com o utilizador "teste".</summary>
    private async Task<HttpClient> LoggedInClientAsync()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        // Só os nomes de ApiFactory.AllowedUsernames podem criar conta (a regra de produção mantém-se).
        // Todos os testes usam o PIN certo, por isso partilhar a conta não provoca bloqueios nem interferências.
        var login = await client.PostAsJsonAsync("/api/auth/login", new { username = "teste", pin = "1234" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return client;
    }

    /// <summary>Lê o corpo como ProblemDetails e confirma o tipo de conteúdo e a presença do traceId.</summary>
    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.TryGetProperty("traceId", out _), "O ProblemDetails deve manter o traceId.");
        return json;
    }

    /// <summary>Confirma o 400 genérico em português e que não há detalhes internos da exceção na resposta.</summary>
    private static async Task AssertBadRequestInPortugueseAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        var problem = await ReadProblemAsync(response);
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.Equal("Pedido inválido", problem.GetProperty("title").GetString());
        Assert.Equal("Um dos parâmetros do pedido é inválido ou está em falta.", problem.GetProperty("detail").GetString());
        Assert.DoesNotContain("Exception", body);
        Assert.DoesNotContain("Failed to", body);
    }

    // Caso reportado: "true:" não é um bool; antes dava 500, agora é erro do cliente (400) em português.
    [Fact]
    public async Task Mine_WithMalformedIncludePast_Returns400InPortuguese()
    {
        var client = await LoggedInClientAsync();

        var response = await client.GetAsync("/api/reservations/mine?includePast=true:");

        await AssertBadRequestInPortugueseAsync(response);
    }

    // O valor válido continua a funcionar: a correção não afeta pedidos bem formados.
    [Fact]
    public async Task Mine_WithValidIncludePast_Returns200()
    {
        var client = await LoggedInClientAsync();

        var response = await client.GetAsync("/api/reservations/mine?includePast=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // Uma data que não se consegue ler como DateOnly é erro de ligação de parâmetros: 400.
    [Fact]
    public async Task Availability_WithInvalidDate_Returns400()
    {
        var client = await LoggedInClientAsync();

        var response = await client.GetAsync("/api/resources/1/availability?date=abc");

        await AssertBadRequestInPortugueseAsync(response);
    }

    // O parâmetro obrigatório 'date' em falta também é erro do cliente.
    [Fact]
    public async Task Availability_WithoutDate_Returns400()
    {
        var client = await LoggedInClientAsync();

        var response = await client.GetAsync("/api/resources/1/availability");

        await AssertBadRequestInPortugueseAsync(response);
    }

    // JSON mal formado no corpo do POST: 400 em vez de 500.
    [Fact]
    public async Task CreateReservation_WithMalformedJson_Returns400()
    {
        var client = await LoggedInClientAsync();

        var response = await client.PostAsync(
            "/api/reservations",
            new StringContent("{ \"resourceId\": 1, \"start\": ", Encoding.UTF8, "application/json"));

        await AssertBadRequestInPortugueseAsync(response);
    }

    // Corpo vazio num POST que exige corpo: 400.
    [Fact]
    public async Task CreateReservation_WithEmptyBody_Returns400()
    {
        var client = await LoggedInClientAsync();

        var response = await client.PostAsync(
            "/api/reservations",
            new StringContent("", Encoding.UTF8, "application/json"));

        await AssertBadRequestInPortugueseAsync(response);
    }

    // A validação do login mantém os erros por campo e passa a ter o título "Dados inválidos".
    [Fact]
    public async Task Login_WithInvalidData_Returns400WithPortugueseTitle()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { username = "x", pin = "12" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadProblemAsync(response);
        Assert.Equal("Dados inválidos", problem.GetProperty("title").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("username", out _));
        Assert.True(problem.GetProperty("errors").TryGetProperty("pin", out _));
    }

    // Os ProblemDetails criados pelos endpoints não são alterados pela tradução genérica.
    [Fact]
    public async Task UnknownResource_Keeps404FromEndpoint()
    {
        var client = await LoggedInClientAsync();

        var response = await client.GetAsync("/api/resources/999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await ReadProblemAsync(response);
        Assert.Equal("Não encontrado", problem.GetProperty("title").GetString());
        Assert.Equal("Recurso não encontrado.", problem.GetProperty("detail").GetString());
    }

    // Sem sessão, o 401 (sem corpo vindo do cookie) passa a ProblemDetails com título em português.
    [Fact]
    public async Task WithoutSession_Returns401InPortuguese()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/reservations/mine");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var problem = await ReadProblemAsync(response);
        Assert.Equal("Não autenticado", problem.GetProperty("title").GetString());
    }
}

/// <summary>
/// Em "Production" a Minimal API não lança exceção: devolve 400 sem corpo e o UseStatusCodePages cria o
/// ProblemDetails. Confirma que o resultado é o mesmo que em "Development".
/// </summary>
public class ErrorHandlingProductionTests(ProductionApiFactory factory) : IClassFixture<ProductionApiFactory>
{
    // O mesmo pedido mal formado dá o mesmo 400 em português, independentemente do ambiente.
    [Fact]
    public async Task Mine_WithMalformedIncludePast_Returns400InPortuguese()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var login = await client.PostAsJsonAsync("/api/auth/login", new { username = "producao", pin = "1234" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var response = await client.GetAsync("/api/reservations/mine?includePast=true:");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Pedido inválido", problem.GetProperty("title").GetString());
        Assert.Equal("Um dos parâmetros do pedido é inválido ou está em falta.", problem.GetProperty("detail").GetString());
    }
}
