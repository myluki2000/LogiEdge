using LogiEdge.CustomerService.Data;
using LogiEdge.CustomerService.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace LogiEdge.CustomerService.Services
{
    /// <summary>
    /// Per-user customer favorites for the customer picker dropdown. The caller (UI layer) resolves and
    /// passes the user id — services never touch the AuthenticationStateProvider (ItemsTableViewService pattern).
    /// </summary>
    public class CustomerFavoritesService(IDbContextFactory<CustomerDbContext> dbContextFactory)
    {
        /// <summary>Returns the ids of all customers the given user has favorited.</summary>
        public async Task<HashSet<Guid>> GetFavoriteCustomerIdsAsync(Guid userId)
        {
            await using CustomerDbContext dbContext = await dbContextFactory.CreateDbContextAsync();
            return await dbContext.CustomerFavorites
                .Where(f => f.UserId == userId)
                .Select(f => f.CustomerId)
                .ToHashSetAsync();
        }

        /// <summary>
        /// Toggles the favorite state of a customer for a user: inserts the favorite if absent (returns true),
        /// removes it if present (returns false). Toggling twice leaves no duplicate rows — the unique
        /// (UserId, CustomerId) index makes a concurrent insert fail softly instead of duplicating.
        /// Throws <see cref="KeyNotFoundException"/> if the customer does not exist.
        /// </summary>
        public async Task<bool> ToggleFavoriteAsync(Guid userId, Guid customerId)
        {
            await using CustomerDbContext dbContext = await dbContextFactory.CreateDbContextAsync();
            if (!await dbContext.Customers.AnyAsync(c => c.Id == customerId))
            {
                throw new KeyNotFoundException($"Customer {customerId} does not exist.");
            }

            CustomerFavorite? existing = await dbContext.CustomerFavorites
                .FirstOrDefaultAsync(f => f.UserId == userId && f.CustomerId == customerId);
            if (existing != null)
            {
                dbContext.CustomerFavorites.Remove(existing);
                await dbContext.SaveChangesAsync();
                return false;
            }

            dbContext.CustomerFavorites.Add(new CustomerFavorite()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                CustomerId = customerId,
                CreatedAtUtc = DateTime.UtcNow,
            });

            try
            {
                await dbContext.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // A concurrent toggle already inserted the same (UserId, CustomerId) row — the desired
                // "favorited" state is in place, so treat the unique-index rejection as success.
                return true;
            }

            return true;
        }
    }
}
