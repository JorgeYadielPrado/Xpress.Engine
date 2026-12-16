// Bindings C del motor de copia: funciones [UnmanagedCallersOnly] que una UI en C
// llama como a una DLL nativa (LoadLibrary/dlopen). Strings UTF-8 en buffers del llamador.
// Protocolo: cada función devuelve los bytes escritos (>= 0) o -1 si no cupo en el buffer;
// los errores de operación van por el buffer «err» que recibe la propia función.
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Bindings.C;

internal static class NativeBindings
{
    private const int LogMax = 80;

    private static readonly object Gate = new();
    private static CopyEngine? engine;
    private static CopyJob? job;
    private static CancellationTokenSource? pump;
    private static readonly Queue<string> Log = new();

    // ---------- versión ----------

    [UnmanagedCallersOnly(EntryPoint = "Xpress_Version")]
    public static unsafe int Version(byte* buf, int cap) => Write(buf, cap, "xpress-bindings 0.9.0 (motor " + typeof(CopyEngine).Assembly.GetName().Version + ")");

    // ---------- discos ----------

    // JSON: [{"root":"C:\\","label":"Sistema","free":123,"total":456}]
    [UnmanagedCallersOnly(EntryPoint = "Xpress_Drives")]
    public static unsafe int Drives(byte* buf, int cap)
    {
        var sb = new StringBuilder("[");
        var first = true;
        foreach (var d in DriveInfo.GetDrives())
        {
            if (!d.IsReady) continue;
            string label;
            long free = 0, total = 0;
            try { label = Esc(d.VolumeLabel); free = d.AvailableFreeSpace; total = d.TotalSize; }
            catch { label = ""; }
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"root\":\"").Append(Esc(d.Name))
              .Append("\",\"label\":\"").Append(label)
              .Append("\",\"free\":").Append(free)
              .Append(",\"total\":").Append(total).Append('}');
        }
        sb.Append(']');
        return Write(buf, cap, sb.ToString());
    }

    // ---------- listar una carpeta ----------

    // JSON: {"path":"...","entries":[{"name":"x","dir":true,"len":0}]}
    [UnmanagedCallersOnly(EntryPoint = "Xpress_List")]
    public static unsafe int List(byte* pathPtr, byte* buf, int cap)
    {
        var path = Read(pathPtr);
        if (string.IsNullOrEmpty(path)) return Write(buf, cap, "{\"entries\":[]}");
        var sb = new StringBuilder("{\"path\":\"").Append(Esc(path)).Append("\",\"entries\":[");
        var first = true;
        var count = 0;
        foreach (var e in Directory.EnumerateFileSystemEntries(path))
        {
            if (++count > 4000) break;
            var info = new FileInfo(e);
            var dir = (info.Attributes & FileAttributes.Directory) != 0;
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"name\":\"").Append(Esc(Path.GetFileName(e)))
              .Append("\",\"dir\":").Append(dir ? "true" : "false")
              .Append(",\"len\":").Append(dir ? 0 : info.Length).Append('}');
        }
        sb.Append("]}");
        return Write(buf, cap, sb.ToString());
    }

    // ---------- motor y destinos ----------

    [UnmanagedCallersOnly(EntryPoint = "Xpress_Create")]
    public static unsafe int Create(byte* err, int cap)
    {
        lock (Gate)
        {
            if (engine != null) return 0;
            try
            {
                engine = CopyEngine.Create(new EngineOptions { Culture = CultureInfo.CurrentUICulture });
                return 0;
            }
            catch (Exception e)
            {
                return WriteErr(err, cap, e.Message);
            }
        }
    }

    // JSON de destinos según el snapshot del motor: [{"id":1,"root":"...","bps":12.5}]
    [UnmanagedCallersOnly(EntryPoint = "Xpress_Targets")]
    public static unsafe int Targets(byte* buf, int cap)
    {
        lock (Gate)
        {
            if (engine == null) return Write(buf, cap, "[]");
            var snap = engine.GetSnapshot();
            var sb = new StringBuilder("[");
            var first = true;
            foreach (var t in snap.Targets)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"id\":").Append(t.Id)
                  .Append(",\"root\":\"").Append(Esc(t.Root))
                  .Append("\",\"bps\":").Append(t.BytesPerSecond.ToString("0", CultureInfo.InvariantCulture))
                  .Append('}');
            }
            sb.Append(']');
            return Write(buf, cap, sb.ToString());
        }
    }

    // ---------- copiar ----------

    // Empieza una tirada: «source» hacia las raíces de «dests» (separadas por \n).
    // Devuelve 0 y arranca la bomba de eventos, o -1 con el motivo en «err».
    [UnmanagedCallersOnly(EntryPoint = "Xpress_Copy")]
    public static unsafe int Copy(byte* sourcePtr, byte* destsPtr, byte* err, int cap)
    {
        var source = Read(sourcePtr);
        var dests = Read(destsPtr)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(d => d.Length > 0)
            .ToArray();
        if (source.Length == 0 || dests.Length == 0)
            return WriteErr(err, cap, "Falta el origen o los destinos.");

        lock (Gate)
        {
            try
            {
                engine ??= CopyEngine.Create(new EngineOptions { Culture = CultureInfo.CurrentUICulture });
                job = engine.Copy(source, to: dests);
                StartPump(engine, job);
                return 0;
            }
            catch (Exception e)
            {
                return WriteErr(err, cap, e.Message);
            }
        }
    }

    // JSON: {"none":true} o {"percent":12.5,"files":10,"completed":6,"failed":0,
    //        "skipped":0,"running":1,"pending":3,"bytes":100,"bytesDone":50,
    //        "finished":false,"paused":false}
    [UnmanagedCallersOnly(EntryPoint = "Xpress_Progress")]
    public static unsafe int Progress(byte* buf, int cap)
    {
        lock (Gate)
        {
            var j = job;
            if (j == null) return Write(buf, cap, "{\"none\":true}");
            var p = j.GetProgress();
            var sb = new StringBuilder("{")
              .Append("\"percent\":").Append(p.Percent.ToString("0.0", CultureInfo.InvariantCulture))
              .Append(",\"files\":").Append(p.Files)
              .Append(",\"completed\":").Append(p.FilesCompleted)
              .Append(",\"failed\":").Append(p.FilesFailed)
              .Append(",\"skipped\":").Append(p.FilesSkipped)
              .Append(",\"running\":").Append(p.FilesRunning)
              .Append(",\"pending\":").Append(p.FilesPending)
              .Append(",\"bytes\":").Append(p.Bytes)
              .Append(",\"bytesDone\":").Append(p.BytesCompleted + p.BytesSettled + p.BytesWriting)
              .Append(",\"finished\":").Append(p.IsFinished ? "true" : "false")
              .Append(",\"paused\":").Append(engine?.IsPaused == true ? "true" : "false")
              .Append('}');
            return Write(buf, cap, sb.ToString());
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "Xpress_Cancel")]
    public static void Cancel()
    {
        lock (Gate) job?.Cancel();
    }

    [UnmanagedCallersOnly(EntryPoint = "Xpress_Pause")]
    public static void Pause()
    {
        lock (Gate) engine?.Pause();
    }

    [UnmanagedCallersOnly(EntryPoint = "Xpress_Resume")]
    public static void Resume()
    {
        lock (Gate) engine?.Resume();
    }

    // ---------- registro de eventos ----------

    // JSON: ["línea 1","línea 2", …] con las últimas «LogMax» líneas del motor.
    [UnmanagedCallersOnly(EntryPoint = "Xpress_Log")]
    public static unsafe int LogDump(byte* buf, int cap)
    {
        lock (Gate)
        {
            var sb = new StringBuilder("[");
            var first = true;
            foreach (var line in Log)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append('"').Append(Esc(line)).Append('"');
            }
            sb.Append(']');
            return Write(buf, cap, sb.ToString());
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "Xpress_Dispose")]
    public static void Dispose()
    {
        lock (Gate)
        {
            pump?.Cancel();
            pump = null;
            job = null;
            var e = engine;
            engine = null;
            Log.Clear();
            if (e != null) _ = e.DisposeAsync().AsTask();
        }
    }

    // ---------- interior ----------

    private static void StartPump(CopyEngine eng, CopyJob j)
    {
        pump?.Cancel();
        pump = new CancellationTokenSource();
        var ct = pump.Token;
        _ = PumpAsync(eng, j, ct);
        _ = j.Completion.ContinueWith(
            t => Remember(t.IsFaulted ? t.Exception?.Message ?? "La tirada falló." : eng.Describe(new JobFinished(j.Id, t.Result))),
            CancellationToken.None);
    }

    private static async Task PumpAsync(CopyEngine eng, CopyJob j, CancellationToken ct)
    {
        try
        {
            await foreach (var e in j.ReadEventsAsync(ct))
                Remember(eng.Describe(e));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Remember(ex.Message); }
    }

    private static void Remember(string line)
    {
        lock (Gate)
        {
            Log.Enqueue(line);
            while (Log.Count > LogMax) Log.Dequeue();
        }
    }

    private static unsafe string Read(byte* ptr) =>
        ptr == null ? string.Empty : Marshal.PtrToStringUTF8((nint)ptr) ?? string.Empty;

    private static unsafe int Write(byte* buf, int cap, string s)
    {
        if (buf == null || cap <= 0) return -1;
        Span<byte> span = new(buf, cap);
        if (Encoding.UTF8.GetMaxByteCount(s.Length) > cap) return -1;
        var n = Encoding.UTF8.GetBytes(s, span);
        if (n < cap) span[n] = 0;
        return n;
    }

    private static unsafe int WriteErr(byte* err, int cap, string message)
    {
        Write(err, cap, message);
        return -1;
    }

    private static string Esc(string s) => s
        .Replace("\\", "\\\\")
        .Replace("\"", "\\\"")
        .Replace("\n", "\\n")
        .Replace("\r", "");
}
