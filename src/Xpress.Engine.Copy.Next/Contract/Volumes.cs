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
