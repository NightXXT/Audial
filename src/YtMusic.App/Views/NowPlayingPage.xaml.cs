using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using YtMusic.App.Platform;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Services.Library;
using YtMusic.Presentation.ViewModels;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;
public sealed partial class NowPlayingPage : Page
{
	public PlayerViewModel ViewModel { get; }

	public QueueViewModel Queue { get; }

	private string _tab = "next";

	private string? _lyricsFor;

	private CancellationTokenSource? _lyricsCts;

	private IReadOnlyList<LyricLine>? _synced;

	private int _litLine = -1;

	// karaoke clock: the player reports its position a few times a second; between reports the time runs on
	private double _posAt;

	private readonly System.Diagnostics.Stopwatch _posClock = System.Diagnostics.Stopwatch.StartNew();

	private DispatcherTimer? _karaoke;

	private static readonly Windows.UI.Color KaraokeOff = Windows.UI.Color.FromArgb(255, 243, 244, 246);

	private static readonly Windows.UI.Color KaraokeOn = Windows.UI.Color.FromArgb(255, 251, 113, 133);

	public NowPlayingPage()
	{
		ViewModel = App.GetService<PlayerViewModel>();
		Queue = App.GetService<QueueViewModel>();
		InitializeComponent();
		UiHelpers.AttachSeek(Seek, ViewModel);
		UpdateTabs("next");
		base.Loaded += delegate
		{
			ViewModel.PropertyChanged += OnPlayerChanged;
			_ = FollowCoverGlowAsync(animate: false);
			_ = ShowPlaysAsync();
			RefreshSeek();
			if (_tab == "lyrics" && _synced != null)
			{
				StartKaraoke();
			}
		};
		base.Unloaded += delegate
		{
			StopKaraoke();
			StopGlow();
			_glowFor = null;
			ViewModel.PropertyChanged -= OnPlayerChanged;
		};
	}

	private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
	{
		string propertyName = e.PropertyName;
		if ((propertyName == "PositionSeconds" || propertyName == "DurationSeconds") ? true : false)
		{
			RefreshSeek();
			_posAt = ViewModel.PositionSeconds;
			_posClock.Restart();
		}
		else if (propertyName == "CurrentTrack")
		{
			_ = FollowCoverGlowAsync(animate: true);
			_ = ShowPlaysAsync();
			if (_tab == "lyrics")
			{
				_ = LoadLyricsAsync();
			}
		}
	}

	private CancellationTokenSource? _playsCts;

	/// <summary>The plays under the album: the list's number, or the exact count of this upload when the list had none.</summary>
	private async Task ShowPlaysAsync()
	{
		_playsCts?.Cancel();
		CancellationTokenSource cts = _playsCts = new CancellationTokenSource();
		Track? track = ViewModel.CurrentTrack;
		PlaysLine.Text = track?.PlaysText ?? "";
		PlaysLine.Visibility = string.IsNullOrEmpty(PlaysLine.Text) ? Visibility.Collapsed : Visibility.Visible;
		// the list's number is the one YouTube Music shows (every upload of the song together); the player's count is
		// only this upload's, so it is asked for only when the list did not say (the radio, a saved playlist)
		if ((object?)track == null || track.IsLocal || track.IsDemo || track.HasPlays)
		{
			return;
		}
		try
		{
			long? exact = await App.GetService<YouTubeMusicLibraryProvider>().GetPlayCountAsync(track.Id, cts.Token);
			if (cts.IsCancellationRequested || exact is not long n)
			{
				return;
			}
			// a video counts views; a song (or a track the list did not say) counts plays
			PlaysLine.Text = YtMusic.Core.Models.PlayCount.FormatFull(n, track.PlaysAreViews);
			PlaysLine.Visibility = Visibility.Visible;
			App.Diagnose($"Tocando agora: {track.Id} {PlaysLine.Text}");
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			// no count today: the line stays as the list said, or hidden
		}
	}

	private void RefreshSeek()
	{
		if (ViewModel.IsSeeking)
		{
			return;
		}
		Seek.Maximum = Math.Max(1.0, ViewModel.DurationSeconds);
		Seek.Value = Math.Min(ViewModel.PositionSeconds, Seek.Maximum);
	}

	private void OnContentSizeChanged(object sender, SizeChangedEventArgs e)
	{
		bool flag = e.NewSize.Width < 960.0;
		RightColumn.Width = (flag ? new GridLength(0.0) : new GridLength(1.0, GridUnitType.Star));
		Grid.SetColumn(SidePanel, (!flag) ? 1 : 0);
		Grid.SetRow(SidePanel, flag ? 1 : 0);
	}

