using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;
using YtMusic.App.Platform.Audio;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Audio;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;

/// <summary>
/// "Teste de audição": an intro, the test itself (beeps in one ear at a time; the person presses "Estou ouvindo" or the
/// space bar whenever they hear one, or "Não estou ouvindo" (N) to move on without waiting) and the result, with a chart of both ears and the boost each one will get. The
/// music pauses during the test and comes back after. Nothing of this leaves the PC.
/// </summary>
public sealed partial class HearingTestPage : Page
{
	private readonly StackPanel _body = new StackPanel { Spacing = 16, MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
	private readonly SettingsViewModel _settings = App.GetService<SettingsViewModel>();
	private readonly PlaybackCoordinator _playback = App.GetService<PlaybackCoordinator>();
	private readonly Random _random = new Random();

	private HearingProcedure? _procedure;
	private CancellationTokenSource? _run;
	private volatile bool _windowOpen;
	private volatile bool _pressed;
	private int _falsePresses;
	private bool _resumeMusic;

	// running
	private readonly TextBlock _earText = ArtistPage.Label("", 28);
	private readonly TextBlock _freqText = ArtistPage.Label("", 13, "Brush.TextSecondary");
	private readonly ProgressBar _progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Stretch };
	private readonly TextBlock _hint = ArtistPage.Label("", 13, "Brush.TextSecondary");
	private Button? _hear;
	private Button? _notHear;
	private TaskCompletionSource<bool>? _answer;
	private int _trials;

	/// <summary>Tests only (AUDIAL_HEARING_SIM=1, with the output muted): a made-up listener answers, quickly.</summary>
	private static readonly bool Simulated = Environment.GetEnvironmentVariable("AUDIAL_HEARING_SIM") == "1";

	public HearingTestPage()
	{
		InitializeComponent();
		Content = new ScrollViewer
		{
			Content = new Border { Padding = new Thickness(40, 32, 40, 48), Child = _body },
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
		};
		KeyboardAccelerator space = new KeyboardAccelerator { Key = VirtualKey.Space };
		space.Invoked += (_, e) =>
		{
			if (_procedure != null && !_procedure.Done)
			{
				Pressed();
				e.Handled = true;
			}
		};
		KeyboardAccelerators.Add(space);
		KeyboardAccelerator no = new KeyboardAccelerator { Key = VirtualKey.N };
		no.Invoked += (_, e) =>
		{
			if (_procedure != null && !_procedure.Done)
			{
				NotHearing();
				e.Handled = true;
			}
		};
		KeyboardAccelerators.Add(no);
		Unloaded += delegate
		{
			Cancel();
		};
		ShowIntro();
	}

	// ---------- intro ----------

	internal void ShowIntro()
	{
		_body.Children.Clear();
		_body.Children.Add(ArtistPage.Label(L.T("Teste de audição"), 30));
		_body.Children.Add(Paragraph(L.T("Ninguém ouve igual, e os dois ouvidos quase nunca ouvem igual. Em uns 6 minutos o Audial descobre o que você ouve menos e reforça só isso, em cada ouvido. O resultado fica só neste computador.")));
		StackPanel steps = new StackPanel { Spacing = 8 };
		foreach (string s in new[]
		{
			L.T("Use o fone com que você mais ouve música. O ajuste vale para ele."),
			L.T("Fique num lugar silencioso."),
			L.T("Deixe o volume do Windows num nível confortável (uns 50%) e não mexa nele até o fim."),
			L.T("Você vai ouvir bipes, primeiro no ouvido esquerdo, depois no direito, cada vez mais baixos. Aperte \"Estou ouvindo\" (ou a barra de espaço) sempre que ouvir um, mesmo bem fraquinho."),
			L.T("Se o botão \"Não estou ouvindo\" acender e você não tiver ouvido nada, aperte ele (ou a tecla N) para ir mais rápido."),
		})
		{
			steps.Children.Add(Bullet(s));
		}
		_body.Children.Add(Card(steps));
		Button start = ArtistPage.Pill(ArtistPage.Button(L.T("Começar o teste"), "Button.Accent"), primary: true);
		start.Click += async delegate
		{
			await StartAsync();
		};
		Button back = ArtistPage.Button(L.T("Voltar"), "Button.Glass");
		back.Click += delegate
		{
			GoBack();
		};
		_body.Children.Add(Row(start, back));
		_body.Children.Add(Paragraph(L.T("O teste não é um exame médico. Se você sente que ouve mal, procure um fonoaudiólogo."), 12));
	}

