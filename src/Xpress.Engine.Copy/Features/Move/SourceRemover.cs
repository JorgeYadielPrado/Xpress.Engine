namespace Xpress.Engine.Copy.Features.Move;

/// <summary>
/// Quitar el origen de algo que se movió. Es lo único del motor que borra un fichero del usuario que no sobra:
/// ante la duda, se queda. Mirar y borrar lo hace cada aparato; aquí se decide.
/// </summary>
internal sealed class SourceRemover(IDevices devices, IRecycleBin? recycleBin, IIoThrottle? throttle)
{
    private static readonly TimeSpan _dateTolerance = TimeSpan.FromSeconds(2);   // FAT guarda la hora de 2 en 2 segundos

    /// <summary>
    /// Todos sus destinos lo tienen completo, y se asegura en ellos. Null si se puede quitar; si no, por qué se queda.
    /// </summary>
    public ReasonCode? Check(MovedSource source)
    {
        if (devices.At(source.Path).Files.Look(source.Path) is not { } now)
        {
            return ReasonCode.SourceMissing;
        }

        if (!IsUntouched(source, now))
        {
            return ReasonCode.SourceChangedBeforeRemoval;
        }

        foreach (var destination in source.Destinations)
        {
            var target = devices.At(destination).Files;
            if (target.Look(destination) is not { } there || !there.CanBe(new Stamp(source.Length, source.LastWriteUtc), _dateTolerance))
            {
                return ReasonCode.MoveIncomplete;
            }
            // El «destino» es el propio origen visto por otro camino: quitarlo sería perder el único. Lo dice el destino, que es quien sabe si es una
            // carpeta de este equipo.
            if (target.IsAlso(destination, source.Path))
            {
                return ReasonCode.MoveIncomplete;
            }
        }
        // Los pequeños no se aseguran al copiarlos: un apagón tras quitar el origen lo dejaría sin copia.
        foreach (var destination in source.Destinations)
        {
            throttle?.BeforeSecure(destination);
            devices.At(destination).Files.Secure(destination);
        }
        return null;
    }

    private static bool IsUntouched(MovedSource source, FileSeen? now) => now is { } seen && seen.Length == source.Length && seen.LastWriteUtc == source.LastWriteUtc;

    /// <summary>Lo quita, y las carpetas que deje vacías. Si se queda, por qué y el mensaje del sistema.</summary>
    public (ReasonCode? Keep, string? Detail) Remove(MovedSource source, bool recycle, bool emptyFolders)
    {
        var device = devices.At(source.Path);
        // Lo último antes de quitarlo: que siga siendo el que se comprobó.
        if (!IsUntouched(source, device.Files.Look(source.Path)))
        {
            return (ReasonCode.SourceChangedBeforeRemoval, null);
        }

        if (Quit(source.Path, recycle, () => device.Tree?.DeleteFile(source.Path) == true) is { } error)
        {
            return (ReasonCode.RemoveFailed, error);
        }

        if (emptyFolders)
        {
            RemoveEmptyFolders(source, recycle, device);
        }

        return (null, null);
    }

    /// <summary>Null si se pudo; si no, el mensaje del error.</summary>
    private string? Quit(string path, bool recycle, Func<bool> delete)
    {
        try
        {
            if (recycle)
            {
                recycleBin!.Recycle(path);
            }
            else if (!delete())
            {
                return path;
            }

            return null;
        }
        catch (Exception e) when (recycle || e is IOException or UnauthorizedAccessException)
        {
            return e.Message;   // la papelera es del cliente: cualquier error suyo deja el origen donde estaba
        }
    }

    /// <summary>De abajo arriba hasta la carpeta tirada, incluida. Nunca una con algo dentro ni la raíz de un volumen.</summary>
    private void RemoveEmptyFolders(MovedSource source, bool recycle, IDevice device)
    {
        if (source.Drop is not { } drop || device.Tree is not { } tree)
        {
            return;   // se tiró un fichero suelto: su carpeta no es nuestra
        }

        var top = Path.TrimEndingDirectorySeparator(drop);
        for (var folder = Path.GetDirectoryName(source.Path);
             folder is not null && (Paths.Comparer.Equals(folder, top) || Paths.IsUnder(top, folder));
             folder = Path.GetDirectoryName(folder))
        {
            if (Path.GetDirectoryName(folder) is null || Paths.Comparer.Equals(folder, Path.TrimEndingDirectorySeparator(source.Volume)))
            {
                return;
            }

            if (!tree.IsEmpty(folder) || Quit(folder, recycle, () => tree.DeleteIfEmpty(folder)) is not null)
            {
                return;
            }
        }
    }
}
