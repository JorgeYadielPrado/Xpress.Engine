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
}