	// ---------- the test ----------

	internal async Task StartAsync()
	{
		Cancel();
		_procedure = new HearingProcedure();
		_falsePresses = 0;
		_trials = 0;
		_resumeMusic = _playback.Player.State == PlayerState.Playing;
		if (_resumeMusic)
		{
			await _playback.Player.PauseAsync();
		}
		ShowRunning();
		CancellationTokenSource cts = new CancellationTokenSource();
		_run = cts;
		try
		{
			await RunAsync(_procedure, cts.Token);
		}
		catch (OperationCanceledException)
		{
			return;
		}
		finally
		{
			TestTone.Stop();
		}
		if (_resumeMusic)
		{
			_resumeMusic = false;
			await _playback.Player.ResumeAsync();
		}
		ShowResult(_procedure.Left, _procedure.Right, fresh: true);
	}

	private async Task RunAsync(HearingProcedure p, CancellationToken ct)
	{
		double speed = Simulated ? 0.03 : 1;
		await Task.Delay(TimeSpan.FromSeconds(1.2 * speed), ct);
		while (!p.Done)
		{
			_earText.Text = p.Ear == 0 ? L.T("Ouvido esquerdo") : L.T("Ouvido direito");
			_freqText.Text = (p.Frequency >= 1000 ? (p.Frequency / 1000.0).ToString("0.#") + " kHz" : p.Frequency + " Hz") + L.T(" · bipes ") + (p.Frequency < 1000 ? L.T("graves") : p.Frequency > 3000 ? L.T("agudos") : L.T("médios"));
			_progress.Value = p.Progress;
			// a random wait, so the beep can't be guessed from the rhythm
			await Task.Delay(TimeSpan.FromMilliseconds(_random.Next(500, 1500) * speed), ct);
			// "Não estou ouvindo" lights up while an answer is expected, which tells when a beep may be playing: so now
			// and then the window opens with no beep at all, and an "Estou ouvindo" there counts as a guess.
			bool silent = !Simulated && ++_trials > 3 && _random.Next(8) == 0;
			TaskCompletionSource<bool> answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			_pressed = false;
			_answer = answer;
			_windowOpen = true;
			SetAnswering(true);
			DateTime started = DateTime.UtcNow;
			TimeSpan length = silent ? TimeSpan.FromMilliseconds(1080) : TestTone.Play(p.Frequency, p.Level, p.Ear);
			if (Simulated && !silent)
			{
				// the made-up listener: right ear 12 dB worse above 3 kHz, both ears at -70 dBFS otherwise
				double threshold = -70 + new[] { 18.5, 4.5, 0, 2, 2.5, 2.5, 8.5, 6 }[Array.IndexOf(HearingProcedure.Frequencies, p.Frequency)] + (p.Ear == 1 && p.Frequency > 3000 ? 12 : 0);
				_pressed = p.Level >= threshold;
			}
			// an answer ends the wait at once; the beep still plays to its end (cutting it would click)
			await Task.WhenAny(Task.Delay((length + TimeSpan.FromMilliseconds(1100)) * speed, ct), answer.Task);
			ct.ThrowIfCancellationRequested();
			_windowOpen = false;
			_answer = null;
			SetAnswering(false);
			TimeSpan left = length * speed - (DateTime.UtcNow - started);
			if (left > TimeSpan.Zero)
			{
				await Task.Delay(left, ct);
			}
			bool heard = _pressed;
			if (silent)
			{
				if (heard)
				{
					Guessed();
				}
				continue;
			}
			p.Respond(heard);
		}
		_progress.Value = 1;
	}

