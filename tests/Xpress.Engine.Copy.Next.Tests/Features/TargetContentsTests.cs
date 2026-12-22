namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>Lo que hay en un destino (<see cref="TargetContents"/>): una ruta nunca cuenta dos veces.</summary>
public sealed class TargetContentsTests
{
    private static KnownFile File(string path, long length, long id = 0, string source = "/s") =>
        new(path, source, length, null, default, null, KnownState.Open, new TransferId(id));

    private static string[] There(TargetContents contents) => [.. contents.Delivered.Select(d => d.Relative).Order()];

    [Fact]
    public void A_path_delivered_again_counts_once()
    {
        var contents = new TargetContents();
        contents.Deliver(File("a.bin", 100));
        contents.Deliver(File("b.bin", 50));
        contents.Deliver(File("a.bin", 120));
        Assert.Equal((2, 170L), (contents.Counts.FilesDone, contents.Counts.BytesDone));
        Assert.Equal(["a.bin", "b.bin"], There(contents));
    }

    // Lo que se copió y luego cambió de nombre ya está entregado en las dos rutas; lo que ya estaba, no.
    [Fact]
    public void A_renamed_file_is_already_delivered_in_its_new_path()
    {
        var contents = new TargetContents();
        contents.Deliver(File("copiado", 10, source: "/s/a"));
        Assert.True(contents.FirstCopy("copiado"));
        contents.Deliver(File("estaba", 10, source: "/s/b"));
        contents.Report([], [new SyncMove("copiado", "copiado2", 10), new SyncMove("estaba", "estaba2", 10)]);
        Assert.Equal((false, false, true), (contents.FirstCopy("copiado"), contents.FirstCopy("copiado2"), contents.FirstCopy("estaba2")));
        Assert.Equal(["copiado"], contents.CopiedAndGone());
        Assert.Equal(["copiado2", "estaba2"], There(contents));
    }

    // Lo que falta, lo que está y lo que se va a reemplazar, sea cual sea el orden en que pasen las cosas.
    [Fact]
    public void The_counts_say_what_is_there_and_what_is_coming()
    {
        var contents = new TargetContents();
        contents.Expect(File("a", 10, 1));
        contents.Expect(File("b", 20, 2));
        Assert.Equal(new FileCounts(0, 0, 2, 30, 0, 0), contents.Counts);
        contents.Deliver(File("a", 10, 1));
        Assert.Equal(new FileCounts(1, 10, 2, 30, 0, 0), contents.Counts);

        contents.Expect(File("a", 15, 3));                                   // otra versión, encima
        Assert.Equal(new FileCounts(1, 10, 2, 35, 1, 10), contents.Counts);
        Assert.Equal(35, contents.Counts.BytesPending);
        contents.Report(["a"], []);                                          // lo borran mientras espera
        Assert.Equal(new FileCounts(0, 0, 2, 35, 0, 0), contents.Counts);
        contents.Drop("a", new TransferId(99));                              // de otro que ya no manda en esa ruta
        Assert.Equal(2, contents.Counts.FilesTotal);
        contents.Resize("b", new TransferId(2), 25);                         // su origen creció
        Assert.Equal(40, contents.Counts.BytesPending);
        contents.Drop("a", new TransferId(3));
        contents.Drop("b", new TransferId(2));
        Assert.Equal(FileCounts.None, contents.Counts);
    }

    // Llega uno a una ruta hacia la que ya va otro: está, y el otro sigue yendo.
    [Fact]
    public void One_that_arrives_does_not_stop_another_on_its_way()
    {
        var contents = new TargetContents();
        contents.Expect(File("a", 15, 2));
        contents.Deliver(File("a", 10, 1));
        Assert.Equal(new FileCounts(1, 10, 1, 15, 1, 10), contents.Counts);
        contents.Deliver(File("a", 15, 2));
        Assert.Equal(new FileCounts(1, 15, 1, 15, 0, 0), contents.Counts);
    }

    // Se miró el disco, pero mientras tanto llegó otra vez: no se borra de la cuenta lo que sí está.
    [Fact]
    public void What_was_delivered_again_while_looking_still_counts()
    {
        var contents = new TargetContents();
        contents.Deliver(File("a", 10, 1));
        contents.Deliver(File("b", 10, 2));
        List<(string, long)> seen = [.. contents.Delivered.Select(d => (d.Relative, d.Version))];
        contents.Deliver(File("a", 25, 3));
        Assert.Equal(["b"], contents.Report(seen, []).Gone.Select(g => g.Path));
        Assert.Equal((1, 25L), (contents.Counts.FilesDone, contents.Counts.BytesDone));
    }

    [Fact]
    public void Two_files_that_swap_names_are_both_kept()
    {
        var contents = new TargetContents();
        contents.Deliver(File("a", 10, 1, "/s/a"));
        contents.Deliver(File("b", 20, 2, "/s/b"));
        var seen = contents.Delivered.ToDictionary(d => d.Relative, d => d.Version);
        contents.Report([], [("a", seen["a"], "b"), ("b", seen["b"], "a")]);
        Assert.Equal([("a", "/s/b"), ("b", "/s/a")], contents.Delivered.Select(d => (d.Relative, d.Source)).Order());
        Assert.Equal((2, 30L), (contents.Counts.FilesDone, contents.Counts.BytesDone));
    }
}
