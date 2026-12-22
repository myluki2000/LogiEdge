﻿using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiEdge.Service.Invoicing.Migrations
{
    /// <inheritdoc />
    public partial class AddCreditNumberRange : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CreditNumberingPattern",
                table: "InvoiceSettings",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "GS-{yyyy}-####");

            migrationBuilder.AddColumn<long>(
                name: "CreditSequence",
                table: "InvoiceSettings",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "CreditSequenceYear",
                table: "InvoiceSettings",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreditNumberingPattern",
                table: "InvoiceSettings");

            migrationBuilder.DropColumn(
                name: "CreditSequence",
                table: "InvoiceSettings");

            migrationBuilder.DropColumn(
                name: "CreditSequenceYear",
                table: "InvoiceSettings");
        }
    }
}
