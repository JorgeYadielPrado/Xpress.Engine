using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Planning;

namespace Xpress.Engine.Copy.Next.Features.AlreadyThere;

/// <summary>Mira en el disco si lo entregado sigue ahí, con plazo. Lo que no se sabe no está: se copia.</summary>
internal sealed class AlreadyThereWorker(ProbeKit kit, TimeSpan limit)
{
    public void Register(Routes routes) => routes.Effect<CheckThere>(check => kit.Work.Track(CheckAsync(check)));

    private async Task CheckAsync(CheckThere check)
    {
        // Cada destino por su lado: uno colgado no deja sin respuesta a los demás.
        var there = await Task.WhenAll(check.Checks.GroupBy(c => c.Target).Select(async g =>
            (await kit.TryAsync(() => Look([.. g], check.Tolerance), limit).ConfigureAwait(false)).Value ?? [])).ConfigureAwait(false);
        kit.Inbox.Post(new ThereChecked(check.Scan, there.SelectMany(t => t).ToHashSet()));
    }

    public static List<(TargetId Target, string Relative)> Look(IReadOnlyList<ThereCheck> checks, TimeSpan tolerance) =>
        [.. checks.Where(c => IsThere(c, tolerance)).Select(c => (c.Target, c.Relative))];

    private static bool IsThere(ThereCheck check, TimeSpan tolerance)
    {
        try
        {
            var file = new FileInfo(check.Path);
            return file.Exists && (check.Same is not { } same || same.IsIdentical(new Stamp(file.Length, file.LastWriteTimeUtc), tolerance));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
