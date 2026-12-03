using System.Text.Json;
using YtMusic.Core.Models;
using YtMusic.Services;

namespace YtMusic.Mobile.Platform;

/// <summary>
/// "Curtidas" do celular: o coração guarda a música aqui, no aparelho (sem conta). Mais nova primeiro.
/// </summary>
public sealed class Likes
{
	private readonly string _path = Path.Combine(AppPaths.DataDirectory, "liked.json");

	private List<Track> _items = new();

	public Likes()
	{
		try
		{
			if (File.Exists(_path))
			{
				_items = JsonSerializer.Deserialize<List<Track>>(File.ReadAllText(_path)) ?? new();
			}
		}
		catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
		{
			YtMusic.App.App.Diagnose("Curtidas: " + ex.Message);
		}
	}

	public IReadOnlyList<Track> Items => _items;

	public event Action? Changed;

	public bool Contains(Track? track) => track != null && _items.Any(t => t.Id == track.Id);

	/// <summary>Curte ou descurte; devolve se ficou curtida.</summary>
	public bool Toggle(Track track)
	{
		bool liked = !Contains(track);
		_items = liked ? new[] { track }.Concat(_items).ToList() : _items.Where(t => t.Id != track.Id).ToList();
		try
		{
			Directory.CreateDirectory(AppPaths.DataDirectory);
			File.WriteAllText(_path, JsonSerializer.Serialize(_items));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			YtMusic.App.App.Diagnose("Curtidas: " + ex.Message);
		}
		Changed?.Invoke();
		return liked;
	}
}
