using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SCA_MVC.Data;
using SCA_MVC.Helpers;
using SCA_MVC.Models;
using SCA_MVC.Services;

namespace SCA_MVC.Tests;

// Iniciar y finalizar un servicio desde la pantalla, con los datos que no deberían entrar,
// y el período con el que abren los reportes.
//
// Cada test levanta su propia app. Lugar 1 = Comedor.
public class ServiciosPantallaTests
{
    private static async Task<string> PostAsync(HttpClient cliente, string ruta, Dictionary<string, string> campos)
    {
        campos["__RequestVerificationToken"] = await AppFactory.TokenDeLaPantallaAsync(cliente, "/Servicio");
        var respuesta = await cliente.PostAsync(ruta, new FormUrlEncodedContent(campos));
        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        return WebUtility.HtmlDecode(await cliente.GetStringAsync(respuesta.Headers.Location));
    }

    private static Task<string> IniciarAsync(HttpClient cliente, int idLugar = 1, int invitados = 0) =>
        PostAsync(cliente, "/Servicio/Iniciar", new()
        {
            ["idLugar"] = idLugar.ToString(),
            ["proyeccion"] = "50",
            ["invitados"] = invitados.ToString()
        });

    private static Task<string> FinalizarAsync(HttpClient cliente, int idServicio, int invitados) =>
        PostAsync(cliente, "/Servicio/Finalizar", new()
        {
            ["idServicio"] = idServicio.ToString(),
            ["invitados"] = invitados.ToString(),
            ["duracionMinutos"] = "30"
        });

    private static async Task<List<Servicio>> ActivosAsync(AppFactory app)
    {
        using var alcance = app.Services.CreateScope();
        return await alcance.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .Servicios.AsNoTracking().Where(s => s.DuracionMinutos == null).ToListAsync();
    }

    private static async Task<Servicio> ServicioAsync(AppFactory app, int id)
    {
        using var alcance = app.Services.CreateScope();
        return await alcance.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .Servicios.AsNoTracking().SingleAsync(s => s.IdServicio == id);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    public async Task IniciarConInvitadosFueraDeRango_NoCreaElServicio(int invitados)
    {
        using var app = new AppFactory();
        var admin = await app.ClienteConSesionAsync();

        var pantalla = await IniciarAsync(admin, invitados: invitados);

        Assert.Contains("Los invitados deben estar entre 0 y 1000.", pantalla);
        Assert.Empty(await ActivosAsync(app));
    }

    [Fact]
    public async Task IniciarEnUnLugarQueNoExiste_AvisaEnVezDeFallar()
    {
        using var app = new AppFactory();
        var admin = await app.ClienteConSesionAsync();

        var pantalla = await IniciarAsync(admin, idLugar: 99);

        Assert.Contains("Elegí un lugar válido.", pantalla);
        Assert.Empty(await ActivosAsync(app));
    }

    [Fact]
    public async Task FinalizarDosVeces_LaSegundaNoPisaLoGuardado()
    {
        using var app = new AppFactory();
        var admin = await app.ClienteConSesionAsync();
        await IniciarAsync(admin);
        var id = (await ActivosAsync(app)).Single().IdServicio;
        await FinalizarAsync(admin, id, invitados: 3);

        // la otra pestaña, que quedó abierta con el servicio de antes
        var pantalla = await FinalizarAsync(admin, id, invitados: 40);

        Assert.Contains("Ese servicio ya estaba finalizado.", pantalla);
        Assert.Equal(3, (await ServicioAsync(app, id)).TotalInvitados);
    }

    [Fact]
    public async Task FinalizarConInvitadosNegativos_DejaElServicioAbierto()
    {
        using var app = new AppFactory();
        var admin = await app.ClienteConSesionAsync();
        await IniciarAsync(admin);
        var id = (await ActivosAsync(app)).Single().IdServicio;

        var pantalla = await FinalizarAsync(admin, id, invitados: -5);

        Assert.Contains("Los invitados deben estar entre 0 y 1000.", pantalla);
        Assert.Single(await ActivosAsync(app));
    }

    [Fact]
    public async Task ElReporteSinFechas_AbreEnLosUltimos30Dias()
    {
        using var app = new AppFactory();
        var admin = await app.ClienteConSesionAsync();
        var hoy = app.Services.GetRequiredService<TimeProvider>().Hoy();

        var pantalla = await admin.GetStringAsync("/Reporte");

        Assert.Contains($"value=\"{hoy.AddDays(-29):yyyy-MM-dd}\"", pantalla);
        Assert.Contains($"value=\"{hoy:yyyy-MM-dd}\"", pantalla);
    }
}
