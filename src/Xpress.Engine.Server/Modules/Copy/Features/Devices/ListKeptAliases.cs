using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Devices;

/// <summary>Los alias que guardaba aquí la versión de antes: para que se los lleve quien los recuerda ahora.</summary>
internal sealed class ListKeptAliases : IEndpoint
{
    /// <param name="Id">El dispositivo.</param>
    /// <param name="Volume">El número de serie de su volumen.</param>
    /// <param name="Disk">El del aparato; no viene si no lo decía.</param>
    /// <param name="Bytes">Lo que mide.</param>
    internal sealed record Kept(string Id, string Alias, string? Volume, string? Disk, long? Bytes);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/devices/aliases", HandleAsync)
        .WithName("listKeptAliases").WithSummary("The aliases an older version kept here, to be moved to whoever remembers them now.");

    private static Task<Result<List<Kept>>> HandleAsync(DeviceChoices choices) =>
        Task.FromResult<Result<List<Kept>>>(choices.Named.Select(c => new Kept(c.Key, c.Value.Alias!, c.Value.AliasVolume, c.Value.AliasDisk, c.Value.AliasBytes)).ToList());
}
