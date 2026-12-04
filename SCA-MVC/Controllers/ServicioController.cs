using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SCA_MVC.Helpers;
using SCA_MVC.Models;
using SCA_MVC.Services;
using SCA_MVC.ViewModels;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace SCA_MVC.Controllers
{
    [Authorize]
    public class ServicioController : Controller
    {
        #region Dependencias

        private readonly IServicioNegocio _servicioNegocio;
        private readonly ILugarNegocio _lugarNegocio;
        private readonly IRegistroNegocio _registroNegocio;
        private readonly IEmpleadoNegocio _empleadoNegocio;
        private readonly TimeProvider _reloj;

        public ServicioController(
            IServicioNegocio servicioNegocio,
            ILugarNegocio lugarNegocio,
            IRegistroNegocio registroNegocio,
            IEmpleadoNegocio empleadoNegocio,
            TimeProvider reloj)
        {
            _servicioNegocio = servicioNegocio;
            _lugarNegocio = lugarNegocio;
            _registroNegocio = registroNegocio;
            _empleadoNegocio = empleadoNegocio;
            _reloj = reloj;
        }

        #endregion

        // =====================================================================

        #region Acciones Públicas (Vistas y Operaciones)

        // GET: Servicio
        public async Task<IActionResult> Index()
        {
            var viewModel = new ServicioActivoViewModel();
            viewModel.LugaresDisponibles = await _lugarNegocio.ListarAsync();

            // Auto-cerrar servicios pendientes de días anteriores para evitar soft-locks
            await _servicioNegocio.FinalizarPendientesAsync();

            // Intentar obtener el servicio actualmente activo
            var activo = await _servicioNegocio.ObtenerActivoGlobalAsync();
            if (activo != null && activo.Fecha.Date == _reloj.Hoy())
            {
                viewModel.ServicioActivo = activo;
                viewModel.ServicioActivo.Lugar = viewModel.LugaresDisponibles.FirstOrDefault(l => l.IdLugar == activo.IdLugar);
                
                // Registros del servicio activo, ya con el nombre del empleado y de su empresa
                // (ListarPorServicioAsync los trae con un Include y completa NombreEmpleado y NombreEmpresa)
                var registros = await _registroNegocio.ListarPorServicioAsync(activo.IdServicio);

                viewModel.UltimosRegistros = registros.OrderByDescending(r => r.Hora).Take(10).ToList();
                viewModel.RegistradosHoy = registros.Count;
                
                if (activo.Proyeccion.HasValue && activo.Proyeccion > 0)
                {
                    viewModel.PorcentajeCobertura = (double)viewModel.RegistradosHoy / activo.Proyeccion.Value * 100;
                    viewModel.PendientesHoy = Math.Max(0, activo.Proyeccion.Value - viewModel.RegistradosHoy);
                }
            }

            return View(viewModel);
        }

        // POST: Servicio/Iniciar
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Iniciar(int idLugar, int? proyeccion, int invitados = 0)
        {
            // Hay un solo servicio activo a la vez, en cualquier lugar: la pantalla, el registro
            // manual, el lector y la finalización al cerrar el navegador trabajan sobre "el"
            // servicio activo, y con dos activos solo verían uno
            var existente = await _servicioNegocio.ObtenerActivoGlobalAsync();
            if (existente != null)
            {
                TempData.MostrarError($"Ya hay un servicio activo en {existente.Lugar?.Nombre ?? "otro lugar"}. Finalizalo antes de iniciar otro.");
                return RedirectToAction(nameof(Index));
            }

            if (proyeccion < 0 || proyeccion > 1000)
            {
                TempData.MostrarAdvertencia("La proyección debe estar entre 0 y 1000.");
                return RedirectToAction(nameof(Index));
            }

            if (!InvitadosValidos(invitados))
            {
                TempData.MostrarAdvertencia(AvisoDeInvitados);
                return RedirectToAction(nameof(Index));
            }

            if ((await _lugarNegocio.ListarAsync()).All(l => l.IdLugar != idLugar))
            {
                TempData.MostrarAdvertencia("Elegí un lugar válido.");
                return RedirectToAction(nameof(Index));
            }

            try
            {
                await _servicioNegocio.CrearServicioAsync(idLugar, proyeccion, invitados);
            }
            catch (ServicioYaActivoException ex)
            {
                TempData.MostrarError(ex.Message);
                return RedirectToAction(nameof(Index));
            }

            TempData.MostrarExito("Servicio iniciado correctamente.");
            return RedirectToAction(nameof(Index));
        }

        // POST: Servicio/Finalizar
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Finalizar(int idServicio, int invitados, int duracionMinutos = 1)
        {
            if (!InvitadosValidos(invitados))
            {
                TempData.MostrarAdvertencia(AvisoDeInvitados);
                return RedirectToAction(nameof(Index));
            }

            var totalComensales = await _registroNegocio.ContarAsync(idServicio);

            if (await _servicioNegocio.FinalizarServicioAsync(idServicio, totalComensales, invitados, Math.Max(1, duracionMinutos)))
                TempData.MostrarExito("Servicio finalizado correctamente.");
            else
                TempData.MostrarError("Ese servicio ya estaba finalizado.");

            return RedirectToAction(nameof(Index));
        }

        // POST: Servicio/Registrar (AJAX)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Registrar(string credencial, int idServicio, int idLugar)
        {
            if (string.IsNullOrEmpty(credencial))
                return Json(new { success = false, message = "Credencial vacía" });

            var empleado = await _empleadoNegocio.BuscarPorCredencialAsync(credencial);
            if (empleado == null)
                return Json(new { success = false, message = "Empleado no encontrado" });

            if (!empleado.Estado)
                return Json(new { success = false, message = "Empleado inactivo" });

            var yaRegistrado = await _registroNegocio.YaRegistradoAsync(empleado.IdEmpleado, idServicio);
            if (yaRegistrado)
                return Json(new { success = false, message = "Ya registrado en este servicio" });

            // El chequeo de arriba no alcanza: si llegan dos lecturas juntas, o si la pantalla
            // quedó abierta con un servicio que ya terminó, RegistrarAsync lo rechaza y dice por qué
            var resultado = await _registroNegocio.RegistrarAsync(empleado.IdEmpleado, empleado.IdEmpresa, idServicio, idLugar);
            if (resultado != ResultadoRegistro.Registrado)
                return Json(new { success = false, message = resultado.Mensaje() });

            return Json(new { 
                success = true, 
                nombre = $"{empleado.Nombre} {empleado.Apellido}",
                empresa = empleado.Empresa?.Nombre ?? "-",
                hora = _reloj.Ahora().ToString("HH:mm")
            });
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> FinalizarDirecto()
        {
            var activo = await _servicioNegocio.ObtenerActivoGlobalAsync();
            if (activo != null)
            {
                int totalNormal = await _registroNegocio.ContarAsync(activo.IdServicio);
                
                // Calculamos duración aproximada en minutos. HoraInicio está en UTC, así que
                // se resta contra la hora UTC de ahora; los servicios viejos que no la tienen
                // usan la fecha, que es de Argentina.
                double mnts = activo.HoraInicio is { } inicio
                    ? (_reloj.GetUtcNow().UtcDateTime - inicio).TotalMinutes
                    : (_reloj.Ahora() - activo.Fecha).TotalMinutes;
                int duracion = (int)Math.Max(1, mnts);

                var finalizado = await _servicioNegocio.FinalizarServicioAsync(activo.IdServicio, totalNormal, activo.TotalInvitados, duracion);
                return Json(new { success = finalizado });
            }
            return Json(new { success = false });
        }

        #endregion

        // =====================================================================

        #region Métodos Privados de Soporte

        // El mismo tope que la proyección: más que eso es un error de tipeo
        private const string AvisoDeInvitados = "Los invitados deben estar entre 0 y 1000.";

        private static bool InvitadosValidos(int invitados) => invitados is >= 0 and <= 1000;

        #endregion
    }
}
