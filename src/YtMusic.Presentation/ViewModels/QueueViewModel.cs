using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Core.Localization;

namespace YtMusic.Presentation.ViewModels;

public sealed class QueueViewModel : ObservableObject
{
	private readonly PlaybackCoordinator _playback;

	private readonly IUiDispatcher _ui;

	public ObservableCollection<Track> Items { get; } = new ObservableCollection<Track>();


	public IAsyncRelayCommand<Track> PlayIndexCommand { get; }

	public IAsyncRelayCommand<Track> RemoveCommand { get; }

	public IAsyncRelayCommand ClearCommand { get; }

	public ObservableCollection<Track> UpNext { get; } = new ObservableCollection<Track>();


	public bool IsEmpty => Items.Count == 0;

	public string CurrentTitle => _playback.Queue.Current?.Title ?? "";

	public Track? Current => _playback.Queue.Current;

	public bool HasCurrent => (object)Current != null;

	public string Position => L.F("Faixa {0:00} de {1}", _playback.Queue.CurrentIndex + 1, Items.Count);

	public string Summary
	{
		get
		{
			if (Items.Count == 0)
			{
				return L.T("Nenhuma faixa preparada");
			}
			return (Items.Count == 1) ? L.T("1 faixa preparada") : L.F("{0} faixas preparadas", Items.Count);
		}
	}

	public QueueViewModel(PlaybackCoordinator playback, IUiDispatcher ui)
	{
		_playback = playback;
		_ui = ui;
		_playback.Queue.Changed += delegate
		{
			_ui.Post(Refresh);
		};
		PlayIndexCommand = new AsyncRelayCommand<Track>((Track? t) => ((object)t != null) ? _playback.PlayIndexAsync(Items.IndexOf(t)) : Task.CompletedTask);
		RemoveCommand = new AsyncRelayCommand<Track>((Track? t) => ((object)t != null) ? _playback.RemoveAsync(Items.IndexOf(t)) : Task.CompletedTask);
		ClearCommand = new AsyncRelayCommand(_playback.ClearAsync);
		Refresh();
	}

	private void Refresh()
	{
		List<Track> all = _playback.Queue.Items.ToList();
		List<Track> upNext = all.Skip(Math.Max(0, _playback.Queue.CurrentIndex + 1)).ToList();
		// The lists change only where they differ, never with a Clear: a Clear ("reset") reaching the "A seguir" list
		// of a page that is not on screen made WinUI throw "Erro não especificado", and the skip to the next track
		// stopped half way. A failed list update must never stop the playback, so it is only left for the next one.
		try
		{
			Sync(Items, all);
			Sync(UpNext, upNext);
		}
		catch (System.Runtime.InteropServices.COMException)
		{
		}
		OnPropertyChanged("IsEmpty");
		OnPropertyChanged("CurrentTitle");
		OnPropertyChanged("Current");
		OnPropertyChanged("HasCurrent");
		OnPropertyChanged("Position");
		OnPropertyChanged("Summary");
	}

	/// <summary>Turns the list into the target with the fewest changes: what moved off the top goes, the rest is
	/// kept where it matches and only the end changes.</summary>
	private static void Sync(ObservableCollection<Track> list, List<Track> target)
	{
		// the usual change after a skip: one or a few tracks left the top
		if (target.Count > 0)
		{
			for (int k = 1; k <= 3 && k < list.Count; k++)
			{
				if ((object)list[k] == target[0])
				{
					for (int r = 0; r < k; r++)
					{
						list.RemoveAt(0);
					}
					break;
				}
			}
		}
		int same = 0;
		while (same < list.Count && same < target.Count && (object)list[same] == target[same])
		{
			same++;
		}
		// a whole new list (another playlist): one reset is lighter than hundreds of removals; if WinUI refuses the
		// reset, the items are already gone from the list and the page simply catches up on its next update
		if (same == 0 && list.Count > 40)
		{
			try
			{
				list.Clear();
			}
			catch (System.Runtime.InteropServices.COMException)
			{
			}
		}
		while (list.Count > same)
		{
			list.RemoveAt(list.Count - 1);
		}
		for (int i = same; i < target.Count; i++)
		{
			list.Add(target[i]);
		}
	}
}
