using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RadarEmpleo.Data.Migraciones
{
    /// <inheritdoc />
    public partial class SuscripcionesAviso : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SuscripcionesAviso",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    DispositivoMovilId = table.Column<int>(type: "INTEGER", nullable: false),
                    Endpoint = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    P256dh = table.Column<string>(type: "TEXT", maxLength: 87, nullable: false),
                    Auth = table.Column<string>(type: "TEXT", maxLength: 22, nullable: false),
                    FechaAlta = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UltimoResumen = table.Column<DateOnly>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SuscripcionesAviso", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SuscripcionesAviso_DispositivosMovil_DispositivoMovilId",
                        column: x => x.DispositivoMovilId,
                        principalTable: "DispositivosMovil",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SuscripcionesAviso_DispositivoMovilId",
                table: "SuscripcionesAviso",
                column: "DispositivoMovilId",
                unique: true);

            // Al desvincular un móvil (se le pone FechaRevocado, no se borra) su suscripción se va con él, venga de donde venga
            // el cambio: «Desvincular», «Desvincular este móvil» o un canje que da de baja el vínculo anterior.
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_DispositivosMovil_Desvincular_BorraAvisos"
                AFTER UPDATE OF "FechaRevocado" ON "DispositivosMovil"
                WHEN NEW."FechaRevocado" IS NOT NULL
                BEGIN
                    DELETE FROM "SuscripcionesAviso" WHERE "DispositivoMovilId" = NEW."Id";
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP TRIGGER IF EXISTS "TR_DispositivosMovil_Desvincular_BorraAvisos";""");

            migrationBuilder.DropTable(
                name: "SuscripcionesAviso");
        }
    }
}
