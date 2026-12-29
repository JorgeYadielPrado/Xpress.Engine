using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Inventory;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Marker;
using Xpress.Engine.Copy.Features.Move;
using Xpress.Engine.Copy.Features.NoRoom;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Features.WorkList;

namespace Xpress.Engine.Copy.Features.Session;

/// <summary>
/// La sesión guardada: cuando algo cambia se guarda, como mucho una vez por
/// <see cref="EngineTimings.JournalDelay"/> (más espaciado si guardarla cuesta), y una última vez al cerrar,
/// antes de cortar nada. No sabe qué hay que guardar: cada feature apunta lo suyo (<see cref="Collecting"/>).
/// </summary>
internal sealed class SessionFeature(EngineTimings timings, bool journal)
{
    // Guardar nunca ocupa más de una décima parte del tiempo.
    private const int _spacing = 10;

    private bool _dirty;
    private bool _busy;       // esperando el margen o guardando
    private bool _closed;
    private TimeSpan _took;

    public void Register(Routes routes)
    {
        routes.Request<CollectSession, SessionDraft>((r, turn) =>
        {
            _closed |= r.Closing;
            if (r.ToSave)
            {
                _dirty = false;
            }

            var draft = new SessionDraft();
            turn.Publish(new Collecting(draft));
            return draft;
        });
        routes.Command<SaveDue>((_, turn) =>
        {
            if (!_closed)
            {
                turn.Run(new SaveSession());
            }
        });
        routes.Command<SessionSaved>((saved, turn) =>
        {
            _busy = false;
            _took = saved.Took;
            if (!saved.Saved)
            {
                _dirty = true;
            }

            if (_dirty)
            {
                Changed(turn);
            }
        });

        On<PathsToPlan>(routes);
        On<FixedToPlan>(routes);
        On<FilesTaken>(routes);
        On<TransfersQueued>(routes);
        On<TransferEnded>(routes);
        On<SessionRenewed>(routes);
        On<AliasChanged>(routes);
        On<TargetLabeled>(routes);
        On<TargetRestored>(routes);
        On<TargetCameBack>(routes);
        On<MarkerPlaced>(routes);
        On<DeliveredChanged>(routes);
        On<WorkRemoved>(routes);
        On<WorkReordered>(routes);
        On<MovedFirst>(routes);
        On<NoRoomDropped>(routes);
        On<SourceSwitched>(routes);
        On<SourceGone>(routes);
        On<SourceStays>(routes);
    }

    private void On<T>(Routes routes) where T : class, IFact => routes.Fact<T>((_, turn) => Changed(turn));

    private void Changed(Turn turn)
    {
        _dirty = true;
        if (!journal || _busy || _closed)
        {
            return;
        }

        _busy = true;
        turn.After(_took * _spacing > timings.JournalDelay ? _took * _spacing : timings.JournalDelay, new SaveDue());
    }
}
