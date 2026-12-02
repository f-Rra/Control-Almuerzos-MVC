using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SCA_MVC.Data;

namespace SCA_MVC.Tests;

// Los tests contra un SQL Server de verdad. Los demás corren sobre SQLite, que es una base real
// pero no es la de producción: no tiene los triggers de SQL Server, ni sus errores de índice
// único, ni resuelve dos pedidos simultáneos igual. Lo que depende de eso se prueba acá.
//
// Se activan con la variable SCA_TEST_SQLSERVER, que trae la conexión a un servidor (con permiso
// para crear bases), por ejemplo:
//   Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true
// Sin ella se saltean y no molestan a nadie; el CI la define con un SQL Server que levanta él.
public static class SqlServerReal
{
    public const string Variable = "SCA_TEST_SQLSERVER";

    public static string? Servidor => Environment.GetEnvironmentVariable(Variable);

    // Una base nueva para cada test, con las migraciones aplicadas como en producción
    public static async Task<BaseDescartable> Crear()
    {
        var baseDescartable = new BaseDescartable(Servidor!);
        await using var contexto = baseDescartable.Contexto();
        await contexto.Database.MigrateAsync();
        return baseDescartable;
    }
}

public sealed class FactConSqlServerAttribute : FactAttribute
{
    public FactConSqlServerAttribute()
    {
        if (SqlServerReal.Servidor is null)
        {
            Skip = $"Falta la variable {SqlServerReal.Variable} con la conexión a un SQL Server.";
        }
    }
}

public sealed class BaseDescartable : IAsyncDisposable
{
    private readonly string _servidor;
    private readonly string _nombre = "sca_test_" + Guid.NewGuid().ToString("N");

    public BaseDescartable(string servidor)
    {
        _servidor = servidor;
        Cadena = new SqlConnectionStringBuilder(servidor)
        {
            InitialCatalog = _nombre,
            // las pruebas de carrera abren varias conexiones a la vez
            MultipleActiveResultSets = true
        }.ConnectionString;
    }

    public string Cadena { get; }

    // Un contexto nuevo cada vez: así cada uno tiene su propia conexión, como dos pedidos
    // distintos que llegan al servidor al mismo tiempo
    public ApplicationDbContext Contexto() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(Cadena).Options);

    public async Task EjecutarAsync(string sql)
    {
        await using var contexto = Contexto();
        await contexto.Database.ExecuteSqlRawAsync(sql);
    }

    public async ValueTask DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        await using var conexion = new SqlConnection(_servidor);
        await conexion.OpenAsync();
        await using var borrar = conexion.CreateCommand();
        borrar.CommandText =
            $"IF DB_ID(N'{_nombre}') IS NOT NULL BEGIN " +
            $"ALTER DATABASE [{_nombre}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{_nombre}]; END";
        await borrar.ExecuteNonQueryAsync();
    }
}
