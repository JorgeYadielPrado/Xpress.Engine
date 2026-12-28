namespace Xpress.Engine.Devices.Platforms;

/// <summary>Un volumen de Windows: su nombre interno (<c>\\?\Volume{…}\</c>) y su letra (<c>E:\</c>), si tiene.</summary>
internal readonly record struct WindowsVolume(string Name, string? Letter);

/// <summary>
/// Con qué raíz sale cada volumen: el que tiene letra, con ella; el que no, con su nombre interno. A uno recién puesto Windows tarda un momento
/// en darle la letra, así que se espera un poco. Si se la dan después, pasa a salir con ella: siempre una sola vez.
/// </summary>
internal sealed class LetterlessVolumes(TimeProvider time)
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(3);

    private readonly Lock _sync = new();
    private readonly Dictionary<string, long> _since = new(StringComparer.OrdinalIgnoreCase);   // desde cuándo está cada uno sin letra

    /// <param name="letters">Las unidades con letra que da el sistema (también las que no son un volumen, como las de red).</param>
    /// <param name="volumes">Los volúmenes que hay.</param>
    public IReadOnlyList<string> Roots(IEnumerable<string> letters, IReadOnlyList<WindowsVolume> volumes)
    {
        lock (_sync)
        {
            var without = volumes.Where(v => v.Letter is null).Select(v => v.Name).ToList();
            foreach (var gone in _since.Keys.Except(without, StringComparer.OrdinalIgnoreCase).ToList())
            {
                _since.Remove(gone);
            }

            return [.. letters, .. without.Where(IsListed)];
        }
    }

    private bool IsListed(string name)
    {
        if (!_since.TryGetValue(name, out var since))
        {
            _since[name] = since = time.GetTimestamp();
        }

        return time.GetElapsedTime(since) >= Grace;
    }
}
