using Xpress.Engine.Copy.Next.Features.Inventory;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>El inventario de un destino: una ruta nunca cuenta dos veces.</summary>
public sealed class InventoryStateTests
{
    [Fact]
    public void A_path_delivered_again_is_a_recopy_and_counts_once()
    {
        var inventory = new TargetInventory();

        Assert.False(inventory.Deliver("a.bin", 100, "/s"));
        Assert.False(inventory.Deliver("b.bin", 50, "/s"));
        Assert.True(inventory.Deliver("a.bin", 120, "/s"));

        Assert.Equal(2, inventory.Files);
        Assert.Equal(170, inventory.Bytes);
        Assert.Equal(["a.bin", "b.bin"], inventory.Delivered());
    }

    // Lo que se copió y luego cambió de nombre ya está entregado en las dos rutas; lo que ya estaba, no.
    [Fact]
    public void A_renamed_file_is_already_delivered_in_its_new_path()
    {
        var inventory = new TargetInventory();
        inventory.Deliver("copiado", 10, "/s/a");
        Assert.True(inventory.FirstCopy("copiado"));
        inventory.Deliver("estaba", 10, "/s/b");
        inventory.Report([], [new SyncMove("copiado", "copiado2", 10), new SyncMove("estaba", "estaba2", 10)]);
        Assert.Equal((false, false, true), (inventory.FirstCopy("copiado"), inventory.FirstCopy("copiado2"), inventory.FirstCopy("estaba2")));
        Assert.Equal(["copiado"], inventory.CopiedAndGone());
    }

    // Lo que falta, lo que está y lo que se va a reemplazar, sea cual sea el orden en que pasen las cosas.
    [Fact]
    public void The_counts_say_what_is_there_and_what_is_coming()
    {
        var inventory = new TargetInventory();
        inventory.Expect("a", new TransferId(1), 10);
        inventory.Expect("b", new TransferId(2), 20);
        Assert.Equal(new FileCounts(0, 0, 2, 30, 0, 0), inventory.Counts);
        inventory.Deliver("a", 10, "/s/a");
        inventory.Settle("a", new TransferId(1));
        Assert.Equal(new FileCounts(1, 10, 2, 30, 0, 0), inventory.Counts);

        inventory.Expect("a", new TransferId(3), 15);                        // otra versión, encima
        Assert.Equal(new FileCounts(1, 10, 2, 35, 1, 10), inventory.Counts);
        Assert.Equal(35, inventory.Counts.BytesPending);
        inventory.Report([inventory.At(["a"])[0]], []);                       // lo borran mientras espera
        Assert.Equal(new FileCounts(0, 0, 2, 35, 0, 0), inventory.Counts);
        inventory.Settle("a", new TransferId(99));                            // de otro que ya no manda en esa ruta
        Assert.Equal(2, inventory.Counts.FilesTotal);
        inventory.Settle("a", new TransferId(3));
        inventory.Settle("b", new TransferId(2));
        Assert.Equal(FileCounts.None, inventory.Counts);
    }
}
