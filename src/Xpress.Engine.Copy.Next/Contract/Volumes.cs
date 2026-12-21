namespace Xpress.Engine.Copy.Next;

/// <summary>
/// En qué volumen está una ruta: <c>D:\</c>, <c>\\servidor\recurso\</c> o el punto de montaje en macOS
/// y Linux. Es información del sistema de ficheros, no del dispositivo.
/// </summary>
internal interface IVolumes
{
    /// <summary>La raíz del volumen de una ruta completa.</summary>
    string RootOf(string fullPath);
}

/// <summary>Los volúmenes del sistema (cada uno a su manera, en <c>Platforms/</c>).</summary>
internal sealed class SystemVolumes : IVolumes
{
    public static SystemVolumes Instance { get; } = new();

    private SystemVolumes()
    {
    }

    public string RootOf(string fullPath) => Platforms.Platform.Current.VolumeRootOf(fullPath);
}
