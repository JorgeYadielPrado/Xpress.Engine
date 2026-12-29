namespace Xpress.Engine.Convert.Carrying;

/// <summary>Lo que lleva el fichero: lo que falta por convertir y lo que se preparaba.</summary>
/// <param name="XpressQueue">Su versión, que dice también de qué es el fichero.</param>
/// <param name="Stamp">De quién es ahora: cambia cada vez que alguien lo guarda o lo carga.</param>
internal sealed record CarriedQueue(int XpressQueue, Guid Stamp, IReadOnlyList<CarriedVideo> Videos, IReadOnlyList<CarriedDraft> Drafts)
{
    public const int Version = 1;
}

/// <summary>Uno de los que faltan. Las rutas «desde aquí» van desde la carpeta del fichero, con «/»; null si son de otro disco.</summary>
/// <param name="Request">Como se pidió, con las rutas del equipo que lo escribió.</param>
/// <param name="Under">Dónde sale dentro de la carpeta de lo convertido: «Cliente/a.mp4».</param>
internal sealed record CarriedVideo(ConvertRequest Request, string? SourceFromHere, string? OutputFromHere, string? ImageFromHere, string Under);

/// <summary>Uno de los que se preparaban.</summary>
/// <param name="Relative">Desde la carpeta que se pidió, con «/».</param>
/// <param name="Choice">Lo elegido, siempre con su perfil: el de todos puede ser otro en el otro equipo.</param>
internal sealed record CarriedDraft(string Source, string? SourceFromHere, string Relative, DraftChoice Choice);

/// <summary>El fichero que se tiene al día, y qué trabajo es cada uno de los suyos.</summary>
internal sealed record Followed(string Path, Guid Stamp, IReadOnlyList<FollowedVideo> Videos, IReadOnlyList<FollowedDraft> Drafts)
{
    public static Followed Nothing { get; } = new("", Guid.Empty, [], []);

    public CarriedQueue Queue => new(CarriedQueue.Version, Stamp, [.. Videos.Select(one => one.Video)], [.. Drafts.Select(one => one.Draft)]);
}

/// <param name="Id">Null si no se encontró aquí: se queda en el fichero para otro equipo.</param>
internal sealed record FollowedVideo(Guid? Id, CarriedVideo Video);

/// <param name="IsHere">Falso si no se encontró aquí: se queda en el fichero para otro equipo.</param>
internal sealed record FollowedDraft(bool IsHere, CarriedDraft Draft);
