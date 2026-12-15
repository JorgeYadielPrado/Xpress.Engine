using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy;

/// <summary>
/// Mover: el origen de cada fichero se quita cuando todos sus destinos lo tienen completo y nadie
/// más lo va a leer (<see cref="MoveLedger"/>). Se decide bajo el candado; se comprueba en cada destino
/// (por su driver: carpeta, teléfono o PC remoto) y se quita fuera, en segundo plano.
/// </summary>
public sealed partial class CopyEngine
{
    /// <summary>Valida las opciones de mover al llamar a <c>Copy</c>: lo imposible falla ya, con un error claro.</summary>
    private void ValidateMove(CopyOptions options)
    {
        if (options.Move is not { } move) return;
        if (move.Removal == SourceRemoval.Recycle && _recycleBin is null)
            throw Texts.Error(m => new ArgumentException(m, nameof(options)), MessageCode.MoveNeedsRecycleBin);
    }

    /// <summary>Apunta un destino de un fichero que se mueve. Bajo <see cref="Sync"/>.</summary>
    private void NoteMoveLeg(CopyJob job, SourceFile file, Transfer t, string relative, Transfer? waitFor, HashSet<MoveEntry> touched)
    {
        var entry = _moves.EntryFor(file, job, job.Options.Move!);
        job.MoveSources.Add(file.FullPath);
        _moves.AddLeg(entry, t.Target.SessionId, t.Target, t.Target.Root, relative, t, waitFor: waitFor);
        touched.Add(entry);
    }

    /// <summary>
    /// <paramref name="t"/> terminó, o dejó de leer su origen: lo que se mueve y dependía de ella se
    /// vuelve a mirar. Bajo <see cref="Sync"/>.
    /// </summary>
    private void Finished(Transfer t)
    {
        _state.Release(t);
        foreach (var entry in _moves.Affected(t)) EvaluateMove(entry);
    }

    /// <summary>Decide qué se hace con un origen que se mueve. Bajo <see cref="Sync"/>.</summary>
    private void EvaluateMove(MoveEntry entry)
    {
        switch (_moves.Decide(entry))
        {
            case MoveDecision.Keep keep:
                KeepSource(entry, Texts.Reason(keep.Code));
                break;
            case MoveDecision.Remove remove:
                entry.Closed = true;
                entry.Job.Removing++;   // el trabajo no termina hasta saber si se quitó
                _background.Track(RemoveSourceAsync(entry, remove.Legs));
                break;
        }
    }

    /// <summary>El origen se queda. Bajo <see cref="Sync"/>.</summary>
    private void KeepSource(MoveEntry entry, Reason why)
    {
        _moves.Kept(entry);
        _hub.Publish(new SourceKept(entry.Job.Id, entry.Source, why.Code, why.Text));
    }

    /// <summary>
    /// Comprueba que el origen no cambió y que cada destino lo tiene completo (su nombre final, su
    /// tamaño y su fecha), y lo quita. Ante cualquier duda, se queda. Nunca lanza.
    /// </summary>
    private async Task RemoveSourceAsync(MoveEntry entry, IReadOnlyList<MoveLeg> legs)
    {
        await Task.Yield();
        var recycle = entry.Options.Removal == SourceRemoval.Recycle;
        var keep = await CheckAsync(entry, legs).ConfigureAwait(false);
        // Antes de quitar el origen, cada carpeta de destino se asegura en el disco: los pequeños copiados
        // enteros no se aseguran uno a uno, y un apagón justo después dejaría sin origen y sin copia. Los
        // demás drivers ya lo aseguran al sellar cada fichero (nunca copian pequeños sin asegurar).
        keep ??= await SecureAsync([.. legs.Where(l => l.Folder).Select(l => l.Destination)]).ConfigureAwait(false);
        if (keep is null)
        {
            // Justo antes de quitarlo: que nadie haya empezado a leerlo mientras se comprobaba el disco.
            lock (Sync)
            {
                entry.Closed = false;
                if (_moves.Decide(entry) is not MoveDecision.Remove)
                {
                    entry.Job.Removing--;
                    EvaluateMove(entry);   // espera (se mirará otra vez) o se queda
                    entry.Job.TryFinish(_hub);
                    return;
                }
                entry.Closed = true;
            }
            keep = Remove(entry.Source, recycle);
            if (keep is null && entry.Options.RemoveEmptyFolders) RemoveEmptyFolders(entry, recycle);
        }

        lock (Sync)
        {
            entry.Job.Removing--;
            if (keep is { } why) KeepSource(entry, why);
            else
            {
                _moves.Removed(entry);
                entry.Job.SourcesRemoved++;
                _hub.Publish(new SourceRemoved(entry.Job.Id, entry.Source, recycle));
            }
            entry.Job.TryFinish(_hub);
        }
    }

