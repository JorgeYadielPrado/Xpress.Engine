using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.AlreadyThere;

/// <summary>Mira en el disco si lo entregado sigue ahí, con plazo. Lo que no se sabe no está: se copia.</summary>
internal sealed class AlreadyThereWorker(ProbeKit kit, IDevices devices, TimeSpan limit)
{
    public void Register(Routes routes) => routes.Effect<CheckThere>(check => kit.Work.Track(CheckAsync(check)));

    private async Task CheckAsync(CheckThere check)
    {
        using var stopped = await kit.Pause.StopAsync([.. check.Checks.Select(c => c.Target).Distinct()]).ConfigureAwait(false);
        // Cada destino por su lado: uno colgado no deja sin respuesta a los demás.
        var there = await Task.WhenAll(check.Checks.GroupBy(c => c.Target).Select(async g =>
            (await kit.TryAsync(() => Look(devices, [.. g], check.Tolerance), limit).ConfigureAwait(false)).Value ?? [])).ConfigureAwait(false);
        kit.Inbox.Post(new ThereChecked(check.Scan, there.SelectMany(t => t).ToHashSet()));
    }

    public static List<(TargetId Target, string Relative)> Look(IDevices devices, IReadOnlyList<ThereCheck> checks, TimeSpan tolerance) =>
        [.. checks.Where(c => IsThere(devices, c, tolerance)).Select(c => (c.Target, c.Relative))];

    private static bool IsThere(IDevices devices, ThereCheck check, TimeSpan tolerance)
    {
        try
        {
            return devices.At(check.Path).Files.Look(check.Path) is { } seen && (check.Same is not { } same || seen.CanBe(same.Stamp, tolerance));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
