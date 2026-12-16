using Xpress.Engine.Host.Hosting;
using Xpress.Engine.Devices;

namespace Xpress.Engine.Host.Services;

/// <summary>
/// Favoritos y tiradas recientes para la interfaz: guardarlos, enseñarlos y convertirlos en una
/// tirada normal (<see cref="CopyRequest"/>). Copiar con un favorito es siempre <c>copy</c>: nunca
/// borra, y lo idéntico ya en el destino se salta (<see cref="CopyOptions.SkipIdentical"/>).
/// </summary>
internal sealed class FavoriteService(
    Favorites favorites, Recents recents, CopyEngine engine, Settings settings, DeviceCatalog devices,
    CopyRequestResolver resolver, XpressEngineHostOptions options)
{
    public IReadOnlyList<FavoriteView> List() => [.. favorites.List().Select(View)];

    public FavoriteView? Find(string id) => favorites.Find(id) is { } f ? View(f) : null;

    public FavoriteView? Add(FavoriteRequest request, out HostError? error)
    {
        error = null;
        var kind = request.Kind?.ToLowerInvariant() ?? (request.Paths is { Length: > 0 } ? Favorites.SourceKind : Favorites.TargetKind);
        FavoriteData data;
        if (kind == Favorites.SourceKind)
        {
            var paths = request.Paths?.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => Path.GetFullPath(p.Trim())).Distinct().ToArray() ?? [];
            if (paths.Length == 0) { error = HostTexts.Error("FavoriteNothing"); return null; }
            if (paths.FirstOrDefault(p => !Exists(p)) is { } missing) { error = HostTexts.Error("FavoriteSourceMissing", missing); return null; }
            data = New(kind, Name(request.Name, Format.Describe(paths)), paths, null, null);
        }
        else if (kind == Favorites.TargetKind)
        {
            Device? device = null;
            if (request.TargetId is { } id && engine.FindTarget(id) is { } target) device = devices.DeviceOf(target.Root);
            else if (!string.IsNullOrWhiteSpace(request.DeviceId)) device = devices.Scan().FirstOrDefault(d => d.Id == request.DeviceId);
            if (device is null) { error = HostTexts.Error("FavoriteNoDevice"); return null; }
            var folder = string.IsNullOrWhiteSpace(request.Folder) ? null : request.Folder.Trim().Trim('/', '\\');
            if (string.IsNullOrEmpty(folder)) folder = null;
            var shown = device.Alias ?? device.Name;
            var name = folder is null ? shown : HostTexts.Format("FavoriteFolderOf", Path.GetFileName(folder), shown);
            data = New(kind, Name(request.Name, name), [], device.Id, folder);
        }
        else
        {
            error = HostTexts.Error("FavoriteUnknownKind", request.Kind);
            return null;
        }
        return View(favorites.Add(data));
    }

    public FavoriteView? Update(string id, FavoriteUpdate update) =>
        favorites.Update(id, update.Name, update.Index) is { } f ? View(f) : null;

    public bool Delete(string id) => favorites.Delete(id);

    /// <summary>La tirada que haría el favorito. Null con <paramref name="error"/> si no se puede.</summary>
    public (CopyRequest Request, ResolvedCopy Copy)? Resolve(string id, FavoriteCopyRequest body, out HostError? error, out bool notFound)
    {
        error = null;
        notFound = false;
        if (favorites.Find(id) is not { } favorite) { notFound = true; error = HostTexts.Error("FavoriteGone"); return null; }
        CopyRequest request;
        if (favorite.Kind == Favorites.SourceKind)
        {
            if (favorite.Paths.FirstOrDefault(p => !Exists(p)) is { } missing) { error = HostTexts.Error("FavoriteSourceMissing", missing); return null; }
            request = new CopyRequest(favorite.Paths, body.TargetIds is { Length: > 0 } ids ? ids : null, null, "copy");
        }
        else
        {
            if (body.Paths is not { Length: > 0 }) { error = HostTexts.Error("CopyNothing"); return null; }
            if (TargetOf(favorite, activate: true) is not { } target) { error = HostTexts.Error("FavoriteNotConnected", favorite.Name); return null; }
            request = favorite.Folder is null
                ? new CopyRequest(body.Paths, [target.Id], null, "copy")
                : new CopyRequest(body.Paths, [target.Id], null, "copy", favorite.Folder, Explorer: true);
        }
        if (resolver.Resolve(request, out error) is not { } copy) return null;
        return (request, copy);
    }

    public void Used(string id) => favorites.Touch(id);

    // ───── Recientes ─────

    /// <summary>Anota una tirada pedida (ventana, favorito o shell) para enseñarla en Recientes.</summary>
    public void Record(CopyRequest request, ResolvedCopy copy) =>
        Record(copy.Paths, copy.Targets, copy.Options, string.IsNullOrWhiteSpace(request.Folder) ? null : request.Folder, request.Explorer == true);

    /// <summary>Anota una tirada hecha sin <see cref="CopyRequest"/> (desde la shell).</summary>
    public void Record(IReadOnlyList<string> paths, IEnumerable<Target> to, CopyOptions? copyOptions, string? folder = null, bool explorer = false)
    {
        var targets = to.Select(t => new RecentTarget(devices.DeviceOf(t.Root)?.Id, devices.NameOf(t.Root))).ToArray();
        var how = copyOptions ?? new CopyOptions();
        recents.Add(new RecentData(
            Guid.NewGuid().ToString("N"), DateTime.UtcNow, [.. paths], targets,
            how.Mode.ToString().ToLowerInvariant(), how.OnlyFiles, folder, explorer, how.Move is not null));
    }

    /// <summary>Guarda como favorito de origen lo que llega de la shell. Null si se guardó; si no, el error.</summary>
    public string? AddFromShell(IReadOnlyList<string> paths)
    {
        if (Add(new FavoriteRequest(Favorites.SourceKind, [.. paths], null, null, null, null), out var error) is null) return error?.Error;
        return null;
    }

    public IReadOnlyList<RecentView> Recent(int limit)
    {
        var scanned = devices.Cached();
        return [.. recents.List(limit).Select(r => new RecentView(
            r.Id, r.AtUtc, Format.Describe(r.Paths), r.Paths,
            [.. r.Targets.Select(t => new RecentTargetView(t.DeviceId, t.Name, scanned.FirstOrDefault(d => d.Id == t.DeviceId)?.TargetId))],
            r.Mode, r.OnlyFiles, r.Folder, r.Explorer, r.Moved, r.Paths.Length > 0 && r.Paths.All(Exists)))];
    }

    public bool DeleteRecent(string id) => recents.Delete(id);

    // ───── Ayudantes ─────

    private FavoriteView View(FavoriteData f)
    {
        if (f.Kind == Favorites.SourceKind)
        {
            var missing = f.Paths.Where(p => !Exists(p)).ToArray();
            return new FavoriteView(f.Id, f.Name, f.Kind, f.Paths, null, null, f.Paths.Length > 0 && missing.Length == 0, missing, null, f.LastUsedUtc);
        }
        var device = devices.Cached().FirstOrDefault(d => d.Id == f.DeviceId);
        return new FavoriteView(f.Id, f.Name, f.Kind, [], f.DeviceId, f.Folder,
            device is not null && AutoAttach.Available(device, options), [], device?.TargetId, f.LastUsedUtc);
    }

    /// <summary>El destino del dispositivo del favorito; si está conectado pero no activo, se activa.</summary>
    private Target? TargetOf(FavoriteData favorite, bool activate)
    {
        var device = devices.Scan().FirstOrDefault(d => d.Id == favorite.DeviceId);
        if (device is null) return null;
        if (device.TargetId is { } id && engine.FindTarget(id) is { IsConnected: true } active) return active;
        if (!activate || !AutoAttach.Available(device, options)) return null;
        var target = AutoAttach.Activate(engine, settings, device, options);
        devices.Invalidate();
        return target;
    }

    private static FavoriteData New(string kind, string name, string[] paths, string? deviceId, string? folder) =>
        new(Guid.NewGuid().ToString("N"), name, kind, paths, deviceId, folder, DateTime.UtcNow, null);

    private static string Name(string? wanted, string fallback) => string.IsNullOrWhiteSpace(wanted) ? fallback : wanted.Trim();

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
}