    /// <summary>Null si se puede quitar; si no, por qué se queda. E/S fuera del candado y con plazo.</summary>
    private async Task<Reason?> CheckAsync(MoveEntry entry, IReadOnlyList<MoveLeg> legs)
    {
        try
        {
            var info = new FileInfo(entry.Source);
            if (!info.Exists) return Texts.Reason(ReasonCode.SourceMissing);
            var fresh = new SourceFile(info.FullName, info.Length, info.LastWriteTimeUtc, entry.Read.VolumeRoot, entry.Read.DropFolder);
            if (fresh.Length != entry.Read.Length || (fresh.LastWriteUtc - entry.Read.LastWriteUtc).Duration() > TimeSpan.FromSeconds(2))
                return Texts.Reason(ReasonCode.SourceChangedBeforeRemoval);
            foreach (var leg in legs)
            {
                if (leg.Folder)
                {
                    if (!IsComplete(fresh, leg.Destination)) return Texts.Reason(ReasonCode.MoveIncomplete);
                    continue;
                }
                // Un teléfono o un PC remoto: se le pregunta a su driver, que puede colgarse.
                var driver = leg.Target!.Driver;
                var stat = await Guard.RunAsync(Task.Run(() => driver.Stat([PartFiles.Normalize(leg.Relative)])), Guard.Limit).ConfigureAwait(false);
                // Sin la fecha del origen (un teléfono pone la suya), basta el tamaño: ya se entregó y
                // verificó en esta sesión; aquí solo se mira que sigue allí entero.
                var complete = stat is [{ } found] && (driver.Capabilities.SetsDate
                    ? Planner.IsIdentical(fresh, found, TimeSpan.FromSeconds(2))
                    : found.Length == fresh.Length);
                if (!complete) return Texts.Reason(ReasonCode.MoveIncomplete);
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or TimeoutException)
        {
            return Texts.Reason(ReasonCode.MoveIncomplete);
        }
    }

    /// <summary>
    /// Asegura en el disco cada destino y su carpeta (el renombrado), con plazo: un disco colgado no
    /// deja el trabajo esperando. Null si se pudo; si no, el origen se queda. Fuera del candado. Nunca lanza.
    /// </summary>
    private async Task<Reason?> SecureAsync(IReadOnlyList<string> destinations)
    {
        long bytes = 0;
        foreach (var d in destinations)
        {
            try { bytes += new FileInfo(d).Length; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Texts.Reason(ReasonCode.MoveIncomplete); }
        }
        try
        {
            await Guard.RunAsync(Task.Run(() =>
            {
                foreach (var destination in destinations)
                {
                    Io.OnSecure(destination);
                    Internal.Sync.FlushFile(destination);
                }
                foreach (var folder in destinations.Select(Path.GetDirectoryName).OfType<string>().Distinct(Planner.PathComparer))
                    Internal.Sync.FlushFolder(folder);
            }), Guard.LimitForFlush(bytes)).ConfigureAwait(false);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Texts.Reason(ReasonCode.MoveIncomplete);
        }
    }

    /// <summary>Quita un fichero o una carpeta vacía. Null si se pudo; si no, por qué.</summary>
    private Reason? Remove(string path, bool recycle)
    {
        try
        {
            if (recycle) _recycleBin!.Recycle(path);
            else if (Directory.Exists(path)) Directory.Delete(path, recursive: false);
            else File.Delete(path);
            return null;
        }
        // La papelera es del cliente: cualquier error suyo deja el origen donde estaba.
        catch (Exception e) when (recycle || e is IOException or UnauthorizedAccessException)
        {
            return Texts.Reason(ReasonCode.RemoveFailed, e.Message);
        }
    }

    /// <summary>
    /// Quita las carpetas del origen que quedaron vacías, de abajo arriba, hasta la carpeta tirada
    /// incluida. Nunca la raíz de un volumen, nunca una carpeta con algo dentro. Fuera del candado.
    /// </summary>
    private void RemoveEmptyFolders(MoveEntry entry, bool recycle)
    {
        if (entry.Read.DropFolder is not { } drop) return;   // se tiró un fichero suelto: su carpeta no es nuestra
        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(drop));
        var dir = Path.GetDirectoryName(entry.Source);
        while (dir is not null && (Planner.PathComparer.Equals(dir, top) || dir.StartsWith(top + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
        {
            if (Planner.PathComparer.Equals(Path.TrimEndingDirectorySeparator(dir), Path.TrimEndingDirectorySeparator(entry.Read.VolumeRoot))
                || Path.GetPathRoot(dir) is { } root && Planner.PathComparer.Equals(Path.TrimEndingDirectorySeparator(root), dir))
                return;
            try
            {
                if (!Directory.Exists(dir) || Directory.EnumerateFileSystemEntries(dir).Any()) return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return;   // no se puede mirar: se queda
            }
            if (Remove(dir, recycle) is not null) return;   // otro fichero acaba de llegar, o no se puede: se queda
            dir = Path.GetDirectoryName(dir);
        }
    }
}
