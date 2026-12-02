using System.Net.NetworkInformation;
using Microsoft.UI.Xaml.Input;
using YtMusic.Linux.Views;

namespace YtMusic.Linux;

/// <summary>A janela: topo com busca, barra lateral, conteúdo (Frame) e o player embaixo.</summary>
public sealed partial class MainPage : Page
{
	public static MainPage Current { get; private set; } = null!;

	private string _active = "";

	public MainPage()
	{
		Current = this;
		InitializeComponent();
		var ctrlK = new KeyboardAccelerator { Key = Windows.System.VirtualKey.K, Modifiers = Windows.System.VirtualKeyModifiers.Control };
		ctrlK.Invoked += (_, e) =>
		{
			SearchBox.Focus(FocusState.Keyboard);
			SearchBox.SelectAll();
			e.Handled = true;
		};
		KeyboardAccelerators.Add(ctrlK);
		// sem isto o Uno mostra a dica "Ctrl+K" solta na tela quando o foco anda (o atalho já aparece na busca)
		KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
		var playback = App.Services.GetRequiredService<YtMusic.Core.Playback.PlaybackCoordinator>();
		playback.PlaybackError += (_, message) => DispatcherQueue.TryEnqueue(() => ShowError(message));
		NetworkChange.NetworkAvailabilityChanged += (_, e) => DispatcherQueue.TryEnqueue(() => ShowOffline(!e.IsAvailable));
		ShowOffline(!NetworkInterface.GetIsNetworkAvailable());
		Navigate("home");
	}

	private CancellationTokenSource? _errorTimer;

	/// <summary>Mostra o aviso de erro acima do player; some sozinho depois de 8 s.</summary>
	public async void ShowError(string message)
	{
		ErrorText.Text = message;
		ErrorToast.Visibility = Visibility.Visible;
		_errorTimer?.Cancel();
		var timer = _errorTimer = new CancellationTokenSource();
		try
		{
			await Task.Delay(8000, timer.Token);
			ErrorToast.Visibility = Visibility.Collapsed;
		}
		catch (OperationCanceledException)
		{
		}
	}

	public void ShowOffline(bool offline)
	{
		OfflineBanner.Visibility = offline ? Visibility.Visible : Visibility.Collapsed;
	}

	/// <summary>Cartão pequeno de "sem conexão" para dentro das telas (Início sem internet).</summary>
	public static FrameworkElement OfflineHint()
	{
		var panel = new StackPanel { Spacing = 8 };
		panel.Children.Add(Ui.Text("Não deu para carregar as sugestões", "Section"));
		panel.Children.Add(Ui.Text("Confira a internet. As músicas do PC continuam funcionando.", "Body"));
		return new Border { Background = Ui.Brush("RaisedBrush"), CornerRadius = new CornerRadius(24), Padding = new Thickness(28), Child = panel };
	}

	private void OnRetryConnection(object sender, RoutedEventArgs e)
	{
		bool online = NetworkInterface.GetIsNetworkAvailable();
		ShowOffline(!online);
		if (online)
		{
			string page = _active;
			_active = "";
			Navigate(page);
		}
	}

	private void OnCloseError(object sender, RoutedEventArgs e)
	{
		_errorTimer?.Cancel();
		ErrorToast.Visibility = Visibility.Collapsed;
	}

	/// <summary>Abre uma tela pelo nome da barra lateral ("search", "nowplaying", "queue"…).</summary>
	public void Navigate(string page, object? parameter = null)
	{
		Type type = page switch
		{
			"home" => typeof(HomePage),
			"together" => typeof(TogetherPage),
			"search" => typeof(SearchPage),
			"nowplaying" => typeof(NowPlayingPage),
			"queue" => typeof(QueuePage),
			"playlist" => typeof(PlaylistPage),
			"artist" => typeof(ArtistPage),
			"computer" or "library" => typeof(ComputerPage),
			"settings" => typeof(SettingsPage),
			_ => typeof(SoonPage),
		};
		if (page == _active && parameter == null && type != typeof(SoonPage))
		{
			return;
		}
		_active = page;
		Content.Navigate(type, parameter ?? page);
		foreach (Button button in Nav.Children.OfType<Button>().Append(SettingsButton))
		{
			bool on = (string)button.Tag == page;
			button.Background = on ? (Brush)Application.Current.Resources["SelectedBrush"] : (Brush)Application.Current.Resources["TransparentBrush"];
			if (button.Content is NavLabel label)
			{
				label.IsActive = on;
			}
		}
	}

	/// <summary>Abre/fecha a gaveta "Som e efeitos" (null = alterna).</summary>
	public void ToggleSound(bool? open = null)
	{
		bool show = open ?? Sound.Visibility != Visibility.Visible;
		Sound.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
	}

	public void Search(string query)
	{
		SearchBox.Text = query;
		Navigate("search", query);
	}

	private void OnNavClick(object sender, RoutedEventArgs e)
	{
		Navigate((string)((Button)sender).Tag);
	}

	private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
	{
		// com texto o TextBox mostra o "x" de apagar no mesmo canto: a dica do atalho sai da frente
		ShortcutBadge.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
	}

	private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == Windows.System.VirtualKey.Enter && !string.IsNullOrWhiteSpace(SearchBox.Text))
		{
			Navigate("search", SearchBox.Text.Trim());
		}
	}
}
