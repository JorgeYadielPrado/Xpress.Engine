using static Xpress.Engine.Copy.Internal.ExplorerPaths;

namespace Xpress.Engine.Copy.Internal;

/// <summary>Cambiar el dispositivo desde el explorador: carpeta nueva, renombrar, borrar y quitar tirando.</summary>
internal sealed partial class ExplorerService
{
    public string CreateFolder(Target target, string folder, string name)
    {
        EnsureConnected(target, texts);
        var dir = Resolve(target, folder, allowRoot: true, texts);
        var full = TargetPaths.Combine(dir, ValidName(name, texts));
        // En virtual, el nombre se mira en la memoria; lo que no sepa lo comprueba el cambio en sí.
        var remembered = Remembered(target, full, out _);
        if (remembered == true) throw texts.Error(m => new IOException(m), MessageCode.AlreadyExists, name.Trim());
        if (BrowserOf(target) is { } browser)
        {
            // Sin virtual, se le pregunta antes si el nombre está cogido, salvo que lo mire él al crear.
            if (!IsVirtual(target) && !browser.ChecksNames && browser.Entry(DriverPath(target, full)) is not null)
                throw texts.Error(m => new IOException(m), MessageCode.AlreadyExists, name.Trim());
            browser.CreateFolder(DriverPath(target, full));
            var made = TargetPaths.Relative(TargetPaths.Root(target.Root), full);
            IndexFor(target)?.FolderCreated(made);
            return made;
        }
        if (remembered is null && (Directory.Exists(full) || File.Exists(full))) throw texts.Error(m => new IOException(m), MessageCode.AlreadyExists, name.Trim());
        Directory.CreateDirectory(full);
        var created = TargetPaths.Relative(TargetPaths.Root(target.Root), full);
        IndexFor(target)?.FolderCreated(created);
        return created;
    }

    public string Rename(Target target, string path, string newName)
    {
        EnsureConnected(target, texts);
        var full = Resolve(target, path, allowRoot: false, texts);
        var to = TargetPaths.Combine(TargetPaths.Parent(full)!, ValidName(newName, texts));
        ThrowIfBusy(target, full);
        if (BrowserOf(target) is { } browser) return RenameWith(browser, target, full, to, newName);
        // En virtual, lo que hay se mira en la memoria; lo que no sepa, en el disco.
        bool isFolder;
        if (Remembered(target, full, out var known) == true) isFolder = known?.IsFolder ?? true;
        else
        {
            isFolder = Directory.Exists(full);
            if (!isFolder && !File.Exists(full)) throw texts.Error(m => new FileNotFoundException(m), ReasonCode.NoLongerExists);
        }
        var onlyCase = Planner.PathComparer.Equals(full, to);
        if (!onlyCase && (Remembered(target, to, out _) ?? (Directory.Exists(to) || File.Exists(to))))
            throw texts.Error(m => new IOException(m), MessageCode.AlreadyExists, newName.Trim());

        var root = TargetPaths.Root(target.Root);
        var oldRel = TargetPaths.Relative(root, full);
        var newRel = TargetPaths.Relative(root, to);
        var index = IndexFor(target);
        index?.Expect(oldRel);
        index?.Expect(newRel);
        try
        {
            if (isFolder) Directory.Move(full, to);
            else File.Move(full, to);
            index?.Renamed(oldRel, newRel);
        }
        finally { index?.Done(oldRel); index?.Done(newRel); }

        // Lo entregado sigue siendo lo entregado, con su ruta nueva.
        host.Renamed(target, oldRel, newRel);
        return newRel;
    }

