using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orkin.Cotizador.Core.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class VisitasPendientesConfirmacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VisitaBorrador",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    IdCalendario = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true),
                    Cliente = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    Locacion = table.Column<string>(type: "varchar(5)", unicode: false, maxLength: 5, nullable: true),
                    TipoServicio = table.Column<string>(type: "varchar(4)", unicode: false, maxLength: 4, nullable: true),
                    FechaInicio = table.Column<DateOnly>(type: "date", nullable: true),
                    HoraInicio = table.Column<TimeSpan>(type: "time", nullable: true),
                    FechaFinal = table.Column<DateOnly>(type: "date", nullable: true),
                    HoraFinal = table.Column<TimeSpan>(type: "time", nullable: true),
                    CodigoVehiculo = table.Column<string>(type: "varchar(4)", unicode: false, maxLength: 4, nullable: true),
                    Nota = table.Column<string>(type: "varchar(250)", unicode: false, maxLength: 250, nullable: true),
                    Plantilla = table.Column<long>(type: "bigint", nullable: false),
                    Estado = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    IdVisita = table.Column<long>(type: "bigint", nullable: true),
                    ConfirmadaUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ConfirmadaPor = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VisitaBorrador", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "VisitaBorradorTecnico",
                schema: "dbo",
                columns: table => new
                {
                    VisitaBorradorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Linea = table.Column<int>(type: "int", nullable: false),
                    CodigoTecnico = table.Column<string>(type: "varchar(4)", unicode: false, maxLength: 4, nullable: true),
                    Iniciales = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VisitaBorradorTecnico", x => new { x.VisitaBorradorId, x.Linea });
                    table.ForeignKey(
                        name: "FK_VisitaBorradorTecnico_VisitaBorrador_VisitaBorradorId",
                        column: x => x.VisitaBorradorId,
                        principalSchema: "dbo",
                        principalTable: "VisitaBorrador",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VisitaBorrador_Estado",
                schema: "dbo",
                table: "VisitaBorrador",
                column: "Estado");

            migrationBuilder.CreateIndex(
                name: "IX_VisitaBorrador_IdVisita",
                schema: "dbo",
                table: "VisitaBorrador",
                column: "IdVisita");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VisitaBorradorTecnico",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "VisitaBorrador",
                schema: "dbo");
        }
    }
}
