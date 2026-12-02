using Microsoft.UI.Xaml;
using YtMusic.Core.Playback;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform.Recommendations;

/// <summary>The "sugerida" mark on queue rows the Audial added by itself, with the "porque você ouviu" line.</summary>
public static class SuggestionBadge
{
	public static Visibility Visible(string id)
	{
		return App.GetService<PlaybackCoordinator>().IsSuggested(id) ? Visibility.Visible : Visibility.Collapsed;
	}

	public static string Reason(string id)
	{
		return Recommender.Current?.ReasonFor(id) ?? L.T("Sugerida pelo Audial");
	}
}
