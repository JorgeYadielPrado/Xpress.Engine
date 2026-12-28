namespace Xpress.Engine.Explorer.Devices;

/// <summary>Lo que un aparato sabe hacer y lo que no. Por defecto, como un disco.</summary>
internal sealed record DeviceTraits
{
    /// <summary>
    /// Hace una sola cosa a la vez (un celular por MTP): mientras sube un fichero no contesta a nada más. Mirar no espera; lo que haya que
    /// cambiar en él, sí, hasta que acabe ese fichero.
    /// </summary>
    public bool OneThingAtATime { get; init; }

    /// <summary>Deja mirar lo que tienen dentro sus ficheros (sumas, comparar contenidos). Copiar desde él es otra cosa: lo lee el motor.</summary>
    public bool LetsRead { get; init; } = true;

    /// <summary>Puede cambiar algo de carpeta sin copiarlo. Si no, solo de nombre, y de él se copia sin quitarle nada.</summary>
    public bool MovesAcrossFolders { get; init; } = true;

    /// <summary>Guarda la fecha de lo que se le copia. Si no, la que dice no sirve para saber si es el mismo fichero: solo el tamaño.</summary>
    public bool KeepsDate { get; init; } = true;
}

/// <summary>Lo que contesta un aparato cuando se le mira sin hacerle esperar.</summary>
/// <param name="Items">Null si la carpeta no existe, o si está ocupado y no se sabe.</param>
/// <param name="IsOld">Está ocupado: es lo último que vio.</param>
/// <param name="IsBusy">Está ocupado y de esa carpeta no sabe nada.</param>
internal readonly record struct Glimpse(IReadOnlyList<Item>? Items, bool IsOld = false, bool IsBusy = false);

/// <summary>El aparato está haciendo otra cosa y no puede contestar ahora. No es un error suyo: más tarde, sí.</summary>
internal sealed class BusyException(string message) : IOException(message);
