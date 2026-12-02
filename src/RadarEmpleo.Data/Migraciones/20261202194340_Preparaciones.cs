using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RadarEmpleo.Data.Migraciones
{
    /// <inheritdoc />
    public partial class Preparaciones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Preparaciones",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CandidaturaId = table.Column<int>(type: "INTEGER", nullable: false),
                    Estado = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Paso = table.Column<int>(type: "INTEGER", nullable: false),
                    Vuelta = table.Column<int>(type: "INTEGER", nullable: false),
                    CorreccionesExtra = table.Column<int>(type: "INTEGER", nullable: false),
                    CvPartidaRuta = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Stack = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    ConCarta = table.Column<bool>(type: "INTEGER", nullable: false),
                    CanalPrevisto = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    DestinoCorreo = table.Column<string>(type: "TEXT", maxLength: 254, nullable: true),
                    CarpetaSemana = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Veredicto = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    InformeRevisorJson = table.Column<string>(type: "TEXT", nullable: true),
                    FallosDeReglas = table.Column<bool>(type: "INTEGER", nullable: false),
                    CambiosJson = table.Column<string>(type: "TEXT", nullable: true),
                    PuentesJson = table.Column<string>(type: "TEXT", nullable: true),
                    DudasJson = table.Column<string>(type: "TEXT", nullable: true),
                    AceptadaPorEduardo = table.Column<bool>(type: "INTEGER", nullable: false),
                    CosteUsd = table.Column<decimal>(type: "TEXT", nullable: false),
                    FechaAlta = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Inicio = table.Column<DateTime>(type: "TEXT", nullable: true),
                    FechaEstado = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Fin = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Error = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    EstadoAlFallar = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Preparaciones", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Preparaciones_Candidaturas_CandidaturaId",
                        column: x => x.CandidaturaId,
                        principalTable: "Candidaturas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EjecucionesAgente_PreparacionId",
                table: "EjecucionesAgente",
                column: "PreparacionId");

            migrationBuilder.CreateIndex(
                name: "IX_Preparaciones_CandidaturaId",
                table: "Preparaciones",
                column: "CandidaturaId");

            migrationBuilder.CreateIndex(
                name: "IX_Preparaciones_CandidaturaId_Activa",
                table: "Preparaciones",
                column: "CandidaturaId",
                unique: true,
                filter: "\"Estado\" IN ('EnCola', 'Redactando', 'Revisando', 'Corrigiendo')");

            // Hasta ahora no había preparaciones: un PreparacionId con valor no apuntaría a nada y haría fallar la
            // clave foránea al guardar esa fila. Nadie lo rellenaba todavía, así que no se pierde nada. Las claves
            // foráneas reconstruyen Documentos y EjecucionesAgente (SQLite): EF copia todas las filas tal cual.
            migrationBuilder.Sql("""UPDATE "Documentos" SET "PreparacionId" = NULL WHERE "PreparacionId" IS NOT NULL;""");
            migrationBuilder.Sql("""UPDATE "EjecucionesAgente" SET "PreparacionId" = NULL WHERE "PreparacionId" IS NOT NULL;""");

            migrationBuilder.AddForeignKey(
                name: "FK_Documentos_Preparaciones_PreparacionId",
                table: "Documentos",
                column: "PreparacionId",
                principalTable: "Preparaciones",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_EjecucionesAgente_Preparaciones_PreparacionId",
                table: "EjecucionesAgente",
                column: "PreparacionId",
                principalTable: "Preparaciones",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Documentos_Preparaciones_PreparacionId",
                table: "Documentos");

            migrationBuilder.DropForeignKey(
                name: "FK_EjecucionesAgente_Preparaciones_PreparacionId",
                table: "EjecucionesAgente");

            migrationBuilder.DropTable(
                name: "Preparaciones");

            migrationBuilder.DropIndex(
                name: "IX_EjecucionesAgente_PreparacionId",
                table: "EjecucionesAgente");
        }
    }
}
