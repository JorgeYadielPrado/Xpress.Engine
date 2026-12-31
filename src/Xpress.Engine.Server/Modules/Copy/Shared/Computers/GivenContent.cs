namespace Xpress.Engine.Server.Modules.Copy.Shared.Computers;

/// <summary>Cómo viaja el contenido de un fichero: tal cual, y en una cabecera, su fecha.</summary>
internal static class GivenContent
{
    public const string Type = "application/octet-stream";

    /// <summary>La fecha del fichero, en UTC y con toda su precisión; no va si no se sabe.</summary>
    public const string LastWrite = "X-Last-Write";
}
