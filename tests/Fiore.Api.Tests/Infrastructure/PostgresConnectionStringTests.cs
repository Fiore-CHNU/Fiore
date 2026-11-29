using Fiore.Api.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Fiore.Api.Tests.Infrastructure;

public class PostgresConnectionStringTests
{
    [Fact]
    public void FromUrl_converts_a_render_style_url()
    {
        var connectionString = PostgresConnectionString.FromUrl("postgresql://fiore:s3cr%40t@dpg-abc123-a:5433/fiore");

        var parsed = new NpgsqlConnectionStringBuilder(connectionString);
        parsed.Host.Should().Be("dpg-abc123-a");
        parsed.Port.Should().Be(5433);
        parsed.Database.Should().Be("fiore");
        parsed.Username.Should().Be("fiore");
        parsed.Password.Should().Be("s3cr@t");
    }

    [Fact]
    public void FromUrl_uses_the_default_port_when_none_is_given()
    {
        var parsed = new NpgsqlConnectionStringBuilder(PostgresConnectionString.FromUrl("postgres://fiore:pw@db.example/fiore"));

        parsed.Port.Should().Be(5432);
    }

    [Fact]
    public void FromUrl_rejects_non_postgres_urls()
    {
        var act = () => PostgresConnectionString.FromUrl("mysql://user:pw@host/db");

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Resolve_prefers_DATABASE_URL_over_the_connection_string()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DATABASE_URL"] = "postgres://fiore:pw@render-db:5432/fiore",
                ["ConnectionStrings:Postgres"] = "Host=localhost;Database=local"
            })
            .Build();

        new NpgsqlConnectionStringBuilder(PostgresConnectionString.Resolve(configuration)).Host.Should().Be("render-db");
    }

    [Fact]
    public void Resolve_falls_back_to_the_Postgres_connection_string()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = "Host=localhost;Database=local" })
            .Build();

        PostgresConnectionString.Resolve(configuration).Should().Be("Host=localhost;Database=local");
    }
}
