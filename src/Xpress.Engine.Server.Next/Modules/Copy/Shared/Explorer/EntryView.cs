using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Explorer;

/// <summary>Un fichero o una carpeta, como lo ve la app. Lo que no dice nada no viene.</summary>
/// <param name="Length">En una carpeta, lo que ocupa si ya se conoce todo lo de dentro.</param>
/// <param name="Modified">No viene si aún no está en el disco.</param>
/// <param name="State">Cómo está para el motor, si tiene que ver con él.</param>
/// <param name="Progress">De 0 a 1 mientras se copia.</param>
/// <param name="Pending">En una carpeta, los que faltan por copiar dentro.</param>
/// <param name="Failed">En una carpeta, los que fallaron dentro.</param>
/// <param name="Items">En una carpeta que ya se conoce, cuántas cosas tiene.</param>
/// <param name="IsSkipped">Es de las que se saltan.</param>
/// <param name="Edit">Lo que se ha pedido hacerle y aún no está hecho.</param>
/// <param name="NewName">El nombre que tendrá.</param>
internal sealed record EntryView(
    string Name, string Path, bool IsFolder, long? Length, DateTime? Modified, bool? IsHidden, EntryState? State, double? Progress, int? Pending, int? Failed, int? Items,
    bool? IsSkipped, EntryEdit? Edit, string? NewName)
{
    public static EntryView Of(Entry e) => new(
        e.Name, e.Path, e.IsFolder, e.IsFolder ? e.Size : e.Length, e.LastWriteUtc, If(e.IsHidden), If(e.State), If(e.Progress), If(e.Pending), If(e.Failed), e.Items,
        If(e.IsSkipped), If(e.Edit), e.NewName);

    public static IReadOnlyList<EntryView> Of(IReadOnlyList<Entry> entries) => [.. entries.Select(Of)];

    /// <summary>Con decenas de miles en una carpeta, lo que vale lo de siempre no se manda.</summary>
    private static T? If<T>(T value) where T : struct => EqualityComparer<T>.Default.Equals(value, default) ? null : value;
}
