using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SCA_MVC.Migrations
{
    /// <inheritdoc />
    public partial class UnSoloServicioActivo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Servicio_Fecha",
                table: "Servicios");

            // Si una base ya tiene más de un servicio sin cerrar, el índice no se puede crear:
            // se cierran todos menos el último, con los comensales contados desde sus registros
            migrationBuilder.Sql(@"
                UPDATE Servicios
                SET DuracionMinutos = 120,
                    TotalComensales = (SELECT COUNT(*) FROM Registros r WHERE r.IdServicio = Servicios.IdServicio)
                WHERE DuracionMinutos IS NULL
                  AND IdServicio <> (SELECT MAX(IdServicio) FROM Servicios WHERE DuracionMinutos IS NULL);");

            migrationBuilder.CreateIndex(
                name: "IX_Servicio_UnSoloActivo",
                table: "Servicios",
                column: "DuracionMinutos",
                unique: true,
                filter: "[DuracionMinutos] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Servicio_UnSoloActivo",
                table: "Servicios");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Servicio_Fecha",
                table: "Servicios",
                sql: "[Fecha] <= '2030-01-01'");
        }
    }
}
