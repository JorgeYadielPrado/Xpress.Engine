using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Planning;

namespace Xpress.Engine.Copy.Next.Features.Admission;

/// <summary>
/// Lo planificado que entra, en el orden en que se planificó: con <see cref="PlannedFile.Skip"/>, lo que no hace
/// falta copiar o no cabe; lo demás, a la cola.
/// </summary>
internal sealed record FilesAdmitted(JobId Job, IReadOnlyList<PlannedFile> Files, long Scan, bool Last) : IFact;
