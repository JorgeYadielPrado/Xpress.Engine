namespace Xpress.Engine.Copy.Next.Core;

/// <summary>Lo que procesa el coordinador. Solo hay dos clases: comandos y hechos.</summary>
internal interface IMessage;

/// <summary>
/// Una intención: la manda la fachada (lo que pide quien usa el motor) o un trabajador (el resultado
/// de su E/S). La atiende exactamente una feature, la dueña de ese estado.
/// </summary>
internal interface ICommand : IMessage;

/// <summary>
/// Un comando que devuelve una respuesta (<see cref="IInbox.AskAsync{TResult}"/>). Sirve para lo que
/// necesita contestar: dar de alta un destino, la foto, la lista de trabajo.
/// </summary>
internal interface IRequest<TResult> : ICommand;

/// <summary>
/// Algo que ya pasó. Lo publica la feature dueña con <see cref="Turn.Publish"/> y reaccionan las que
/// quieran, en el mismo turno. Nadie fuera del coordinador publica hechos.
/// </summary>
internal interface IFact : IMessage;

/// <summary>
/// Una petición de E/S que una feature deja en el turno (<see cref="Turn.Run"/>). La ejecuta su
/// trabajador fuera del coordinador y contesta con un comando.
/// </summary>
internal interface IEffect;
