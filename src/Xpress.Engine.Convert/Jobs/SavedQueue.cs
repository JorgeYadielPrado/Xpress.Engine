namespace Xpress.Engine.Convert.Jobs;

/// <summary>Lo que se guarda para la próxima vez.</summary>
internal sealed record SavedQueue(ConvertSettings Settings, IReadOnlyList<ConvertJob> Jobs)
{
    public static SavedQueue Empty { get; } = new(new ConvertSettings(), []);
}
