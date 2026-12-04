using System.Net;

namespace SCA_MVC.Tests;

// Un error sin contenido no puede llegar como una hoja en blanco: la aplicación muestra su
// página y conserva el código de estado.
public class PaginasDeErrorTests
{
    [Fact]
    public async Task UnaDireccionQueNoExiste_MuestraLaPaginaDe404()
    {
        using var app = new AppFactory();

        var respuesta = await app.CreateClient().GetAsync("/esta/pagina/no-existe");
        var pagina = WebUtility.HtmlDecode(await respuesta.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
        Assert.Contains("Página no encontrada", pagina);
    }

    [Fact]
    public async Task UnFormularioSinSuToken_MuestraUnaPaginaYNoUnaHojaEnBlanco()
    {
        using var app = new AppFactory();
        var admin = await app.ClienteConSesionAsync();

        var respuesta = await admin.PostAsync("/Usuario/Delete",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["idUsuario"] = "x" }));
        var pagina = WebUtility.HtmlDecode(await respuesta.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Contains("No se pudo completar la operación", pagina);
    }
}
