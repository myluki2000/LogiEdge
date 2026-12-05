using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiEdge.Service.Invoicing.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoiceLinePerformanceDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly?>(
                name: "PerformanceDate",
                table: "InvoiceLines",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PerformanceDate",
                table: "InvoiceLines");
        }
    }
}
