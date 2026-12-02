using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace YtMusic.Core.Abstractions;

/// <summary>Completions for what is being typed in a search box (songs, artists), as the catalogue suggests them.</summary>
public interface ISearchSuggestions
{
	Task<IReadOnlyList<string>> GetSearchSuggestionsAsync(string input, CancellationToken ct);
}
