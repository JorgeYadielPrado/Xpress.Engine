namespace Xpress.Engine.Host.Services;

/// <summary>Carpetas de datos del servidor, todas dentro de <see cref="Settings.DataDir"/>.</summary>
internal static class ServerPaths
{
    /// <summary>Historial del día: el engine anota cada fichero copiado o fallido (aaaa-mm-dd.jsonl).</summary>
    public static string HistoryDir => Path.Combine(Settings.DataDir, "historial");   // nombre de carpeta ya guardado en disco: no es un texto

    /// <summary>Registro de lo que se ve en la interfaz, un .log por día.</summary>
    public static string LogDir => Path.Combine(Settings.DataDir, "registro");   // nombre de carpeta ya guardado en disco: no es un texto

    /// <summary>Donde se dejan las exportaciones: Descargas o, si no existe, la carpeta del usuario.</summary>
    public static string DownloadsFolder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Directory.Exists(Path.Combine(home, "Downloads")) ? Path.Combine(home, "Downloads") : home;
    }
}
