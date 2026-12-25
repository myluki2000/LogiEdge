using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiEdge.CustomerService.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerPaymentTermsDays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PaymentTermsDays",
                table: "Customers",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PaymentTermsDays",
                table: "Customers");
        }
    }
}
