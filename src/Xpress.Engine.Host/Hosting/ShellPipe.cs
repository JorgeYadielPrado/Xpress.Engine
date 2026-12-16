using Xpress.Engine.Devices;
using Xpress.Engine.Platform;

namespace Xpress.Engine.Host.Hosting;

/// <summary>Tareas de copia desde la shell por un named pipe: a la carpeta o dispositivo indicado, o a todos los activos.</summary>
public static class ShellPipe
{
    /// <summary>
    /// Abre el pipe <paramref name="pipeName"/> para recibir copias desde la shell (ver <see cref="Platform.CopyPipe"/>).
    /// Escucha hasta que el host se para, y el host espera a que cierre.
    /// </summary>
    public static void StartShellPipe(this WebApplication app, string pipeName)
    {
        var engine = app.Services.GetRequiredService<CopyEngine>();
        var settings = app.Services.GetRequiredService<Settings>();
        var devices = app.Services.GetRequiredService<DeviceCatalog>();
        var feed = app.Services.GetRequiredService<EventFeed>();
        var jobs = app.Services.GetRequiredService<JobRegistry>();
        var options = app.Services.GetRequiredService<XpressEngineHostOptions>();
        var favorites = app.Services.GetRequiredService<FavoriteService>();
        var copyOptions = new CopyOptions { StructureOf = t => settings.StructureFor(devices.DeviceOf(t.Root)?.Kind) };

        var listening = CopyPipe.Start(engine, pipeName, copy =>
            {
                if (copy.Target is null) return engine.Targets.Where(t => t.IsConnected && devices.IsVisible(t)).ToList();
                var full = Path.GetFullPath(copy.Target);
                // El dispositivo que contiene esa carpeta (el de raíz más larga, por si hay uno dentro de otro).
                var device = devices.Scan()
                    .Where(d => Directory.Exists(d.Root) && DevicePaths.IsUnder(full, d.Root))
                    .MaxBy(d => d.Root.Length);
                return device is null ? [] : [AutoAttach.Activate(engine, settings, device, options)];
            },
            app.Lifetime.ApplicationStopping,
            copyOptions,
            (job, copy) =>
            {
                jobs.Add(job);
                favorites.Record(copy.Sources, job.Targets, copyOptions);
                var to = copy.Target is null ? HostTexts.Get("PipeAllTargets")
                    : devices.NameOf(engine.Targets.Where(t => DevicePaths.IsUnder(Path.GetFullPath(copy.Target), t.Root)).MaxBy(t => t.Root.Length)?.Root ?? copy.Target);
                feed.Note(HostTexts.Format("NoteShellCopy", Format.Describe([.. copy.Sources]), to), "acc");
            },
            // Clic derecho en el explorador de ficheros, «Añadir a favoritos».
            copy =>
            {
                var error = favorites.AddFromShell(copy.Sources);
                if (error is null) feed.Note(HostTexts.Format("NoteFavoriteAdded", Format.Describe([.. copy.Sources])), "acc");
                return error;
            });
        app.Services.GetRequiredService<HostTasks>().Track(listening);
        Console.WriteLine(HostTexts.Format("ConsolePipe", pipeName));
    }
}
