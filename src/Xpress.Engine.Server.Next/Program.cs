using Xpress.Engine.Server.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

await ServerApp.Build(new ServerOptions(Port: 5199, ServerOptions.DefaultFolder, DeviceSource.System)).RunAsync();
