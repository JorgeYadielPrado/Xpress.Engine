using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared;

/// <summary>Los errores previstos de copiar. Los que da el motor van por <see cref="CopyErrorHandler"/>.</summary>
internal sealed class CopyErrors(ServerTexts texts)
{
    public Error CopyNotFound => texts.NotFound(nameof(CopyNotFound));

    public Error DeleteNotAllowed => texts.Error(StatusCodes.Status409Conflict, nameof(DeleteNotAllowed));

    public Error DeviceNotFound => texts.NotFound(nameof(DeviceNotFound));

    /// <summary>De esa carpeta no se sabe nada aún.</summary>
    public Error FolderNotRemembered => texts.NotFound(nameof(FolderNotRemembered));

    public Error NoUnfinishedCopy => texts.NotFound(nameof(NoUnfinishedCopy));

    public Error OperationNotEnded => texts.Error(StatusCodes.Status409Conflict, nameof(OperationNotEnded));

    public Error OperationNotFound => texts.NotFound(nameof(OperationNotFound));

    public Error ReaderNotFound => texts.NotFound(nameof(ReaderNotFound));

    public Error SessionNotFound => texts.NotFound(nameof(SessionNotFound));

    public Error SessionNameExists => texts.Error(StatusCodes.Status409Conflict, nameof(SessionNameExists));

    public Error SessionNameInvalid => texts.Error(StatusCodes.Status400BadRequest, nameof(SessionNameInvalid));

    public Error TargetNotFound => texts.NotFound(nameof(TargetNotFound));
}
