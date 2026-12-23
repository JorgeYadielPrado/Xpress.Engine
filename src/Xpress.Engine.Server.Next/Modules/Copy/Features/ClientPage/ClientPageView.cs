namespace Xpress.Engine.Server.Next.Modules.Copy.Features.ClientPage;

/// <param name="Running">Se puede abrir ahora.</param>
/// <param name="Addresses">Las de este equipo en la red, la mejor antes: se abre en <c>http://dirección:puerto/</c>.</param>
/// <param name="Problem">Por qué no se pudo abrir.</param>
internal sealed record ClientPageView(bool Enabled, bool ShowFiles, bool Running, int Port, IReadOnlyList<string> Addresses, string? Problem);