    public DeleteResult Delete(Target target, IEnumerable<string> paths, IProgress<DeleteProgress>? progress = null, string? keep = null, CancellationToken ct = default)
    {
        EnsureConnected(target, texts);
        var root = TargetPaths.Root(target.Root);
        var items = paths.Select(p => Resolve(target, p, allowRoot: false, texts)).Distinct(Planner.PathComparer).ToList();
        var keepFull = keep is null ? null : Resolve(target, keep, allowRoot: true, texts);
        // Las carpetas que contenían lo borrado y se quedan vacías también se quitan, hacia arriba.
        var parents = EmptyCandidates(root, items, keepFull);
        if (BrowserOf(target) is { } browser)
            return host.WhileDeleting(target, items, () =>
            {
                var result = DeleteWith(browser, target, root, items, progress, ct);
                if (!result.Cancelled) RemoveEmptyFoldersWith(browser, target, root, parents);
                return result;
            });
        return host.WhileDeleting(target, items, () =>
        {
            using var quiet = IndexFor(target)?.HoldReading();   // el lector de fondo no abre carpetas mientras
            var result = DeleteCore(target, root, items, progress, ct);
            if (!result.Cancelled) RemoveEmptyFolders(target, root, parents);
            return result;
        });
    }

    /// <summary>
    /// Las carpetas por encima de lo borrado, de la más honda hacia arriba, hasta la raíz (sin ella). Se
    /// para en <paramref name="keep"/> (la carpeta abierta en el explorador): ni ella ni las que la contienen.
    /// </summary>
    private static List<string> EmptyCandidates(string root, List<string> items, string? keep)
    {
        var folders = new HashSet<string>(Planner.PathComparer);
        foreach (var item in items)
            for (var dir = TargetPaths.Parent(item); dir is not null && IsStrictlyInside(dir, root); dir = TargetPaths.Parent(dir))
            {
                if (keep is not null && (Planner.PathComparer.Equals(dir, keep) || IsStrictlyInside(keep, dir))) break;
                if (!folders.Add(TargetPaths.Relative(root, dir))) break;   // ya se subió por aquí
            }
        return [.. folders.OrderByDescending(Depth).ThenBy(d => d, Planner.PathComparer)];
    }

    private static bool IsStrictlyInside(string path, string folder) =>
        path.StartsWith(WithSeparator(folder), PathCase) && path.Length > WithSeparator(folder).Length;

    private static int Depth(string relative) => relative.Count(c => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar);

    /// <summary>Como <see cref="RemoveEmptyFolders"/>, con el driver.</summary>
    private void RemoveEmptyFoldersWith(ITargetBrowser browser, Target target, string root, IReadOnlyList<string> folders)
    {
        foreach (var relative in folders)
        {
            var full = TargetPaths.Combine(root, relative);
            if (host.IsBusy(target, full)) continue;
            try
            {
                var inside = browser.List(DriverPath(target, full), recursive: false, hidden: true);
                if (inside is null) continue;
                if (inside.Any(e => e.IsFolder || !IsJunk(e))) continue;
                foreach (var junk in inside) browser.Delete(junk.Path);
                browser.Delete(DriverPath(target, full));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Se queda la carpeta: lo pedido ya se borró, y un fallo aquí no lo deshace.
            }
        }
    }

    private static bool IsJunk(TargetEntry e) => e.Hidden || Path.GetFileName(e.Path).StartsWith('.');

    private string RenameWith(ITargetBrowser browser, Target target, string full, string to, string newName)
    {
        // En virtual, en la memoria; lo que no sepa lo comprueba el driver al renombrar. Sin virtual, se
        // le pregunta antes, salvo que lo mire él al renombrar.
        var onlyCase = Planner.PathComparer.Equals(full, to);
        if (IsVirtual(target))
        {
            if (Remembered(target, full, out _) == false) throw texts.Error(m => new FileNotFoundException(m), ReasonCode.NoLongerExists);
            if (!onlyCase && Remembered(target, to, out _) == true) throw texts.Error(m => new IOException(m), MessageCode.AlreadyExists, newName.Trim());
        }
        else if (!browser.ChecksNames)
        {
            if (browser.Entry(DriverPath(target, full)) is null) throw texts.Error(m => new FileNotFoundException(m), ReasonCode.NoLongerExists);
            if (!onlyCase && browser.Entry(DriverPath(target, to)) is not null)
                throw texts.Error(m => new IOException(m), MessageCode.AlreadyExists, newName.Trim());
        }
        var root = TargetPaths.Root(target.Root);
        var (oldRel, newRel) = (TargetPaths.Relative(root, full), TargetPaths.Relative(root, to));
        var index = IndexFor(target);
        index?.Expect(oldRel);
        index?.Expect(newRel);
        try
        {
            browser.Move(DriverPath(target, full), DriverPath(target, to));
            index?.Renamed(oldRel, newRel);
        }
        finally { index?.Done(oldRel); index?.Done(newRel); }
        host.Renamed(target, oldRel, newRel);   // lo entregado sigue siendo lo entregado, con su ruta nueva
        return newRel;
    }

