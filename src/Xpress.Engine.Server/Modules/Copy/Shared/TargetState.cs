using Xpress.Engine.Copy;

namespace Xpress.Engine.Server.Modules.Copy.Shared;

/// <summary>Cómo está un destino, en una palabra.</summary>
internal enum TargetState { Idle, Copy, Queued, Paused, Done, Errors, Cancelled, Off }

internal static class TargetStates
{
    /// <summary>Terminado con ficheros sin copiar no es «terminado». Sin nada pendiente, «cancelado» dice más que «en pausa».</summary>
    public static TargetState StateOf(TargetSnapshot t)
    {
        if (!t.IsConnected)
        {
            return TargetState.Off;
        }

        var open = t.HasWork;
        if (!open && t.Endings.CancelledNow > 0)
        {
            return TargetState.Cancelled;
        }

        if (t.IsPaused)
        {
            return TargetState.Paused;
        }

        if (open)
        {
            return t.Running.Count > 0 ? TargetState.Copy : TargetState.Queued;
        }

        if (t.FilesFailed > 0)
        {
            return TargetState.Errors;
        }

        return t.Files.FilesTotal + t.Endings.Skipped > 0 ? TargetState.Done : TargetState.Idle;
    }
}
