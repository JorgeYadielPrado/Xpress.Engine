namespace Xpress.Engine.Server.Next.Copies;

/// <summary>Las rutas de las copias: cada una, en su fichero.</summary>
internal static class CopyRoutes
{
    public static void Map(RouteGroupBuilder api)
    {
        var copies = api.MapGroup("/copies").WithTags("Copies");
        StartCopy.Map(copies);
        GetCopy.Map(copies);
        AddPaths.Map(copies);
        CancelCopy.Map(copies);
    }
}
