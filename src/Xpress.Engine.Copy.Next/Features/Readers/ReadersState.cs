namespace Xpress.Engine.Copy.Next.Features.Readers;

/// <summary>Un disco que ayuda a otro.</summary>
internal sealed class Helper(string disk, FolderPair folders)
{
    public string Disk { get; } = disk;
    public FolderPair Folders { get; } = folders;

    /// <summary>Lecturas suyas que fallaron seguidas.</summary>
    public int Failures { get; set; }
}

/// <summary>Cómo se quiere leer un disco de origen. Vale para toda la vida del motor, tenga trabajo o no.</summary>
internal sealed class ReaderSettings
{
    public bool Paused { get; set; }
    public int Parallel { get; set; } = 1;
    public List<Helper> Helpers { get; } = [];

    public Helper? Find(string disk) => Helpers.Find(h => Paths.Comparer.Equals(h.Disk, disk));
}
