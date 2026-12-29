using System.Diagnostics;
using System.Threading.Channels;
using Xpress.Engine.Index.Names;

namespace Xpress.Engine.Index.Reading;

/// <summary>Lee una carpeta con todo lo de dentro, varias a la vez, y lo va metiendo en el índice: se puede buscar mientras.</summary>
internal sealed class TreeReader(IFolderReader reader, IndexOptions options)
{
    /// <param name="folder">Su ruta.</param>
    /// <param name="id">Qué es en <paramref name="store"/>.</param>
    /// <param name="rest">Se llama después de cada carpeta con lo que costó leerla, y no se sigue hasta que acaba. Con él se lee una sola a la vez.</param>
    /// <returns>Cuántas de las de dentro no dejó leer el disco.</returns>
    /// <exception cref="IOException">La propia carpeta no se puede leer. De las de dentro, la que no se pueda se queda sin nada.</exception>
    public async Task<int> ReadAsync(NameStore store, string folder, int id, CancellationToken cancel, Func<TimeSpan, Task>? rest = null)
    {
        var skipped = Skipped.Folders();
        var work = Channel.CreateUnbounded<(string Folder, int Id)>();
        var (pending, unread) = (1, 0);
        ReadOne(folder, id);   // la primera, aquí: si falla, falla todo
        await Task.WhenAll(Enumerable.Range(0, rest is null ? Math.Max(1, options.Readers) : 1).Select(_ => Task.Run(ReadMoreAsync, cancel))).ConfigureAwait(false);
        return unread;

        async Task ReadMoreAsync()
        {
            await foreach (var next in work.Reader.ReadAllAsync(cancel).ConfigureAwait(false))
            {
                await options.WaitQuiet(next.Folder, cancel).ConfigureAwait(false);
                var started = Stopwatch.GetTimestamp();
                try
                {
                    ReadOne(next.Folder, next.Id);
                }
                catch (Exception e)
                {
                    // Sin permiso, ya no está, o lo que sea: una carpeta nunca deja a las demás esperando.
                    if (DiskFault.IsSaidBy(e))
                    {
                        Interlocked.Increment(ref unread);
                    }

                    Done();
                }

                if (rest is not null)
                {
                    await rest(Stopwatch.GetElapsedTime(started)).ConfigureAwait(false);
                }
            }
        }

        void ReadOne(string path, int parent)
        {
            var found = new NameBatch();
            reader.Read(path, found);
            int first;
            lock (store.Sync)
            {
                first = store.Add(parent, found);
            }

            for (var i = 0; i < found.Items.Count; i++)
            {
                if (found.Items[i].Kind != EntryKind.Folder)
                {
                    continue;
                }

                var inside = Path.Combine(path, found.Text(found.Items[i]));
                if (skipped.Contains(inside))
                {
                    continue;
                }

                Interlocked.Increment(ref pending);
                work.Writer.TryWrite((inside, first + i));
            }
            Done();
        }

        void Done()
        {
            if (Interlocked.Decrement(ref pending) == 0)
            {
                work.Writer.Complete();
            }
        }
    }
}
