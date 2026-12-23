# Xpress.Engine.Copy — guide for building an app on the engine

For people and AI agents **using** the engine in their own app. (Contributing to the engine itself:
see `CLAUDE.md` in the repository.) Code names are English; XML docs and texts are Spanish and
English (`EngineOptions.Culture`).

## The model in five lines

- `CopyEngine.Create()` — one engine per app. Everything has a safe default.
- `engine.Copy(source, to: [folders])` → `CopyJob` (a *tirada*). Never blocks: it queues and returns.
- A destination is a `Target` (`engine.AddTarget(root)` or `AddTarget(driver)`); `Copy` adds missing ones.
- Follow a job: `job.GetProgress()` (cheap, poll it), `job.ReadEventsAsync()` (its events since it was created), `await job.Completion`.
- Show it to people: `engine.Describe(event)` / `engine.Describe(exception)` give a localized sentence (logs, toasts, screen readers).

## Where things are

| You want to… | Use |
|---|---|
| Copy, move, mirror, sync | `engine.Copy(paths, targets, new CopyOptions { Mode = …, Move = new MoveOptions() })` |
| Preview what Mirror/Sync would delete or move | `engine.PlanRemoval`, `engine.PlanSync` |
| Pause / resume one destination | `target.Pause()`, `target.Resume()`; everything: `engine.Pause()` |
| Slow USB stick that must not slow the rest | `new TargetConfig { Read = Read.Isolated() }` |
| Cancel | `job.Cancel()`, `job.CancelFile(id)`, `target.WorkList.Cancel(id)` |
| What a destination is copying, waiting, failed, does not fit | `target.WorkList` |
| Browse / search / rename / delete on a destination | `target.Explorer` |
| Readers per source volume (pause, switch disk, helper disk) | `engine.Readers[volume]` |
| Memory limits and presets | `engine.Memory`, `EngineOptions.Memory` |
| Settings, grouped (memory, explorer, telemetry, storage) | `new EngineOptions { Memory = new() { LimitRam = true }, Storage = new() { HistoryDir = dir } }` |
| Check settings before using them (e.g. from a settings screen) | `options.Validate()`, `copyOptions.Validate()`, `config.Validate()` → `MessageCode?` (null = valid) |
| Whole-engine view for a UI (every target, speed, ETA, space) | `engine.GetSnapshot()` |
| All events of the engine | `engine.SubscribeEvents()` |
| Survive a crash / power loss | `EngineOptions.Storage.JournalPath`, then `engine.Restore(JournalSession.Read(path))` |
| Attach USB disks automatically (.NET app) | `Xpress.Engine.Devices`: `await using var d = engine.AutoAttach(policy, stopping: appClosing);` with your `IAttachPolicy<TDevice>` (which devices, how each is configured); its notices are the events of `d.Attacher` |
| A destination that is not a folder (phone, remote PC) | implement `ITargetDriver`; check it with `Xpress.Engine.Copy.Testing.TargetDriverContract` |
| A UI that is not .NET | `Xpress.Engine.Host` (HTTP) or the `xpress-engine-server` executable |

## Rules the engine keeps (you can rely on them)

- A file with its final name is always complete and identical to the source (it is written as `.xpart` and renamed).
- A slow, paused or unplugged destination never slows the others.
- An unplugged destination is a pause: it keeps its session and resumes when it comes back.
- A moved source is deleted only when every destination has it complete.
- Every job finishes (`Completion`), also when the engine is disposed mid-copy.

## Common mistakes

- **Blocking on the engine.** Never `.Result` / `.Wait()`; `await job.Completion`.
- **Parsing texts.** Decide by codes: `ReasonCode` on `FileFailed`/`FileSkipped`…, `EngineErrors.MessageOf(exception)`; the texts are for people.
- **Expecting a restored destination to be connected.** After `Restore`, a destination comes back connected only if its device is there with its session marker; otherwise it waits disconnected until you `AddTarget` it again (or auto-attach does).
- **Creating the destination root.** The engine never creates a target root: if it does not exist, the device is not there.
- **Subscribing to `engine.SubscribeEvents()` after copying.** You only get what happens after subscribing; use `job.ReadEventsAsync()` to get a job's events from its start.

## Recipes (compiled and run with every test pass)

`tests/Xpress.Engine.Copy.Tests/Recipes/Recipes.cs`: copy to two disks, follow a job, move, mirror,
isolate a USB stick, pause one destination, resume from the journal. Runnable sample:
`samples/Xpress.Engine.Quickstart` (`dotnet run -- <source> <target1> [target2…]`).

## Reference

- Public API, one member per line: `api/Xpress.Engine.Copy.txt` (and the other `api/*.txt`).
- Defaults table and design: `docs/diseno-engine.html`; site: `docs/site/`; index and glossary (Spanish ↔ code): `docs/README.md`.
