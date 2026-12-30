using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Shared;

/// <summary>Los errores previstos de copiar. Los que da el motor van por <see cref="CopyErrorHandler"/>.</summary>
internal sealed class CopyErrors(ServerTexts texts)
{
    public Error ComputerNotValid => texts.Error(StatusCodes.Status400BadRequest, nameof(ComputerNotValid));

    public Error CopyNotFound => texts.NotFound(nameof(CopyNotFound));

    public Error DeleteNotAllowed => texts.Error(StatusCodes.Status409Conflict, nameof(DeleteNotAllowed));

    public Error DeviceNotFound => texts.NotFound(nameof(DeviceNotFound));

    public Error DeviceNotTarget => texts.Error(StatusCodes.Status409Conflict, nameof(DeviceNotTarget));

    public Error FavoriteEmpty => texts.Error(StatusCodes.Status400BadRequest, nameof(FavoriteEmpty));

    public Error FavoriteNotFound => texts.NotFound(nameof(FavoriteNotFound));

    public Error FavoritePathMissing => texts.Error(StatusCodes.Status400BadRequest, nameof(FavoritePathMissing));

    /// <summary>De esa carpeta no se sabe nada aún.</summary>
    public Error FolderNotRemembered => texts.NotFound(nameof(FolderNotRemembered));

    public Error MoveNotAllowed => texts.Error(StatusCodes.Status409Conflict, nameof(MoveNotAllowed));

    public Error NoUnfinishedCopy => texts.NotFound(nameof(NoUnfinishedCopy));

    public Error NoteTooLong(int longest) => new(StatusCodes.Status400BadRequest, nameof(NoteTooLong), texts.Text(nameof(NoteTooLong), longest));

    /// <summary>El otro equipo pide algo que no se le dio.</summary>
    public Error NotGiven => texts.Error(StatusCodes.Status403Forbidden, nameof(NotGiven));

    /// <summary>A otro equipo solo se le da lo que está en una carpeta de este.</summary>
    public Error OnlyFromDisks => texts.Error(StatusCodes.Status400BadRequest, nameof(OnlyFromDisks));

    public Error OperationNotEnded => texts.Error(StatusCodes.Status409Conflict, nameof(OperationNotEnded));

    public Error OperationNotFound => texts.NotFound(nameof(OperationNotFound));

    public Error PathNotFound => texts.NotFound(nameof(PathNotFound));

    public Error ReaderNotFound => texts.NotFound(nameof(ReaderNotFound));

    public Error RecentNotFound => texts.NotFound(nameof(RecentNotFound));

    public Error SessionNotFound => texts.NotFound(nameof(SessionNotFound));

    public Error SessionNameExists => texts.Error(StatusCodes.Status409Conflict, nameof(SessionNameExists));

    public Error SessionNameInvalid => texts.Error(StatusCodes.Status400BadRequest, nameof(SessionNameInvalid));

    public Error ShareExists => texts.Error(StatusCodes.Status409Conflict, nameof(ShareExists));

    public Error ShareIsAddress => texts.Error(StatusCodes.Status400BadRequest, nameof(ShareIsAddress));

    public Error ShareIsFile => texts.Error(StatusCodes.Status400BadRequest, nameof(ShareIsFile));

    public Error ShareNotFound => texts.NotFound(nameof(ShareNotFound));

    public Error ShareNotFull => texts.Error(StatusCodes.Status400BadRequest, nameof(ShareNotFull));

    public Error TargetNotFound => texts.NotFound(nameof(TargetNotFound));
}
