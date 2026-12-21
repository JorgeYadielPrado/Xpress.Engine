namespace Xpress.Engine.Copy.Next.Tests.Oracle;

// El arnés diferencial (plan §4.2): los escenarios del oráculo se escriben con este vocabulario, que
// no es la API de ningún motor. Cada motor tiene su adaptador (OldEngine, y el nuevo cuando copie).
// El mismo escenario corre en los dos y debe dar lo mismo. Solo vive en tests; desaparece en el corte.

/// <summary>Cómo se crea el motor para un escenario.</summary>
public sealed record EngineSetup
{
    /// <summary>Copiar también los ficheros vacíos (por defecto se omiten con su razón).</summary>
    public bool CopyEmptyFiles { get; init; }

    /// <summary>Si se da, todas las rutas de origen se consideran de un volumen con esta raíz (hace de «E:»).</summary>
    public string? VolumeRoot { get; init; }
}

/// <summary>Cómo se configura un destino.</summary>
public sealed record TargetSetup
{
    /// <summary>Con su propio lector y escritor (por defecto, el lector compartido del volumen).</summary>
    public bool Isolated { get; init; }

    /// <summary>Los pequeños por el lector compartido (por defecto, cada destino copia los suyos).</summary>
    public bool SmallFilesShared { get; init; }

    /// <summary>Por debajo de este tamaño un fichero es pequeño (null: el valor por defecto).</summary>
    public long? SmallFileLimit { get; init; }
}

/// <summary>Dónde queda en el destino lo que se tira (la tabla del Copier).</summary>
public enum Layout { Preserve, KeepFolder, NoStructure, TopFolder, OnlyFiles, CustomFolder }

/// <summary>Opciones de una tirada.</summary>
public sealed record CopySetup
{
    /// <summary>Null: lo que el motor hace por defecto (la carpeta tirada, sin lo de encima).</summary>
    public Layout? Layout { get; init; }

    /// <summary>El nombre de la carpeta con <see cref="Layout.CustomFolder"/>.</summary>
    public string? CustomFolder { get; init; }

    /// <summary>Clic derecho «solo ficheros»: aplana sea cual sea el modo (salvo la carpeta personalizada).</summary>
    public bool OnlyFiles { get; init; }

    /// <summary>Estructura distinta por destino (por su posición en la tirada).</summary>
    public IReadOnlyDictionary<int, (Layout Layout, string? Custom)>? PerTarget { get; init; }
}

/// <summary>El resultado de una tirada: cuántas transferencias acabaron de cada forma.</summary>
public sealed record Outcome(int Completed, int Skipped, int Failed, int Cancelled);

/// <summary>Un evento visto desde fuera: qué pasó, con qué código y a qué fichero.</summary>
public sealed record Observed(string Kind, string? Code, string? Path, string? Text);

/// <summary>Un destino registrado en el motor bajo prueba.</summary>
public sealed record TargetRef(object Handle, string Root);

/// <summary>Una tirada en curso.</summary>
public interface IJobUnderTest
{
    /// <summary>Termina siempre, con el recuento final.</summary>
    Task<Outcome> Completion { get; }

    /// <summary>Los eventos de la tirada, desde su creación. Completos cuando <see cref="Completion"/> termina.</summary>
    Task<IReadOnlyList<Observed>> EventsAsync();
}

/// <summary>Un motor bajo prueba.</summary>
public interface IEngineUnderTest : IAsyncDisposable
{
    string Name { get; }

    /// <summary>Registra un destino. Si su raíz no existe, falla con <see cref="DirectoryNotFoundException"/>.</summary>
    Task<TargetRef> AddTargetAsync(string root, TargetSetup? setup = null);

    /// <summary>Las rutas, relativas al destino y en orden, que la sesión dejó en él.</summary>
    Task<IReadOnlyList<string>> DeliveredAsync(TargetRef target);

    /// <summary>Tira rutas a unos destinos. Vuelve al momento.</summary>
    IJobUnderTest Copy(IReadOnlyList<string> paths, IReadOnlyList<TargetRef> targets, CopySetup? setup = null);
}

/// <summary>Crea un motor bajo prueba.</summary>
public sealed class EngineFactory(string name, Func<EngineSetup, IEngineUnderTest> create)
{
    public string Name { get; } = name;

    public IEngineUnderTest Create(EngineSetup? setup = null) => create(setup ?? new EngineSetup());

    public override string ToString() => Name;
}

/// <summary>Los motores contra los que corre cada escenario.</summary>
public static class Engines
{
    /// <summary>El viejo (la referencia) y el nuevo: cada escenario corre en los dos y debe dar lo mismo.</summary>
    public static IReadOnlyList<EngineFactory> Factories { get; } =
    [
        new EngineFactory("old", s => new OldEngine(s)),
        new EngineFactory("new", s => new NewEngine(s)),
    ];

    public static TheoryData<EngineFactory> All() => [.. Factories];
}
