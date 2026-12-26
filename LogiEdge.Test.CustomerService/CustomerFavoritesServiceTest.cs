using LogiEdge.CustomerService.Data;
using LogiEdge.CustomerService.Dto;
using LogiEdge.CustomerService.Persistence;
using LogiEdge.CustomerService.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LogiEdge.Test.CustomerService
{
    public class CustomerFavoritesServiceTest(DatabaseFixture dbFixture) : IClassFixture<DatabaseFixture>
    {
        private readonly CustomerManagementService _customerService = new(dbFixture.CustomerDbContextFactory);
        private readonly CustomerFavoritesService _service = new(dbFixture.CustomerDbContextFactory);

        [Fact]
        public async Task ToggleFavoriteAsync_AddsThenRemoves()
        {
            CustomerDto customer = await _customerService.CreateCustomer("Fav Toggle Co.", "FavToggle", "FTOG");
            Guid userId = Guid.NewGuid();

            bool added = await _service.ToggleFavoriteAsync(userId, customer.Id);
            Assert.True(added);
            Assert.Contains(customer.Id, await _service.GetFavoriteCustomerIdsAsync(userId));

            // persisted to the database, not just returned
            using CustomerDbContext ctx = dbFixture.CustomerDbContextFactory.CreateDbContext();
            CustomerFavorite row = Assert.Single(ctx.CustomerFavorites, f => f.UserId == userId && f.CustomerId == customer.Id);
            Assert.NotEqual(default, row.CreatedAtUtc);

            bool removed = await _service.ToggleFavoriteAsync(userId, customer.Id);
            Assert.False(removed);
            Assert.DoesNotContain(customer.Id, await _service.GetFavoriteCustomerIdsAsync(userId));

            using CustomerDbContext ctxAfterRemoval = dbFixture.CustomerDbContextFactory.CreateDbContext();
            Assert.Empty(ctxAfterRemoval.CustomerFavorites.Where(f => f.UserId == userId && f.CustomerId == customer.Id));
        }

        [Fact]
        public async Task GetFavoriteCustomerIdsAsync_ReturnsOnlyTheUsersFavorites()
        {
            CustomerDto customerA = await _customerService.CreateCustomer("Fav UserA Co.", "FavUserA", "FUZA");
            CustomerDto customerB = await _customerService.CreateCustomer("Fav UserB Co.", "FavUserB", "FUZB");
            Guid userOne = Guid.NewGuid();
            Guid userTwo = Guid.NewGuid();

            Assert.True(await _service.ToggleFavoriteAsync(userOne, customerA.Id));
            Assert.True(await _service.ToggleFavoriteAsync(userTwo, customerB.Id));

            HashSet<Guid> favoritesOfUserOne = await _service.GetFavoriteCustomerIdsAsync(userOne);
            Assert.Equal(new[] { customerA.Id }, favoritesOfUserOne);

            HashSet<Guid> favoritesOfUserTwo = await _service.GetFavoriteCustomerIdsAsync(userTwo);
            Assert.Equal(new[] { customerB.Id }, favoritesOfUserTwo);

            // a user without favorites gets an empty set, not someone else's favorites
            Assert.Empty(await _service.GetFavoriteCustomerIdsAsync(Guid.NewGuid()));
        }

        [Fact]
        public async Task DuplicateFavorite_IsPreventedByTheUniqueIndex()
        {
            CustomerDto customer = await _customerService.CreateCustomer("Fav Dup Co.", "FavDup", "FDUP");
            Guid userId = Guid.NewGuid();

            // toggling twice through the service is idempotent: add, then remove — never two rows
            Assert.True(await _service.ToggleFavoriteAsync(userId, customer.Id));
            Assert.False(await _service.ToggleFavoriteAsync(userId, customer.Id));
            Assert.True(await _service.ToggleFavoriteAsync(userId, customer.Id));

            // bypass the service so the DB unique index on (UserId, CustomerId) is what rejects the insert
            using CustomerDbContext ctx = dbFixture.CustomerDbContextFactory.CreateDbContext();
            ctx.CustomerFavorites.Add(new CustomerFavorite
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                CustomerId = customer.Id,
                CreatedAtUtc = DateTime.UtcNow,
            });

            DbUpdateException ex = await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
            PostgresException pgEx = Assert.IsType<PostgresException>(ex.InnerException);
            Assert.Equal("23505", pgEx.SqlState); // unique_violation
        }

        [Fact]
        public async Task ToggleFavoriteAsync_UnknownCustomer_Throws()
        {
            await Assert.ThrowsAsync<KeyNotFoundException>(
                () => _service.ToggleFavoriteAsync(Guid.NewGuid(), Guid.NewGuid()));
        }
    }
}
