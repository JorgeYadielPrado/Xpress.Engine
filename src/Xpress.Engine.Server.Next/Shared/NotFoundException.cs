namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Se pidió algo que no existe. <see cref="ErrorHandler"/> la contesta como 404.</summary>
internal sealed class NotFoundException(ErrorCode code) : Exception
{
    public ErrorCode Code { get; } = code;
}
