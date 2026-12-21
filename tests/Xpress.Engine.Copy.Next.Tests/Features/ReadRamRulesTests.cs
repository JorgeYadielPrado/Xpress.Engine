using Xpress.Engine.Copy.Next.Features.Dispatch;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>Cuánta RAM toma una lectura, decidido antes de empezarla (<see cref="ReadRamRules"/>).</summary>
public sealed class ReadRamRulesTests
{
    private const int Chunk = 1024 * 1024;

    private static MemoryProfile Memory(long sharedChunks, long capChunks, bool throughput = false, bool limit = false) =>
        new(MemoryPreset.Advanced, throughput ? MemoryMode.Throughput : MemoryMode.Bounded, sharedChunks * Chunk, capChunks * Chunk, 0, 0, limit);

    [Fact]
    public void Bounded_reserves_the_biggest_lane_plus_the_chunk_being_written_and_the_one_being_read()
    {
        var plan = ReadRamRules.Plan(Memory(100, 4), Chunk, freeRam: null, reserved: 0, 50L * Chunk, [4L * Chunk, 8L * Chunk])!;

        Assert.Equal(10, plan.Budget);
        Assert.Equal([4, 8], plan.Lanes);
    }

    [Fact]
    public void A_small_file_never_reserves_more_than_itself()
    {
        var plan = ReadRamRules.Plan(Memory(100, 50), Chunk, null, 0, 3L * Chunk, [50L * Chunk])!;

        Assert.Equal(4, plan.Budget);
    }

    [Fact]
    public void A_file_that_fits_in_the_free_ram_goes_whole_unless_ram_is_limited()
    {
        var free = 1000L * Chunk;
        var whole = ReadRamRules.Plan(Memory(100, 4), Chunk, free, 0, 50L * Chunk, [4L * Chunk])!;
        var limited = ReadRamRules.Plan(Memory(100, 4, limit: true), Chunk, free, 0, 50L * Chunk, [4L * Chunk])!;

        Assert.Equal((51, 50), (whole.Budget, whole.Lanes[0]));
        Assert.Equal((6, 4), (limited.Budget, limited.Lanes[0]));
    }

    [Fact]
    public void Throughput_takes_what_is_free_up_to_the_whole_file()
    {
        var plan = ReadRamRules.Plan(Memory(30, 4, throughput: true), Chunk, null, reserved: 10, 50L * Chunk, [4L * Chunk])!;

        Assert.Equal(20, plan.Budget);
        Assert.Equal([20], plan.Lanes);
    }

    [Fact]
    public void A_read_that_does_not_fit_waits_unless_it_is_alone()
    {
        Assert.Null(ReadRamRules.Plan(Memory(8, 4), Chunk, null, reserved: 3, 50L * Chunk, [4L * Chunk]));

        var alone = ReadRamRules.Plan(Memory(3, 4), Chunk, null, reserved: 0, 50L * Chunk, [4L * Chunk])!;
        Assert.Equal((3, 3), (alone.Budget, alone.Lanes[0]));
    }
}
