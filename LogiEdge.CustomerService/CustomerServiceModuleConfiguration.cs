using LogiEdge.CustomerService.Persistence;
using LogiEdge.CustomerService.Services;
using LogiEdge.Shared;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;

namespace LogiEdge.CustomerService
{
    public class CustomerServiceModuleConfiguration : IServiceModuleConfiguration
    {
        public Assembly Assembly => typeof(CustomerServiceModuleConfiguration).Assembly;

        public void OnAppBuilt(WebApplication app)
        {
            using CustomerDbContext dbContext =
                app.Services.GetService<IDbContextFactory<CustomerDbContext>>()!.CreateDbContext();
            dbContext.Database.Migrate();
        }

        public void RegisterServices(WebApplicationBuilder builder)
        {
            builder.Services.AddDbContextFactory<CustomerDbContext>();
            builder.Services.AddSingleton<CustomerManagementService>();
            builder.Services.AddSingleton<CustomerFavoritesService>();
            builder.Services.AddControllers().AddApplicationPart(Assembly);
        }
    }
}
