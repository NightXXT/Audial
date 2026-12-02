using System;
using System.Collections.Generic;
using YtMusic.Core.Models;

namespace YtMusic.Core.Playback;

public sealed class PlaybackQueue
{
	private readonly List<Track> _items = new List<Track>();

	public IReadOnlyList<Track> Items => _items;

	public int CurrentIndex { get; private set; } = -1;


	public Track? Current
	{
		get
		{
			if (CurrentIndex < 0 || CurrentIndex >= _items.Count)
			{
				return null;
			}
			return _items[CurrentIndex];
		}
	}

	public bool HasNext => CurrentIndex + 1 < _items.Count;

	public bool HasPrevious => CurrentIndex > 0;

	/// <summary>The order the list had before it was shuffled (null when it is not shuffled).</summary>
	private List<Track>? _original;

	/// <summary>True while the list is in shuffled order; <see cref="Unshuffle"/> puts the original order back.</summary>
	public bool IsShuffled => _original != null;

	public event EventHandler? Changed;

	public void Replace(IEnumerable<Track> tracks, int startIndex)
	{
		_original = null;
		_items.Clear();
		_items.AddRange(tracks);
		CurrentIndex = ((_items.Count == 0) ? (-1) : Math.Clamp(startIndex, 0, _items.Count - 1));
		this.Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>
	/// Mixes the rest of the list: the current track stays (and moves to the top), every other track follows in random
	/// order. The original order is kept for <see cref="Unshuffle"/>.
	/// </summary>
	public void Shuffle(Random? random = null)
	{
		if (_items.Count == 0)
		{
			return;
		}
		random ??= Random.Shared;
		_original ??= new List<Track>(_items);
		Track? current = Current;
		List<Track> rest = new List<Track>(_items.Count);
		for (int i = 0; i < _items.Count; i++)
		{
			if (i != CurrentIndex)
			{
				rest.Add(_items[i]);
			}
		}
		for (int i = rest.Count - 1; i > 0; i--)
		{
			int j = random.Next(i + 1);
			(rest[i], rest[j]) = (rest[j], rest[i]);
		}
		_items.Clear();
		if ((object?)current != null)
		{
			_items.Add(current);
		}
		_items.AddRange(rest);
		CurrentIndex = (object?)current != null ? 0 : -1;
		this.Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>Puts the order from before <see cref="Shuffle"/> back, staying on the current track.</summary>
	public void Unshuffle()
	{
		if (_original == null)
		{
			return;
		}
		Track? current = Current;
		List<Track> original = _original;
		_original = null;
		_items.Clear();
		_items.AddRange(original);
		int index = -1;
		if ((object?)current != null)
		{
			index = _items.FindIndex((Track t) => (object)t == current);
			if (index < 0)
			{
				index = _items.FindIndex((Track t) => t.Id == current.Id);
			}
		}
		CurrentIndex = index >= 0 ? index : (_items.Count == 0 ? -1 : 0);
		this.Changed?.Invoke(this, EventArgs.Empty);
	}

	public void Add(Track track)
	{
		_items.Add(track);
		_original?.Add(track);
		this.Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>Puts a track at this place in the list (a suggestion in the middle of a shuffled list). It is not
	/// part of the original order, so turning shuffle off leaves it out.</summary>
	public void Insert(int index, Track track)
	{
		index = Math.Clamp(index, 0, _items.Count);
		_items.Insert(index, track);
		if (index <= CurrentIndex)
		{
			CurrentIndex++;
		}
		this.Changed?.Invoke(this, EventArgs.Empty);
	}

	public void Update(int index, Track track)
	{
		if (index >= 0 && index < _items.Count)
		{
			if (_original != null)
			{
				int o = _original.FindIndex((Track t) => (object)t == _items[index]);
				if (o >= 0)
				{
					_original[o] = track;
				}
			}
			_items[index] = track;
			this.Changed?.Invoke(this, EventArgs.Empty);
		}
	}

	public bool MoveTo(int index)
	{
		if (index < 0 || index >= _items.Count)
		{
			return false;
		}
		CurrentIndex = index;
		this.Changed?.Invoke(this, EventArgs.Empty);
		return true;
	}

	public bool MoveNext()
	{
		return MoveTo(CurrentIndex + 1);
	}

	public bool MovePrevious()
	{
		if (CurrentIndex > 0)
		{
			return MoveTo(CurrentIndex - 1);
		}
		return false;
	}

	public void RemoveAt(int index)
	{
		if (index >= 0 && index < _items.Count)
		{
			if (_original != null)
			{
				Track removed = _items[index];
				int o = _original.FindIndex((Track t) => (object)t == removed);
				if (o >= 0)
				{
					_original.RemoveAt(o);
				}
			}
			_items.RemoveAt(index);
			if (index < CurrentIndex)
			{
				CurrentIndex--;
			}
			else if (index == CurrentIndex && CurrentIndex >= _items.Count)
			{
				CurrentIndex = _items.Count - 1;
			}
			this.Changed?.Invoke(this, EventArgs.Empty);
		}
	}

	public void Clear()
	{
		_original = null;
		_items.Clear();
		CurrentIndex = -1;
		this.Changed?.Invoke(this, EventArgs.Empty);
	}
}
