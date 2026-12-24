namespace Xpress.Engine.Devices.Platforms;

/// <summary>Un volumen de Windows: su nombre interno (<c>\\?\Volume{…}\</c>) y su letra (<c>E:\</c>), si tiene.</summary>
internal readonly record struct WindowsVolume(string Name, string? Letter);

/// <summary>
/// Con qué raíz sale cada volumen: el que tiene letra, con ella; el que no, con su nombre interno. A uno recién puesto Windows tarda un momento
/// en darle la letra, así que se espera un poco. El que ya salió sin letra sigue igual hasta que se quite, aunque se la den después: si no, el
/// mismo disco sería dos destinos.
/// </summary>
internal sealed class LetterlessVolumes(TimeProvider time)
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(3);

    private readonly Lock _sync = new();
    private readonly Dictionary<string, Seen> _seen = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Seen
    {
        public long? Since;    // desde cuándo está sin letra
        public bool IsListed;  // ya salió por su nombre interno
    }

    /// <param name="letters">Las unidades con letra que da el sistema (también las que no son un volumen, como las de red).</param>
    /// <param name="volumes">Los volúmenes que hay.</param>
    public IReadOnlyList<string> Roots(IEnumerable<string> letters, IReadOnlyList<WindowsVolume> volumes)
    {
        lock (_sync)
        {
            foreach (var gone in _seen.Keys.Except(volumes.Select(v => v.Name), StringComparer.OrdinalIgnoreCase).ToList())
            {
                _seen.Remove(gone);
            }

            var listed = volumes.Where(IsListedByName).ToList();
            return [.. letters.Except(listed.Select(v => v.Letter).OfType<string>(), StringComparer.OrdinalIgnoreCase), .. listed.Select(v => v.Name)];
        }
    }

    private bool IsListedByName(WindowsVolume volume)
    {
        if (!_seen.TryGetValue(volume.Name, out var seen))
        {
            _seen[volume.Name] = seen = new Seen();
        }

        if (seen.IsListed)
        {
            return true;
        }

        if (volume.Letter is not null)
        {
            seen.Since = null;
            return false;
        }
        seen.Since ??= time.GetTimestamp();
        return seen.IsListed = time.GetElapsedTime(seen.Since.Value) >= Grace;
    }
}
