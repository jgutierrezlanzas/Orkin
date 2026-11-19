using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orkin.Cotizador.Core.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PlantillasAprobacionBloqueo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlantillaDesbloqueoToken",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Plantilla = table.Column<long>(type: "bigint", nullable: false),
                    TokenHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    CreadoUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    ExpiraUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreadoPor = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    ConsumidoUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ConsumidoPor = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    Intentos = table.Column<int>(type: "int", nullable: false),
                    RevocadoUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RevocadoPor = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlantillaDesbloqueoToken", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlantillaEstado",
                schema: "dbo",
                columns: table => new
                {
                    Plantilla = table.Column<long>(type: "bigint", nullable: false),
                    Aprobada = table.Column<bool>(type: "bit", nullable: false),
                    Desbloqueada = table.Column<bool>(type: "bit", nullable: false),
                    AprobadaUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    AprobadaPor = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    DesbloqueadaUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    DesbloqueadaPor = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlantillaEstado", x => x.Plantilla);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlantillaDesbloqueoToken_Vigentes",
                schema: "dbo",
                table: "PlantillaDesbloqueoToken",
                columns: new[] { "Plantilla", "ConsumidoUtc", "ExpiraUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_PlantillaDesbloqueoToken_Hash",
                schema: "dbo",
                table: "PlantillaDesbloqueoToken",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlantillaEstado_Aprobada",
                schema: "dbo",
                table: "PlantillaEstado",
                column: "Aprobada");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlantillaDesbloqueoToken",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "PlantillaEstado",
                schema: "dbo");
        }
    }
}
