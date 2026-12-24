namespace Xpress.Engine.Explorer.Changes;

/// <summary>La cuenta de una operación. La llevan varios discos a la vez y la mira la interfaz cuando quiere.</summary>
internal sealed class Tally
{
    private readonly Lock _sync = new();
    private readonly List<ChangeFailure> _failed = [];
    private readonly List<Func<Task<long>>> _writing = [];
    private int _seen, _total, _done;
    private long _bytes, _totalBytes;
    private bool _begun;

    /// <summary>A alguno de sus discos ya le tocó.</summary>
    public bool Begun
    {
        get
        {
            lock (_sync)
            {
                return _begun;
            }
        }
    }

    /// <summary>Lo hecho y lo que va a medias.</summary>
    public async Task<OperationProgress> ProgressAsync()
    {
        List<Func<Task<long>>> writing;
        lock (_sync)
        {
            writing = [.. _writing];
        }

        long now = 0;
        foreach (var ask in writing)
        {
            now += await ask().ConfigureAwait(false);
        }

        lock (_sync)
        {
            return new(_seen, _total, Math.Min(_bytes + now, _totalBytes), _totalBytes);
        }
    }

    /// <summary>A quién preguntar por los bytes de lo que va a medias.</summary>
    public void Follow(Func<Task<long>> writing)
    {
        lock (_sync)
        {
            _writing.Add(writing);
        }
    }

    public void Begin()
    {
        lock (_sync)
        {
            _begun = true;
        }
    }

    public void Expect(int files, long bytes = 0)
    {
        lock (_sync)
        {
            _total += files;
            _totalBytes += bytes;
        }
    }

    public void Done(long bytes)
    {
        lock (_sync)
        {
            _seen++;
            _done++;
            _bytes += bytes;
        }
    }

    /// <summary>No hacía falta: al borrar, ya no estaba; al copiar, ya estaba igual. Ni se hizo ni falló.</summary>
    public void Gone()
    {
        lock (_sync)
        {
            _seen++;
        }
    }

    /// <summary>Se deja como estaba porque así se pidió.</summary>
    public void Skipped()
    {
        lock (_sync)
        {
            _total++;
            _seen++;
        }
    }

    /// <summary>Se copió pero el origen no se pudo quitar. Si no se copió, ya está dicho.</summary>
    public void Kept(string path, string reason)
    {
        lock (_sync)
        {
            if (!_failed.Exists(f => f.Path == path))
            {
                _failed.Add(new ChangeFailure(path, reason));
            }
        }
    }

    /// <param name="files">Cuántos de los esperados son: ninguno si es una carpeta.</param>
    public void Failed(string path, string reason, int files)
    {
        lock (_sync)
        {
            _seen += files;
            _failed.Add(new ChangeFailure(path, reason));
        }
    }

    public OperationResult Result(bool cancelled)
    {
        lock (_sync)
        {
            return new(_done, _bytes, [.. _failed], cancelled);
        }
    }
}
