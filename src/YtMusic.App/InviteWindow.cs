using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using VirtualKey = Windows.System.VirtualKey;
using Windows.UI;
using YtMusic.Services.Beta;

namespace YtMusic.App;

/// <summary>
/// The closed beta door: shown instead of the app when this PC has no valid invite (only while the lock is on, see
/// <see cref="BetaAccessService.LockEnabled"/>). With a saved code it keeps asking the server every few minutes, so
/// when the invite is renewed the app opens by itself. Settings, history and playlists are left alone.
/// </summary>
public sealed class InviteWindow : Window
{
	private static readonly Color WindowColor = Color.FromArgb(255, 17, 19, 25);

	// AUDIAL_BETA_RETRY_SECONDS shortens it for a test copy
	private static readonly TimeSpan RetryEvery = int.TryParse(Environment.GetEnvironmentVariable("AUDIAL_BETA_RETRY_SECONDS"), out int s) && s >= 5 ? TimeSpan.FromSeconds(s) : TimeSpan.FromMinutes(5);

	private readonly BetaAccessService _beta;

	private readonly TextBox _code = new TextBox
	{
		PlaceholderText = "AUD-XXXX-XXXX",
		CharacterCasing = CharacterCasing.Upper,
		MaxLength = 20,
		FontSize = 18,
		HorizontalAlignment = HorizontalAlignment.Stretch,
		TextAlignment = TextAlignment.Center
	};

	private readonly Button _enter = new Button
	{
		Content = "Entrar no beta",
		HorizontalAlignment = HorizontalAlignment.Stretch,
		HorizontalContentAlignment = HorizontalAlignment.Center
	};

	private readonly ProgressRing _busy = new ProgressRing
	{
		Width = 18,
		Height = 18,
		IsActive = false,
		Visibility = Visibility.Collapsed
	};

	private readonly TextBlock _status = new TextBlock
	{
		TextWrapping = TextWrapping.Wrap,
		FontSize = 13,
		TextAlignment = TextAlignment.Center
	};

	private readonly DispatcherQueueTimer _retry;

	private bool _working;

	private bool _unlocked;

	private readonly string? _reason;

	/// <summary>Raised once, when this PC has a valid license again.</summary>
	public event EventHandler? Unlocked;

	public InviteWindow(BetaAccessService beta, string? reason = null)
	{
		_beta = beta;
		_reason = reason ?? ReasonFor(beta.Current);
		Title = "Audial · Beta fechado";
		Content = Build(_reason);
		ExtendsContentIntoTitleBar = true;
		AppWindowTitleBar bar = AppWindow.TitleBar;
		bar.ButtonBackgroundColor = Colors.Transparent;
		bar.ButtonInactiveBackgroundColor = Colors.Transparent;
		bar.ButtonForegroundColor = Colors.White;
		AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
		AppWindow.Resize(new SizeInt32(560, 720));
		Center();
		_code.Text = beta.Code ?? "";
		_code.Loaded += (_, _) => _code.Focus(FocusState.Programmatic);
		_enter.Click += async (_, _) => await ActivateAsync();
		_code.KeyDown += async (object _, KeyRoutedEventArgs e) =>
		{
			if (e.Key == VirtualKey.Enter)
			{
				e.Handled = true;
				await ActivateAsync();
			}
		};
		_retry = DispatcherQueue.GetForCurrentThread().CreateTimer();
		_retry.Interval = RetryEvery;
		_retry.Tick += async (_, _) => await RecheckAsync(quiet: true);
		_retry.Start();
		Closed += (_, _) => _retry.Stop();
		if (beta.Code != null)
		{
			_ = RecheckAsync(quiet: false);
		}
	}

	internal static string? ReasonFor(BetaState state)
	{
		return state.Access switch
		{
			BetaAccess.Expired => "Seu período de teste terminou. Quando o convite for renovado, o Audial abre sozinho.",
			BetaAccess.NeedsCheck => "Faz mais de 7 dias que o Audial não confere seu convite. Conecte o computador à internet.",
			BetaAccess.Revoked => App.Beta.LastMessage ?? "Este convite não vale mais.",
			_ => null
		};
	}

