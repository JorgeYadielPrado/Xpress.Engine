namespace Xpress.Engine.Server.Next;

/// <summary>Con qué arranca el servidor.</summary>
/// <param name="Port">Dónde escucha, solo en este equipo. 0: uno libre.</param>
/// <param name="DataFolder">Dónde guarda lo suyo cada módulo.</param>
internal sealed record ServerOptions(int Port, string DataFolder)
{
    /// <summary>La carpeta de datos de siempre. Hasta el corte no es la de la app de hoy: lo que hay en ella tiene otra forma.</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Xpress Engine Next");
}
