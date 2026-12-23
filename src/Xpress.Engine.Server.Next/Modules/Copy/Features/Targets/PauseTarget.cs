using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Targets;

/// <summary>Pausa un destino: lo que escribe espera en el mismo byte. Los demás siguen.</summary>
internal sealed class PauseTarget : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/pause", HandleAsync)
        .WithName("pauseTarget").WithSummary("Pauses a target; the others go on.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(int id, TargetFinder targets, CopyEngine engine, SettingsStore settings)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok) return target.Error;
        var kind = DeviceLabels.KindIn((await engine.SnapshotAsync()).Targets.FirstOrDefault(t => t.Id == target.Data.Id)?.Labels);
        target.Data.Pause(kind == DeviceKind.Phone ? settings.Current.Devices.PhonePause : PauseAt.Now);
        return Result.Done;
    }
}
