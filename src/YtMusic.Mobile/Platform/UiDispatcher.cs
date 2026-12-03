using Microsoft.UI.Dispatching;
using YtMusic.Core.Abstractions;

namespace YtMusic.Mobile.Platform;

/// <summary>Leva o trabalho para a thread da tela (no Android é a thread principal, a mesma do ExoPlayer).</summary>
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
