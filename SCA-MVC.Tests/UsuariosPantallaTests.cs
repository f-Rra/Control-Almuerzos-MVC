using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using SCA_MVC.Models;

namespace SCA_MVC.Tests;

// La pantalla donde el administrador gestiona los usuarios: desactivar tiene que cerrar de
// verdad las sesiones, la pantalla no puede anunciar un cambio que no se guardó, y el sistema
// no puede quedar sin nadie que lo administre.
//
// Cada test levanta su propia app, con el administrador y, si hace falta, el usuario común
// "operador@sca.com" (clave Operador1).
public class UsuariosPantallaTests
{
    private const string Operador = "operador@sca.com";

    private static async Task<ApplicationUser> UsuarioAsync(AppFactory app, string email)
    {
        using var alcance = app.Services.CreateScope();
        var usuarios = alcance.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return (await usuarios.FindByEmailAsync(email))!;
    }

    private static async Task<bool> PuedeEntrarConAsync(AppFactory app, string email, string clave)
    {
        using var alcance = app.Services.CreateScope();
        var usuarios = alcance.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return await usuarios.CheckPasswordAsync((await usuarios.FindByEmailAsync(email))!, clave);
    }

    private static async Task<bool> EsAdminAsync(AppFactory app, string email)
    {
        using var alcance = app.Services.CreateScope();
        var usuarios = alcance.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return await usuarios.IsInRoleAsync((await usuarios.FindByEmailAsync(email))!, "Admin");
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient cliente, string ruta, Dictionary<string, string> campos)
    {
        campos["__RequestVerificationToken"] = await AppFactory.TokenDeLaPantallaAsync(cliente, "/Servicio");
        return await cliente.PostAsync(ruta, new FormUrlEncodedContent(campos));
    }

    private static Task<HttpResponseMessage> CambiarEstadoAsync(HttpClient cliente, string idUsuario) =>
        PostAsync(cliente, "/Usuario/Delete", new() { ["idUsuario"] = idUsuario });

    private static Task<HttpResponseMessage> EditarAsync(
        HttpClient cliente, ApplicationUser usuario, string rol, string? email = null, string? clave = null) =>
        PostAsync(cliente, "/Usuario/Edit", new()
        {
            ["UsuarioActual.Id"] = usuario.Id,
            ["UsuarioActual.NombreUsuario"] = "Editado",
            ["UsuarioActual.Nombre"] = "Nombre",
            ["UsuarioActual.Apellido"] = "Apellido",
            ["UsuarioActual.Email"] = email ?? usuario.Email!,
            ["UsuarioActual.Rol"] = rol,
            ["UsuarioActual.NuevaContrasena"] = clave ?? ""
        });

    // La pantalla a la que redirige, ya con el aviso que le quedó al usuario
    private static async Task<string> PantallaSiguienteAsync(HttpClient cliente, HttpResponseMessage respuesta)
    {
        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        return WebUtility.HtmlDecode(await cliente.GetStringAsync(respuesta.Headers.Location));
    }

    // ───────────── desactivar ─────────────

    [Fact]
    public async Task DesactivarUnUsuario_CierraLaSesionQueTeniaAbierta()
    {
        using var app = new AppFactory();
        var operador = await app.ClienteDeUsuarioComunAsync();
        var admin = await app.ClienteConSesionAsync();
        Assert.Equal(HttpStatusCode.OK, (await operador.GetAsync("/Servicio")).StatusCode);

        await CambiarEstadoAsync(admin, (await UsuarioAsync(app, Operador)).Id);

        var despues = await operador.GetAsync("/Servicio");
        Assert.Equal(HttpStatusCode.Redirect, despues.StatusCode);
        Assert.Contains("/Account/Login", despues.Headers.Location!.ToString());
    }

    [Fact]
    public async Task ElAdminNoPuedeDesactivarseASiMismo()
    {
        using var app = new AppFactory();
        var admin = await app.ClienteConSesionAsync();

        var pantalla = await PantallaSiguienteAsync(admin,
            await CambiarEstadoAsync(admin, (await UsuarioAsync(app, AppFactory.AdminEmail)).Id));

        Assert.Contains("No podés desactivar tu propio usuario.", pantalla);
        Assert.Null((await UsuarioAsync(app, AppFactory.AdminEmail)).LockoutEnd);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/Usuario")).StatusCode);
    }

    // ───────────── editar ─────────────

    [Fact]
    public async Task ElAdminNoPuedeQuitarseSuPropioRol()
    {
        using var app = new AppFactory();
        var admin = await app.ClienteConSesionAsync();

        var pantalla = await PantallaSiguienteAsync(admin,
            await EditarAsync(admin, await UsuarioAsync(app, AppFactory.AdminEmail), "Usuario"));

        Assert.Contains("No podés cambiar tu propio rol.", pantalla);
        Assert.True(await EsAdminAsync(app, AppFactory.AdminEmail));
    }

    [Fact]
    public async Task EditarConUnEmailRepetido_NoAnunciaQueSeGuardo()
    {
        using var app = new AppFactory();
        await app.ClienteDeUsuarioComunAsync();
        var admin = await app.ClienteConSesionAsync();

        var pantalla = await PantallaSiguienteAsync(admin,
            await EditarAsync(admin, await UsuarioAsync(app, Operador), "Usuario", email: AppFactory.AdminEmail));

        Assert.Contains("No se guardó", pantalla);
        Assert.DoesNotContain("actualizado correctamente", pantalla);
        Assert.Equal("Operador", (await UsuarioAsync(app, Operador)).NombreUsuario);
    }

    [Fact]
    public async Task EditarConUnaClaveDebil_NoCambiaNadaNiAnunciaQueSeGuardo()
    {
        using var app = new AppFactory();
        await app.ClienteDeUsuarioComunAsync();
        var admin = await app.ClienteConSesionAsync();

        // seis letras sin ningún número: pasa el largo del formulario pero no la política
        var pantalla = await PantallaSiguienteAsync(admin,
            await EditarAsync(admin, await UsuarioAsync(app, Operador), "Admin", clave: "abcdef"));

        Assert.Contains("No se guardó", pantalla);
        Assert.True(await PuedeEntrarConAsync(app, Operador, "Operador1"));
        Assert.Equal("Operador", (await UsuarioAsync(app, Operador)).NombreUsuario);
        Assert.False(await EsAdminAsync(app, Operador));
    }

    [Fact]
    public async Task CambiarLaClaveDeOtro_LaCambiaYCierraSuSesion()
    {
        using var app = new AppFactory();
        var operador = await app.ClienteDeUsuarioComunAsync();
        var admin = await app.ClienteConSesionAsync();

        await EditarAsync(admin, await UsuarioAsync(app, Operador), "Usuario", clave: "ClaveNueva1");

        Assert.True(await PuedeEntrarConAsync(app, Operador, "ClaveNueva1"));
        Assert.Equal(HttpStatusCode.Redirect, (await operador.GetAsync("/Servicio")).StatusCode);
    }

    [Fact]
    public async Task ElAdminQueCambiaSuPropiaClave_SigueAdentro()
    {
        using var app = new AppFactory();
        var admin = await app.ClienteConSesionAsync();

        await EditarAsync(admin, await UsuarioAsync(app, AppFactory.AdminEmail), "Admin", clave: "ClaveNueva1");

        Assert.True(await PuedeEntrarConAsync(app, AppFactory.AdminEmail, "ClaveNueva1"));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/Usuario")).StatusCode);
    }
}
