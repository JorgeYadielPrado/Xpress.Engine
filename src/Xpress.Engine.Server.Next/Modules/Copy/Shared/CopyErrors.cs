using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared;

/// <summary>Los errores previstos de copiar. Los que da el motor van por <see cref="CopyErrorHandler"/>.</summary>
internal sealed class CopyErrors(ServerTexts texts)
{
    public Error CopyNotFound => texts.NotFound(nameof(CopyNotFound));

    public Error DeviceNotFound => texts.NotFound(nameof(DeviceNotFound));

    public Error NoUnfinishedCopy => texts.NotFound(nameof(NoUnfinishedCopy));

    public Error ReaderNotFound => texts.NotFound(nameof(ReaderNotFound));

    public Error SessionNotFound => texts.NotFound(nameof(SessionNotFound));

    public Error SessionNameExists => texts.Error(StatusCodes.Status409Conflict, nameof(SessionNameExists));

    public Error SessionNameInvalid => texts.Error(StatusCodes.Status400BadRequest, nameof(SessionNameInvalid));

    public Error TargetNotFound => texts.NotFound(nameof(TargetNotFound));
}
