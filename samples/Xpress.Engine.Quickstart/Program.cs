// Quickstart: copiar una carpeta a varios destinos con barra de progreso.
// Uso: dotnet run --project samples/Xpress.Engine.Quickstart -- <origen> <destino1> [destino2 …]
// Ctrl+C cancela la tirada (de verdad: espera a que pare) y enseña el resumen.
// Sample code: its console texts are the app's, not the engine's (the engine's come from Describe).
using System.Globalization;
using Xpress.Engine.Copy;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: quickstart <source> <target1> [target2 ...]");
    return 2;
}

// 1. El motor, en el idioma del sistema. Todo lo demás va con sus valores por defecto.
await using var engine = CopyEngine.Create(new EngineOptions { Culture = CultureInfo.CurrentUICulture });

// 2. Una tirada: el origen hacia todos los destinos. Copy encola y vuelve al momento.
var job = engine.Copy(args[0], to: args[1..]);

// 3. Ctrl+C cancela la tirada; el motor cierra lo que tenga abierto y Completion termina.
Console.CancelKeyPress += (_, e) => { e.Cancel = true; job.Cancel(); };

// 4. Los eventos de la tirada, contados en frases del motor: aquí solo los que piden atención.
var log = LogAsync(engine, job);

// 5. La barra: se pregunta el progreso cuando se quiere, sin recorrer nada.
while (!job.Completion.IsCompleted)
{
    Draw(job.GetProgress());
    await Task.WhenAny(job.Completion, Task.Delay(250));
}
var result = await job.Completion;
await log;
Draw(job.GetProgress());
Console.WriteLine();

// 6. El resumen: la frase de JobFinished en el idioma del motor.
Console.WriteLine(engine.Describe(new JobFinished(job.Id, result)));
return result.Failed > 0 ? 1 : 0;

static async Task LogAsync(CopyEngine engine, CopyJob job)
{
    await foreach (var e in job.ReadEventsAsync())
        if (e is FileFailed or FileRetrying or FilesNoRoom or ItemFailed)
            Console.Error.WriteLine("\n" + engine.Describe(e));
}

static void Draw(JobProgress p)
{
    const int width = 30;
    var filled = (int)(p.Percent / 100 * width);
    Console.Write($"\r[{new string('#', filled)}{new string('.', width - filled)}] {p.Percent,5:0.0}%  " +
                  $"{p.FilesCompleted + p.FilesSkipped}/{p.Files}  {Mb(p.BytesSettled + p.BytesWriting)}/{Mb(p.Bytes)} MB ");
}

static string Mb(long bytes) => (bytes / 1024.0 / 1024.0).ToString("0.0", CultureInfo.CurrentCulture);
