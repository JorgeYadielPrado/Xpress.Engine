namespace Xpress.Engine.Server.Next.Features.Targets;

/// <summary>Las rutas de los destinos: cada una, en su fichero.</summary>
internal static class TargetRoutes
{
    public static void Map(RouteGroupBuilder api)
    {
        var targets = api.MapGroup("/targets").WithTags("Targets");
        ListTargets.Map(targets);
        AddTarget.Map(targets);
        PauseTarget.Map(targets);
        ResumeTarget.Map(targets);
        CancelTarget.Map(targets);
    }
}
