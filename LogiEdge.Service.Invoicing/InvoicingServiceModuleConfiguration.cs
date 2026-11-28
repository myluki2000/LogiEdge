using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using LogiEdge.Shared;
using Microsoft.AspNetCore.Builder;

namespace LogiEdge.Service.Invoicing
{
    public class InvoicingServiceModuleConfiguration : IServiceModuleConfiguration
    {
        public void RegisterServices(WebApplicationBuilder builder)
        {
            
        }

        public void OnAppBuilt(WebApplication app)
        {
            
        }

        public Assembly Assembly => typeof(InvoicingServiceModuleConfiguration).Assembly;
    }
}
