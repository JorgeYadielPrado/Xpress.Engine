using System.Diagnostics;
using Xpress.Engine.Index.Names;
using Xpress.Engine.Index.Searching;

namespace Xpress.Engine.Index.Tests;

/// <summary>Buscar se nota al escribir: dos millones de nombres se repasan en menos de lo que se tarda en pulsar otra tecla.</summary>
[Trait("Category", "Speed")]
[Collection(nameof(SpeedTests))]
[CollectionDefinition(nameof(SpeedTests), DisableParallelization = true)]   // con las demás a la vez se mide lo que hacen ellas
public sealed class SpeedTests
{
    [Fact]
    public void Two_million_names_are_searched_as_you_type()
    {
        var store = new NameStore();
        var folder = new NameBatch();
        for (var i = 0; i < 2_000; i++)
        {
            folder.Add($"Serie número {i}", isFolder: true, 0, 0);
        }

        store.Add(NameStore.Root, folder);
        for (var i = 0; i < 2_000; i++)
        {
            var files = new NameBatch();
            for (var j = 0; j < 1_000; j++)
            {
                files.Add($"Temporada {j % 20} Capítulo {j} - El título.mkv", isFolder: false, j, j);
            }

            store.Add(i, files);
        }
        foreach (var text in new[] { "e", "capitulo", "1234 capitulo 999", "no está" })
        {
            var search = new NameSearch(new SearchWords(text), new IndexQuery(text), 600);
            search.Run(store);
            var watch = Stopwatch.StartNew();
            var (total, _) = search.Run(store);
            TestContext.Current.TestOutputHelper!.WriteLine($"{text}: {total} en {watch.ElapsedMilliseconds} ms");
            Assert.True(watch.ElapsedMilliseconds < 500, $"{text}: {watch.ElapsedMilliseconds} ms");
        }
    }
}
