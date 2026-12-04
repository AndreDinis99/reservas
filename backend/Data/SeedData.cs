using Reservas.Api.Models;

namespace Reservas.Api.Data;

/// <summary>Recursos iniciais do site, criados no arranque do backend.</summary>
public static class SeedData
{
    // Lista de recursos que devem existir. Para acrescentar um recurso novo, basta juntá-lo aqui
    // e reiniciar o backend.
    private static Resource[] InitialResources() =>
    [
        new()
        {
            Name = "Sala de Reuniões A",
            Description = "Sala para 8 pessoas com ecrã e videoconferência.",
            Location = "Piso 1",
            Capacity = 1,
        },
        new()
        {
            Name = "Sala de Formação",
            Description = "Sala para 20 pessoas com quadro branco e projetor fixo.",
            Location = "Piso 2",
            Capacity = 1,
        },
        new()
        {
            Name = "Portáteis",
            Description = "Portáteis para empréstimo (cada reserva corresponde a 1 portátil).",
            Location = "Receção",
            Capacity = 5,
        },
        new()
        {
            Name = "Projetor portátil",
            Description = "Projetor com cabo HDMI e comando.",
            Location = "Receção",
            Capacity = 2,
        },
        new()
        {
            Name = "Telemóvel",
            Description = "Telemóvel de serviço para chamadas e testes.",
            Location = "Receção",
            Capacity = 1,
        },
    ];

    /// <summary>
    /// Cria os recursos da lista que ainda não existem na base de dados (comparando pelo nome).
    /// Os que já existem não são alterados, por isso mudanças feitas na base de dados mantêm-se
    /// e o arranque nunca cria duplicados.
    /// </summary>
    public static void Initialize(AppDbContext db)
    {
        // Lê só os nomes existentes (uma consulta) em vez de perguntar recurso a recurso.
        var existing = db.Resources.Select(r => r.Name).ToHashSet();

        var missing = InitialResources().Where(r => !existing.Contains(r.Name)).ToList();
        if (missing.Count == 0)
            return;

        db.Resources.AddRange(missing);
        db.SaveChanges();
    }
}
