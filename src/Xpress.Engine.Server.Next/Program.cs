using Xpress.Engine.Server.Next;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

// El proceso que lleva el motor para una interfaz: la API solo se oye en este equipo.
//   xpress-engine-server [--port 5199] [--page-port 5202] [--data carpeta] [--parent pid] [--pipe [nombre]]
var options = ServerOptions.Parse(args);
var app = ServerApp.Build(options);
if (options.ParentId is { } parent) app.StopWithParent(parent);
app.ExitForSure();
var texts = app.Services.GetRequiredService<ServerTexts>();
app.Lifetime.ApplicationStarted.Register(() => Console.WriteLine(texts.Text("ConsoleListening", options.Port)));
await app.RunAsync();
