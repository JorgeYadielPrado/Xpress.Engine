namespace Xpress.Engine.Convert;

/// <summary>Un fichero que convertir.</summary>
/// <param name="Source">Su ruta completa.</param>
/// <param name="Output">La ruta completa del resultado, con su extensión. Su carpeta se crea si hace falta.</param>
/// <param name="AudioTracks">
/// Qué pistas de sonido (<see cref="AudioTrack.Id"/>) y en qué orden: la primera es la que suena al abrirlo. Null, lo que diga el perfil; vacía,
/// sin sonido. Un MP3 solo lleva una: la primera.
/// </param>
/// <param name="SubtitleTracks">
/// Qué subtítulos (<see cref="SubtitleTrack.Id"/>) y en qué orden: el primero es el que sale al abrirlo o, si el perfil los pega, el que se pega.
/// Null, lo que diga el perfil; vacía, ninguno.
/// </param>
/// <param name="Overwrite">Si ya hay uno con ese nombre, se cambia por el nuevo cuando está terminado.</param>
/// <param name="ProfileName">Cómo llama al perfil quien lo pide. Solo se guarda para enseñarlo.</param>
internal sealed record ConvertRequest(
    string Source, string Output, ConvertProfile Profile,
    IReadOnlyList<string>? AudioTracks = null, IReadOnlyList<string>? SubtitleTracks = null, bool Overwrite = false, string? ProfileName = null);

/// <summary>Lo que ocupará.</summary>
/// <param name="IsExact">Con una tasa fija se sabe; por calidad, depende de lo que se vea y es una idea.</param>
internal sealed record SizeEstimate(long Bytes, bool IsExact);

/// <summary>Lo que se sabe de un fichero antes de convertirlo.</summary>
/// <param name="AudioTracks">Las pistas que irían, la principal primero.</param>
/// <param name="SubtitleTracks">Los subtítulos que irían, el principal primero.</param>
/// <param name="Problem">Por qué no se puede; null si se puede.</param>
/// <param name="Detail">Lo que dijo FFmpeg, si dijo algo.</param>
internal sealed record Analysis(
    MediaFile? Media,
    SizeEstimate? Estimate = null,
    IReadOnlyList<string>? AudioTracks = null,
    IReadOnlyList<string>? SubtitleTracks = null,
    ConvertProblem? Problem = null,
    string? Detail = null);
