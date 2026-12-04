using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RadarEmpleo.Data.Migraciones
{
    /// <inheritdoc />
    public partial class Envios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Envios",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CandidaturaId = table.Column<int>(type: "INTEGER", nullable: false),
                    PreparacionId = table.Column<int>(type: "INTEGER", nullable: false),
                    Canal = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Modo = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Estado = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Destino = table.Column<string>(type: "TEXT", maxLength: 254, nullable: false),
                    Asunto = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Cuerpo = table.Column<string>(type: "TEXT", maxLength: 5000, nullable: false),
                    AdjuntosJson = table.Column<string>(type: "TEXT", nullable: false),
                    HashResumen = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    CuentaRemitente = table.Column<string>(type: "TEXT", maxLength: 254, nullable: false),
                    FechaAlta = table.Column<DateTime>(type: "TEXT", nullable: false),
                    FechaEstado = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ConfirmadoEn = table.Column<DateTime>(type: "TEXT", nullable: true),
                    FechaEnvio = table.Column<DateTime>(type: "TEXT", nullable: true),
                    TextoConfirmacion = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Error = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Envios", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Envios_Candidaturas_CandidaturaId",
                        column: x => x.CandidaturaId,
                        principalTable: "Candidaturas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Envios_Preparaciones_PreparacionId",
                        column: x => x.PreparacionId,
                        principalTable: "Preparaciones",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Envios_CandidaturaId",
                table: "Envios",
                column: "CandidaturaId");

            migrationBuilder.CreateIndex(
                name: "IX_Envios_CandidaturaId_Ocupa",
                table: "Envios",
                column: "CandidaturaId",
                unique: true,
                filter: "\"Estado\" IN ('Rellenando', 'EsperaTuOk', 'Enviando', 'Enviada', 'SinConfirmar')");

            migrationBuilder.CreateIndex(
                name: "IX_Envios_PreparacionId",
                table: "Envios",
                column: "PreparacionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Envios");
        }
    }
}
