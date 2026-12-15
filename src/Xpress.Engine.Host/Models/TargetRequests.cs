namespace Xpress.Engine.Host.Models;

/// <summary>Cuerpo de las acciones de un destino: cuánto sube la prioridad o qué ruta abrir.</summary>
internal sealed record PriorityRequest(int? Delta, string? Path = null);

/// <summary>Carpeta nueva, renombrar y borrar desde el explorador.</summary>
internal sealed record ExplorerRequest(string? Path, string? Name, string[]? Paths);

/// <summary>Carpetas del explorador que pasan a no indexarse (<c>Skip</c>) o vuelven a indexarse.</summary>
internal sealed record IndexSkipRequest(string[] Paths, bool Skip);

/// <summary>Ficheros de la lista de trabajo de un destino, por su id.</summary>
internal sealed record WorkRequest(long[] Ids);