	private UIElement Build(string? reason)
	{
		Grid root = new Grid
		{
			Background = new SolidColorBrush(WindowColor),
			RequestedTheme = ElementTheme.Dark
		};
		root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
		root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		Grid drag = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
		root.Children.Add(drag);
		SetTitleBar(drag);

		root.Children.Add(new Ellipse
		{
			Width = 460,
			Height = 460,
			Fill = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0x53, 0x57)),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			IsHitTestVisible = false
		});
		Grid.SetRowSpan((FrameworkElement)root.Children[^1], 2);

		StackPanel panel = new StackPanel
		{
			Spacing = 18,
			MaxWidth = 400,
			Margin = new Thickness(32, 0, 32, 32),
			VerticalAlignment = VerticalAlignment.Center
		};
		Grid.SetRow(panel, 1);
		root.Children.Add(panel);

		panel.Children.Add(new Image
		{
			Source = new BitmapImage(new Uri("ms-appx:///Assets/Logo.png")),
			Width = 64,
			Height = 64,
			HorizontalAlignment = HorizontalAlignment.Center
		});
		panel.Children.Add(Text("AUDIAL · BETA FECHADO", 12, "Brush.Rose", bold: true, spacing: 160));
		panel.Children.Add(Text("Entre com seu convite", 28, null, bold: true));
		panel.Children.Add(Text("O Audial está em teste com quem recebeu um convite. Digite o código que você recebeu para liberar este computador.", 14, "Brush.TextSecondary"));
		if (!string.IsNullOrEmpty(reason))
		{
			Border box = new Border
			{
				Padding = new Thickness(14, 10, 14, 10),
				CornerRadius = new CornerRadius(10),
				Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFB, 0x71, 0x85)),
				BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFB, 0x71, 0x85)),
				BorderThickness = new Thickness(1),
				Child = Text(reason!, 13, null)
			};
			panel.Children.Add(box);
		}
		_enter.Style = (Style)Application.Current.Resources["Button.Accent"];
		panel.Children.Add(_code);
		panel.Children.Add(_enter);
		StackPanel status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
		status.Children.Add(_busy);
		status.Children.Add(_status);
		panel.Children.Add(status);
		panel.Children.Add(Text("Suas preferências, playlists e histórico continuam salvos neste computador.", 12, "Brush.TextSecondary"));
		HyperlinkButton site = new HyperlinkButton
		{
			Content = "Ainda não tem convite? Saiba mais em audial.com.br",
			NavigateUri = new Uri("https://audial.com.br"),
			HorizontalAlignment = HorizontalAlignment.Center,
			FontSize = 12
		};
		panel.Children.Add(site);
		return root;
	}

	private static TextBlock Text(string text, double size, string? brush, bool bold = false, int spacing = 0)
	{
		TextBlock block = new TextBlock
		{
			Text = text,
			FontSize = size,
			TextWrapping = TextWrapping.Wrap,
			TextAlignment = TextAlignment.Center,
			HorizontalAlignment = HorizontalAlignment.Center,
			CharacterSpacing = spacing
		};
		if (bold)
		{
			block.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
		}
		if (brush != null)
		{
			block.Foreground = (Brush)Application.Current.Resources[brush];
		}
		return block;
	}

	private void Center()
	{
		DisplayArea area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
		RectInt32 work = area.WorkArea;
		SizeInt32 size = AppWindow.Size;
		AppWindow.Move(new PointInt32(work.X + Math.Max(0, (work.Width - size.Width) / 2), work.Y + Math.Max(0, (work.Height - size.Height) / 2)));
	}

	private void SetBusy(bool busy, string text, bool error = false)
	{
		_working = busy;
		_busy.IsActive = busy;
		_busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
		_enter.IsEnabled = !busy;
		_code.IsEnabled = !busy;
		_status.Text = text;
		_status.Foreground = (Brush)Application.Current.Resources[error ? "Brush.Rose" : "Brush.TextSecondary"];
	}

	private async Task ActivateAsync()
	{
		if (_working || _unlocked)
		{
			return;
		}
		SetBusy(true, "Conferindo o convite…");
		BetaResult result = await _beta.ActivateAsync(_code.Text);
		App.Diagnose("Beta activate: " + result.Status);
		Finish(result);
	}

	private async Task RecheckAsync(bool quiet)
	{
		if (_working || _unlocked || _beta.Code == null)
		{
			return;
		}
		if (!quiet)
		{
			SetBusy(true, "Conferindo seu convite…");
		}
		BetaResult result = await _beta.RefreshAsync();
		App.Diagnose("Beta recheck: " + result.Status);
		if (quiet && !result.Ok)
		{
			return;
		}
		Finish(result);
	}

	private void Finish(BetaResult result)
	{
		if (result.Ok && _beta.Current.IsValid)
		{
			SetBusy(false, "Convite confirmado. Abrindo o Audial…");
			_unlocked = true;
			_retry.Stop();
			Unlocked?.Invoke(this, EventArgs.Empty);
			return;
		}
		string message = result.Ok ? "O convite foi aceito, mas a licença não vale neste computador." : result.Message;
		// the box above already says it
		SetBusy(false, message == _reason ? "" : message, error: true);
	}
}
