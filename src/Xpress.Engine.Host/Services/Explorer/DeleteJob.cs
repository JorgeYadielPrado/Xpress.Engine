namespace Xpress.Engine.Host.Services;

/// <summary>Un borrado en curso: lo último que contó el engine.</summary>
internal sealed class DeleteJob(CancellationToken token = default) : IProgress<DeleteProgress>
{
    /// <summary>Se cancela con <see cref="DeleteService.Cancel"/>: se para entre un fichero y el siguiente.</summary>
    public CancellationToken Token { get; } = token;

    private DeleteProgress? _last;

    public DeleteProgress? Last => Volatile.Read(ref _last);

    public void Report(DeleteProgress value) => Volatile.Write(ref _last, value);
}
