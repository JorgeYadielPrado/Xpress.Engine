namespace Xpress.Engine.Convert.Drafts;

/// <summary>Si, con lo que se sabe de un fichero, merece la pena convertirlo con ese perfil.</summary>
internal static class Worth
{
    public static bool HasLimits(DraftProfile profile) => profile.LargestBytes is not null || profile.LeastSaving is not null;

    public static DraftState Of(Analysis analysis, DraftProfile profile, bool isForced)
    {
        if (analysis.Problem is not null || analysis.Media is null)
        {
            return DraftState.Impossible;
        }

        if (isForced || analysis.Estimate is not { Bytes: var after })
        {
            return DraftState.Good;
        }

        if (after > profile.LargestBytes)
        {
            return DraftState.TooBig;
        }

        return SavingOf(analysis.Media.Length, after) < profile.LeastSaving ? DraftState.LittleSaving : DraftState.Good;
    }

    /// <summary>Qué tanto por ciento se ahorra; negativo si crece.</summary>
    private static double SavingOf(long before, long after) => before > 0 ? Math.Round(100 - (100d * after / before), MidpointRounding.AwayFromZero) : 0;
}
