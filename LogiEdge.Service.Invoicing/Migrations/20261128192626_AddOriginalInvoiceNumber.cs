using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiEdge.Service.Invoicing.Migrations
{
    /// <inheritdoc />
    public partial class AddOriginalInvoiceNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OriginalInvoiceNumber",
                table: "Invoices",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OriginalInvoiceNumber",
                table: "Invoices");
        }
    }
}
