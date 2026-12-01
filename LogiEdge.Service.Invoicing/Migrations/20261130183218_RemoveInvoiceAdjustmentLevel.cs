using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiEdge.Service.Invoicing.Migrations
{
    /// <inheritdoc />
    public partial class RemoveInvoiceAdjustmentLevel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Level",
                table: "InvoiceAdjustments");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Level",
                table: "InvoiceAdjustments",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }
    }
}
