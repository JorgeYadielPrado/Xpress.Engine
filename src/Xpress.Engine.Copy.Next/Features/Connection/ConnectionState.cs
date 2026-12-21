namespace Xpress.Engine.Copy.Next.Features.Connection;

/// <summary>La conexión de un destino: dónde está, si está, y lo que sabe de su marca.</summary>
internal sealed class DeviceState(string root, TargetConfig config, Guid session)
{
    /// <summary>Cuántos ficheros entregados se guardan como prueba de que es él.</summary>
    public const int SampleSize = 8;

    public string Root { get; set; } = root;
    public TargetConfig Config { get; } = config;
    public Guid Session { get; set; } = session;
    public bool Connected { get; set; } = true;

    /// <summary>Su marca está en el dispositivo (la dejó esta sesión).</summary>
    public bool MarkerOnDisk { get; set; }

    /// <summary>Alguna vez tuvo la marca: sin ella, ya no se le reconoce solo por sus ficheros.</summary>
    public bool MarkerEver { get; set; }

    /// <summary>Se está dejando la marca (no empieza ningún fichero hasta que quede, o no se pueda).</summary>
    public bool MarkerWriting { get; set; }

    /// <summary>Ya se intentó y el dispositivo no la admite (lleno, solo lectura): se sigue sin ella.</summary>
    public bool MarkerRefused { get; set; }

    /// <summary>Vueltas seguidas en que su marca no estaba: con dos, ante la duda, se da por otro.</summary>
    public int MarkerMissing { get; set; }

    /// <summary>Hay una vigilancia tras error en marcha.</summary>
    public bool Checking { get; set; }

    /// <summary>Su sonda se colgó: no se le vuelve a mirar hasta entonces.</summary>
    public DateTimeOffset QuietUntil { get; set; }

    /// <summary>Parciales (relativos a su raíz) que no se pudieron quitar: se fue con ellos.</summary>
    public HashSet<string> Leftovers { get; } = new(Paths.Comparer);

    /// <summary>Lo último que la sesión dejó en él: la prueba de que es él si no tiene marca.</summary>
    public Queue<(string Relative, long Length)> Sample { get; } = new();

    /// <summary>Puede empezar ficheros: con marca configurada, cuando ya está (o no se pudo).</summary>
    public bool Marked => !Config.SessionMarker || MarkerOnDisk || MarkerRefused;
}
