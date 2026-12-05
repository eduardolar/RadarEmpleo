using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RadarEmpleo.Data.Migraciones
{
    /// <inheritdoc />
    public partial class EnviosPortal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Envios_CandidaturaId_Ocupa",
                table: "Envios");

            migrationBuilder.CreateIndex(
                name: "IX_Envios_CandidaturaId_Ocupa",
                table: "Envios",
                column: "CandidaturaId",
                unique: true,
                filter: "\"Estado\" IN ('Comprobando', 'Rellenando', 'EsperaTuOk', 'Enviando', 'Enviada', 'NecesitaTuAyuda', 'LoTerminasTu', 'SinConfirmar')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Envios_CandidaturaId_Ocupa",
                table: "Envios");

            migrationBuilder.CreateIndex(
                name: "IX_Envios_CandidaturaId_Ocupa",
                table: "Envios",
                column: "CandidaturaId",
                unique: true,
                filter: "\"Estado\" IN ('Rellenando', 'EsperaTuOk', 'Enviando', 'Enviada', 'SinConfirmar')");
        }
    }
}
