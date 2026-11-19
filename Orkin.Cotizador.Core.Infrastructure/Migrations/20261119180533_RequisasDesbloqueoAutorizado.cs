using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orkin.Cotizador.Core.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RequisasDesbloqueoAutorizado : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RequisaDesbloqueoToken",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequisaNumero = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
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
                    table.PrimaryKey("PK_RequisaDesbloqueoToken", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RequisaEstado",
                schema: "dbo",
                columns: table => new
                {
                    RequisaNumero = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Desbloqueada = table.Column<bool>(type: "bit", nullable: false),
                    DesbloqueadaUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    DesbloqueadaPor = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequisaEstado", x => x.RequisaNumero);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RequisaDesbloqueoToken_Vigentes",
                schema: "dbo",
                table: "RequisaDesbloqueoToken",
                columns: new[] { "RequisaNumero", "ConsumidoUtc", "ExpiraUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_RequisaDesbloqueoToken_Hash",
                schema: "dbo",
                table: "RequisaDesbloqueoToken",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RequisaDesbloqueoToken",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "RequisaEstado",
                schema: "dbo");
        }
    }
}
