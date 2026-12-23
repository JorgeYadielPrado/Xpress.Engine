using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared;

/// <summary>Los errores previstos de copiar. Los que da el motor van por <see cref="CopyErrorHandler"/>.</summary>
internal sealed class CopyErrors(ServerTexts texts)
{
    public Error ClientPageAddressUnknown => texts.Error(StatusCodes.Status400BadRequest, nameof(ClientPageAddressUnknown));

    /// <summary>No se pudo escuchar en ese puerto.</summary>
    public Error ClientPageNotOpen(int port) => new(StatusCodes.Status409Conflict, nameof(ClientPageNotOpen), texts.Text(nameof(ClientPageNotOpen), port));

    public Error CopyNotFound => texts.NotFound(nameof(CopyNotFound));

    public Error DeleteNotAllowed => texts.Error(StatusCodes.Status409Conflict, nameof(DeleteNotAllowed));

    public Error DeviceNotFound => texts.NotFound(nameof(DeviceNotFound));

    public Error FavoriteEmpty => texts.Error(StatusCodes.Status400BadRequest, nameof(FavoriteEmpty));

    public Error FavoriteNotFound => texts.NotFound(nameof(FavoriteNotFound));

    public Error FavoritePathMissing => texts.Error(StatusCodes.Status400BadRequest, nameof(FavoritePathMissing));

    /// <summary>De esa carpeta no se sabe nada aún.</summary>
    public Error FolderNotRemembered => texts.NotFound(nameof(FolderNotRemembered));

    public Error NoUnfinishedCopy => texts.NotFound(nameof(NoUnfinishedCopy));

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