    /// <summary>Como <see cref="DeleteCore"/>, pero con el driver: fichero a fichero, y luego cada carpeta.</summary>
    private DeleteResult DeleteWith(ITargetBrowser browser, Target target, string root, List<string> items, IProgress<DeleteProgress>? progress, CancellationToken ct)
    {
        var deleted = new List<(string Rel, long Length)>();
        var failed = new List<(string Path, string Reason)>();
        var missing = new List<string>();
        // Lo que se va a borrar no es «borrado fuera de la app» aunque el índice lo note antes.
        var index = IndexFor(target);
        var rels = items.Select(full => TargetPaths.Relative(root, full)).ToList();
        foreach (var rel in rels) index?.Expect(rel);
        var gone = new HashSet<string>(Planner.PathComparer);   // lo pedido que ya no está
        try { return DeleteWithCore(browser, target, root, items, progress, ct, deleted, failed, missing, gone); }
        finally
        {
            if (index is not null)
                foreach (var rel in rels)
                {
                    // Lo que ya no está sale de la memoria (no es «borrado fuera»); lo demás se relee.
                    if (gone.Contains(rel)) index.Removed(rel);
                    else index.MarkStale(rel);
                    index.MarkStale(Path.GetDirectoryName(rel) ?? "");
                    index.Done(rel);
                }
        }
    }

    private DeleteResult DeleteWithCore(ITargetBrowser browser, Target target, string root, List<string> items, IProgress<DeleteProgress>? progress, CancellationToken ct,
        List<(string Rel, long Length)> deleted, List<(string Path, string Reason)> failed, List<string> missing, HashSet<string> gone)
    {
        // Primero lo que hay (todo lo de dentro de cada carpeta, también lo oculto): así se sabe el total.
        var found = items.Select(full => (Full: full, Entry: browser.Entry(DriverPath(target, full)))).ToList();
        var filesOf = found.ToDictionary(f => f.Full,
            f => f.Entry is { IsFolder: true } ? (browser.List(DriverPath(target, f.Full), recursive: true, hidden: true) ?? []).Where(e => !e.IsFolder).ToList() : [],
            Planner.PathComparer);
        var total = filesOf.Values.Sum(f => f.Count) + found.Count(f => f.Entry is not { IsFolder: true });
        var done = 0;
        long freed = 0;
        progress?.Report(new DeleteProgress(0, total, 0));
        void DeleteFile(TargetEntry file)
        {
            if (ct.IsCancellationRequested) return;
            var rel = TargetPaths.Relative(root, FullOf(target, file.Path));
            try
            {
                io.OnDelete(FullOf(target, file.Path));
                browser.Delete(file.Path);
                deleted.Add((rel, file.Length));
                freed += file.Length;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((rel, texts.Reason(ReasonCode.DeleteFailed, e.Message).Text));
            }
            progress?.Report(new DeleteProgress(++done, total, freed));
        }
        foreach (var (full, entry) in found)
        {
            if (ct.IsCancellationRequested) break;
            var rel = TargetPaths.Relative(root, full);
            if (entry is null)
            {
                // Ya no estaba (se borró desde fuera): no es un fallo, pero lo entregado ahí deja de contar.
                missing.Add(rel);
                gone.Add(rel);
                progress?.Report(new DeleteProgress(++done, total, freed));
            }
            else if (!entry.IsFolder)
            {
                var before = deleted.Count;
                DeleteFile(entry);
                if (deleted.Count > before) gone.Add(rel);
            }
            else
            {
                var before = failed.Count;
                foreach (var file in filesOf[full]) DeleteFile(file);
                if (failed.Count > before || ct.IsCancellationRequested) continue;   // la carpeta se queda con lo que no se pudo borrar
                try { browser.Delete(entry.Path); gone.Add(rel); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    failed.Add((rel, texts.Reason(ReasonCode.DeleteFailed, e.Message).Text));
                }
            }
        }

        // Ya no está en el dispositivo: deja de contar, y una tirada nueva lo vuelve a copiar.
        host.Deleted(target, deleted);
        if (missing.Count > 0) host.Missing(target, missing);
        return new DeleteResult(deleted.Count, deleted.Sum(d => d.Length), failed) { Cancelled = ct.IsCancellationRequested };
    }

