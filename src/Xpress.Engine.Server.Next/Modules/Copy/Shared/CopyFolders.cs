namespace Xpress.Engine.Server.Next.Modules.Copy.Shared;

/// <summary>Dónde guarda copiar cada cosa.</summary>
internal sealed record CopyFolders(string Root)
{
    public string Settings => Path.Combine(Root, "settings.json");

    /// <summary>Lo elegido para cada dispositivo.</summary>
    public string Devices => Path.Combine(Root, "devices.json");

    /// <summary>Las carpetas de red.</summary>
    public string Shares => Path.Combine(Root, "shares.json");

    /// <summary>Si la página para los clientes está encendida.</summary>
    public string ClientPage => Path.Combine(Root, "client-page.json");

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
