using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.History;

/// <summary>Lo que se hizo un día (el de este equipo): los totales y cada dispositivo con sus ficheros.</summary>
internal sealed class GetDay : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/history/{day}", HandleAsync)
        .WithName("getDay").WithSummary("What was done on a day: totals, and each device with its files.")
        .Fails(StatusCodes.Status400BadRequest);

    private static Task<Result<DaySummary>> HandleAsync(DateOnly day, CopyFolders folders)
    {
        return Task.FromResult<Result<DaySummary>>(DaySummary.Of(day, DayHistory.Read(folders.History, day)));
    }
}