    // Entre rondas de reintento de un borrado: empieza corto y crece hasta este tope.
    private static readonly TimeSpan FirstRetryWait = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MaxRetryWait = TimeSpan.FromSeconds(5);
    // En Windows: lo que se espera a que otro programa suelte un fichero antes de darlo por fallido.
    private static readonly TimeSpan WindowsInUseWait = TimeSpan.FromSeconds(10);

    private static bool IsInside(string root, string relative, string folder)
    {
        var full = Path.Combine(root, relative);
        return full.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private DeleteResult DeleteCore(Target target, string root, List<string> items, IProgress<DeleteProgress>? progress, CancellationToken ct)
    {
        // Lo que se va a borrar no es «borrado fuera de la app» aunque se note antes de terminar.
        var expecting = IndexFor(target);
        foreach (var full in items) expecting?.Expect(TargetPaths.Relative(root, full));

        var deleted = new List<(string Full, long Length)>();
        var failed = new List<(string Path, string Reason)>();
        var missing = new List<string>();
        // Lo que no se dejó borrar a la primera: se reintenta al final, todo junto (ver RetryWaits).
        var stubborn = new Dictionary<string, (long Length, string Error)>(StringComparer.Ordinal);
        // Primero lo que hay (todo lo de dentro de cada carpeta, también lo oculto): así se sabe el total.
        var all = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        var filesOf = items.ToDictionary(full => full,
            full => Directory.Exists(full) ? Directory.EnumerateFiles(AppleDoubleOrphans.Real(full), "*", all).ToList() : [], Planner.PathComparer);
        var total = filesOf.Values.Sum(f => f.Count) + items.Count(f => !Directory.Exists(f));
        var done = 0;
        long freed = 0;
        progress?.Report(new DeleteProgress(0, total, 0));

        // Un intento. Devuelve si ya no está; si no, queda en «stubborn» con su motivo.
        bool TryDelete(string file, long length)
        {
            string error;
            try
            {
                io.OnDelete(file);   // en cada intento
                if (AppleDoubleOrphans.DeleteFile(file))
                {
                    stubborn.Remove(file);
                    deleted.Add((file, length));
                    freed += length;
                    return true;
                }
                error = texts.Reason(ReasonCode.DeleteFailed, Path.GetFileName(file)).Text;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                stubborn.Remove(file);   // desapareció justo ahora: no es un fallo
                return true;
            }
            catch (UnauthorizedAccessException e)
            {
                // Sin permiso: no se arregla esperando.
                stubborn.Remove(file);
                failed.Add((TargetPaths.Relative(root, file), texts.Reason(ReasonCode.DeleteFailed, e.Message).Text));
                return false;
            }
            catch (IOException e)
            {
                error = texts.Reason(ReasonCode.DeleteFailed, e.Message).Text;
            }
            stubborn[file] = (length, error);
            return false;
        }
        void DeleteFile(string file)
        {
            if (ct.IsCancellationRequested) return;
            try
            {
                var info = new FileInfo(file);
                // Ya no está: otro lo borró entre contar y borrar. En macOS, en discos FAT/exFAT, al borrar
                // un fichero el sistema borra con él su «._fichero» (AppleDouble). No es un fallo.
                if (info.Exists && !TryDelete(file, info.Length) && AppleDoubleOrphans.IsSidecar(file))
                    stubborn.Remove(file);   // un «._» se va con su fichero o como huérfano, al quitar la carpeta
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                // Desapareció justo ahora (mismo caso): tampoco es un fallo.
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((TargetPaths.Relative(root, file), texts.Reason(ReasonCode.DeleteFailed, e.Message).Text));
            }
            progress?.Report(new DeleteProgress(++done, total, freed));
        }
        // La carpeta y lo que quede dentro, todo lo que se deje (lo que no, se reintenta al final).
        bool DeleteFolder(string full)
        {
            try { return AppleDoubleOrphans.DeleteTree(full, ct, io.OnDelete); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        foreach (var full in items)
        {
            if (ct.IsCancellationRequested) break;
            if (Directory.Exists(full))
            {
                // Todo lo de dentro, también lo oculto: es la carpeta lo que se borra. Los «._» al final:
                // casi siempre se van solos con su fichero.
                foreach (var file in filesOf[full].OrderBy(AppleDoubleOrphans.IsSidecar)) DeleteFile(file);
                // Y la carpeta con sus subcarpetas, aunque algo no se dejara: las vacías se van igual.
                if (!ct.IsCancellationRequested) DeleteFolder(full);
            }
            else if (File.Exists(full)) DeleteFile(full);
            else
            {
                // Ya no estaba (se borró desde fuera): no es un fallo, pero lo entregado ahí deja de contar.
                missing.Add(TargetPaths.Relative(root, full));
                progress?.Report(new DeleteProgress(++done, total, freed));
            }
        }

        // Justo después de copiar, en macOS una memoria FAT/exFAT puede no soltar algo durante un rato
        // (Spotlight lee los ficheros nuevos: borrar no da error y no borra, u «ocupado»). Se reintenta
        // todo lo que quedó junto, con esperas que crecen, hasta el plazo de E/S del engine
        // (StallTimeout): mejor tardar que dejarlo a medias, y se puede cancelar. Lo que no se borra por
        // falta de permiso no se espera.
        bool Left() => stubborn.Count > 0
            || items.Any(f => Directory.Exists(AppleDoubleOrphans.Real(f)) && !failed.Any(x => IsInside(root, x.Path, f)));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, shutdown);
        var waited = TimeSpan.Zero;
        var wait = FirstRetryWait;
        // En Windows, lo que no se deja borrar lo tiene abierto otro programa (miniaturas del Explorador,
        // antivirus): se reintenta un rato corto y se da por fallido con su motivo, para no tener el
        // destino parado; se puede volver a borrar luego.
        var patience = OperatingSystem.IsWindows() ? TimeSpan.FromTicks(Math.Min(WindowsInUseWait.Ticks, options.StallTimeout.Ticks)) : options.StallTimeout;
        while (!stop.IsCancellationRequested && Left() && waited < patience)
        {
            if (stop.Token.WaitHandle.WaitOne(wait)) break;   // cancelado mientras esperaba
            waited += wait;
            wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, MaxRetryWait.Ticks));
            foreach (var (file, (length, _)) in stubborn.ToList())
                if (!File.Exists(file) && !File.Exists(AppleDoubleOrphans.Real(file)))
                {
                    stubborn.Remove(file);   // se lo llevó su carpeta en la vuelta anterior
                    deleted.Add((file, length));
                    freed += length;
                }
                else TryDelete(file, length);
            foreach (var full in items.Where(Directory.Exists)) DeleteFolder(full);
            progress?.Report(new DeleteProgress(done, total, freed));
        }
        foreach (var (file, (_, error)) in stubborn) failed.Add((TargetPaths.Relative(root, file), error));
        if (!ct.IsCancellationRequested)
            foreach (var full in items.Where(f => Directory.Exists(f) && !failed.Any(x => IsInside(root, x.Path, f))))
                failed.Add((TargetPaths.Relative(root, full), texts.Reason(ReasonCode.DeleteFailed, Path.GetFileName(full)).Text));

        // Lo borrado pudo dejar su «._» huérfano en su carpeta (macOS en FAT/exFAT): fuera también.
        foreach (var parent in items.Select(TargetPaths.Parent).OfType<string>().Distinct(Planner.PathComparer))
            AppleDoubleOrphans.Remove(parent);

        // La memoria del explorador olvida lo borrado (lo que no se pudo borrar se relee al visitarlo).
        if (IndexFor(target) is { } index)
            foreach (var full in items)
            {
                var rel = TargetPaths.Relative(root, full);
                if (!Directory.Exists(full) && !File.Exists(full)) index.Removed(rel);
                else index.MarkStale(Path.GetDirectoryName(rel) ?? "");
                index.Done(rel);
            }

        // Ya no está en el dispositivo: deja de contar, y una tirada nueva lo vuelve a copiar.
        host.Deleted(target, [.. deleted.Select(d => (TargetPaths.Relative(root, d.Full), d.Length))]);
        if (missing.Count > 0) host.Missing(target, missing);
        return new DeleteResult(deleted.Count, deleted.Sum(d => d.Length), failed) { Cancelled = ct.IsCancellationRequested };
    }

