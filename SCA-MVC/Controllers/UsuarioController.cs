using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using SCA_MVC.Helpers;
using SCA_MVC.Models;
using SCA_MVC.ViewModels;

namespace SCA_MVC.Controllers
{
    [Authorize(Roles = "Admin")]
    public class UsuarioController : Controller
    {
        #region Dependencias

        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly SignInManager<ApplicationUser> _signInManager;

        public UsuarioController(
            UserManager<ApplicationUser> userManager,
            RoleManager<IdentityRole> roleManager,
            SignInManager<ApplicationUser> signInManager)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _signInManager = signInManager;
        }

        #endregion

        // =====================================================================

        #region Acciones Públicas

        // GET: Usuario
        // Vista principal: tabla de usuarios con búsqueda y panel lateral de alta/edición.
        public async Task<IActionResult> Index(string? filtro, string? idUsuario, bool nuevo = false)
        {
            var roles = _roleManager.Roles
                .Select(r => r.Name!)
                .OrderBy(n => n)
                .ToList();

            var todosUsuarios = _userManager.Users.ToList();

            // Filtro por nombre de usuario, nombre completo o email
            if (!string.IsNullOrWhiteSpace(filtro))
            {
                todosUsuarios = todosUsuarios.Where(u =>
                    u.NombreUsuario.Contains(filtro, StringComparison.OrdinalIgnoreCase) ||
                    u.NombreCompleto.Contains(filtro, StringComparison.OrdinalIgnoreCase) ||
                    (u.Email ?? "").Contains(filtro, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            // Construir ítems de lista con el rol de cada usuario
            var items = new List<UsuarioListItem>();
            foreach (var u in todosUsuarios)
            {
                var userRoles = await _userManager.GetRolesAsync(u);
                items.Add(new UsuarioListItem
                {
                    Id             = u.Id,
                    NombreUsuario  = u.NombreUsuario,
                    NombreCompleto = u.NombreCompleto,
                    Email          = u.Email ?? "",
                    Rol            = userRoles.FirstOrDefault() ?? "Sin rol",
                    Activo         = !u.LockoutEnd.HasValue || u.LockoutEnd <= DateTimeOffset.UtcNow
                });
            }

            // Determinar el usuario a mostrar en el panel lateral
            string? seleccionadoId = nuevo ? null : (idUsuario ?? items.FirstOrDefault()?.Id);

            UsuarioFormViewModel formModel = new();
            if (!string.IsNullOrEmpty(seleccionadoId))
            {
                var user = await _userManager.FindByIdAsync(seleccionadoId);
                if (user != null)
                {
                    var userRoles = await _userManager.GetRolesAsync(user);
                    formModel = new UsuarioFormViewModel
                    {
                        Id            = user.Id,
                        NombreUsuario = user.NombreUsuario,
                        Nombre        = user.Nombre,
                        Apellido      = user.Apellido,
                        Email         = user.Email ?? "",
                        Rol           = userRoles.FirstOrDefault() ?? ""
                    };
                }
            }

            var vm = new UsuarioViewModel
            {
                Usuarios             = items,
                UsuarioActual        = formModel,
                Filtro               = filtro,
                UsuarioSeleccionadoId = seleccionadoId,
                RolesDisponibles     = roles
            };

            return View(vm);
        }

        // POST: Usuario/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(UsuarioViewModel vm)
        {
            var model = vm.UsuarioActual;

            if (string.IsNullOrWhiteSpace(model.NuevaContrasena))
                ModelState.AddModelError("UsuarioActual.NuevaContrasena", "La contraseña es obligatoria al crear un usuario.");

            if (!string.IsNullOrEmpty(model.Rol) && !await _roleManager.RoleExistsAsync(model.Rol))
                ModelState.AddModelError("UsuarioActual.Rol", "Elegí un rol válido.");

            // Ignorar propiedades del ViewModel que no vienen del formulario
            ModelState.Remove(nameof(vm.Usuarios));
            ModelState.Remove(nameof(vm.RolesDisponibles));
            ModelState.Remove(nameof(vm.Filtro));
            ModelState.Remove(nameof(vm.UsuarioSeleccionadoId));

            if (!ModelState.IsValid)
                return await RebuildAndReturn(model, null);

            var user = new ApplicationUser
            {
                UserName       = model.Email,
                Email          = model.Email,
                NombreUsuario  = model.NombreUsuario,
                Nombre         = model.Nombre,
                Apellido       = model.Apellido,
                EmailConfirmed = true
            };

            var resultado = await _userManager.CreateAsync(user, model.NuevaContrasena!);

            if (!resultado.Succeeded)
            {
                foreach (var error in resultado.Errors)
                    ModelState.AddModelError(string.Empty, error.Description);

                return await RebuildAndReturn(model, null);
            }

            if (!string.IsNullOrEmpty(model.Rol))
                await _userManager.AddToRoleAsync(user, model.Rol);

            TempData.MostrarExito($"Usuario '{model.NombreUsuario}' creado correctamente.", "¡Creado!");
            return RedirectToAction(nameof(Index), new { idUsuario = user.Id });
        }

        // POST: Usuario/Edit
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(UsuarioViewModel vm)
        {
            var model = vm.UsuarioActual;

            // La contraseña es opcional en edición — se elimina del estado de modelo
            ModelState.Remove("UsuarioActual.NuevaContrasena");
            ModelState.Remove(nameof(vm.Usuarios));
            ModelState.Remove(nameof(vm.RolesDisponibles));
            ModelState.Remove(nameof(vm.Filtro));
            ModelState.Remove(nameof(vm.UsuarioSeleccionadoId));

            if (!ModelState.IsValid)
                return await RebuildAndReturn(model, model.Id);

            var user = await _userManager.FindByIdAsync(model.Id ?? "");
            if (user == null)
            {
                TempData.MostrarError("Usuario no encontrado.", "Error");
                return RedirectToAction(nameof(Index));
            }

            // Todo lo que puede rechazar el cambio se revisa antes de guardar nada
            var rechazo = await MotivoParaRechazarAsync(user, model);
            if (rechazo != null)
                return VolverConError(rechazo, user.Id);

            user.NombreUsuario = model.NombreUsuario;
            user.Nombre        = model.Nombre;
            user.Apellido      = model.Apellido;
            user.Email         = model.Email;
            user.UserName      = model.Email;

            // Identity no lanza excepciones cuando rechaza algo (un email repetido, por ejemplo):
            // lo dice en el resultado, y si no se mira, la pantalla anuncia un cambio que no ocurrió
            var guardado = await _userManager.UpdateAsync(user);
            if (!guardado.Succeeded)
                return VolverConError(Describir(guardado), user.Id);

            // Resetear contraseña solo si se ingresó una nueva
            if (!string.IsNullOrWhiteSpace(model.NuevaContrasena))
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                var cambio = await _userManager.ResetPasswordAsync(user, token, model.NuevaContrasena);
                if (!cambio.Succeeded)
                    return VolverConError(Describir(cambio), user.Id);
            }

            // El rol se toca solo si cambió
            var rolesActuales = await _userManager.GetRolesAsync(user);
            if (!rolesActuales.SequenceEqual(new[] { model.Rol }))
            {
                var quitado = await _userManager.RemoveFromRolesAsync(user, rolesActuales);
                if (!quitado.Succeeded)
                    return VolverConError(Describir(quitado), user.Id);

                var asignado = await _userManager.AddToRoleAsync(user, model.Rol);
                if (!asignado.Succeeded)
                    return VolverConError(Describir(asignado), user.Id);
            }

            // Si el administrador cambió su propia contraseña, su sesión se renueva: si no,
            // quedaría afuera en el pedido siguiente, como cualquier otra sesión abierta
            if (user.Id == _userManager.GetUserId(User))
                await _signInManager.RefreshSignInAsync(user);

            TempData.MostrarExito($"Usuario '{model.NombreUsuario}' actualizado correctamente.", "¡Guardado!");
            return RedirectToAction(nameof(Index), new { idUsuario = user.Id });
        }

        // POST: Usuario/Delete
        // Alterna el estado del usuario: desactiva si está activo, reactiva si está desactivado.
        // Usa LockoutEnd = DateTimeOffset.MaxValue para bloquear la cuenta sin eliminar datos.
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(string idUsuario)
        {
            var user = await _userManager.FindByIdAsync(idUsuario);
            if (user == null)
            {
                TempData.MostrarError("Usuario no encontrado.", "Error");
                return RedirectToAction(nameof(Index));
            }

            // Quien está operando no se puede desactivar: así siempre queda un administrador
            if (user.Id == _userManager.GetUserId(User))
            {
                TempData.MostrarError("No podés desactivar tu propio usuario.", "Error");
                return RedirectToAction(nameof(Index), new { idUsuario });
            }

            try
            {
                bool activo = !user.LockoutEnd.HasValue || user.LockoutEnd <= DateTimeOffset.UtcNow;

                if (activo)
                {
                    await _userManager.SetLockoutEnabledAsync(user, true);
                    await _userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);
                    // El bloqueo solo frena el próximo ingreso. Cambiar el sello de seguridad
                    // cierra además las sesiones que tenga abiertas
                    await _userManager.UpdateSecurityStampAsync(user);
                    TempData.MostrarAdvertencia($"Usuario '{user.NombreUsuario}' desactivado.", "Desactivado");
                }
                else
                {
                    await _userManager.SetLockoutEndDateAsync(user, null);
                    TempData.MostrarExito($"Usuario '{user.NombreUsuario}' reactivado.", "¡Reactivado!");
                }

                return RedirectToAction(nameof(Index), new { idUsuario });
            }
            catch
            {
                TempData.MostrarError("Ocurrió un error al cambiar el estado del usuario.", "Error");
                return RedirectToAction(nameof(Index), new { idUsuario });
            }
        }

        #endregion

        // =====================================================================

        #region Métodos Privados de Soporte

        // Lo que impide guardar una edición, o null si se puede
        private async Task<string?> MotivoParaRechazarAsync(ApplicationUser user, UsuarioFormViewModel model)
        {
            if (!await _roleManager.RoleExistsAsync(model.Rol))
                return "Elegí un rol válido.";

            if (user.Id == _userManager.GetUserId(User) && !await _userManager.IsInRoleAsync(user, model.Rol))
                return "No podés cambiar tu propio rol.";

            if (!string.IsNullOrWhiteSpace(model.NuevaContrasena))
            {
                foreach (var validador in _userManager.PasswordValidators)
                {
                    var resultado = await validador.ValidateAsync(_userManager, user, model.NuevaContrasena);
                    if (!resultado.Succeeded)
                        return Describir(resultado);
                }
            }

            return null;
        }

        private static string Describir(IdentityResult resultado) =>
            string.Join(" ", resultado.Errors.Select(e => e.Description));

        private IActionResult VolverConError(string mensaje, string idUsuario)
        {
            TempData.MostrarError(mensaje, "No se guardó");
            return RedirectToAction(nameof(Index), new { idUsuario });
        }

        // Reconstruye el ViewModel completo para volver a mostrar el Index con errores de validación.
        private async Task<IActionResult> RebuildAndReturn(UsuarioFormViewModel model, string? seleccionadoId)
        {
            var roles = _roleManager.Roles
                .Select(r => r.Name!)
                .OrderBy(n => n)
                .ToList();

            var todos = _userManager.Users.ToList();
            var items = new List<UsuarioListItem>();

            foreach (var u in todos)
            {
                var userRoles = await _userManager.GetRolesAsync(u);
                items.Add(new UsuarioListItem
                {
                    Id             = u.Id,
                    NombreUsuario  = u.NombreUsuario,
                    NombreCompleto = u.NombreCompleto,
                    Email          = u.Email ?? "",
                    Rol            = userRoles.FirstOrDefault() ?? "Sin rol",
                    Activo         = !u.LockoutEnd.HasValue || u.LockoutEnd <= DateTimeOffset.UtcNow
                });
            }

            var vm = new UsuarioViewModel
            {
                Usuarios             = items,
                UsuarioActual        = model,
                UsuarioSeleccionadoId = seleccionadoId,
                RolesDisponibles     = roles
            };

            return View("Index", vm);
        }

        #endregion
    }
}
