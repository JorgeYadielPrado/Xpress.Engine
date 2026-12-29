using System.Collections.Concurrent;
using Xpress.Engine.Copy;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>
/// El explorador de las pruebas: mira y cambia el disco de verdad, pero solo dentro de la carpeta temporal. Un fallo del código que se
/// prueba nunca puede tocar otra cosa del equipo.
/// </summary>
internal static class TestDisk
{
    /// <summary>Un motor para el que esas carpetas temporales son discos enteros: al pegar en una, el destino es ella y no el disco del equipo.</summary>
    public static CopyEngine Engine(params TempDir[] disks) => Engine(new EngineOptions(), disks);

    public static CopyEngine Engine(EngineOptions options, params TempDir[] disks) => CopyEngine.Create(options, new EngineServices { Volumes = new Disks([.. disks.Select(d => d.Path)]) });

    private sealed class Disks(IReadOnlyList<string> roots) : IVolumes
    {
        public string RootOf(string path) => roots.FirstOrDefault(r => FilePath.IsIn(r, path)) ?? throw new InvalidOperationException($"No es un disco de la prueba: {path}");
    }

    public static FileExplorer Explorer(CopyEngine engine, TestEditor? editor = null, Func<string, string>? rootOf = null, IRecycleBin? bin = null, TimeSpan? answer = null) =>
        new(engine, new ExplorerOptions { RecycleBin = bin }, new DeviceTable(rootOf ?? engine.VolumeOf,
            root => new LocalDisk(root, new TestEditorOf(new LocalEditor(root, engine.TreeAt(root)!), editor ?? new TestEditor()), engine.SpaceOf), new ExplorerOptions { AnswerLimit = answer ?? TimeSpan.FromSeconds(30) }));

    public static void MustBeTemporary(string path)
    {
        if (!FilePath.IsIn(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), path) || Path.GetFullPath(path) != path)
        {
            throw new InvalidOperationException($"Una prueba quiso tocar {path}");
        }
    }

    private sealed class TestEditorOf(IFileEditor disk, TestEditor says) : IFileEditor
    {
        public TimeSpan HeldFor => says.HeldFor;

        public void CreateFolder(string path)
        {
            MustBeTemporary(path);
            disk.CreateFolder(path);
        }

        public void CreateFile(string path)
        {
            MustBeTemporary(path);
            disk.CreateFile(path);
        }

        public void Move(Item from, string to, bool replace)
        {
            MustBeTemporary(from.Path);
            MustBeTemporary(to);
            disk.Move(from, to, replace);
        }

        public void Delete(Item item)
        {
            MustBeTemporary(item.Path);
            says.Tries.Enqueue(item.Path);
            says.OnDelete(item.Path);
            disk.Delete(item);
        }
    }
}

/// <summary>Lo que pasa al borrar, para probar lo que un disco hace a veces.</summary>
internal sealed class TestEditor
{
    public Action<string> OnDelete { get; set; } = _ => { };
    public ConcurrentQueue<string> Tries { get; } = new();
    public TimeSpan HeldFor { get; set; } = TimeSpan.FromSeconds(10);
    public int TriesOf(string path) => Tries.Count(t => t == path);
}
