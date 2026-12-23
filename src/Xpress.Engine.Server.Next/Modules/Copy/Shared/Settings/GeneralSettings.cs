using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

/// <summary>Los idiomas que hay.</summary>
internal enum TextLanguage { Es, En }

/// <param name="Language">El de todos los textos.</param>
/// <param name="MoveRemoval">Qué se hace con el origen al mover, si no se dice otra cosa.</param>
/// <param name="SessionHours">Cuánto se reconoce un dispositivo que vuelve, para seguir con lo que tenía.</param>
/// <param name="PauseMinutes">Lo más que dura una pausa olvidada. Sin él, hasta que alguien la quite.</param>
/// <param name="KeepAwake">Que el equipo no se duerma con trabajo pendiente.</param>
internal sealed record GeneralSettings(
    TextLanguage Language = TextLanguage.Es, SourceRemoval MoveRemoval = SourceRemoval.Recycle, ushort SessionHours = 24, ushort? PauseMinutes = null, bool KeepAwake = true);
