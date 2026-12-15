using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy;

/// <summary>La foto del engine para la interfaz: destinos, lectores, RAM y salud.</summary>
public sealed partial class CopyEngine
{
    /// <summary>Foto del estado actual, para pintar una interfaz.</summary>
    public EngineSnapshot GetSnapshot()
    {
        List<TargetSnapshot> targets;
        List<DeviceIndex?> indexes;
        List<ReaderSnapshot> readers;
        long ramInUse, ramCapacity, ramRetained;
        bool paused;
        EngineHealthInfo health;
        lock (Sync)
        {
            indexes = new List<DeviceIndex?>(_state.Targets.Count);
            targets = _state.Targets.Select(t =>
            {
                indexes.Add(_explorer.IndexOf(t));
                var deliveries = t.Work.Deliveries;
                var done = deliveries.CompletedBytes + t.Work.RunningBytes;
                // Una recopia reemplaza al fichero ya entregado: no suma a lo entregado (no es una entrega
                // nueva), pero en lo que se ve vuelve a estar por copiar. Copiar 6, borrarlos y volver a
                // tirarlos se ve como una copia normal: de 0 a 6, no de 6 a 12.
                var repeatWritten = t.Work.Running.Where(r => !r.CountsAsNew).Sum(r => r.BytesWritten);
                // Lo cancelado desde la última tirada sigue en el total: cancelar no se ve como «100 %».
                var progressTotal = deliveries.TotalBytes + t.Work.CancelledRecentBytes;
                var progressDone = Math.Clamp(done - t.Work.RepeatBytesOpen + repeatWritten, 0, progressTotal);
                var remaining = RemainingBytes(t);
                var freeNow = t.Work.FreeNow(t.Speed.Written);
                // La ETA sale de la media, no de la instantánea: así no salta con la caché del sistema.
                TimeSpan? eta = t.Speed.Average > 1 && remaining > 0 ? TimeSpan.FromSeconds(remaining / t.Speed.Average) : null;
                return new TargetSnapshot
                {
                    Id = t.Id,
                    Root = t.Root,
                    Alias = t.Alias,
                    IsIsolated = t.IsIsolated,
                    IsPaused = t.IsPaused,
                    IsPausing = t.IsPausing,
                    IsConnected = t.IsConnected,
                    Priority = t.Priority,
                    BytesDone = done,
                    BytesTotal = deliveries.TotalBytes,
                    FilesDone = deliveries.FilesDone,
                    FilesTotal = deliveries.FilesTotal,
                    ProgressDone = progressDone,
                    ProgressTotal = progressTotal,
                    BytesRemaining = remaining,
                    FilesFailed = t.Work.FilesFailed,
                    FilesSkipped = t.Work.FilesSkipped,
                    FilesRecopied = t.Work.FilesRecopied,
                    FilesRecopying = t.Work.RepeatsOpen,
                    FilesCancelled = t.Work.FilesCancelled,
                    FilesCancelledRecent = t.Work.CancelledRecentFiles,
                    FilesDeleted = t.Work.FilesDeleted,
                    FilesMoved = t.Work.FilesMoved,
                    FilesNoRoom = t.Work.NoRoom.Count,
                    BytesNoRoom = t.Work.NoRoom.Bytes,
                    BytesPerSecond = t.Speed.Average,
                    CurrentBytesPerSecond = t.Speed.Current,
                    Eta = eta,
                    Elapsed = t.Speed.WorkingTime,
                    Running = [.. t.Work.Running.OrderBy(r => r.Id).Select(r => new RunningFile(r.Id, RelativeOf(r), r.BytesWritten, r.File.Length, r.Writing))],
                    RamInUse = t.IsolatedBudget?.InUse ?? t.Work.SharedQueued,
                    RamLimit = t.IsolatedBudget?.Capacity ?? Ram.SharedRamWithExtraOf(t),
                    FreeBytes = freeNow,
                    FreeAfter = freeNow - remaining,
                };
            }).ToList();
            // Lo que le queda a cada lector: cada fichero de origen una vez, aunque vaya a varios destinos.
            static ReaderSnapshot WithPending(ReaderStats stats, TransferQueue pending) => stats.Snapshot(pending.Bytes, pending.Files);
            readers = [
                .. _readers.Live.Select(r => WithPending(r.Stats, r.Pending)),
                .. _state.Targets.Where(t => t.Work.Isolated is not null).Select(t => WithPending(t.Work.Isolated!.Stats, t.Work.Isolated!.Pending))];

            ramInUse = Ram.Shared.InUse;
            ramCapacity = Ram.Shared.Capacity;
            ramRetained = Ram.Shared.Pool.RetainedBytes
                + _state.Targets.Sum(t => t.IsolatedBudget?.Pool.RetainedBytes ?? 0);
            paused = IsPaused;
            health = Health;
        }

        // El estado del índice se lee fuera del candado: su lector de fondo también puede necesitarlo.
        for (var i = 0; i < targets.Count; i++)
            if (indexes[i] is { } index) targets[i] = targets[i] with { Index = index.State };
        return new EngineSnapshot(targets, ramInUse, ramCapacity, readers, paused, health, ramRetained);
    }
}
