using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared;

/// <summary>Los errores previstos de copiar. Los que da el motor van por <see cref="CopyErrorHandler"/>.</summary>
internal sealed class CopyErrors(ServerTexts texts)
{
    public Error CopyNotFound => texts.NotFound(nameof(CopyNotFound));

    public Error ReaderNotFound => texts.NotFound(nameof(ReaderNotFound));

    public Error TargetNotFound => texts.NotFound(nameof(TargetNotFound));
}
