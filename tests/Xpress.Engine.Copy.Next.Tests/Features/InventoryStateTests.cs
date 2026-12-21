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
}
