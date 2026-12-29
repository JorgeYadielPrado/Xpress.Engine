using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Marker;

/// <summary>
/// La marca de sesión de cada destino, y en ella su alias y la nota del cliente. Se deja en cuanto se conecta; si ya trae otra, antes del
/// primer fichero. Con ella se le reconoce al volver: eso lo decide <see cref="TargetDoor"/>.
/// </summary>
internal sealed class MarkerFeature(TargetRegistry targets)
{
    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, turn) =>
        {
            if (f is { Online: true, Adopted: false, IsClean: true } && targets.Find(f.Id) is { IsMarked: false, Device.Can.IsFolder: true } target)
            {
                Write(target, turn);   // desde ya: si cambia de letra o lo quitan, se sabe cuál es
            }
        });
        // Desde que se le tira algo: si todo se cae antes de su primer fichero, al volver se le reconoce por ella.
        routes.Fact<PathsToPlan>((f, turn) => EnsureAll(f.Targets, turn));
        routes.Fact<TransfersQueued>((f, turn) => EnsureAll(f.Transfers.Select(q => q.Transfer.TargetId), turn));
        routes.Fact<TargetCameBack>(OnCameBack);
        routes.Fact<SessionRenewed>(OnRenewed);
        routes.Command<MarkerWritten>(OnWritten);
        routes.Fact<AliasChanged>((f, turn) =>
        {
            if (targets.Find(f.Target) is { } target)
            {
                target.Mark.IsAliasRefused = false;
                Rewrite(target, turn);
            }
        });
        routes.Command<SetNote>((c, turn) =>
        {
            if (targets.Find(c.Target) is { } target)
            {
                target.Mark.Note = c.Note;
                Rewrite(target, turn);
            }
        });
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var (id, target) in targets.All)
            {
                f.Draft.Of(id).CarriesAlias = target.CarriesAlias;
            }
        });
    }

    private void EnsureAll(IEnumerable<TargetId> ids, Turn turn)
    {
        foreach (var id in ids.Distinct())
        {
            Ensure(id, turn);
        }
    }

    private void OnCameBack(TargetCameBack back, Turn turn)
    {
        if (targets.Find(back.Target) is not { } target)
        {
            return;
        }

        Ensure(target.Id, turn);
        target.Mark.IsAliasRefused = false;
        Rewrite(target, turn);
    }

    private void Ensure(TargetId id, Turn turn)
    {
        if (targets.Find(id) is not { } target || target.IsMarked)
        {
            return;
        }

        target.Mark.IsNeeded = true;
        if (target.Mark.IsWriting || !target.IsConnected)
        {
            return;
        }

        Write(target, turn);
    }

    /// <summary>
    /// Un alias o una nota nuevos se llevan a la marca que ya está. Sin marca todavía, irán con ella; sin el aparato, cuando vuelva. A uno que
    /// trae la de otra copia, un alias se le escribe ya, sin quitarle esa copia.
    /// </summary>
    private static void Rewrite(Target target, Turn turn)
    {
        var mark = target.Mark;
        if (target.IsConnected && !mark.IsWriting && ((mark.IsOnDevice && mark.Note is not null) || (target.Marked is not null && mark.Alias != target.Alias && !mark.IsAliasRefused)))
        {
            Write(target, turn, mark.IsOnDevice ? null : mark.Brought);
        }
    }

    private static void Write(Target target, Turn turn, Guid? brought = null)
    {
        var session = brought ?? target.Session;
        target.Mark.IsWriting = true;
        turn.Run(new WriteMarker(target.Id, target.Device.Root, session, target.Alias, target.Mark.Note));
    }

    private void OnWritten(MarkerWritten written, Turn turn)
    {
        var asked = written.Asked;
        if (targets.Find(asked.Target) is not { } target)
        {
            return;
        }

        target.Mark.IsWriting = false;
        // Si el aparato no los guarda, no se insiste: ni el alias ni la nota frenan nada.
        target.Mark.IsAliasRefused = !written.Written && asked.Alias == target.Alias;
        if (written.Written)
        {
            target.Mark.Alias = asked.Alias;
        }

        if (target.Mark.Note == asked.Note && target.IsConnected)
        {
            target.Mark.Note = null;
        }

        if (asked.Session == target.Mark.Brought)
        {
            if (target.Mark.IsNeeded)
            {
                Ensure(target.Id, turn);   // se le tiró algo mientras
            }
            else
            {
                Rewrite(target, turn);
            }

            return;
        }

        if (asked.Session != target.Session)
        {
            Ensure(target.Id, turn);   // empezó otra sesión mientras se escribía
            return;
        }
        if (!target.Mark.IsOnDevice)
        {
            FirstWritten(target, written.Written, turn);
        }

        Rewrite(target, turn);
    }

    private static void FirstWritten(Target target, bool isThere, Turn turn)
    {
        if (isThere)
        {
            target.Mark.Placed();
            turn.Publish(new MarkerPlaced(target.Id));
        }
        // No la admite (lleno, solo lectura): se sigue sin ella. Si se acaba de ir, ya se verá al volver.
        else if (target is { IsConnected: true, Mark.IsNeeded: true })
        {
            target.Mark.Refused();
        }

        turn.Publish(TargetReadiness.Of(target));
    }

    /// <summary>Sesión nueva: su marca se reescribe (ya, si el dispositivo está y la tuvo; si no, antes del próximo fichero).</summary>
    private void OnRenewed(SessionRenewed renewed, Turn turn)
    {
        if (targets.Find(renewed.Target) is not { } target)
        {
            return;
        }

        turn.Publish(TargetReadiness.Of(target));
        if (target.Mark.WasEver)
        {
            Ensure(renewed.Target, turn);
        }
    }
}