	private void OnTabClick(object sender, RoutedEventArgs e)
	{
		if (sender is Button { Tag: string tag })
		{
			UpdateTabs(tag);
		}
	}

	internal void ShowTab(string tag)
	{
		UpdateTabs(tag);
	}

	private void UpdateTabs(string tag)
	{
		_tab = tag;
		if (tag == "lyrics")
		{
			_ = LoadLyricsAsync();
			_litLine = -1;
			DispatcherQueue.TryEnqueue(FollowLyrics);
			if (_synced != null)
			{
				StartKaraoke();
			}
		}
		else
		{
			StopKaraoke();
		}
		NextPanel.Visibility = ((tag == "next") ? Visibility.Visible : Visibility.Collapsed);
		LyricsPanel.Visibility = ((tag == "lyrics") ? Visibility.Visible : Visibility.Collapsed);
		foreach (Button item in Tabs.Children.OfType<Button>())
		{
			bool flag = item.Tag as string == tag;
			item.Background = (Brush)Application.Current.Resources[flag ? "Brush.Accent" : "Brush.SurfaceRaised"];
			item.Foreground = (Brush)Application.Current.Resources[flag ? "Brush.AccentText" : "Brush.TextSecondary"];
		}
	}

	// ---------- Letra: the lyrics YouTube Music shows for the song (plain text, with its credit line) ----------

	private async Task LoadLyricsAsync(bool retry = false)
	{
		Track? track = ViewModel.CurrentTrack;
		string? id = track?.Id;
		if (!retry && id == _lyricsFor && id != null)
		{
			return;
		}
		_lyricsFor = id;
		_lyricsCts?.Cancel();
		CancellationTokenSource cts = (_lyricsCts = new CancellationTokenSource());
		LyricsRetry.Visibility = Visibility.Collapsed;
		if ((object?)track == null)
		{
			ShowLyricsStatus(L.T("Nada tocando"), L.T("Escolha uma música para ver a letra."), busy: false);
			return;
		}
		if (track.IsDemo)
		{
			ShowLyricsStatus(L.T("Letra indisponível"), L.T("As músicas de demonstração não têm letra."), busy: false);
			return;
		}
		ShowLyricsStatus(L.T("Buscando a letra…"), "", busy: true);
		try
		{
			// Both sources at once: LRCLIB for timed lyrics, YouTube Music for its own (plain) text.
			Task<(Lyrics? Lyrics, bool Failed)> timed = Safe(() => App.GetService<LrcLibClient>().GetLyricsAsync(track, cts.Token));
			Task<(Lyrics? Lyrics, bool Failed)> music = Safe(() => App.GetService<YouTubeMusicLibraryProvider>().GetLyricsAsync(track.Id, cts.Token));
			await Task.WhenAll(timed, music);
			if (cts.IsCancellationRequested)
			{
				return;
			}
			Lyrics? lyrics = (timed.Result.Lyrics?.IsSynced ?? false) ? timed.Result.Lyrics : (music.Result.Lyrics ?? timed.Result.Lyrics);
			if ((object?)lyrics == null)
			{
				if (timed.Result.Failed && music.Result.Failed)
				{
					throw new System.Net.Http.HttpRequestException("lyrics");
				}
				ShowLyricsStatus(L.T("Letra indisponível"), L.T("Não achamos a letra desta música."), busy: false);
				return;
			}
			ShowLyrics(lyrics);
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex) when (ex is ProviderException || ex is System.Net.Http.HttpRequestException || ex is System.Text.Json.JsonException || ex is InvalidOperationException)
		{
			if (!cts.IsCancellationRequested)
			{
				_lyricsFor = null;
				ShowLyricsStatus(L.T("Não deu para carregar a letra"), (ex is ProviderException) ? ex.Message : L.T("Confira sua conexão e tente de novo."), busy: false);
				LyricsRetry.Visibility = Visibility.Visible;
			}
		}
	}

	private static async Task<(Lyrics? Lyrics, bool Failed)> Safe(Func<Task<Lyrics?>> fetch)
	{
		try
		{
			return (await fetch(), false);
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex) when (ex is ProviderException || ex is System.Net.Http.HttpRequestException || ex is System.Text.Json.JsonException || ex is InvalidOperationException)
		{
			return (null, true);
		}
	}

