using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LogiEdge.Service.Invoicing.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BuildingBlockAdjustments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric", nullable: true),
                    Percent = table.Column<decimal>(type: "numeric", nullable: true),
                    Reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    VatRate = table.Column<decimal>(type: "numeric", nullable: true),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BuildingBlockAdjustments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BuildingBlockPositions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Description = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Detail = table.Column<string>(type: "text", nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric", nullable: false),
                    UnitCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    NetUnitPrice = table.Column<decimal>(type: "numeric", nullable: false),
                    VatRate = table.Column<decimal>(type: "numeric", nullable: false),
                    VatCategory = table.Column<int>(type: "integer", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BuildingBlockPositions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Invoices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Number = table.Column<string>(type: "text", nullable: true),
                    IssuedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OrderReference = table.Column<string>(type: "text", nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: true),
                    BuyerName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    BuyerStreet = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    BuyerHouseNumber = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    BuyerZipCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    BuyerCity = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    BuyerCountryCode = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    BuyerVatId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SellerName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    SellerStreet = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    SellerHouseNumber = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SellerZipCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SellerCity = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    SellerCountryCode = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    SellerVatId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SellerTaxNumber = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SellerIban = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: true),
                    SellerBic = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: true),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    PaymentTermsText = table.Column<string>(type: "text", nullable: true),
                    PaymentMeansCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    PrepaidAmount = table.Column<decimal>(type: "numeric", nullable: false),
                    LineTotalAmount = table.Column<decimal>(type: "numeric", nullable: true),
                    AllowanceTotalAmount = table.Column<decimal>(type: "numeric", nullable: true),
                    ChargeTotalAmount = table.Column<decimal>(type: "numeric", nullable: true),
                    TaxBasisTotalAmount = table.Column<decimal>(type: "numeric", nullable: true),
                    TaxTotalAmount = table.Column<decimal>(type: "numeric", nullable: true),
                    GrandTotalAmount = table.Column<decimal>(type: "numeric", nullable: true),
                    DuePayableAmount = table.Column<decimal>(type: "numeric", nullable: true),
                    PdfAttachmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    XmlAttachmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invoices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InvoiceSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SellerName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    SellerStreet = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    SellerHouseNumber = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SellerZipCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SellerCity = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    SellerCountryCode = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    SellerVatId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SellerTaxNumber = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SellerIban = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: true),
                    SellerBic = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    NumberingPattern = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    DefaultPaymentTermsText = table.Column<string>(type: "text", nullable: true),
                    DefaultPaymentMeansCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoiceSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BuildingBlockPositionAdjustments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PositionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric", nullable: true),
                    Percent = table.Column<decimal>(type: "numeric", nullable: true),
                    Reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BuildingBlockPositionAdjustments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BuildingBlockPositionAdjustments_BuildingBlockPositions_Pos~",
                        column: x => x.PositionId,
                        principalTable: "BuildingBlockPositions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InvoiceLines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Description = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Detail = table.Column<string>(type: "text", nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric", nullable: false),
                    UnitCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    NetUnitPrice = table.Column<decimal>(type: "numeric", nullable: false),
                    VatRate = table.Column<decimal>(type: "numeric", nullable: false),
                    VatCategory = table.Column<int>(type: "integer", nullable: false),
                    BuildingBlockPositionId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoiceLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InvoiceLines_Invoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InvoiceAdjustments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    LineId = table.Column<Guid>(type: "uuid", nullable: true),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric", nullable: true),
                    Percent = table.Column<decimal>(type: "numeric", nullable: true),
                    Reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    VatRate = table.Column<decimal>(type: "numeric", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoiceAdjustments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InvoiceAdjustments_InvoiceLines_LineId",
                        column: x => x.LineId,
                        principalTable: "InvoiceLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InvoiceAdjustments_Invoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BuildingBlockAdjustments_CustomerId",
                table: "BuildingBlockAdjustments",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_BuildingBlockPositionAdjustments_PositionId",
                table: "BuildingBlockPositionAdjustments",
                column: "PositionId");

            migrationBuilder.CreateIndex(
                name: "IX_BuildingBlockPositions_CustomerId",
                table: "BuildingBlockPositions",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceAdjustments_InvoiceId_LineId",
                table: "InvoiceAdjustments",
                columns: new[] { "InvoiceId", "LineId" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceAdjustments_LineId",
                table: "InvoiceAdjustments",
                column: "LineId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceLines_InvoiceId_Position",
                table: "InvoiceLines",
                columns: new[] { "InvoiceId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_CustomerId",
                table: "Invoices",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_Number",
                table: "Invoices",
                column: "Number",
                unique: true,
                filter: "\"Number\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_Status",
                table: "Invoices",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BuildingBlockAdjustments");

            migrationBuilder.DropTable(
                name: "BuildingBlockPositionAdjustments");

            migrationBuilder.DropTable(
                name: "InvoiceAdjustments");

            migrationBuilder.DropTable(
                name: "InvoiceSettings");

            migrationBuilder.DropTable(
                name: "BuildingBlockPositions");

            migrationBuilder.DropTable(
                name: "InvoiceLines");

            migrationBuilder.DropTable(
                name: "Invoices");
        }
    }
}
