namespace Xpress.Engine.Convert;

/// <summary>Un fichero que se prepara para convertir: lo elegido para él y lo que se sabe.</summary>
/// <param name="Relative">Desde la carpeta que se pidió, con ella incluida.</param>
/// <param name="IsReady">Se puede mandar ya: vale, o aún no se ha mirado y su perfil no deja fuera nada.</param>
/// <param name="Analysis">Lo último que se supo, aunque se esté mirando otra vez; null si aún nada.</param>
internal sealed record Draft(string Source, string Relative, long Length, DraftChoice Choice, DraftState State, bool IsReady, Analysis? Analysis);

/// <summary>Lo elegido a mano para un fichero.</summary>
/// <param name="Profile">El nombre de su perfil; null, el de todos.</param>
/// <param name="AudioTracks">Null, las que toquen por el perfil.</param>
/// <param name="SubtitleTracks">Null, los que toquen por el perfil.</param>
/// <param name="IsForced">Se convierte aunque el perfil lo deje fuera por lo que ocupará.</param>
/// <param name="Notes">Lo que quien lo pide quiera guardar con él. Aquí no se mira.</param>
internal sealed record DraftChoice(
    string? Profile = null, IReadOnlyList<string>? AudioTracks = null, IReadOnlyList<string>? SubtitleTracks = null, bool IsForced = false, string? Notes = null);

internal enum DraftState
{
    /// <summary>Aún se está mirando, o espera a que se mire.</summary>
    Reading,
    Good,

    /// <summary>Pasaría de lo que admite el perfil.</summary>
    TooBig,

    /// <summary>Ahorraría menos de lo que pide el perfil.</summary>
    LittleSaving,
    Impossible,
}

/// <summary>Un perfil y lo que deja fuera.</summary>
/// <param name="LargestBytes">Lo que no puede pasar de esto; null, da igual.</param>
/// <param name="LeastSaving">El tanto por ciento que hay que ahorrar; null, da igual.</param>
internal sealed record DraftProfile(ConvertProfile Profile, long? LargestBytes = null, int? LeastSaving = null);

/// <summary>Los perfiles con los que se prepara, por el nombre que les ponga quien los usa.</summary>
/// <param name="Common">El de los que no tienen uno suyo; null, el de serie.</param>
internal sealed record DraftProfiles(string? Common, IReadOnlyDictionary<string, DraftProfile> All);

/// <summary>Lo que cambió en la lista.</summary>
/// <param name="IsAll">Es la lista entera: lo de antes no cuenta.</param>
/// <param name="Drafts">Los nuevos, que van al final, y los que cambiaron.</param>
/// <param name="Gone">Los que ya no están. Se quitan antes de poner los otros.</param>
internal sealed record DraftNews(bool IsAll, string? Common, IReadOnlyList<Draft> Drafts, IReadOnlyCollection<string> Gone);
