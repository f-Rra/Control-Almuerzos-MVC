using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SCA_MVC.Models;
using SCA_MVC.Services;

namespace SCA_MVC.Tests;

// Lo que SQLite no puede decir. Ver SqlServerReal.
// El empleado 1 es de la empresa 1 (viene del HasData).
public class SqlServerRealTests
{
    private static async Task<int> UnServicioActivoAsync(BaseDescartable bd)
    {
        await using var contexto = bd.Contexto();
        return await new ServicioNegocio(contexto, RelojDePrueba.Cualquiera())
            .CrearServicioAsync(idLugar: 1, proyeccion: 50);
    }

    [FactConSqlServer]
    public async Task Migraciones_AplicanDesdeCero_YElModeloNoTieneCambiosPendientes()
    {
        await using var bd = await SqlServerReal.Crear();
        await using var contexto = bd.Contexto();

        Assert.Empty(await contexto.Database.GetPendingMigrationsAsync());
        // Si el modelo cambió y falta la migración, esto lo marca antes de que lo haga producción
        Assert.False(contexto.Database.HasPendingModelChanges());
    }

    [FactConSqlServer]
    public async Task Registrar_ConUnTriggerActivoEnLaTabla_Registra()
    {
        // La tabla Registros tiene un trigger en las bases reales: por eso RegistrarAsync inserta con
        // SQL directo (el INSERT ... OUTPUT que arma EF lo rechaza SQL Server con un trigger activo).
        // El trigger no hace nada: lo que importa es que exista.
        await using var bd = await SqlServerReal.Crear();
        await bd.EjecutarAsync(
            "CREATE TRIGGER Registros_Trigger ON Registros AFTER INSERT AS BEGIN SET NOCOUNT ON; END");
        var idServicio = await UnServicioActivoAsync(bd);

        await using var contexto = bd.Contexto();
        var resultado = await new RegistroNegocio(contexto, RelojDePrueba.Cualquiera())
            .RegistrarAsync(idEmpleado: 1, idEmpresa: 1, idServicio, idLugar: 1);

        Assert.Equal(ResultadoRegistro.Registrado, resultado);
        Assert.Equal(1, await contexto.Registros.CountAsync(r => r.IdServicio == idServicio));
    }

    [FactConSqlServer]
    public async Task LaMismaCredencialDiezVecesAlMismoTiempo_RegistraUnaSolaVez()
    {
        // La carrera de verdad: diez lecturas de la misma credencial que llegan juntas, cada una con
        // su propia conexión. Todas pasan antes de que alguna inserte, y solo el índice único de
        // SQL Server puede decidir cuál gana. Las otras nueve tienen que salir como "ya registrado",
        // no como un error ni duplicadas.
        await using var bd = await SqlServerReal.Crear();
        var idServicio = await UnServicioActivoAsync(bd);

        var lecturas = Enumerable.Range(0, 10).Select(async _ =>
        {
            await using var contexto = bd.Contexto();
            return await new RegistroNegocio(contexto, RelojDePrueba.Cualquiera())
                .RegistrarAsync(idEmpleado: 1, idEmpresa: 1, idServicio, idLugar: 1);
        });
        var resultados = await Task.WhenAll(lecturas);

        Assert.Equal(1, resultados.Count(r => r == ResultadoRegistro.Registrado));
        Assert.Equal(9, resultados.Count(r => r == ResultadoRegistro.YaRegistrado));

        await using var lectura = bd.Contexto();
        Assert.Equal(1, await lectura.Registros.CountAsync(r => r.IdServicio == idServicio));
    }

    [FactConSqlServer]
    public async Task DiezIniciarAlMismoTiempo_CreanUnSoloServicioActivo()
    {
        await using var bd = await SqlServerReal.Crear();

        var intentos = Enumerable.Range(0, 10).Select(async i =>
        {
            await using var contexto = bd.Contexto();
            try
            {
                await new ServicioNegocio(contexto, RelojDePrueba.Cualquiera())
                    .CrearServicioAsync(idLugar: 1 + i % 2, proyeccion: 50);
                return true;
            }
            catch (ServicioYaActivoException)
            {
                return false;
            }
        });
        var resultados = await Task.WhenAll(intentos);

        Assert.Equal(1, resultados.Count(creado => creado));
        await using var lectura = bd.Contexto();
        Assert.Equal(1, await lectura.Servicios.CountAsync(s => s.DuracionMinutos == null));
    }

    [FactConSqlServer]
    public async Task LaMigracion_SobreUnaBaseConDosServiciosAbiertos_CierraElViejoYSeAplica()
    {
        await using var bd = new BaseDescartable(SqlServerReal.Servidor!);
        await using var contexto = bd.Contexto();
        await contexto.GetService<IMigrator>().MigrateAsync("20261020212445_AgregarLectores");
        await bd.EjecutarAsync(
            "INSERT INTO Servicios (IdLugar, Fecha, TotalComensales, TotalInvitados) " +
            "VALUES (1, '2026-03-09', 0, 0), (2, '2026-03-10', 0, 0)");

        await contexto.Database.MigrateAsync();

        var abierto = await contexto.Servicios.AsNoTracking().SingleAsync(s => s.DuracionMinutos == null);
        Assert.Equal(new DateTime(2026, 3, 10), abierto.Fecha);
    }

    [FactConSqlServer]
    public async Task UnServicioPosteriorAl2030_SePuedeGuardar()
    {
        await using var bd = await SqlServerReal.Crear();
        await using var contexto = bd.Contexto();

        var id = await new ServicioNegocio(contexto, RelojDePrueba.EnArgentina(2031, 5, 2, 12, 0))
            .CrearServicioAsync(idLugar: 1, proyeccion: 50);

        Assert.True(id > 0);
    }

    [FactConSqlServer]
    public async Task LosInvitados_NoChocanEntreSiEnElIndiceUnico()
    {
        // El índice único de (empleado, servicio) excluye los registros sin empleado: los invitados
        // son todos null y no pueden contar como repetidos. En SQL Server eso lo hace el filtro del índice.
        await using var bd = await SqlServerReal.Crear();
        var idServicio = await UnServicioActivoAsync(bd);

        await using (var contexto = bd.Contexto())
        {
            for (var i = 0; i < 3; i++)
            {
                contexto.Registros.Add(new Registro
                {
                    IdEmpleado = null,
                    IdEmpresa = 1,
                    IdServicio = idServicio,
                    IdLugar = 1,
                    Fecha = new DateTime(2026, 3, 10),
                    Hora = new TimeSpan(12, i, 0)
                });
            }
            await contexto.SaveChangesAsync();
        }

        await using var lectura = bd.Contexto();
        Assert.Equal(3, await lectura.Registros.CountAsync(r => r.IdServicio == idServicio && r.IdEmpleado == null));
    }
}
