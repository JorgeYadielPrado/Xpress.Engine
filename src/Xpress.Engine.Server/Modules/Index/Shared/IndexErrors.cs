using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Index.Shared;

/// <summary>Los errores previstos del índice.</summary>
internal sealed class IndexErrors(ServerTexts texts)
{
    public Error PlaceNotFolder => texts.Error(StatusCodes.Status400BadRequest, nameof(PlaceNotFolder));

    public Error PlaceNotFound => texts.NotFound(nameof(PlaceNotFound));

    /// <param name="other">El que ya estaba.</param>
    public Error PlaceOverlaps(string other) => new(StatusCodes.Status409Conflict, nameof(PlaceOverlaps), texts.Text(nameof(PlaceOverlaps), other));

    public Error SearchEmpty => texts.Error(StatusCodes.Status400BadRequest, nameof(SearchEmpty));
}
