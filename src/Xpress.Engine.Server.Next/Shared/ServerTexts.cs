using System.Resources;
using Xpress.Engine.Copy.Next;

[assembly: NeutralResourcesLanguage("en")]

namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Los errores del servidor. Su texto está en <c>Resources/Strings*.resx</c>, con el mismo nombre.</summary>
internal enum ErrorCode
{
    InvalidRequest,
    CopyNotFound,
    TargetNotFound,
    Unexpected,
}

/// <summary>Los textos del servidor, en el idioma del motor.</summary>
internal sealed class ServerTexts(CopyEngine engine)
{
    private static readonly ResourceManager Strings = new("Xpress.Engine.Server.Next.Resources.Strings", typeof(ServerTexts).Assembly);

    public ApiError Error(ErrorCode code) => new(code.ToString(), Strings.GetString(code.ToString(), engine.Culture) ?? code.ToString());
}
