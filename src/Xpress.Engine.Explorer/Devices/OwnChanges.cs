using System.Collections.Concurrent;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Explorer.Devices;

/// <summary>
/// Lo que la app acaba de hacer en un aparato. El sistema avisa de todo, también de esto: así no se vuelve a mirar cada fichero que se copia.
/// </summary>
internal sealed class OwnChanges
{
    private static readonly TimeSpan _kept = TimeSpan.FromSeconds(10);   // el aviso del sistema tarda como mucho un momento

    private readonly ConcurrentDictionary<string, (bool IsThere, long At)> _recent = new(Paths.Comparer);
    private readonly ConcurrentQueue<(string Path, long At)> _oldest = new();

    /// <param name="isThere">Lo puso, o lo está poniendo. Si no, lo quitó.</param>
    public void Add(string path, bool isThere)
    {
        var now = TimeProvider.System.GetTimestamp();
        _recent[path] = (isThere, now);
        _oldest.Enqueue((path, now));
        while (_oldest.TryPeek(out var old) && TimeProvider.System.GetElapsedTime(old.At, now) > _kept && _oldest.TryDequeue(out old))
        {
            if (_recent.TryGetValue(old.Path, out var last) && last.At == old.At)
            {
                _recent.TryRemove(new(old.Path, last));
            }
        }
    }

    /// <summary>Si ese aviso es de algo que hizo la app. Si ella lo puso y ya no está, lo quitó otro.</summary>
    public bool Has(string path, bool isThere) => _recent.TryGetValue(path, out var own) && own.IsThere == isThere && TimeProvider.System.GetElapsedTime(own.At) <= _kept;
}