    public DeleteResult RemoveDropped(Target target, RemovalPlan plan, IProgress<DeleteProgress>? progress, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.TargetId != target.Id || !Planner.PathComparer.Equals(TargetPaths.Root(plan.Root), TargetPaths.Root(target.Root)))
            throw texts.Error(m => new ArgumentException(m, nameof(plan)), MessageCode.PlanOtherTarget);
        if (plan.Refused is not null) throw new InvalidOperationException(plan.Refused);
        EnsureConnected(target, texts);
        var root = TargetPaths.Root(target.Root);
        var items = plan.Remove.Select(f => Resolve(target, f.Path, allowRoot: false, texts)).Distinct(Planner.PathComparer).ToList();
        if (BrowserOf(target) is { } browser)
            return host.WhileDeleting(target, items, () =>
            {
                var result = DeleteWith(browser, target, root, items, progress, ct);
                if (!result.Cancelled) RemoveEmptyFoldersWith(browser, target, root, plan.Folders);
                return result;
            });
        return host.WhileDeleting(target, items, () =>
        {
            using var quiet = IndexFor(target)?.HoldReading();   // el lector de fondo no abre carpetas mientras
            var result = DeleteCore(target, root, items, progress, ct);
            if (!result.Cancelled) RemoveEmptyFolders(target, root, plan.Folders);
            return result;
        });
    }

    /// <summary>
    /// Quita las carpetas que se quedaron vacías. Vacía es sin nada más que ficheros ocultos o de
    /// sistema (.DS_Store, Thumbs.db, desktop.ini, los «._» de macOS), que tampoco se copian.
    /// Nunca la raíz, nunca una carpeta con algo dentro ni una en la que se esté copiando.
    /// </summary>
    private void RemoveEmptyFolders(Target target, string root, IReadOnlyList<string> folders)
    {
        var index = IndexFor(target);
        foreach (var relative in folders)
        {
            string full;
            try { full = Resolve(target, relative, allowRoot: false, texts); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { continue; }   // no es una carpeta que se pueda tocar
            if (!Directory.Exists(full)) continue;
            if (host.IsBusy(target, full)) continue;
            try
            {
                if (Directory.EnumerateDirectories(full).Any()) continue;
                var junk = Directory.EnumerateFiles(full).ToList();
                if (junk.Any(f => (File.GetAttributes(f) & (FileAttributes.Hidden | FileAttributes.System)) == 0
                    && !Path.GetFileName(f).StartsWith('.'))) continue;
                foreach (var file in junk.Where(File.Exists))
                    AppleDoubleOrphans.DeleteFile(file);
                if (!AppleDoubleOrphans.DeleteEmptyFolder(full)) continue;
                var rel = TargetPaths.Relative(root, full);
                index?.Removed(rel);
                index?.MarkStale(Path.GetDirectoryName(rel) ?? "");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Se queda la carpeta: no es lo que se tiró, y un fallo aquí no tumba lo ya quitado.
                index?.MarkStale(TargetPaths.Relative(root, full));
            }
        }
    }

    /// <summary>Se niega si hay trabajo vivo en esa ruta (o dentro, si es carpeta).</summary>
    private void ThrowIfBusy(Target target, string full)
    {
        if (host.IsBusy(target, full)) throw texts.Error(m => new InvalidOperationException(m), MessageCode.BeingCopied, Path.GetFileName(full));
    }
}
