namespace Xpress.Engine.Explorer;

/// <summary>Cómo se mira un dispositivo. Se elige por tipo (<see cref="DeviceViews"/>) y vale para todos los paneles.</summary>
internal sealed record DiskView
{
    /// <summary>
    /// Cuánto se lee por adelantado. Va por detrás, de una carpeta en una, y despacio mientras se copia. Por defecto, solo la raíz. En un
    /// dispositivo suelto se quita y se pone con <see cref="FileExplorer.SetAheadAsync"/>.
    /// </summary>
    public Ahead Ahead { get; init; } = Ahead.Root;

    /// <summary>
    /// Modo virtual: mirar y buscar salen de lo que ya se sabe, sin tocar el disco, y lo que hace la app se ve igual. Solo se lee la carpeta en
    /// la que se entra y no se conoce. Lo que cambie otro programa no se ve. Para un celular o un disco lento. Por defecto no.
    /// </summary>
    public bool FromMemory { get; init; }

    /// <summary>Carpetas que no se aprenden por adelantado, ni lo de dentro: «Android/data». Por defecto, ninguna.</summary>
    public IReadOnlyList<string> Skip { get; init; } = [];

    /// <summary>Además no se enseñan ni se busca en ellas, salvo que se pida o se copie algo dentro. Por defecto sí.</summary>
    public bool HideSkipped { get; init; } = true;
}
