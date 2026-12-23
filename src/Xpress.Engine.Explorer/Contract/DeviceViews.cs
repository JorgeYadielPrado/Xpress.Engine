namespace Xpress.Engine.Explorer;

/// <summary>De qué tipo es un dispositivo, para saber cómo se mira. Lo dice la app, que es quien los detecta.</summary>
internal enum DeviceType
{
    /// <summary>Un disco, interno o externo, o un recurso de red.</summary>
    Disk,

    /// <summary>Una memoria USB o una tarjeta.</summary>
    Memory,

    /// <summary>Un celular o una tableta.</summary>
    Phone,
}

/// <summary>Cómo se mira cada tipo de dispositivo.</summary>
internal sealed record DeviceViews
{
    public DiskView Disk { get; init; } = new();

    public DiskView Memory { get; init; } = new();

    /// <summary>Por defecto en modo virtual: hacen una sola cosa a la vez.</summary>
    public DiskView Phone { get; init; } = new() { FromMemory = true };

    public DiskView For(DeviceType type) => type switch { DeviceType.Memory => Memory, DeviceType.Phone => Phone, _ => Disk };

    public DeviceViews With(DeviceType type, DiskView view) => type switch
    {
        DeviceType.Memory => this with { Memory = view },
        DeviceType.Phone => this with { Phone = view },
        _ => this with { Disk = view },
    };
}

/// <summary>Cuánto se lee de un dispositivo por adelantado, por detrás: después se entra al momento y se sabe cuánto ocupa cada carpeta.</summary>
internal enum Ahead
{
    /// <summary>Nada: cada carpeta se lee al entrar.</summary>
    Off,

    /// <summary>Solo la raíz.</summary>
    Root,

    /// <summary>La carpeta que se abre y un nivel más, se esté donde se esté.</summary>
    Two,

    /// <summary>Todo el dispositivo, poco a poco.</summary>
    Full,
}

/// <summary>Cómo va lo que se lee por adelantado.</summary>
/// <param name="Depth">Lo que toca leer en ese dispositivo.</param>
/// <param name="Folders">Las carpetas que se conocen.</param>
/// <param name="Pending">Las que faltan, de las que ya se sabe que están. Cero: acabó, o no ha empezado.</param>
internal sealed record AheadState(Ahead Depth, int Folders, int Pending);
