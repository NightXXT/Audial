using Windows.ApplicationModel.DataTransfer;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Linux.Platform;
using YtMusic.Services.Together;

namespace YtMusic.Linux.Views;

/// <summary>
/// Ouvir junto do Stitch: Criar sala / Entrar com código e, com a sala aberta, o código, a música sincronizada e quem
/// está na sala. É a mesma sala do Windows (ListenRoom): Linux e Windows podem ouvir juntos.
/// </summary>
public sealed partial class TogetherPage : Page
{
	private readonly ListenRoom _room = App.Services.GetRequiredService<ListenRoom>();
	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();
	private readonly ISound _player = App.Services.GetRequiredService<ISound>();
	private readonly StackPanel _body = new() { Spacing = 28 };
	private readonly TextBox _code = new() { PlaceholderText = "Ex.: AUD-K3P7Q-M2X9R", CornerRadius = new CornerRadius(20), Padding = new Thickness(18, 9, 18, 0), FontSize = 15 };
	private readonly TextBlock _notice = new() { Style = (Style)Application.Current.Resources["Small"], Foreground = (Brush)Application.Current.Resources["AccentLightBrush"], TextWrapping = TextWrapping.Wrap };
	private Border? _fill;
	private TextBlock? _elapsed;

	public TogetherPage()
	{
		var page = new StackPanel { Padding = new Thickness(32, 28, 32, 32), Spacing = 12 };
		var live = Rounded.Pill(new Border { Background = Windows.UI.Color.FromArgb(0x26, 0xF4, 0x3F, 0x5E).ToBrush(), CornerRadius = new CornerRadius(999), Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left });
		var liveText = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
		liveText.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 7, Height = 7, Fill = Ui.Brush("AccentBrush"), VerticalAlignment = VerticalAlignment.Center });
		TextBlock caps = Ui.Text("SESSÃO EM TEMPO REAL", "Caps");
		caps.Foreground = Ui.Brush("AccentLightBrush");
		liveText.Children.Add(caps);
		live.Child = liveText;
		page.Children.Add(live);
		page.Children.Add(Ui.Text("Ouvir junto", "Display"));
		TextBlock intro = Ui.Text("Crie uma sala ou entre com um código para tocar a mesma música, no mesmo segundo, com os seus amigos — no Linux ou no Windows.", "Body");
		intro.TextWrapping = TextWrapping.Wrap;
		intro.MaxWidth = 780;
		intro.HorizontalAlignment = HorizontalAlignment.Left;
		page.Children.Add(intro);
		_body.Margin = new Thickness(0, 20, 0, 0);
		page.Children.Add(_body);
		Content = new ScrollViewer { Content = page };

		_room.Changed += OnChanged;
		_playback.CurrentTrackChanged += OnChanged;
		_player.PositionChanged += OnPosition;
		Unloaded += (_, _) =>
		{
			_room.Changed -= OnChanged;
			_playback.CurrentTrackChanged -= OnChanged;
			_player.PositionChanged -= OnPosition;
		};
		Render();
	}

	private void OnChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Render);

	private void Render()
	{
		_body.Children.Clear();
		_notice.Text = _room.Notice ?? "";
		if (_room.Role == RoomRole.None)
		{
			var cards = new Grid { ColumnSpacing = 24 };
			cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			var create = new Button { Style = (Style)Application.Current.Resources["PrimaryPill"], Content = "Criar nova sala", Padding = new Thickness(24, 11, 24, 11), HorizontalAlignment = HorizontalAlignment.Left };
			create.Click += (_, _) => _room.Create(Environment.UserName);
			cards.Children.Add(Choice("", "AccentBrush", "Criar sala", "Você vira o anfitrião: escolhe as músicas, controla a fila e passa o código para quem quiser.", create));

			var join = new Button { Style = (Style)Application.Current.Resources["SecondaryPill"], Content = "Entrar", Padding = new Thickness(24, 9, 24, 9) };
			join.Click += async (_, _) => await JoinAsync();
			var row = new Grid { ColumnSpacing = 12 };
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			row.Children.Add(_code);
			Grid.SetColumn(join, 1);
			row.Children.Add(join);
			var joinPanel = new StackPanel { Spacing = 10 };
			joinPanel.Children.Add(row);
			joinPanel.Children.Add(_notice);
			FrameworkElement second = Choice("", "VioletBrush", "Entrar com código", "Recebeu um convite? Cole o código da sala aqui e o seu player acompanha o do anfitrião.", joinPanel);
			Grid.SetColumn(second, 1);
			cards.Children.Add(second);
			_body.Children.Add(cards);
			return;
		}
		_body.Children.Add(ActiveRoom());
	}

	private async Task JoinAsync()
	{
		string? code = RoomSignal.ParseCode(_code.Text);
		if (code == null)
		{
			_notice.Text = "Esse código não parece de uma sala do Audial (AUD-XXXXX-XXXXX).";
			return;
		}
		_notice.Text = "Entrando na sala…";
		if (!await _room.JoinAsync(code, Environment.UserName))
		{
			_notice.Text = _room.Notice ?? "Não deu para entrar. Confira o código e tente de novo.";
		}
	}

	private static FrameworkElement Choice(string glyph, string tint, string title, string text, UIElement action)
	{
		var panel = new StackPanel { Spacing = 14 };
		panel.Children.Add(new Border
		{
			Width = 52,
			Height = 52,
			CornerRadius = new CornerRadius(16),
			Background = Ui.Brush("SelectedBrush"),
			HorizontalAlignment = HorizontalAlignment.Left,
			Child = Ui.Icon(glyph, 22, tint),
		});
		panel.Children.Add(Ui.Text(title, "Headline"));
		TextBlock body = Ui.Text(text, "Body");
		body.TextWrapping = TextWrapping.Wrap;
		panel.Children.Add(body);
		if (action is FrameworkElement fe)
		{
			fe.Margin = new Thickness(0, 14, 0, 0);
		}
		panel.Children.Add(action);
		return new Border
		{
			Background = Ui.Brush("RaisedBrush"),
			BorderBrush = Ui.Brush("StrokeBrush"),
			BorderThickness = new Thickness(1),
			CornerRadius = new CornerRadius(28),
			Padding = new Thickness(32),
			Child = panel,
		};
	}

	private UIElement ActiveRoom()
	{
		var card = new StackPanel { Spacing = 28 };
		// faixa do topo: sala ativa, código, copiar, sair
		var top = new Grid { ColumnSpacing = 12 };
		top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		var status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
		status.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 10, Height = 10, Fill = Ui.Brush("AccentBrush"), VerticalAlignment = VerticalAlignment.Center });
		TextBlock caps = Ui.Text(_room.Role == RoomRole.Host ? "SALA ATIVA  •  VOCÊ É O ANFITRIÃO" : "SALA ATIVA  •  CONVIDADO", "Caps");
		caps.Foreground = Ui.Brush("TextPrimaryBrush");
		status.Children.Add(caps);
		top.Children.Add(status);
		var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
		var code = Rounded.Pill(new Border { Background = Ui.Brush("SelectedBrush"), CornerRadius = new CornerRadius(999), Padding = new Thickness(16, 7, 16, 7) });
		var codeText = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
		codeText.Children.Add(new TextBlock { Text = "CÓDIGO", FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.Bold, CharacterSpacing = 100, Foreground = Ui.Brush("TextMutedBrush"), VerticalAlignment = VerticalAlignment.Center });
		codeText.Children.Add(new TextBlock { Text = _room.Code ?? "", FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.Bold, CharacterSpacing = 80, Foreground = Ui.Brush("AccentLightBrush") });
		code.Child = codeText;
		actions.Children.Add(code);
		var copy = new Button { Style = (Style)Application.Current.Resources["SecondaryPill"], Content = "Copiar" };
		copy.Click += (_, _) =>
		{
			var data = new DataPackage();
			data.SetText(_room.Code ?? "");
			Clipboard.SetContent(data);
			copy.Content = "Copiado";
		};
		actions.Children.Add(copy);
		var leave = new Button { Style = (Style)Application.Current.Resources["SecondaryPill"], Content = "Sair da sala" };
		leave.Click += (_, _) => _room.Leave();
		actions.Children.Add(leave);
		Grid.SetColumn(actions, 1);
		top.Children.Add(actions);
		card.Children.Add(top);

		// música sincronizada + quem está na sala
		var columns = new Grid { ColumnSpacing = 28 };
		columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
		columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
		columns.Children.Add(NowSynced());
		FrameworkElement people = People();
		Grid.SetColumn(people, 1);
		columns.Children.Add(people);
		card.Children.Add(columns);
		if (!string.IsNullOrEmpty(_room.Notice))
		{
			card.Children.Add(_notice);
		}
		return new Border
		{
			Background = Ui.Brush("RaisedBrush"),
			BorderBrush = Ui.Brush("StrokeBrush"),
			BorderThickness = new Thickness(1),
			CornerRadius = new CornerRadius(28),
			Padding = new Thickness(32),
			Child = card,
		};
	}

	private FrameworkElement NowSynced()
	{
		var panel = new StackPanel { Spacing = 14 };
		panel.Children.Add(Ui.Text("MÚSICA SINCRONIZADA", "Caps"));
		Track? track = _playback.CurrentTrack;
		var box = new Grid { Background = Ui.Brush("CanvasBrush"), CornerRadius = new CornerRadius(20), Padding = new Thickness(20), ColumnSpacing = 20 };
		box.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		box.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		box.Children.Add(Ui.Cover(track?.ArtworkUrl, 140, 16));
		var info = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
		TextBlock caps = Ui.Text(track == null ? "NADA TOCANDO" : "TOCANDO AGORA", "Caps");
		caps.Foreground = Ui.Brush("AccentLightBrush");
		info.Children.Add(caps);
		TextBlock title = Ui.Text(track?.Title ?? (_room.Role == RoomRole.Host ? "Escolha uma música para começar" : "Esperando o anfitrião"), "Headline");
		title.TextTrimming = TextTrimming.CharacterEllipsis;
		info.Children.Add(title);
		info.Children.Add(Ui.Text(track?.Artist ?? "", "Body"));
		var bar = new Grid { Height = 5, CornerRadius = new CornerRadius(3), Background = Ui.Brush("SelectedBrush"), Margin = new Thickness(0, 14, 0, 0) };
		_fill = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = 0, CornerRadius = new CornerRadius(3), Background = Ui.Brush("ProgressBrush") };
		bar.Children.Add(_fill);
		info.Children.Add(bar);
		_elapsed = Ui.Text("", "Small");
		info.Children.Add(_elapsed);
		Grid.SetColumn(info, 1);
		box.Children.Add(info);
		panel.Children.Add(box);
		OnPosition(null, EventArgs.Empty);
		return panel;
	}

	private void OnPosition(object? sender, EventArgs e)
	{
		if (_fill?.Parent is FrameworkElement bar && bar.ActualWidth > 0 && _player.Duration > TimeSpan.Zero)
		{
			_fill.Width = bar.ActualWidth * Math.Clamp(_player.Position / _player.Duration, 0, 1);
		}
		if (_elapsed != null)
		{
			_elapsed.Text = _playback.CurrentTrack == null ? "" : $"{Ui.Time(_player.Position)} / {Ui.Time(_player.Duration)}";
		}
	}

	private FrameworkElement People()
	{
		var panel = new StackPanel { Spacing = 10 };
		IReadOnlyList<string> members = _room.Members;
		panel.Children.Add(Ui.Text($"NA SALA AGORA ({members.Count})", "Caps"));
		for (int i = 0; i < members.Count; i++)
		{
			var row = new Grid { Background = Ui.Brush("CanvasBrush"), CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 10, 14, 10), ColumnSpacing = 12 };
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			string name = members[i];
			row.Children.Add(new Border
			{
				Width = 40,
				Height = 40,
				CornerRadius = new CornerRadius(20),
				Background = Ui.Brush(i == 0 ? "AccentBrush" : "SelectedBrush"),
				Child = new TextBlock { Text = name.Length > 0 ? name[..1].ToUpperInvariant() : "?", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = Ui.Brush("TextPrimaryBrush") },
			});
			TextBlock label = Ui.Text(name, "Title");
			label.VerticalAlignment = VerticalAlignment.Center;
			Grid.SetColumn(label, 1);
			row.Children.Add(label);
			var tag = Rounded.Pill(new Border { Background = Ui.Brush("SelectedBrush"), CornerRadius = new CornerRadius(999), Padding = new Thickness(10, 3, 10, 3), VerticalAlignment = VerticalAlignment.Center });
			tag.Child = new TextBlock { Text = i == 0 ? "Anfitrião" : "Ouvindo", FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Ui.Brush(i == 0 ? "AccentLightBrush" : "TextSecondaryBrush") };
			Grid.SetColumn(tag, 2);
			row.Children.Add(tag);
			panel.Children.Add(row);
		}
		return panel;
	}
}

internal static class ColorBrush
{
	public static SolidColorBrush ToBrush(this Windows.UI.Color color) => new(color);
}
