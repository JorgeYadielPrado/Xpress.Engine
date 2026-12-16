using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Xpress.Engine.Host.Services;

/// <summary>
/// Exportar para enviarlo si hay problemas: un .zip en Descargas con un resumen (equipo, dispositivos,
/// destinos), el registro y el historial de los últimos días, los ajustes y las sesiones.
/// </summary>
internal sealed class LogExporter(CopyEngine engine, EventFeed feed, Sessions sessions, DeviceCatalog devices, ServerInfo info)
{
    private const int Days = 7;

    /// <summary>Escribe el .zip y devuelve su ruta. Lanza <see cref="IOException"/> o <see cref="UnauthorizedAccessException"/> si no puede.</summary>
    public string Export()
    {
        var now = DateTime.Now;
        var summary = Summary(now);
        var path = Path.Combine(ServerPaths.DownloadsFolder(), HostTexts.Format("LogZipName", now.ToString("yyyy-MM-dd h.mm tt", CultureInfo.InvariantCulture)));
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(zip.CreateEntry("summary.txt").Open())) writer.Write(summary);
        for (var i = Days - 1; i >= 0; i--)
        {
            var day = DateOnly.FromDateTime(now).AddDays(-i);
            Add(zip, feed.FileOf(day), $"log/{day:yyyy-MM-dd}.log");
            Add(zip, Path.Combine(ServerPaths.HistoryDir, $"{day:yyyy-MM-dd}.jsonl"), $"history/{day:yyyy-MM-dd}.jsonl");
        }
        Add(zip, Path.Combine(Settings.DataDir, "settings.json"), "settings.json");
        Add(zip, sessions.JournalPath, "sessions/current.json");
        Add(zip, sessions.RecoveryPath, "sessions/unfinished.json");
        if (Directory.Exists(sessions.SavedDir))
            foreach (var saved in Directory.EnumerateFiles(sessions.SavedDir))
                Add(zip, saved, $"sessions/saved/{Path.GetFileName(saved)}");
        return path;
    }

    private string Summary(DateTime now)
    {
        var text = new StringBuilder();
        text.AppendLine($"Xpress Engine — {now.ToString("yyyy-MM-dd h:mm:ss tt", CultureInfo.InvariantCulture)}");
        text.AppendLine(HostTexts.Format("SummarySystem", RuntimeInformation.OSDescription, RuntimeInformation.OSArchitecture));
        text.AppendLine(HostTexts.Format("SummaryRuntime", Environment.Version, typeof(CopyEngine).Assembly.GetName().Version, info.StartedAt.ToString("yyyy-MM-dd h:mm:ss tt", CultureInfo.InvariantCulture)));
        text.AppendLine(HostTexts.Format("SummaryRam", Format.Size(MemoryProbe.Default?.AvailableBytes() ?? 0), Format.Size(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes)));
        text.AppendLine();
        text.AppendLine(HostTexts.Get("SummaryDevices"));
        foreach (var d in devices.Scan())
            text.AppendLine(HostTexts.Format("SummaryDevice", d.Name, Format.KindText(d.Kind), d.Bus, d.Format, d.Root, Format.Size(d.FreeBytes), Format.Size(d.TotalBytes),
                d.Visible ? "" : HostTexts.Get("SummaryHidden"), d.TargetId is { } id ? HostTexts.Format("SummaryTargetId", id) : ""));
        text.AppendLine();
        text.AppendLine(HostTexts.Get("SummaryTargets"));
        var snapshot = engine.GetSnapshot();
        text.AppendLine(HostTexts.Get(snapshot.IsPaused ? "NoteAllPaused" : "SummaryRunning"));
        foreach (var t in snapshot.Targets)
            text.AppendLine(HostTexts.Format("SummaryTarget", t.Id, devices.NameOf(t.Root), Format.StateText(TargetStates.StateOf(t)), t.FilesDone, t.FilesTotal,
                Format.Size(t.BytesDone), Format.Size(t.BytesTotal), t.FilesFailed, t.IsConnected ? "" : HostTexts.Get("SummaryDisconnected")));
        text.AppendLine();
        text.AppendLine(HostTexts.Format("SummaryZip", Days));
        return text.ToString();
    }

    // Ficheros que pueden estar escribiéndose ahora: se leen compartidos. Si alguno falla, va el resto.
    private static void Add(ZipArchive zip, string? file, string entry)
    {
        if (file is null || !File.Exists(file)) return;
        try
        {
            using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var target = zip.CreateEntry(entry).Open();
            source.CopyTo(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Un fichero que no se puede leer se queda fuera; el .zip sigue con el resto.
        }
    }
}
