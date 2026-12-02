using System;
using YtMusic.Core.Models;

namespace YtMusic.Core.Abstractions;

/// <summary>
/// A player that can move on to the next track by itself (the Automix mixes into it before the current one ends).
/// The coordinator keeps it told what comes next and follows when it advances.
/// </summary>
public interface IGaplessPlayer
{
	/// <summary>The track that follows the current one, or null when nothing should follow automatically.</summary>
	void SetUpcoming(Track? next);

	/// <summary>Raised on the UI thread when the player has started the upcoming track on its own.</summary>
	event EventHandler<Track>? AdvancedToUpcoming;
}
