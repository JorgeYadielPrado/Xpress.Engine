namespace Xpress.Engine.Server.Modules.Copy.Shared.Computers;

/// <summary>Un fichero o carpeta que otro equipo puede leer de este.</summary>
/// <param name="Name">Su nombre, contando desde lo que se preguntó y con «/»; vacío, eso mismo.</param>
/// <param name="LastWriteUtc">No viene si no se sabe.</param>
internal sealed record GivenEntry(string Name, bool IsFolder, long Length, DateTime? LastWriteUtc, bool IsHidden = false, bool IsLink = false);

/// <param name="Entry">No viene si ya no está.</param>
internal sealed record EntryFound(GivenEntry? Entry);

/// <param name="Entries">Lo que tiene, sin lo de dentro de las suyas. No viene si ya no está.</param>
internal sealed record FolderListed(IReadOnlyList<GivenEntry>? Entries);

/// <param name="Files">Todos los ficheros de dentro, sin lo oculto ni lo del sistema. No viene si la carpeta ya no está.</param>
/// <param name="Unread">Las carpetas de dentro que no se pudieron leer.</param>
internal sealed record FolderWalked(IReadOnlyList<GivenEntry>? Files, IReadOnlyList<UnreadFolder> Unread);

/// <param name="Why">Por qué, para enseñarlo.</param>
internal sealed record UnreadFolder(string Name, string Why);