	private void ShowLyrics(Lyrics lyrics)
	{
		_synced = lyrics.IsSynced ? lyrics.Lines : null;
		_litLine = -1;
		LyricsLines.Children.Clear();
		if (_synced != null)
		{
			LyricsText.Visibility = Visibility.Collapsed;
			LyricsLines.Visibility = Visibility.Visible;
			foreach (LyricLine line in _synced)
			{
				TextBlock block = new TextBlock
				{
					FontSize = 20,
					FontWeight = Microsoft.UI.Text.FontWeights.Bold,
					TextWrapping = TextWrapping.Wrap,
					Opacity = 0.38,
					Tag = line.Seconds,
					OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(280) },
					ScaleTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(280) }
				};
				string[] words = ((line.Text.Length == 0) ? "♪" : line.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
				for (int w = 0; w < words.Length; w++)
				{
					block.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
					{
						Text = (w < words.Length - 1) ? (words[w] + " ") : words[w],
						Foreground = new SolidColorBrush(KaraokeOff)
					});
				}
				block.SizeChanged += delegate
				{
					block.CenterPoint = new System.Numerics.Vector3(0f, (float)block.ActualHeight / 2f, 0f);
				};
				block.Tapped += async delegate
				{
					await ViewModel.SeekToAsync((double)block.Tag);
				};
				LyricsLines.Children.Add(block);
			}
		}
		else
		{
			LyricsText.Text = lyrics.Text;
			LyricsText.Visibility = Visibility.Visible;
			LyricsLines.Visibility = Visibility.Collapsed;
		}
		LyricsSource.Text = lyrics.Source ?? "";
		LyricsSource.Visibility = string.IsNullOrEmpty(lyrics.Source) ? Visibility.Collapsed : Visibility.Visible;
		LyricsStatus.Visibility = Visibility.Collapsed;
		LyricsContent.Visibility = Visibility.Visible;
		LyricsScroll.ChangeView(null, 0.0, null, disableAnimation: true);
		FollowLyrics();
		if (_synced != null)
		{
			StartKaraoke();
		}
		else
		{
			StopKaraoke();
		}
	}

	private void StartKaraoke()
	{
		if (_karaoke == null)
		{
			_karaoke = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
			_karaoke.Tick += delegate
			{
				FollowLyrics();
			};
		}
		_karaoke.Start();
	}

	private void StopKaraoke()
	{
		_karaoke?.Stop();
	}

	/// <summary>Where the song is now: the last reported position plus the time since, while it plays.</summary>
	private double KaraokeNow()
	{
		double since = ViewModel.IsPlaying ? Math.Min(_posClock.Elapsed.TotalSeconds, 1.0) : 0.0;
		return _posAt + since;
	}

	/// <summary>
	/// Paints the line being sung word by word: LRCLIB times lines, not words, so the words share the line's
	/// singing time in proportion to their length, and the word being sung blends from white to rose.
	/// </summary>
	private void PaintLine(TextBlock block, int index, double now)
	{
		IReadOnlyList<LyricLine> lines = _synced!;
		double start = lines[index].Seconds;
		double next = (index + 1 < lines.Count) ? lines[index + 1].Seconds : (start + 4.0);
		int chars = Math.Max(1, lines[index].Text.Length);
		double span = Math.Max(0.4, Math.Min((next - start) * 0.92, 0.6 + chars * 0.085));
		double sung = Math.Clamp((now - start) / span, 0.0, 1.0) * chars;
		double at = 0.0;
		foreach (Microsoft.UI.Xaml.Documents.Inline inline in block.Inlines)
		{
			if (!(inline is Microsoft.UI.Xaml.Documents.Run run))
			{
				continue;
			}
			double len = Math.Max(1, run.Text.TrimEnd().Length);
			double k = Math.Clamp((sung - at) / len, 0.0, 1.0);
			at += run.Text.Length;
			Windows.UI.Color c = Windows.UI.Color.FromArgb(255, (byte)(KaraokeOff.R + (KaraokeOn.R - KaraokeOff.R) * k), (byte)(KaraokeOff.G + (KaraokeOn.G - KaraokeOff.G) * k), (byte)(KaraokeOff.B + (KaraokeOn.B - KaraokeOff.B) * k));
			if (run.Foreground is SolidColorBrush brush && brush.Color != c)
			{
				brush.Color = c;
			}
		}
	}

	private static void ResetLine(TextBlock block)
	{
		foreach (Microsoft.UI.Xaml.Documents.Inline inline in block.Inlines)
		{
			if (inline is Microsoft.UI.Xaml.Documents.Run { Foreground: SolidColorBrush brush })
			{
				brush.Color = KaraokeOff;
			}
		}
	}

	/// <summary>Lights the line being sung and keeps it a third of the way down the panel.</summary>
	private void FollowLyrics()
	{
		IReadOnlyList<LyricLine>? lines = _synced;
		if (lines == null || _tab != "lyrics" || LyricsLines.Children.Count != lines.Count)
		{
			return;
		}
		double now = KaraokeNow() + 0.15;
		int lit = -1;
		for (int i = 0; i < lines.Count && lines[i].Seconds <= now; i++)
		{
			lit = i;
		}
		if (lit >= 0)
		{
			PaintLine((TextBlock)LyricsLines.Children[lit], lit, now);
		}
		if (lit == _litLine)
		{
			return;
		}
		if (_litLine >= 0 && _litLine < LyricsLines.Children.Count)
		{
			TextBlock previous = (TextBlock)LyricsLines.Children[_litLine];
			ResetLine(previous);
			previous.Opacity = 0.38;
			previous.Scale = new System.Numerics.Vector3(1f, 1f, 1f);
		}
		_litLine = lit;
		if (lit < 0)
		{
			LyricsScroll.ChangeView(null, 0.0, null);
			return;
		}
		TextBlock current = (TextBlock)LyricsLines.Children[lit];
		current.Opacity = 1.0;
		current.Scale = new System.Numerics.Vector3(1.06f, 1.06f, 1f);
		double y = current.TransformToVisual(LyricsLines).TransformPoint(new Windows.Foundation.Point(0.0, 0.0)).Y;
		LyricsScroll.ChangeView(null, Math.Max(0.0, y - LyricsScroll.ViewportHeight * 0.33), null);
	}

	private void ShowLyricsStatus(string heading, string note, bool busy)
	{
		_synced = null;
		LyricsHeading.Text = heading;
		LyricsNote.Text = note;
		LyricsNote.Visibility = string.IsNullOrEmpty(note) ? Visibility.Collapsed : Visibility.Visible;
		LyricsRing.IsActive = busy;
		LyricsRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
		LyricsContent.Visibility = Visibility.Collapsed;
		LyricsStatus.Visibility = Visibility.Visible;
	}

	private void OnLyricsRetry(object sender, RoutedEventArgs e)
	{
		_ = LoadLyricsAsync(retry: true);
	}

	private void OnAddToPlaylist(object sender, RoutedEventArgs e)
	{
		Track? track = ViewModel.CurrentTrack;
		if ((object?)track != null)
		{
			PlaylistMenu.ShowAddMenu((FrameworkElement)sender, new Track[1] { track });
		}
	}

	private async void OnSongMix(object sender, RoutedEventArgs e)
	{
		Track? track = ViewModel.CurrentTrack;
		if ((object?)track == null)
		{
			return;
		}
		if (!App.GetService<Platform.Recommendations.Recommender>().CanMix(track))
		{
			PlaylistMenu.Notify((FrameworkElement)sender, L.T("Mix só para músicas do catálogo"));
			return;
		}
		await PlaylistMenu.PlaySongMixAsync((FrameworkElement)sender, track);
	}

	private void OnUpNextClick(object sender, RoutedEventArgs e)
	{
		if (UiHelpers.ItemOf(sender) is Track dataContext)
		{
			Queue.PlayIndexCommand.Execute(dataContext);
		}
	}

	private void OnBack(object sender, RoutedEventArgs e)
	{
		GoBack();
	}

	private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
	{
		GoBack();
		args.Handled = true;
	}

	private void GoBack()
	{
		if (base.Frame.CanGoBack)
		{
			base.Frame.GoBack();
		}
		else
		{
			((App)Application.Current).NavigateTo("home");
		}
	}

	private void OnMiniPlayer(object sender, RoutedEventArgs e)
	{
		((App)Application.Current).ShowMiniPlayer();
	}

	private void OnArtist(object sender, RoutedEventArgs e)
	{
		((App)Application.Current).NavigateTo("artist");
	}

	private void OnOpenQueue(object sender, RoutedEventArgs e)
	{
		((App)Application.Current).NavigateTo("queue");
	}
}
