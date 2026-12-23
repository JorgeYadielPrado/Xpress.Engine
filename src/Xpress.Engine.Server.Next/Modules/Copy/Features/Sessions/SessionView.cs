using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Sessions;

/// <summary>Una sesión guardada: lo que le falta.</summary>
internal sealed record SessionView(DateTimeOffset SavedAt, int Files, long Bytes, IReadOnlyList<SessionView.Device> Devices)
{
    /// <param name="Name">El nombre que se le puso, si se le puso.</param>
    internal sealed record Device(string Root, string? Name, int Files, long Bytes);

    public static SessionView Of(SavedSession session) => new(session.SavedAt, session.Files, session.Bytes, [.. session.Targets.Select(DeviceOf)]);

    private static Device DeviceOf(SavedTarget target)
    {
        List<SavedFile> left = [.. target.Pending, .. target.Failed, .. target.NoRoom];
        return new Device(target.Root, target.Alias, left.Count, left.Sum(f => f.Length));
    }
}
