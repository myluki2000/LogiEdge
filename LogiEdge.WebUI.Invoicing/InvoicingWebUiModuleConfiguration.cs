using LogiEdge.WebUI.Shared;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace LogiEdge.WebUI.Invoicing
{
    public class InvoicingWebUiModuleConfiguration : IWebUIModuleConfiguration
    {
        public Assembly Assembly => typeof(InvoicingWebUiModuleConfiguration).Assembly;

        public IReadOnlyList<NavMenuItem> MenuItems { get; } = [];
    }
}
