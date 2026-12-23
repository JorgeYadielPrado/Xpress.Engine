using System.Globalization;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next;

var engine = CopyEngine.Create(new EngineOptions { Culture = CultureInfo.GetCultureInfo("es") });
await ServerApp.Build(engine, port: 5199).RunAsync();
