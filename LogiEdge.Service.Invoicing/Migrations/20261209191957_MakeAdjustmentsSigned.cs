using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiEdge.Service.Invoicing.Migrations
{
    /// <inheritdoc />
    public partial class MakeAdjustmentsSigned : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Convert stored allowances (Type 0) to negative values before dropping the Type
            // column; charges (Type 1) keep their positive values. Sign convention:
            // Calculation/Contracts.cs (positive = charge, negative = allowance).
            foreach (string table in new[] { "InvoiceAdjustments", "BuildingBlockPositionAdjustments", "BuildingBlockAdjustments" })
            {
                migrationBuilder.Sql($"UPDATE \"{table}\" SET \"Amount\" = -\"Amount\" WHERE \"Type\" = 0 AND \"Amount\" IS NOT NULL;");
                migrationBuilder.Sql($"UPDATE \"{table}\" SET \"Percent\" = -\"Percent\" WHERE \"Type\" = 0 AND \"Percent\" IS NOT NULL;");
            }

            migrationBuilder.DropColumn(
                name: "Type",
                table: "InvoiceAdjustments");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "BuildingBlockPositionAdjustments");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "BuildingBlockAdjustments");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Type",
                table: "InvoiceAdjustments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Type",
                table: "BuildingBlockPositionAdjustments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Type",
                table: "BuildingBlockAdjustments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Restore the old representation (positive magnitude + Type): the type is derived
            // from the sign of the stored value, then negative values are flipped back.
            foreach (string table in new[] { "InvoiceAdjustments", "BuildingBlockPositionAdjustments", "BuildingBlockAdjustments" })
            {
                migrationBuilder.Sql($"UPDATE \"{table}\" SET \"Type\" = 1 WHERE \"Amount\" > 0;");
                migrationBuilder.Sql($"UPDATE \"{table}\" SET \"Type\" = 1 WHERE \"Percent\" > 0;");
                migrationBuilder.Sql($"UPDATE \"{table}\" SET \"Amount\" = -\"Amount\" WHERE \"Amount\" < 0;");
                migrationBuilder.Sql($"UPDATE \"{table}\" SET \"Percent\" = -\"Percent\" WHERE \"Percent\" < 0;");
            }
        }
    }
}
