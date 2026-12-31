namespace Xpress.Engine.Server.Modules.Copy.Shared;

/// <summary>Dónde guarda copiar cada cosa.</summary>
internal sealed record CopyFolders(string Root)
{
    public string Settings => Path.Combine(Root, "settings.json");

    /// <summary>Lo elegido para cada dispositivo.</summary>
    public string Devices => Path.Combine(Root, "devices.json");

    /// <summary>De qué volumen es cada id.</summary>
    public string Volumes => Path.Combine(Root, "volumes.json");

    /// <summary>El id de cada uuid.</summary>
    public string Uuids => Path.Combine(Root, "uuids.json");

    /// <summary>Las carpetas de red.</summary>
    public string Shares => Path.Combine(Root, "shares.json");

    /// <summary>Lo que otro equipo puede leer de este.</summary>
    public string Given => Path.Combine(Root, "given.json");

    public string Favorites => Path.Combine(Root, "favorites.json");

    /// <summary>Lo último que se copió.</summary>
    public string Recent => Path.Combine(Root, "recent.json");

    /// <summary>Lo que se está copiando: lo escribe el motor.</summary>
    public string Session => Path.Combine(Root, "session.json");

    /// <summary>Lo que quedó de la vez anterior.</summary>
    public string Previous => Path.Combine(Root, "previous.json");

    /// <summary>Las guardadas con nombre.</summary>
    public string Sessions => Path.Combine(Root, "sessions");

    /// <summary>Un fichero por día.</summary>
    public string History => Path.Combine(Root, "history");
}
