using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy;

public sealed partial class CopyEngine
{
    /// <summary>
    /// Una frase en el idioma actual (<see cref="Culture"/>) que cuenta un evento: «foto.jpg copiado a
    /// ANA». Sirve tal cual para un registro, una notificación o un lector de pantalla. Los destinos se
    /// nombran por su alias (<see cref="Target.Alias"/>) o, sin él, por su raíz.
    /// </summary>
    public string Describe(CopyEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var t = Texts;
        return e switch
        {
            FileStarted x => t.Event(EventText.FileStarted, Name(x.Transfer), TargetName(x.Transfer.TargetId)),
            FileCompleted x => t.Event(x.IsRecopy ? EventText.FileRecopied : EventText.FileCompleted, Name(x.Transfer), TargetName(x.Transfer.TargetId)),
            FileSkipped x => t.Event(EventText.FileSkipped, Name(x.Transfer), TargetName(x.Transfer.TargetId), x.Reason),
            FileRetrying x => t.Event(EventText.FileRetrying, Name(x.Transfer), TargetName(x.Transfer.TargetId), x.Attempt, x.Reason),
            FileFailed x => t.Event(EventText.FileFailed, Name(x.Transfer), TargetName(x.Transfer.TargetId), x.Reason),
            FileCancelled x => t.Event(EventText.FileCancelled, Name(x.Transfer), TargetName(x.Transfer.TargetId)),
            FileRequeued x => t.Event(EventText.FileRequeued, Name(x.Transfer), TargetName(x.Transfer.TargetId), x.Reason),
            FilesNoRoom x => t.Event(EventText.FilesNoRoom, TargetName(x.TargetId), x.Files, t.Size(x.Bytes), t.Size(x.Free)),
            NoRoomRequeued x => t.Event(EventText.NoRoomRequeued, TargetName(x.TargetId), x.Files),
            TargetDisconnected x => t.Event(EventText.TargetDisconnected, TargetName(x.TargetId, x.Root)),
            SourceSwitched x => t.Event(EventText.SourceSwitched, x.FromFolder, x.ToFolder, x.Files),
            TargetReconnected x => t.Event(EventText.TargetReconnected, TargetName(x.TargetId, x.OldRoot), x.NewRoot),
            ReconnectAmbiguous x => t.Event(EventText.ReconnectAmbiguous, TargetName(x.NewTargetId), x.CandidateTargetIds.Count),
            SessionFound x => t.Event(EventText.SessionFound, TargetName(x.TargetId)),
            SessionReset x => t.Event(EventText.SessionReset, TargetName(x.TargetId)),
            DuplicateIdentity x => t.Event(EventText.DuplicateIdentity, TargetName(x.NewTargetId), TargetName(x.ExistingTargetId)),
            ItemFailed x => t.Event(EventText.ItemFailed, Path.GetFileName(x.Path), x.Reason),
            FileDeleted x => t.Event(EventText.FileDeleted, Path.GetFileName(x.Path), TargetName(x.TargetId)),
            FileMoved x => t.Event(EventText.FileMoved, Path.GetFileName(x.From), x.To, TargetName(x.TargetId)),
            JobFinished x => t.Event(EventText.JobFinished, x.Result.Completed, x.Result.Skipped, x.Result.Failed, x.Result.Cancelled),
            SourceRemoved x => t.Event(x.Recycled ? EventText.SourceRecycled : EventText.SourceRemoved, Path.GetFileName(x.Path)),
            SourceKept x => t.Event(EventText.SourceKept, Path.GetFileName(x.Path), x.Reason),
            // Un evento nuevo sin frase: lo vigila DescribeTests; aquí se cuenta por su nombre.
            _ => e.GetType().Name,
        };
    }

    private static string Name(TransferInfo transfer) => Path.GetFileName(transfer.SourcePath);

    private string TargetName(int id, string? root = null)
    {
        var target = Targets.FirstOrDefault(t => t.Id == id);
        return target?.Alias ?? target?.Root ?? root ?? id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
