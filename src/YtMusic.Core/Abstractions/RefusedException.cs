using System;

namespace YtMusic.Core.Abstractions;

/// <summary>YouTube is refusing requests from this network for now (HTTP 403/429): waiting helps, asking again doesn't.</summary>
public sealed class RefusedException : ProviderException
{
	public RefusedException(string message, Exception? inner = null)
		: base(message, inner)
	{
	}
}
