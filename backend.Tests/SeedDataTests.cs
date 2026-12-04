using Microsoft.EntityFrameworkCore;
using Reservas.Api.Data;

namespace Reservas.Api.Tests;

public class SeedDataTests
{
    /// <summary>Numa base de dados vazia, cria todos os recursos iniciais (incluindo o Telemóvel).</summary>
    [Fact]
    public void Initialize_EmptyDatabase_CreatesAllResources()
    {
        using var env = new TestEnvironment();

        SeedData.Initialize(env.Db);

        var names = env.Db.Resources.AsNoTracking().Select(r => r.Name).ToList();
        Assert.Contains("Sala de Reuniões A", names);
        Assert.Contains("Telemóvel", names);
        Assert.Equal(5, names.Count);
    }

    /// <summary>
    /// Com recursos já criados, só acrescenta os que faltam: não duplica os existentes nem altera
    /// o que foi mudado na base de dados (aqui, a capacidade dos Portáteis).
    /// </summary>
    [Fact]
    public void Initialize_ExistingResources_AddsOnlyMissingAndKeepsChanges()
    {
        using var env = new TestEnvironment();
        env.AddResource("Portáteis", capacity: 9);

        SeedData.Initialize(env.Db);

        var resources = env.Db.Resources.AsNoTracking().ToList();
        Assert.Equal(5, resources.Count);
        Assert.Single(resources, r => r.Name == "Portáteis");
        Assert.Equal(9, resources.Single(r => r.Name == "Portáteis").Capacity);
        Assert.Contains(resources, r => r.Name == "Telemóvel");
    }

    /// <summary>Correr o seed várias vezes (vários arranques) não cria duplicados.</summary>
    [Fact]
    public void Initialize_RunTwice_DoesNotDuplicate()
    {
        using var env = new TestEnvironment();

        SeedData.Initialize(env.Db);
        SeedData.Initialize(env.Db);

        Assert.Equal(5, env.Db.Resources.Count());
    }
}
