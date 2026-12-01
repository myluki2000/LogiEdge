using System.Reflection;
using LogiEdge.WebUI.Shared;

namespace LogiEdge.WebUI.Invoicing
{
    public class InvoicingWebUiModuleConfiguration : IWebUIModuleConfiguration
    {
        public Assembly Assembly => typeof(InvoicingWebUiModuleConfiguration).Assembly;

        public IReadOnlyList<NavMenuItem> MenuItems { get; } =
        [
            new NavMenuItem
            {
                Label = "Invoices",
                Href = RouteTo<Pages.Invoices.IndexPage>(),
                Icon = "receipt_long",
                Order = 350,
            },
            new NavMenuItem
            {
                Label = "Invoice building blocks",
                Href = RouteTo<Pages.BuildingBlocksPage>(),
                Icon = "construction",
                Order = 360,
            },
        ];
    }
}
