namespace Xpress.Engine.Observer;

/// <summary>Qué le pasó a algo.</summary>
internal enum ChangeKind
{
    /// <summary>Antes no estaba. Un fichero puede estar aún creciendo.</summary>
    Appeared,

    /// <summary>Cambió lo que tiene dentro, su tamaño o su fecha.</summary>
    Changed,

    /// <summary>Ya no está. De una carpeta se dice ella, y no siempre lo de dentro.</summary>
    Gone,

    /// <summary>Cambió de nombre o de sitio, sin salir de lo que se observa (<see cref="Change.From"/>).</summary>
    Renamed,

    /// <summary>Hubo tantos cambios que se perdió la cuenta: no se sabe cómo está nada de lo que hay ahí.</summary>
    Lost,
}

/// <summary>Un cambio. Dice que pasó, no quién lo hizo: también sale lo que hace la propia app.</summary>
/// <param name="Root">La carpeta que se observa.</param>
/// <param name="Path">Su ruta completa. En <see cref="ChangeKind.Lost"/>, la de la carpeta que se observa.</param>
/// <param name="From">Al cambiar de nombre, la de antes.</param>
internal sealed record Change(string Root, ChangeKind Kind, string Path, string? From = null);

/// <summary>Cómo se observa.</summary>
internal sealed record ObserverOptions
{
    /// <summary>Cuánto se juntan los cambios antes de contarlos: borrar mil ficheros es una noticia, no mil. Por defecto 300 ms.</summary>
    public TimeSpan Gather { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>Cuántos cambios se guardan como mucho antes de contarlos; con más se dice <see cref="ChangeKind.Lost"/>. Por defecto 20.000.</summary>
    public int MostGathered { get; init; } = 20_000;

    /// <summary>Lo que no se cuenta, por su nombre: ficheros a medias, marcas, basura del sistema. Por defecto, se cuenta todo.</summary>
    public Func<string, bool> Ignores { get; init; } = _ => false;
}
