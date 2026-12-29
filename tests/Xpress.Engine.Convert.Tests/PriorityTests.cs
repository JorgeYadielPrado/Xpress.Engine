using Xpress.Engine.Convert.Tools;

namespace Xpress.Engine.Convert.Tests;

/// <summary>Quién cede el sitio a lo demás del equipo.</summary>
public sealed class PriorityTests
{
    [Fact]
    public void Converting_waits_for_others_and_looking_at_a_file_does_not()
    {
        Assert.True(ProcessTools.CanWait(Tool.Ffmpeg));
        Assert.False(ProcessTools.CanWait(Tool.Ffprobe));
    }
}
