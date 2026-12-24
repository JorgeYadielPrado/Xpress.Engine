namespace Xpress.Engine.Server.Shared;

/// <summary>Lo pesado que se está haciendo en los discos. Lo dice quien copia; lo pregunta quien puede esperar.</summary>
internal interface IDiskTraffic
{
    /// <summary>Espera a que en el disco de esa ruta no se copie nada. Con una copia larga deja pasar uno de vez en cuando: poco a poco, también se acaba.</summary>
    public Task WaitQuietAsync(string path, CancellationToken cancel);
}
