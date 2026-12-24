namespace Xpress.Engine.Copy.Features.Failures;

/// <summary>
/// Los destinos que están pero no contestan. A los pocos ficheros seguidos en que se cuelga uno (distintos: el motor no insiste con el
/// mismo, pasa al siguiente) se deja de intentar con él. Lo que se le mande después tiene una oportunidad, y con uno más que se cuelgue
/// se deja otra vez.
/// </summary>
internal sealed class HungTargets
{
    /// <summary>Ficheros seguidos en los que se cuelga un destino antes de dejar de intentarlo con él.</summary>
    internal const int Allowed = 3;

    private readonly Dictionary<TargetId, HashSet<TransferId>> _hangs = [];
    private readonly HashSet<TargetId> _hung = [];

    /// <summary>Se cuelga con este fichero. Contesta si ya son demasiados.</summary>
    public bool Hangs(TransferInfo info)
    {
        if (!_hangs.TryGetValue(info.TargetId, out var files))
        {
            _hangs[info.TargetId] = files = [];
        }

        files.Add(info.Id);
        if (files.Count < Allowed)
        {
            return false;
        }

        files.Remove(info.Id);
        _hung.Add(info.TargetId);
        return true;
    }

    /// <summary>Contestó, o entró un fichero. Contesta si se había dejado de intentar con él.</summary>
    public bool Works(TargetId target)
    {
        _hangs.Remove(target);
        return _hung.Remove(target);
    }
}
