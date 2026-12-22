using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiEdge.CustomerService.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerVatId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VatId",
                table: "Customers",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VatId",
                table: "Customers");
        }
    }
}
