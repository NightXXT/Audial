using Microsoft.UI.Dispatching;
using YtMusic.Core.Abstractions;

namespace YtMusic.Linux.Platform;

/// <summary>Leva o trabalho para a thread da tela (DispatcherQueue do Uno, igual ao do WinUI).</summary>
public sealed class UiDispatcher : IUiDispatcher
{
	private readonly DispatcherQueue _queue;

	public UiDispatcher(DispatcherQueue queue)
	{
		_queue = queue;
	}

	public void Post(Action action)
	{
		_queue.TryEnqueue(() => action());
	}
}

/// <summary>Sem tela (teste --smoke): roda direto no pool de threads.</summary>
public sealed class ThreadPoolDispatcher : IUiDispatcher
{
	public void Post(Action action)
	{
		ThreadPool.QueueUserWorkItem(_ => action());
	}
}
