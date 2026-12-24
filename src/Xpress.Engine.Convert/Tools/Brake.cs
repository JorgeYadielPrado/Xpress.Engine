using Xpress.Engine.Convert.Platforms;

namespace Xpress.Engine.Convert.Tools;

/// <summary>Para un proceso un rato, tal como está, y lo deja seguir. Vale aunque el proceso aún no haya empezado.</summary>
internal sealed class Brake
{
    private readonly Lock _sync = new();
    private int? _process;
    private bool _isOn;

    public bool IsOn
    {
        get
        {
            lock (_sync)
            {
                return _isOn;
            }
        }
    }

    public void Set(bool isOn)
    {
        lock (_sync)
        {
            if (_isOn == isOn)
            {
                return;
            }

            _isOn = isOn;
            Apply();
        }
    }

    /// <summary>El proceso de ahora; null cuando ya acabó.</summary>
    public void Attach(int? process)
    {
        lock (_sync)
        {
            _process = process;
            if (_isOn)
            {
                Apply();
            }
        }
    }

    private void Apply()
    {
        if (_process is { } process)
        {
            ProcessBrake.Set(process, _isOn);
        }
    }
}
