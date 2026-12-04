using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace Reservas.Api.Extensions;

/// <summary>
/// Traduz para português os ProblemDetails genéricos criados pela framework (erros de ligação de parâmetros,
/// JSON mal formado, exceções não tratadas, 401/403/404 sem corpo). Os ProblemDetails criados pelos endpoints,
/// que já têm título e detalhe em português, ficam intactos.
/// </summary>
public static class ProblemDetailsLocalization
{
    /// <summary>Título por omissão do <c>HttpValidationProblemDetails</c> da framework.</summary>
    private const string FrameworkValidationTitle = "One or more validation errors occurred.";

    /// <summary>Título por omissão que a framework dá aos 500.</summary>
    private const string FrameworkServerErrorTitle = "An error occurred while processing your request.";

    // Título e detalhe em português por status. Só se usam quando o título original é o genérico da framework.
    private static readonly Dictionary<int, (string Title, string Detail)> Messages = new()
    {
        [StatusCodes.Status400BadRequest] = ("Pedido inválido", "Um dos parâmetros do pedido é inválido ou está em falta."),
        [StatusCodes.Status401Unauthorized] = ("Não autenticado", "Tens de iniciar sessão para continuar."),
        [StatusCodes.Status403Forbidden] = ("Sem permissão", "Não tens permissão para fazer este pedido."),
        [StatusCodes.Status404NotFound] = ("Não encontrado", "O endereço pedido não existe."),
        [StatusCodes.Status405MethodNotAllowed] = ("Método não permitido", "Este endereço não aceita este método HTTP."),
        [StatusCodes.Status413PayloadTooLarge] = ("Pedido demasiado grande", "O corpo do pedido excede o tamanho máximo permitido."),
        [StatusCodes.Status415UnsupportedMediaType] = ("Tipo de conteúdo não suportado", "O corpo do pedido tem de ser JSON (Content-Type: application/json)."),
        [StatusCodes.Status500InternalServerError] = ("Erro interno", "Ocorreu um erro inesperado no servidor. Tenta novamente."),
    };

    /// <summary>
    /// Para usar em <c>ProblemDetailsOptions.CustomizeProblemDetails</c>: substitui título e detalhe quando
    /// o ProblemDetails tem o título genérico (em inglês) da framework. O <c>traceId</c> mantém-se.
    /// </summary>
    public static void Localize(ProblemDetailsContext context)
    {
        var problem = context.ProblemDetails;
        var status = problem.Status ?? context.HttpContext.Response.StatusCode;

        // Erros de validação sem título próprio (ex.: Results.ValidationProblem sem 'title').
        if (problem is HttpValidationProblemDetails && problem.Title == FrameworkValidationTitle)
        {
            problem.Title = "Dados inválidos";
            return;
        }

        if (!Messages.TryGetValue(status, out var message) || !HasFrameworkTitle(problem, status))
            return;

        // O título genérico indica que o erro veio da framework: o detalhe (se existir) é interno e em inglês,
        // por isso é substituído para não expor mensagens de exceções ao cliente.
        problem.Title = message.Title;
        problem.Detail = message.Detail;

        // Em desenvolvimento a framework pode juntar dados da exceção; nunca os devolvemos ao cliente.
        problem.Extensions.Remove("exception");
    }

    // Um título é "da framework" se estiver vazio, for a frase HTTP padrão (ex.: "Bad Request")
    // ou o título fixo que a framework usa nos 500. Os títulos em português dos endpoints nunca coincidem.
    private static bool HasFrameworkTitle(ProblemDetails problem, int status) =>
        string.IsNullOrEmpty(problem.Title)
        || problem.Title == ReasonPhrases.GetReasonPhrase(status)
        || problem.Title == FrameworkServerErrorTitle;
}
