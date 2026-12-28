namespace Xpress.Engine.Index.Places;

/// <summary>Dónde está ahora una carpeta de un disco que se quita y se pone. Un disco colgado no contesta: para el índice, no está.</summary>
internal sealed class VolumeFinder
{
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(5);

    private Task<Spot?>? _asking;

    /// <param name="Path">La carpeta.</param>
    /// <param name="Mount">Donde está montado su disco: lo pesado va por turnos en cada uno.</param>
    public sealed record Spot(string Path, string Mount, VolumeMark? Mark);

    /// <summary>Dónde está; null si no está conectada.</summary>
    /// <param name="mark">El disco en el que se conoció. Otro en el mismo sitio no es el suyo.</param>
    /// <param name="wasThere">Estaba ahí hace un momento: si solo cambia su nombre, es que se lo han cambiado.</param>
    public async Task<Spot?> FindAsync(string path, VolumeMark? mark, bool wasThere, CancellationToken cancel)
    {
        // Mientras el disco no conteste no se le pregunta otra vez: cada pregunta dejaría otro hilo esperando.
        if (_asking is not { IsCompleted: false })
        {
            _asking = Task.Run(() => Find(path, mark, wasThere), CancellationToken.None);
        }

        try
        {
            return await _asking.WaitAsync(_patience, cancel).ConfigureAwait(false);
        }
        catch (TimeoutException) { return null; }
    }

    private static Spot? Find(string path, VolumeMark? mark, bool wasThere)
    {
        var drives = DriveInfo.GetDrives();
        var home = DriveOf(path, drives);
        if (home is null && Directory.Exists(path))
        {
            return new Spot(path, path, null);
        }

        if (home is not null && Directory.Exists(path) && VolumeMark.Of(home) is var now && (mark is null || now == mark || wasThere && now == mark with { Label = now?.Label ?? "" }))
        {
            return new Spot(path, home.Name, now);
        }

        if (mark is null)
        {
            return null;
        }
        // El mismo disco puede haber vuelto con otra letra o en otra carpeta. En Windows, la letra de antes puede no existir ya.
        var root = home?.Name ?? Path.GetPathRoot(path)!;
        foreach (var drive in drives)
        {
            if (VolumeMark.Of(drive) != mark)
            {
                continue;
            }

            var moved = Path.Combine(drive.Name, Path.GetRelativePath(root, path));
            if (Directory.Exists(moved))
            {
                return new Spot(Path.TrimEndingDirectorySeparator(Path.GetFullPath(moved)), drive.Name, mark);
            }
        }
        return null;
    }

    /// <summary>El disco de una ruta: el que esté montado más adentro.</summary>
    private static DriveInfo? DriveOf(string path, DriveInfo[] drives) =>
        drives.Where(d => Folders.IsInside(path, d.Name)).MaxBy(d => d.Name.Length);
}
