using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Explorer;

/// <summary>Lo encontrado en una carpeta y las de dentro.</summary>
/// <param name="IsTruncated">Había más: se paró en el límite.</param>
/// <param name="Unread">Las carpetas en las que no se pudo mirar.</param>
internal sealed record FoundView(IReadOnlyList<EntryView> Entries, bool IsTruncated, int Unread)
{
    public static FoundView Of(Found found) => new(EntryView.Of(found.Entries), found.Truncated, found.Unread);
}
