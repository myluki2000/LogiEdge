namespace LogiEdge.WebUI.Shared.Components;

/// <summary>One selectable column of a table, as shown in <see cref="ColumnSelectionModal"/>.</summary>
/// <param name="Id">Stable column id persisted by the consumer.</param>
/// <param name="Label">Display label shown next to the checkbox.</param>
public sealed record ColumnSelectionItem(string Id, string Label);
