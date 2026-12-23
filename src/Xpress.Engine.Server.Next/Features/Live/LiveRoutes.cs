namespace Xpress.Engine.Server.Next.Features.Live;

/// <summary>Las rutas para seguir lo que pasa: cada una, en su fichero.</summary>
internal static class LiveRoutes
{
    public static void Map(RouteGroupBuilder api)
    {
        var live = api.MapGroup("").WithTags("Live");
        GetSnapshot.Map(live);
        WatchLive.Map(live);
    }
}
