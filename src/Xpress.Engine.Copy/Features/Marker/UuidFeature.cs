using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Targets;

namespace Xpress.Engine.Copy.Features.Marker;

/// <summary>
/// El uuid de cada destino: se le deja escrito al conectarlo si no lo lleva, y no se cambia nunca. Con él se le reconoce al volver: eso lo
/// decide <see cref="TargetDoor"/>. No frena la copia: si no se puede escribir, se sigue sin él.
/// </summary>
internal sealed class UuidFeature(TargetRegistry targets)
{
    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, turn) => Ensure(f.Id, turn));
        routes.Fact<TargetCameBack>((f, turn) => Ensure(f.Target, turn));
        routes.Fact<UuidMissing>((f, turn) => Ensure(f.Target, turn));
        routes.Command<UuidWritten>((c, _) =>
        {
            if (c.Written && targets.Find(c.Asked.Target) is { } target && target.Uuid == c.Asked.Uuid)
            {
                target.IsNamed(c.Asked.Uuid);
            }
        });
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var (id, target) in targets.All)
            {
                f.Draft.Of(id).Uuid = target.IsUuidThere ? target.Uuid : null;
            }
        });
    }

    private void Ensure(TargetId id, Turn turn)
    {
        if (targets.Find(id) is { IsConnected: true, IsUuidThere: false, Config.SessionMarker: true, Device.Can.IsFolder: true } target)
        {
            turn.Run(new WriteUuid(id, target.Device.Root, target.ToName()));
        }
    }
}
