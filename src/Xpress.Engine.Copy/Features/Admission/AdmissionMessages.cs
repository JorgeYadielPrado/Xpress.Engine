using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Planning;

namespace Xpress.Engine.Copy.Features.Admission;

/// <summary>
/// Lo planificado que entra, en el orden en que se planificó: con <see cref="PlannedFile.Skip"/>, lo que no hace
/// falta copiar o no cabe; lo demás, a la cola.
/// </summary>
internal sealed record FilesAdmitted(JobId Job, IReadOnlyList<PlannedFile> Files, long Scan, bool Last) : IFact;
