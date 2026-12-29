using System.Threading.Channels;

namespace Xpress.Engine.Convert.Drafts;

/// <summary>Lo que le falta por saber a uno que mira la lista. Lo apunta la lista, con su candado; muchos cambios seguidos son un solo aviso.</summary>
internal sealed class DraftWatch(DraftList list) : IDisposable
{
    private readonly Channel<bool> _news = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public HashSet<string> Changed { get; } = [];

    public HashSet<string> Gone { get; } = [];

    /// <summary>Hay que contárselo todo.</summary>
    public bool IsAll { get; set; } = true;

    public void Tell() => _news.Writer.TryWrite(true);

    /// <summary>Espera a que haya algo que contar y lo cuenta de una vez.</summary>
    public async Task<DraftNews> NextAsync(CancellationToken cancel)
    {
        await _news.Reader.ReadAsync(cancel).ConfigureAwait(false);
        return list.TakeNews(this);
    }

    public void Dispose() => list.Forget(this);
}