	private void Pressed()
	{
		if (_windowOpen)
		{
			_pressed = true;
			Flash(_hear);
			_answer?.TrySetResult(true);
		}
		else
		{
			Guessed();
		}
	}

	/// <summary>"Não estou ouvindo": only while an answer is expected; moves on without waiting out the beep's time.</summary>
	private void NotHearing()
	{
		if (_windowOpen && !_pressed)
		{
			Flash(_notHear);
			_answer?.TrySetResult(false);
		}
	}

	private void Guessed()
	{
		if (++_falsePresses == 4)
		{
			_hint.Text = L.T("Aperte só quando ouvir um bipe. Se não ouvir nada, não aperte: os bipes ficam mais altos sozinhos.");
		}
	}

	private void Flash(Button? b)
	{
		if (b == null)
		{
			return;
		}
		b.Opacity = 0.6;
		DispatcherQueue.TryEnqueue(async () =>
		{
			await Task.Delay(150);
			b.Opacity = 1;
		});
	}

	private void SetAnswering(bool on)
	{
		if (_notHear != null)
		{
			_notHear.IsEnabled = on;
		}
	}

	private void ShowRunning()
	{
		_body.Children.Clear();
		_body.Children.Add(ArtistPage.Label(L.T("Teste de audição"), 30));
		_body.Children.Add(_earText);
		_body.Children.Add(_freqText);
		_body.Children.Add(_progress);
		_hear = new Button
		{
			Content = new TextBlock { Text = L.T("Estou ouvindo"), FontSize = 22, FontWeight = FontWeights.SemiBold },
			Width = 320,
			Height = 120,
			CornerRadius = new CornerRadius(24),
			Style = (Style)Application.Current.Resources["Button.Accent"],
			Margin = new Thickness(0, 12, 0, 0),
		};
		_hear.Click += delegate
		{
			Pressed();
		};
		_notHear = new Button
		{
			Content = new TextBlock { Text = L.T("Não estou ouvindo"), FontSize = 16, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
			Width = 200,
			Height = 120,
			CornerRadius = new CornerRadius(24),
			Style = (Style)Application.Current.Resources["Button.Glass"],
			Margin = new Thickness(0, 12, 0, 0),
			IsEnabled = false,
			IsTabStop = false,
		};
		_notHear.Click += delegate
		{
			NotHearing();
			_hear?.Focus(FocusState.Programmatic);
		};
		_body.Children.Add(Row(_hear, _notHear));
		_hint.Text = L.T("Aperte \"Estou ouvindo\" ou a barra de espaço sempre que ouvir um bipe, mesmo bem fraquinho. Se o outro botão acender e você não ouviu nada, aperte \"Não estou ouvindo\" ou N. Não mexa no volume.");
		_body.Children.Add(_hint);
		Button cancel = ArtistPage.Button(L.T("Cancelar"), "Button.Glass");
		cancel.Click += async delegate
		{
			Cancel();
			if (_resumeMusic)
			{
				_resumeMusic = false;
				await _playback.Player.ResumeAsync();
			}
			ShowIntro();
		};
		_body.Children.Add(cancel);
		_hear.Focus(FocusState.Programmatic);
	}

	private void Cancel()
	{
		_run?.Cancel();
		_run = null;
		_windowOpen = false;
		_answer = null;
		TestTone.Stop();
	}

	// ---------- result ----------

	private double[]? _lastLeft, _lastRight;

	/// <summary>"Usar este ajuste": keeps the result and turns it on, back to Configurações.</summary>
	internal void Use()
	{
		if (_lastLeft != null && _lastRight != null)
		{
			_settings.SaveHearing(_lastLeft, _lastRight);
		}
		GoBack();
	}

	internal void ShowResult(double[] left, double[] right, bool fresh)
	{
		_lastLeft = left;
		_lastRight = right;
		var (gl, gr) = HearingCompensation.Gains(left, right);
		_body.Children.Clear();
		_body.Children.Add(ArtistPage.Label(fresh ? L.T("Pronto!") : L.T("Sua audição"), 30));
		_body.Children.Add(ArtistPage.Label(HearingCompensation.Describe(gl, gr), 16));
		_body.Children.Add(Card(Chart(left, right, gl, gr)));
		_body.Children.Add(Paragraph(L.T("Em cima, o que cada ouvido ouve em cada frequência comparado com uma audição típica (mais alto = ouve melhor). Embaixo, o reforço que o Audial vai dar. O volume geral não aumenta: só fica mais claro onde o seu ouvido precisa.")));
		if (fresh)
		{
			Button use = ArtistPage.Pill(ArtistPage.Button(L.T("Usar este ajuste"), "Button.Accent"), primary: true);
			use.Click += delegate
			{
				Use();
			};
			Button again = ArtistPage.Button(L.T("Refazer o teste"), "Button.Glass");
			again.Click += async delegate
			{
				await StartAsync();
			};
			Button discard = ArtistPage.Button(L.T("Descartar"), "Button.Glass");
			discard.Click += delegate
			{
				GoBack();
			};
			_body.Children.Add(Row(use, again, discard));
		}
		else
		{
			Button back = ArtistPage.Button(L.T("Voltar"), "Button.Glass");
			back.Click += delegate
			{
				GoBack();
			};
			_body.Children.Add(Row(back));
		}
	}

	/// <summary>Two panels: hearing per ear (relative to typical) and the boosts per ear.</summary>
	private static FrameworkElement Chart(double[] left, double[] right, double[] gl, double[] gr)
	{
		double[] typical = { 18.5, 4.5, 0, 2, 2.5, 2.5, 8.5, 6 };
		int n = HearingProcedure.Frequencies.Length;
		double[] rl = new double[n], rr = new double[n];
		double best = double.MaxValue;
		for (int i = 0; i < n; i++)
		{
			rl[i] = left[i] - typical[i];
			rr[i] = right[i] - typical[i];
			best = Math.Min(best, Math.Min(double.IsFinite(rl[i]) ? rl[i] : best, double.IsFinite(rr[i]) ? rr[i] : best));
		}
		// "hearing" panel: 0 = the person's best, going down = hears less (dB)
		double[] hl = rl.Select(v => double.IsFinite(v) ? -(v - best) : double.NaN).ToArray();
		double[] hr = rr.Select(v => double.IsFinite(v) ? -(v - best) : double.NaN).ToArray();
		StackPanel panel = new StackPanel { Spacing = 10 };
		panel.Children.Add(Legend());
		panel.Children.Add(ArtistPage.Label(L.T("Como você ouve"), 13, "Brush.TextSecondary"));
		panel.Children.Add(Plot(hl, hr, -40, 5, "0 dB", "-40"));
		panel.Children.Add(ArtistPage.Label(L.T("Reforço do Audial"), 13, "Brush.TextSecondary"));
		panel.Children.Add(Plot(gl, gr, 0, 10, "+10", "0"));
		Grid labels = new Grid();
		for (int i = 0; i < n; i++)
		{
			labels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			int f = HearingProcedure.Frequencies[i];
			TextBlock t = ArtistPage.Label(f >= 1000 ? (f / 1000.0).ToString("0.#") + "k" : f.ToString(), 11, "Brush.TextSecondary");
			t.HorizontalAlignment = HorizontalAlignment.Center;
			Grid.SetColumn(t, i);
			labels.Children.Add(t);
		}
		labels.Margin = new Thickness(36, 0, 0, 0);
		panel.Children.Add(labels);
		return panel;
	}

	private static readonly Windows.UI.Color LeftColor = Windows.UI.Color.FromArgb(255, 0xF4, 0x3F, 0x5E);
	private static readonly Windows.UI.Color RightColor = Windows.UI.Color.FromArgb(255, 0x8B, 0x5C, 0xF6);

	private static FrameworkElement Legend()
	{
		StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18 };
		foreach ((string name, Windows.UI.Color c) in new[] { (L.T("Ouvido esquerdo"), LeftColor), (L.T("Ouvido direito"), RightColor) })
		{
			StackPanel item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
			item.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center });
			item.Children.Add(ArtistPage.Label(name, 13));
			row.Children.Add(item);
		}
		return row;
	}

	private static FrameworkElement Plot(double[] a, double[] b, double min, double max, string top, string bottom)
	{
		const double height = 110;
		Grid grid = new Grid { Height = height };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		StackPanel axis = new StackPanel();
		TextBlock t1 = ArtistPage.Label(top, 10, "Brush.TextSecondary");
		TextBlock t2 = ArtistPage.Label(bottom, 10, "Brush.TextSecondary");
		t2.Margin = new Thickness(0, height - 30, 0, 0);
		axis.Children.Add(t1);
		axis.Children.Add(t2);
		grid.Children.Add(axis);
		Canvas canvas = new Canvas { Background = ArtistPage.Brush("Brush.Subtle") };
		Grid.SetColumn(canvas, 1);
		grid.Children.Add(canvas);
		canvas.SizeChanged += (_, e) =>
		{
			canvas.Children.Clear();
			double w = e.NewSize.Width;
			int n = a.Length;
			double X(int i) => w * (i + 0.5) / n;
			double Y(double v) => 6 + (height - 12) * (1 - (Math.Clamp(v, min, max) - min) / (max - min));
			foreach ((double[] values, Windows.UI.Color c) in new[] { (a, LeftColor), (b, RightColor) })
			{
				PointCollection points = new PointCollection();
				for (int i = 0; i < n; i++)
				{
					if (double.IsFinite(values[i]))
					{
						points.Add(new Windows.Foundation.Point(X(i), Y(values[i])));
					}
				}
				canvas.Children.Add(new Polyline { Points = points, Stroke = new SolidColorBrush(c), StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round });
				foreach (Windows.Foundation.Point p in points)
				{
					Ellipse dot = new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(c) };
					Canvas.SetLeft(dot, p.X - 3.5);
					Canvas.SetTop(dot, p.Y - 3.5);
					canvas.Children.Add(dot);
				}
			}
		};
		return grid;
	}

	// ---------- helpers ----------

	private void GoBack()
	{
		Cancel();
		if (Frame?.CanGoBack == true)
		{
			Frame.GoBack();
		}
	}

	private static TextBlock Paragraph(string text, double size = 14)
	{
		TextBlock t = ArtistPage.Label(text, size, "Brush.TextSecondary");
		t.TextWrapping = TextWrapping.Wrap;
		t.TextTrimming = TextTrimming.None;
		return t;
	}

	private static FrameworkElement Bullet(string text)
	{
		Grid g = new Grid { ColumnSpacing = 10 };
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		g.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = ArtistPage.Brush("Brush.Rose"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0) });
		TextBlock t = Paragraph(text);
		Grid.SetColumn(t, 1);
		g.Children.Add(t);
		return g;
	}

	private static Border Card(UIElement child) => new Border
	{
		Child = child,
		Padding = new Thickness(20),
		CornerRadius = new CornerRadius(16),
		Background = ArtistPage.Brush("Brush.Glass"),
		BorderBrush = ArtistPage.Brush("Brush.Border"),
		BorderThickness = new Thickness(1),
	};

	private static StackPanel Row(params UIElement[] items)
	{
		StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
		foreach (UIElement e in items)
		{
			row.Children.Add(e);
		}
		return row;
	}
}
