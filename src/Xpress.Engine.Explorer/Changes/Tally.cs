namespace Xpress.Engine.Explorer.Changes;

/// <summary>La cuenta de una operación. La llevan varios discos a la vez y la mira la interfaz cuando quiere.</summary>
internal sealed class Tally
{
    private readonly Lock _sync = new();
    private readonly List<ChangeFailure> _failed = [];
    private int _seen, _total, _done;
    private long _bytes;
    private bool _begun;

    /// <summary>A alguno de sus discos ya le tocó.</summary>
    public bool Begun { get { lock (_sync) return _begun; } }

    public OperationProgress Progress { get { lock (_sync) return new(_seen, _total, _bytes); } }

    public void Begin() { lock (_sync) _begun = true; }

    public void Expect(int files) { lock (_sync) _total += files; }

    public void Done(long bytes)
    {
        lock (_sync)
        {
            _seen++;
            _done++;
            _bytes += bytes;
        }
    }

    /// <summary>Se pidió, pero ya no estaba: ni se hizo ni falló.</summary>
    public void Gone() { lock (_sync) _seen++; }

    /// <param name="files">Cuántos de los esperados son: ninguno si es una carpeta.</param>
    public void Failed(string path, string reason, int files)
    {
        lock (_sync)
        {
            _seen += files;
            _failed.Add(new ChangeFailure(path, reason));
        }
    }

    public OperationResult Result(bool cancelled) { lock (_sync) return new(_done, _bytes, [.. _failed], cancelled); }
}
