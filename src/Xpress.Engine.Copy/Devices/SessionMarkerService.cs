namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// La marca de sesión en cada dispositivo: se deja antes de escribir y se queda al terminar (su fecha
/// dice si aún vale). Mientras copia se refresca como mucho una vez por hora. Cada destino tiene su
/// candado de marca; nunca se coge el del núcleo dentro.
/// </summary>
internal sealed class SessionMarkerService(IClock clock)
{
    private static readonly TimeSpan Refresh = TimeSpan.FromHours(1);

    /// <summary>Antes de escribir en un dispositivo: deja su marca si aún no la tiene (o la refresca). Nunca bloquea la copia.</summary>
    public void Ensure(Target target) => Ensure(target, Timeout.InfiniteTimeSpan);

    /// <summary>
    /// Como <see cref="Ensure(Target)"/>, sin esperar al candado más de <paramref name="wait"/>: si otra
    /// escritura de la marca está colgada en el disco, esta no se queda detrás para siempre.
    /// </summary>
    public void Ensure(Target target, TimeSpan wait)
    {
        if (!target.Config.SessionMarker) return;
        if (!target.Marker.Lock.TryEnter(wait)) throw new ReasonIOException(ReasonCode.Stalled, (int)Math.Ceiling(wait.TotalSeconds));
        try
        {
            if (target.Marker.OnDisk && clock.UtcNow - target.Marker.WrittenUtc < Refresh) return;
            try
            {
                target.Driver.WriteMarker(target.SessionId);
                target.Marker.OnDisk = true;
                target.Marker.Ever = true;
                target.Marker.WrittenUtc = clock.UtcNow;
                target.Marker.Failed = false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Si el dispositivo sigue ahí, no admite la marca (llena, solo lectura...): se
                // reconocerá por identidad y ficheros completados. Si se acaba de desconectar, no
                // cuenta: lo detectará la escritura del fichero.
                if (target.RootExists) target.Marker.Failed = true;
            }
        }
        finally
        {
            target.Marker.Lock.Exit();
        }
    }

    /// <summary>La sesión cambió (<see cref="Target.ResetSession"/>): la marca se reescribe con la nueva antes del próximo fichero, o ya.</summary>
    public void Rewrite(Target target)
    {
        lock (target.Marker.Lock) target.Marker.OnDisk = false;
        if (target.IsConnected && target.Marker.Ever) Ensure(target);
    }
}
