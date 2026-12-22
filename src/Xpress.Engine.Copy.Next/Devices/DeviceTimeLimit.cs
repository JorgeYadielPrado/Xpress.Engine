namespace Xpress.Engine.Copy.Next;

/// <summary>Cuánto se le da a un aparato para contestar.</summary>
internal static class DeviceTimeLimit
{
    /// <summary>Lo más lento que se le supone a uno que funciona. Por debajo, está colgado.</summary>
    private const double SlowestBytesPerSecond = 512 * 1024;

    /// <summary>
    /// El plazo de una operación que mueve esos bytes: el de no contestar más lo que tardaría uno muy lento. Asegurar un
    /// fichero grande en una memoria lenta puede llevar minutos, y no está colgada.
    /// </summary>
    public static TimeSpan LimitFor(TimeSpan silence, long bytes) => silence + TimeSpan.FromSeconds(Math.Max(0, bytes) / SlowestBytesPerSecond);
}
