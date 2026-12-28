using System.Text;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Index.Names;
using Xpress.Engine.Index.Reading;
using Xpress.Engine.Index.Searching;

namespace Xpress.Engine.Index.Tests;

/// <summary>Los nombres en memoria: doblarlos, ordenarlos, quitarlos y guardarlos.</summary>
public sealed class NamesTests
{
    [Theory]
    [InlineData("Canción ÑANDÚ.MKV", "cancion nandu.mkv")]
    [InlineData("Cancio\u0301n", "cancion")]   // la tilde aparte, como la escribe macOS
    [InlineData("Øre Łódź", "ore lodz")]
    [InlineData("映画.mp4", "映画.mp4")]
    public void A_name_is_folded_without_case_or_accents(string name, string expected) => Assert.Equal(expected, NameFold.Of(name));

    [Theory]
    [InlineData("*.mp4", "peli.mp4", true)]
    [InlineData("*.mp4", "peli.mp4.txt", false)]
    [InlineData("cap?.mkv", "cap1.mkv", true)]
    [InlineData("cap?.mkv", "cap10.mkv", false)]
    [InlineData("?.mkv", "映.mkv", true)]
    [InlineData("a*b*c", "a-b-b-c", true)]
    [InlineData("a*b*c", "a-c-b", false)]
    [InlineData("*", "lo que sea", true)]
    public void A_word_with_wildcards_is_the_whole_name(string pattern, string name, bool expected) =>
        Assert.Equal(expected, new NamePattern(pattern).Matches(Encoding.UTF8.GetBytes(name)));

    [Theory]
    [InlineData("cap 2", "cap 10")]
    [InlineData("cap 02", "cap 3")]
    [InlineData("a", "a 1")]
    [InlineData("a", "b")]
    public void Numbers_are_ordered_by_their_value(string first, string second)
    {
        Assert.True(NameOrder.Compare(Encoding.UTF8.GetBytes(first), Encoding.UTF8.GetBytes(second)) < 0);
        Assert.True(NameOrder.Compare(Encoding.UTF8.GetBytes(second), Encoding.UTF8.GetBytes(first)) > 0);
    }

    [Theory]
    [InlineData("peli.mkv", nameof(EntryKind.Video))]
    [InlineData("tema.mp3", nameof(EntryKind.Audio))]
    [InlineData("foto.jpeg", nameof(EntryKind.Image))]
    [InlineData("sin extension", nameof(EntryKind.Other))]
    [InlineData(".mkv", nameof(EntryKind.Other))]
    public void A_file_is_known_by_its_extension(string name, string expected) => Assert.Equal(expected, EntryKinds.Of(Encoding.UTF8.GetBytes(name)).ToString());

    [Fact]
    public void Removing_a_folder_removes_everything_inside()
    {
        var store = Sample();
        store.Remove([0]);
        Assert.Equal((1, 0, 7L), (store.Files, store.Folders, store.Bytes));
    }

    [Fact]
    public void What_is_saved_is_read_back_the_same()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "a.names");
        var store = Sample();
        store.Remove([1]);
        var when = DateTimeOffset.UtcNow;
        StoreFile.Write(path, store, when);

        var read = StoreFile.Read(path)!;
        Assert.Equal(when, read.ReadAt);
        Assert.Equal((store.Files, store.Folders, store.Bytes, store.Gone), (read.Store.Files, read.Store.Folders, read.Store.Bytes, read.Store.Gone));
        Assert.Equal(Path.Combine("Serie", "Cap 2.mkv"), read.Store.PathOf(2));
    }

    [Fact]
    public void A_broken_file_counts_as_none()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "a.names");
        Assert.Null(StoreFile.Read(path));
        StoreFile.Write(path, Sample(), DateTimeOffset.UtcNow);
        var bytes = File.ReadAllBytes(path);
        bytes[40] ^= 1;
        File.WriteAllBytes(path, bytes);
        Assert.Null(StoreFile.Read(path));
        File.WriteAllBytes(path, [1, 2, 3]);
        Assert.Null(StoreFile.Read(path));
        bytes[40] ^= 1;
        File.WriteAllBytes(path, bytes);
        Assert.NotNull(StoreFile.Read(path));
        File.WriteAllBytes(path, bytes[..^5]);   // a medias
        Assert.Null(StoreFile.Read(path));
        File.WriteAllBytes(path, [.. bytes, 0]);   // con algo de más
        Assert.Null(StoreFile.Read(path));
        BitConverter.TryWriteBytes(bytes.AsSpan(16), 2_000_000_000L);   // una cuenta imposible
        File.WriteAllBytes(path, bytes);
        Assert.Null(StoreFile.Read(path));
    }

    [Fact]
    public void Letting_go_of_the_spare_room_loses_nothing()
    {
        var store = Sample();
        store.Trim();
        Assert.Equal((store.Count, store.NameAt[store.Count], store.FoldedAt[store.Count]), (store.Parents.Length, store.Names.Length, store.FoldedNames.Length));

        for (var i = 0; i < 100; i++)   // y sigue creciendo
        {
            var more = new NameBatch();
            more.Add($"nuevo {i}.mkv", isFolder: false, 1, 0);
            store.Add(0, more);
        }

        Assert.Equal((103, 1, 137L), (store.Files, store.Folders, store.Bytes));
        Assert.Equal(["Serie", Path.Combine("Serie", "Cap 2.mkv"), "suelto.txt", Path.Combine("Serie", "nuevo 99.mkv")], new[] { 0, 2, 3, 103 }.Select(store.PathOf));
    }

    /// <summary>El lector rápido de cada sistema ve lo mismo que el de siempre.</summary>
    [Fact]
    public void Every_reader_sees_the_same()
    {
        using var dir = new TempDir();
        for (var i = 0; i < 3000; i++)
        {
            dir.File($"fichero con un nombre bastante largo {i}.mkv", i % 5);
        }

        dir.File("Película ñ/dentro.txt", 3);
        dir.File(".oculto", 3);
        dir.File("a medias.xpart", 3);
        Assert.Equal(Read(new FolderReader()), Read(IFolderReader.ForThisSystem));
        Assert.Equal(3001, Read(IFolderReader.ForThisSystem).Count);

        List<(string, EntryKind, long, long)> Read(IFolderReader reader)
        {
            var found = new NameBatch();
            reader.Read(dir.Path, found);
            return [.. found.Items.Select(i => (found.Text(i), i.Kind, i.Bytes, i.Modified / TimeSpan.TicksPerSecond)).Order()];
        }
    }

    /// <summary>Serie/{Cap 1.mkv, Cap 2.mkv} y suelto.txt.</summary>
    private static NameStore Sample()
    {
        var store = new NameStore();
        var top = new NameBatch();
        top.Add("Serie", isFolder: true, 0, 0);
        store.Add(NameStore.Root, top);
        var inside = new NameBatch();
        inside.Add("Cap 1.mkv", isFolder: false, 10, 0);
        inside.Add("Cap 2.mkv", isFolder: false, 20, 0);
        store.Add(0, inside);
        var last = new NameBatch();
        last.Add("suelto.txt", isFolder: false, 7, 0);
        store.Add(NameStore.Root, last);
        return store;
    }
}
