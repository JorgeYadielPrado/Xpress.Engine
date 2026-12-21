namespace Xpress.Engine.Copy.Next.Features.Targets;

/// <summary>Un destino registrado, visto por el registro.</summary>
internal sealed class RegisteredTarget(string root, TargetConfig config, Guid session, DeviceIdentity identity)
{
    /// <summary>Cuántos ficheros entregados se guardan como prueba de que es él.</summary>
    public const int SampleSize = 8;

    public string Root { get; set; } = root;
    public TargetConfig Config { get; } = config;
    public Guid Session { get; set; } = session;
    public DeviceIdentity Identity { get; } = identity;
    public bool Connected { get; set; } = true;

    /// <summary>Su marca está en el dispositivo: solo es él si la trae.</summary>
    public bool MarkerOnDisk { get; set; }

    /// <summary>Alguna vez tuvo su marca: sin ella ya no se le reconoce por identidad.</summary>
    public bool MarkerEver { get; set; }

    /// <summary>Alguna vez tuvo trabajo (no se puede retirar).</summary>
    public bool Used { get; set; }

    /// <summary>Transferencias abiertas (en cola o en curso).</summary>
    public int Open { get; set; }

    public string? Alias { get; set; }

    /// <summary>Lo último que la sesión dejó en él: la prueba de que es él por identidad.</summary>
    public Queue<(string Relative, long Length)> Sample { get; } = new();
}
