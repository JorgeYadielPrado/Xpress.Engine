using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Shares;

/// <summary>Añade una carpeta de red: sale con los dispositivos en cuanto responda.</summary>
internal sealed class AddShare : IEndpoint
{
    /// <param name="Path">«\\servidor\recurso», o la carpeta en la que está montada.</param>
    internal sealed record Request(string Path);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/shares", HandleAsync)
        .WithName("addShare").WithSummary("Adds a network folder; it shows up as a device as soon as it answers.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static async Task<Result<List<ShareView>>> HandleAsync(Request request, NetworkShares shares, CopyErrors errors)
    {
        var path = Path.TrimEndingDirectorySeparator(request.Path.Trim());
        if (DevicePath.IsAddress(path))
        {
            return errors.ShareIsAddress;
        }

        if (!Path.IsPathFullyQualified(path))
        {
            return errors.ShareNotFull;
        }

        if (File.Exists(path))
        {
            return errors.ShareIsFile;
        }

        if (!await shares.AddAsync(path))
        {
            return errors.ShareExists;
        }

        return ShareView.Of(shares);
    }
}
