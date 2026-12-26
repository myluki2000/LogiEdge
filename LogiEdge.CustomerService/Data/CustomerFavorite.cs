using System;
using System.ComponentModel.DataAnnotations;

namespace LogiEdge.CustomerService.Data
{
    /// <summary>
    /// Per-user favorite marker for the customer picker dropdown.
    /// UserId has no foreign key because Identity lives in a separate database (same convention as
    /// ItemsTableView in LogiEdge.WarehouseService); CustomerId is a plain column with a unique
    /// (UserId, CustomerId) index configured in CustomerDbContext — no navigation to Customer.
    /// </summary>
    public class CustomerFavorite
    {
        /// <summary>Primary key.</summary>
        [Key] public Guid Id { get; set; }

        /// <summary>The user this favorite belongs to; no FK (Identity lives in a separate database).</summary>
        public Guid UserId { get; set; }

        /// <summary>The favorited customer; plain column without FK, guarded by the unique (UserId, CustomerId) index.</summary>
        public Guid CustomerId { get; set; }

        /// <summary>UTC timestamp of when the customer was favorited.</summary>
        public DateTime CreatedAtUtc { get; set; }
    }
}
