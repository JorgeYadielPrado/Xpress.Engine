using Xpress.Engine.Copy.Next;
using Xpress.Engine.Platform;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared;

/// <summary>La papelera del sistema. Hasta el corte está hecha para el motor viejo: esto la da al nuevo.</summary>
internal sealed class SystemRecycleBin : IRecycleBin
{
    public void Recycle(string path) => RecycleBin.Default.Recycle(path);
}
