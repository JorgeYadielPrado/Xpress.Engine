using System.Collections.Concurrent;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Las carpetas de destino en las que ya se escribió. La primera vez que se entra en una que ya existía se
/// quitan los parciales huérfanos: los que dejó un apagón o un cierre a la fuerza. Cada intento usa un nombre
/// distinto, así que nadie los pisaría nunca. Pieza hoja segura entre hilos.
/// </summary>
internal sealed class PartFolders(PartFiles parts)
{
    private readonly ConcurrentDictionary<string, bool> _seen = new(Paths.Comparer);

    /// <summary>Deja lista la carpeta de <paramref name="destination"/>. Aún no hay nada de este motor escribiéndose en ella.</summary>
    public void Enter(string destination)
    {
        var folder = Path.GetDirectoryName(destination)!;
        if (!_seen.TryAdd(folder, true) || !Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder);
            return;
        }
        try
        {
            foreach (var part in Directory.EnumerateFiles(folder, "*" + Paths.PartExtension))
                if (PartFiles.IsOurs(part) && !InUse(part)) parts.Discard(part);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(e.Message);   // limpiar nunca impide copiar
        }
    }

    /// <summary>Otro motor (otra app) lo está escribiendo ahora: los parciales se abren en exclusiva.</summary>
    private static bool InUse(string part)
    {
        try
        {
            using var only = File.OpenHandle(part, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
