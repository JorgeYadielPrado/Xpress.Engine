using System.Text.Json;
using Xpress.Engine.Convert.Media;

namespace Xpress.Engine.Convert.Tests;

/// <summary>Lo que un fichero lleva escrito de qué es.</summary>
public sealed class TagTests
{
    private const string _sound = """{ "index": 0, "codec_type": "audio", "codec_name": "mp3" """;
    private const string _image = """{ "index": 1, "codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080 }""";

    [Fact]
    public void A_song_says_what_it_is()
    {
        Assert.Equal(
            new MediaTags("Uno", "Grupo", "Disco", 3),
            TagsOf($$"""{ "streams": [{{_sound}} }], "format": { "tags": { "TITLE": " Uno ", "artist": "Grupo", "album": "Disco", "track": "3/12" } } }"""));

        // En Ogg y Opus va en el sonido; sin artista, vale el del disco.
        Assert.Equal(
            new MediaTags("Dos", "Varios", null, null),
            TagsOf($$"""{ "streams": [{{_sound}}, "tags": { "title": "Dos", "ALBUM_ARTIST": "Varios", "track": "A" } }], "format": {} }"""));
    }

    [Fact]
    public void Without_anything_written_there_are_none()
    {
        Assert.Null(TagsOf($$"""{ "streams": [{{_sound}} }], "format": { "tags": { "title": " ", "encoder": "x" } } }"""));

        // El nombre de la pista de un vídeo no es el del vídeo.
        Assert.Null(TagsOf($$"""{ "streams": [{{_sound}}, "tags": { "title": "Español 5.1" } }, {{_image}}], "format": {} }"""));
    }

    private static MediaTags? TagsOf(string probe) =>
        MediaBuilder.Build("/v/a.mp3", 1, JsonSerializer.Deserialize<Probe>(probe, JsonSerializerOptions.Web)!).Tags;
}
