using Microsoft.EntityFrameworkCore;
using SCA_MVC.Data;
using SCA_MVC.Helpers;
using SCA_MVC.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SCA_MVC.Services
{
    public class ServicioNegocio : IServicioNegocio
    {
        private readonly ApplicationDbContext _context;
        private readonly TimeProvider _reloj;

        public ServicioNegocio(ApplicationDbContext context, TimeProvider reloj)
        {
            _context = context;
            _reloj = reloj;
        }

        public Task<Servicio?> ObtenerActivoAsync(int idLugar)
        {
            return _context.Servicios.AsNoTracking().Include(s => s.Lugar)
                .FirstOrDefaultAsync(s => s.IdLugar == idLugar && s.DuracionMinutos == null);
        }

        public Task<Servicio?> ObtenerActivoGlobalAsync()
        {
            return _context.Servicios.AsNoTracking().Include(s => s.Lugar)
                .FirstOrDefaultAsync(s => s.DuracionMinutos == null);
        }

        public async Task<int> CrearServicioAsync(int idLugar, int? proyeccion, int invitados = 0)
        {
            var servicio = new Servicio
            {
                IdLugar = idLugar,
                Proyeccion = proyeccion,
                TotalInvitados = invitados,
                Fecha = _reloj.Hoy(),
                // el inicio es un instante, no una hora de reloj: va en UTC y la pantalla
                // lo convierte (ver el cronómetro de Servicio/Index)
                HoraInicio = _reloj.GetUtcNow().UtcDateTime
            };

            _context.Servicios.Add(servicio);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Si dos "Iniciar" llegan juntos, los dos pasan el chequeo de la pantalla y el
                // índice IX_Servicio_UnSoloActivo rechaza al segundo. Si no hay uno activo, el
                // problema fue otro y tiene que seguir saliendo como error.
                _context.Entry(servicio).State = EntityState.Detached;
                if (await _context.Servicios.AnyAsync(s => s.DuracionMinutos == null))
                    throw new ServicioYaActivoException();

                throw;
            }
            return servicio.IdServicio;
        }

        // false si no hay nada que finalizar: el servicio no existe o ya estaba cerrado. Una
        // pantalla que quedó abierta no puede pisar los datos de un servicio terminado.
        public async Task<bool> FinalizarServicioAsync(int idServicio, int totalComensales, int totalInvitados, int? duracionMinutos)
        {
            var servicio = await _context.Servicios.FindAsync(idServicio);
            if (servicio == null || servicio.DuracionMinutos != null)
                return false;

            servicio.TotalComensales = totalComensales;
            servicio.TotalInvitados = totalInvitados;
            servicio.DuracionMinutos = duracionMinutos;
            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<int> FinalizarPendientesAsync()
        {
            var hoy = _reloj.Hoy();
            var pendientes = await _context.Servicios
                .Where(s => s.DuracionMinutos == null && s.Fecha.Date < hoy)
                .ToListAsync();

            if (pendientes.Any())
            {
                foreach(var s in pendientes)
                {
                    s.DuracionMinutos = 120; // Default a 2 horas
                    s.TotalComensales = await _context.Registros.CountAsync(r => r.IdServicio == s.IdServicio);
                }
                await _context.SaveChangesAsync();
                return pendientes.Count;
            }
            return 0;
        }
    }
}