using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SCA_MVC.Models;

namespace SCA_MVC.Data.Configurations
{
    public class ServicioConfiguration : IEntityTypeConfiguration<Servicio>
    {
        public void Configure(EntityTypeBuilder<Servicio> builder)
        {
            // Relación: Servicio → Registros (1:N)
            builder.HasMany(s => s.Registros)
                .WithOne(r => r.Servicio)
                .HasForeignKey(r => r.IdServicio)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_Registros_Servicio");

            // Valores por defecto: totales arrancan en 0
            builder.Property(s => s.TotalComensales)
                .HasDefaultValue(0);

            builder.Property(s => s.TotalInvitados)
                .HasDefaultValue(0);

            // Un solo servicio activo a la vez (activo = todavía sin duración). Para SQL Server
            // todos los null son iguales en un índice único, así que el filtro deja entrar uno solo.
            // La pantalla ya lo revisa antes; esto cubre a dos pedidos que llegan juntos.
            builder.HasIndex(s => s.DuracionMinutos)
                .IsUnique()
                .HasFilter("[DuracionMinutos] IS NULL")
                .HasDatabaseName("IX_Servicio_UnSoloActivo");
        }
    }
}
