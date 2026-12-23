using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Shares;

/// <summary>Una carpeta de red añadida.</summary>
/// <param name="CheckedAt">La última vez que se miró; no viene si aún no.</param>
/// <param name="Problem">Por qué no responde.</param>
internal sealed record ShareView(string Path, bool IsConnected, DateTime? CheckedAt, string? Problem)
{
    public static List<ShareView> Of(NetworkShares shares) => [.. shares.Status.Select(s => new ShareView(s.Path, s.Online, s.CheckedUtc, s.Error))];
}
