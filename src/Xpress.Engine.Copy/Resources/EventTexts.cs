using System.Globalization;

namespace Xpress.Engine.Copy;

/// <summary>La frase de cada evento, para un registro o un aviso. Quien decide algo mira el evento, nunca la frase.</summary>
internal static class EventTexts
{
    /// <param name="name">Cómo se llama un destino.</param>
    public static string Describe(CopyEvent e, CultureInfo culture, Func<TargetId, string> name)
    {
        string Say(string key, params object?[] args) => Texts.Event(key, culture, args);
        string Of(string key, TransferInfo t, params object?[] more) => Say(key, [Path.GetFileName(t.SourcePath), name(t.TargetId), .. more]);
        return e switch
        {
            FileStarted x => Of("FileStarted", x.Transfer),
            FileCompleted x => Of(x.IsRecopy ? "FileRecopied" : "FileCompleted", x.Transfer),
            FileSkipped x => Of("FileSkipped", x.Transfer, x.Reason),
            FileFailed x => Of("FileFailed", x.Transfer, x.Reason),
            FileRetrying x => Of("FileRetrying", x.Transfer, x.Attempt, x.Reason),
            FileRequeued x => Of("FileRequeued", x.Transfer, x.Reason),
            FileCancelled x => Of("FileCancelled", x.Transfer),
            FilesNoRoom x => Say("FilesNoRoom", name(x.TargetId), x.Files, Texts.Size(x.Bytes, culture)),
            FilesLeftOut x => Say(x.Files == 1 ? "FileLeftOut" : "FilesLeftOut", name(x.TargetId), x.Files, Texts.Size(x.Bytes, culture)),
            NoRoomRequeued x => Say("NoRoomRequeued", name(x.TargetId), x.Files),
            FailedRequeued x => Say("FailedRequeued", name(x.TargetId), x.Files),
            FileDeleted x => Say("FileDeleted", x.Path, name(x.TargetId)),
            FileMoved x => Say("FileMoved", x.From, x.To, name(x.TargetId)),
            SourceRemoved x => Say(x.Recycled ? "SourceRecycled" : "SourceRemoved", x.Path),
            SourceKept x => Say("SourceKept", x.Path, x.Reason),
            TargetDisconnected x => Say("TargetDisconnected", name(x.TargetId)),
            TargetReconnected x => Say("TargetReconnected", name(x.TargetId), x.NewRoot),
            EngineRecovered x => Say("EngineRecovered", name(x.TargetId), x.Files),
            PauseExpired { TargetId: { } id } => Say("PauseExpired", name(id)),
            PauseExpired { Volume: { } volume } => Say("PauseExpiredReader", volume),
            PauseExpired => Say("PauseExpiredAll"),
            SourceAvailability x => Say(x.IsAway ? "SourceAway" : "SourceBack", x.Volume),
            TargetSlow x => Say(x.IsSlow ? "TargetSlow" : "TargetResponds", name(x.TargetId)),
            ReconnectAmbiguous x => Say("ReconnectAmbiguous", name(x.NewTarget), x.Candidates.Count),
            SessionFound x => Say("SessionFound", name(x.TargetId)),
            SessionReset x => Say("SessionReset", name(x.TargetId)),
            DuplicateIdentity x => Say("DuplicateIdentity", name(x.NewTarget), name(x.Existing)),
            ReaderSwitched x => Say("ReaderSwitched", x.Volume, x.NewVolume, x.Files),
            HelperStopped x => Say("HelperStopped", x.HelperVolume, x.Volume),
            ItemFailed x => Say("ItemFailed", x.Path, x.Reason),
            JobFinished x => Say("JobFinished", x.Result.Completed, x.Result.Skipped, x.Result.Failed, x.Result.Cancelled),
            _ => e.GetType().Name,
        };
    }
}
