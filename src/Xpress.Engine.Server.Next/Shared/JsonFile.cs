using System.Text.Json;

namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Un dato guardado en un fichero JSON.</summary>
internal static class JsonFile
{
    /// <summary>Lo que hay en él; null si no existe o no se entiende.</summary>
    public static T? Read<T>(string path, JsonSerializerOptions json) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), json) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Entero o nada: un apagón deja el de antes.</summary>
    public static async Task WriteAsync<T>(string path, T data, JsonSerializerOptions json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        await using (var file = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(file, data, json);
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }
}
