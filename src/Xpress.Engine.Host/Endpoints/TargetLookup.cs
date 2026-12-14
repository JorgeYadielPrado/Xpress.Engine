namespace Xpress.Engine.Host.Endpoints;

/// <summary>Buscar el destino de la ruta <c>/api/targets/{id}</c> y traducir los errores del engine.</summary>
internal static class TargetLookup
{
    /// <summary>
    /// Ejecuta <paramref name="action"/> con el destino: 404 si no existe; 400 con el mensaje si el
    /// engine se niega (ruta fuera, raíz, fichero en copia, dispositivo que no se puede explorar…);
    /// 409 si el dispositivo está ocupado (un celular subiendo un fichero): se podrá al terminarlo.
    /// </summary>
    public static IResult WithTarget(this CopyEngine engine, int id, Func<Target, IResult> action)
    {
        var target = engine.FindTarget(id);
        if (target is null) return Results.NotFound();
        try { return action(target); }
        catch (IOException e) when (EngineErrors.ReasonOf(e) == ReasonCode.TargetBusy)
        {
            var file = EngineErrors.ArgsOf(e) is [_, string name, ..] ? name : "";
            return Results.Json(new { error = Busy(file), busy = true, file }, statusCode: StatusCodes.Status409Conflict);
        }
        catch (Exception e) when (DeleteService.IsRefusal(e))
        {
            return Results.BadRequest(new { error = e.Message });
        }
    }

    /// <summary>El aviso de «ocupado» de un celular, en palabras del usuario.</summary>
    public static string Busy(string file) => file.Length == 0
        ? "El celular está ocupado copiando. Podrás entrar en cuanto termine el fichero en curso."
        : $"El celular está copiando «{file}». Podrás entrar en cuanto termine ese fichero.";
}
