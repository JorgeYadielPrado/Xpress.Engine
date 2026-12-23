namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Una ruta de la API. Basta con escribirla en su feature: el servidor la encuentra solo (<see cref="EndpointDiscovery"/>).</summary>
internal interface IEndpoint
{
    void Map(IEndpointRouteBuilder api);
}
