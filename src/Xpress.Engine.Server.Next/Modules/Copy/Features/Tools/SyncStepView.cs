using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Tools;

/// <summary>Qué se hace con una de las diferencias, por su ruta.</summary>
internal sealed record SyncStepView(string Path, SyncAction Action);
