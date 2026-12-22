﻿using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogiEdge.Service.Invoicing.Migrations
{
    /// <summary>
    /// The Voided invoice status was removed: cancelling an issued invoice is a correction
    /// (384 full-mirror Storno), so a local "voided" flag without a legal document is dead.
    /// Existing voided invoices become issued (the data-only part; the enum value removal
    /// needs no schema change — Status stays an integer column).
    /// </summary>
    public partial class RemoveVoidedStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // InvoiceStatus.Voided (2) → InvoiceStatus.Issued (1).
            migrationBuilder.Sql(@"UPDATE ""Invoices"" SET ""Status"" = 1 WHERE ""Status"" = 2;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Irreversible: after the up-migration, previously voided invoices are indistinguishable
            // from regular issued ones. Voided no longer exists as a concept.
        }
    }
}
