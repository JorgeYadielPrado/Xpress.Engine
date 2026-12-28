using Xpress.Engine.Copy;
using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Features.Devices;

/// <summary>Cambia lo que venga de un dispositivo, y lo recuerda para cuando vuelva.</summary>
internal sealed class UpdateDevice : IEndpoint
{
    /// <param name="Kind">Qué es. Las carpetas que se crean en él cambian ya; cómo se copia, al volver a conectarlo, y cómo se mira, al arrancar otra vez.</param>
    /// <param name="Alias">El nombre que se le pone; vacío, se le quita.</param>
    /// <param name="Visible">Es un destino en cuanto se conecta.</param>
    /// <param name="CanDelete">Se puede borrar en él.</param>
    /// <param name="CanMove">Se puede mover lo que hay en él; si no, solo se copia. Mover borra el original: también hace falta que se pueda borrar.</param>
    /// <param name="ReadsAhead">Se lee algo de él por adelantado; cuánto, lo dice su tipo.</param>
    internal sealed record Request(DeviceKind? Kind = null, string? Alias = null, bool? Visible = null, bool? CanDelete = null, bool? CanMove = null, bool? ReadsAhead = null);

    public void Map(IEndpointRouteBuilder api) => api.MapPatch("/devices", HandleAsync)
        .WithName("updateDevice").WithSummary("Changes the kind, the alias, or what is allowed on a device; it is remembered.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(string id, Request request, SeenDevices devices, DeviceAliases aliases, DeviceChoices choices, DeviceAttacher attacher, DeviceWatcher watcher, CopyEngine engine, FileExplorer explorer)
    {
        var found = devices.Find(id);
        if (!found.Ok)
        {
            return found.Error;
        }

        var info = found.Data.Info;
        await choices.ChangeAsync(id, c => c with
        {
            Kind = request.Kind is null ? c.Kind : request.Kind == info.Kind ? null : request.Kind,
            Visible = request.Visible ?? c.Visible,
            CanDelete = request.CanDelete ?? c.CanDelete,
            CanMove = request.CanMove ?? c.CanMove,
            ReadsAhead = request.ReadsAhead ?? c.ReadsAhead,
        });
        List<CopyTarget> targets = [.. (await engine.SnapshotAsync()).Targets.Where(t => found.Data.Holds(t.Root) && DeviceLabels.KindIn(t.Labels) is not null).Select(t => engine.Target(t.Id))];
        if (request.Alias is not null)
        {
            await aliases.NameAsync(found.Data, TargetMark.CleanAlias(request.Alias));
        }
        else if (request.Visible == false && found.Data.Alias is { } its)
        {
            await aliases.NameAsync(found.Data, its);   // deja de ser destino: nadie más mirará su marca
        }

        if (devices.Find(id) is { Ok: true, Data: { } device })
        {
            foreach (var target in targets)
            {
                target.SetLabels(DeviceLabels.Of(device));
                target.SetAlias(device.Alias);
            }
            attacher.Retry(device);
            if (request.ReadsAhead is not null)
            {
                await explorer.SetAheadAsync(info.Root, device.ReadsAhead);
            }
        }
        watcher.LookNow();
        return Result.Done;
    }
}
