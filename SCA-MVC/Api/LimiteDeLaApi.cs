using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace SCA_MVC.Api
{
    // Un tope de pedidos por minuto para cada lector. La clave de un lector no se puede adivinar,
    // pero eso no impide que un lector con la clave bien (o uno descompuesto que repite la
    // lectura sin parar) llene la cola del servidor y deje a los demás sin respuesta. Cada lector
    // tiene su propio cupo: uno que se pasa no le quita nada a los otros.
    //
    // El cupo alcanza de sobra para un comedor: 120 lecturas por minuto son una cada medio
    // segundo, bastante más rápido de lo que pasa gente con una credencial.
    public static class LimiteDeLaApi
    {
        public const string Politica = "api-lectores";

        // Se puede cambiar con la configuración Api:PedidosPorMinuto (los tests usan uno chico)
        public const int PedidosPorMinuto = 120;
        public const string ClaveDeConfiguracion = "Api:PedidosPorMinuto";

        public static void Configurar(RateLimiterOptions opciones)
        {
            opciones.AddPolicy(Politica, contexto =>
            {
                // Esto corre después de la autenticación: el lector ya está identificado. Si por
                // algún motivo no lo está, se limita por dirección, para que nadie quede sin tope.
                var lector = contexto.User.FindFirstValue(ClaimTypes.NameIdentifier);
                var clave = lector is not null
                    ? $"lector:{lector}"
                    : $"ip:{contexto.Connection.RemoteIpAddress}";

                var permitidos = contexto.RequestServices.GetRequiredService<IConfiguration>()
                    .GetValue<int?>(ClaveDeConfiguracion) ?? PedidosPorMinuto;

                return RateLimitPartition.GetFixedWindowLimiter(clave, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitidos,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                });
            });

            opciones.OnRejected = async (contexto, cancelacion) =>
            {
                var respuesta = contexto.HttpContext.Response;
                respuesta.StatusCode = StatusCodes.Status429TooManyRequests;
                respuesta.Headers.RetryAfter = "60";

                // El mismo formato de error que el resto de la API
                await respuesta.WriteAsJsonAsync(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Demasiados pedidos",
                        Detail = "Este lector mandó demasiados pedidos seguidos. Esperá un minuto."
                    },
                    options: null,
                    contentType: "application/problem+json",
                    cancellationToken: cancelacion);
            };
        }
    }
}
