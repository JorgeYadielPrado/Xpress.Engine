using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Tools;

/// <summary>En qué se distinguen dos ficheros y qué se propone hacer. Puro.</summary>
internal static class SyncRules
{
    public static DifferenceKind Kind(Item left, Item right, CompareOptions options)
    {
        if (left.IsFolder != right.IsFolder)
        {
            return DifferenceKind.Clash;
        }

        if (left.IsFolder)
        {
            return DifferenceKind.Same;
        }

        var apart = left.LastWriteUtc - right.LastWriteUtc;
        if (options.IgnoreDates || apart.Duration() <= options.Tolerance)
        {
            return left.Length == right.Length ? DifferenceKind.Same : DifferenceKind.Different;
        }

        return apart > TimeSpan.Zero ? DifferenceKind.LeftNewer : DifferenceKind.RightNewer;
    }

    /// <summary>Lo que se haría con cada diferencia. En lo dudoso (no se sabe cuál es el bueno, choca o no se pudo mirar) no se toca nada.</summary>
    /// <param name="deleteExtra">Al igualar a un lado, borrar de él lo que el otro no tiene.</param>
    public static SyncAction ActionFor(DifferenceKind kind, SyncWay way, bool deleteExtra) => (kind, way) switch
    {
        (DifferenceKind.OnlyLeft, SyncWay.ToRight or SyncWay.Both) => SyncAction.CopyToRight,
        (DifferenceKind.OnlyRight, SyncWay.ToLeft or SyncWay.Both) => SyncAction.CopyToLeft,
        (DifferenceKind.OnlyLeft, SyncWay.ToLeft) when deleteExtra => SyncAction.DeleteLeft,
        (DifferenceKind.OnlyRight, SyncWay.ToRight) when deleteExtra => SyncAction.DeleteRight,
        (DifferenceKind.LeftNewer, SyncWay.Both) => SyncAction.CopyToRight,
        (DifferenceKind.RightNewer, SyncWay.Both) => SyncAction.CopyToLeft,
        (DifferenceKind.LeftNewer or DifferenceKind.RightNewer or DifferenceKind.Different, SyncWay.ToRight) => SyncAction.CopyToRight,
        (DifferenceKind.LeftNewer or DifferenceKind.RightNewer or DifferenceKind.Different, SyncWay.ToLeft) => SyncAction.CopyToLeft,
        _ => SyncAction.Leave,
    };
}
