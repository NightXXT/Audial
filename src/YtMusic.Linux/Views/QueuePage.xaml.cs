using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Linux.Platform;

namespace YtMusic.Linux.Views;

/// <summary>Fila do Stitch: cartão "Tocando agora" com brilho, "A seguir" com duração restante, "Limpar fila".</summary>
public sealed partial class QueuePage : Page
{
	private readonly PlaybackCoordinator _playback;
	private readonly ISound _player;

	public QueuePage()
	{
		InitializeComponent();
		_playback = App.Services.GetRequiredService<PlaybackCoordinator>();
		_player = App.Services.GetRequiredService<ISound>();
		_playback.Queue.Changed += OnChanged;
		_playback.CurrentTrackChanged += OnChanged;
		Unloaded += (_, _) =>
		{
			_playback.Queue.Changed -= OnChanged;
			_playback.CurrentTrackChanged -= OnChanged;
		};
		Render();
	}

	private void OnChanged(object? sender, EventArgs e) => Render();

	private void Render()
	{
		IReadOnlyList<Track> items = _playback.Queue.Items;
		int current = _playback.Queue.CurrentIndex;
		Count.Text = items.Count == 1 ? "1 faixa na fila" : $"{items.Count} faixas na fila";
		Quality.Text = _player.Format ?? "";

		Track? playing = _playback.CurrentTrack;
		if (playing == null)
		{
			Current.Content = Ui.Text("Nada tocando agora.", "Body");
		}
		else
		{
			Grid row = Ui.TrackRow(playing, null, false, 80);
			row.Padding = new Thickness(20);
			row.CornerRadius = new CornerRadius(20);
			var glow = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0) };
			glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x40, 0xF4, 0x3F, 0x5E), Offset = 0 });
			glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x1E, 0x20, 0x29), Offset = 1 });
			row.Background = glow;
			Current.Content = row;
		}

		Upcoming.Children.Clear();
		TimeSpan left = TimeSpan.Zero;
		for (int i = current + 1; i < items.Count; i++)
		{
			int index = i;
			Track track = items[i];
			left += track.Duration ?? TimeSpan.Zero;
			Grid content = Ui.TrackRow(track, null, false);
			content.Background = Ui.Brush("RaisedBrush");
			content.CornerRadius = new CornerRadius(14);
			content.Padding = new Thickness(16, 10, 16, 10);
			var row = new Button
			{
				Style = (Style)Application.Current.Resources["PlainButton"],
				Padding = new Thickness(0),
				CornerRadius = new CornerRadius(14),
				HorizontalAlignment = HorizontalAlignment.Stretch,
				HorizontalContentAlignment = HorizontalAlignment.Stretch,
				Content = content,
			};
			row.Click += async (_, _) => await _playback.PlayIndexAsync(index);
			Upcoming.Children.Add(row);
		}
		if (Upcoming.Children.Count == 0)
		{
			Upcoming.Children.Add(Ui.Text("Nada na fila depois desta música.", "Body"));
		}
		Remaining.Text = left > TimeSpan.Zero ? $"Duração restante: {Math.Round(left.TotalMinutes)} min" : "";
	}

	private async void OnClear(object sender, RoutedEventArgs e) => await _playback.ClearAsync();
}
