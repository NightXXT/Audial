using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using YtMusic.App.Platform;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Services.Import;
using YtMusic.Presentation.ViewModels;
using YtMusic.Services.Library;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;

/// <summary>
/// Brings playlists over from a file the person exported from Spotify (Exportify CSV, or the JSON/.zip of the
/// account's data request). Each song is looked up in the catalog with the app's usual search; sure matches go
/// straight in, doubtful ones are shown to confirm or swap, and the rest are listed. The file stays in memory.
/// </summary>
public sealed partial class SpotifyImportPage : Page
{
	private readonly StackPanel _body = new StackPanel { Spacing = 16.0 };

	/// <summary>The import this page shows while it runs (the search itself lives in <see cref="SpotifyImportJob"/>).</summary>
	private SpotifyImportJob? _job;

	private Action? _progressUpdate;

	private List<PlaylistResult> _results = new List<PlaylistResult>();

	/// <summary>One imported playlist after the search: per song, which candidate goes in (-1 = left out).</summary>
	public sealed class PlaylistResult
	{
		public required ImportedPlaylist Source { get; init; }

		public required IReadOnlyList<TrackMatch> Matches { get; init; }

		public required int[] Choice { get; init; }

		public LocalPlaylist? Saved { get; set; }

		public int Count(MatchStatus s) => Matches.Count((TrackMatch m) => m.Status == s);
	}

	public IReadOnlyList<PlaylistResult> Results => _results;

	public string Stage { get; private set; } = "intro";

	public SpotifyImportPage()
	{
		InitializeComponent();
		StackPanel page = new StackPanel
		{
			Spacing = 20.0,
			Padding = new Thickness(24.0, 20.0, 24.0, 48.0),
			MaxWidth = 920.0,
			HorizontalAlignment = HorizontalAlignment.Left
		};
		Button back = new Button { Style = Res<Style>("Button.Icon"), Content = new FontIcon { Glyph = "", FontSize = 14.0 } };
		ToolTipService.SetToolTip(back, L.T("Voltar para as playlists"));
		back.Click += delegate
		{
			// the search goes on (the sidebar shows it); "Cancelar" on the progress card is what stops it
			if (Frame.CanGoBack)
			{
				Frame.GoBack();
			}
		};
		StackPanel titles = new StackPanel { Spacing = 4.0 };
		titles.Children.Add(new TextBlock { Text = L.T("Importar playlists"), Style = Res<Style>("Text.Display") });
		titles.Children.Add(ArtistPage.Label(L.T("Traga suas playlists a partir do arquivo que você exporta. Sem login e sem conectar conta: o arquivo é lido só neste PC."), 13.0, "Brush.TextSecondary"));
		StackPanel header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12.0 };
		header.Children.Add(back);
		header.Children.Add(titles);
		page.Children.Add(header);
		page.Children.Add(_body);
		Content = new ScrollViewer { Content = page };
		EventHandler changed = (_, _) => OnJobChanged();
		Loaded += delegate
		{
			SpotifyImportJob.Changed -= changed;
			SpotifyImportJob.Changed += changed;
		};
		Unloaded += delegate
		{
			SpotifyImportJob.Changed -= changed;
		};
		// coming back to the page: the import going on, or the one that ended while the person was elsewhere
		SpotifyImportJob? job = SpotifyImportJob.Current;
		if (job == null)
		{
			ShowIntro(null);
		}
		else if (job.State == SpotifyImportJob.JobState.Running)
		{
			ShowProgress(job);
		}
		else
		{
			ShowResult(job);
		}
	}

	private void OnJobChanged()
	{
		if (Stage != "progress" || _job == null)
		{
			return;
		}
		if (SpotifyImportJob.Current != _job || _job.State == SpotifyImportJob.JobState.Finished)
		{
			ShowResult(_job);
		}
		else
		{
			_progressUpdate?.Invoke();
		}
	}

	/// <summary>The end of an import: its summary, or back to the start when nothing was found before it stopped.</summary>
	private void ShowResult(SpotifyImportJob job)
	{
		_job = null;
		_progressUpdate = null;
		if (job.Results.Count == 0)
		{
			if (SpotifyImportJob.Current == job)
			{
				SpotifyImportJob.Clear();
			}
			ShowIntro(null);
			return;
		}
		_results = job.Results;
		ShowSummary(job.Cancelled, job.Refused);
	}

	private static T Res<T>(string key)
	{
		return (T)Application.Current.Resources[key];
	}

	private static Border Card(UIElement child)
	{
		return new Border { Style = Res<Style>("Card.Border"), Child = child };
	}

	private static Grid Step(string number, string text)
	{
		// a grid, not a horizontal stack: the text wraps in whatever width the card has (three cards side by side)
		Grid row = new Grid { ColumnSpacing = 10.0 };
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		row.ColumnDefinitions.Add(new ColumnDefinition());
		Border dot = new Border
		{
			Width = 22.0,
			Height = 22.0,
			CornerRadius = new CornerRadius(11.0),
			Background = ArtistPage.Brush("Brush.AccentSoft"),
			Child = new TextBlock { Text = number, FontSize = 12.0, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = ArtistPage.Brush("Brush.Accent") }
		};
		TextBlock label = ArtistPage.Label(text, 13.0, "Brush.TextSecondary");
		label.TextWrapping = TextWrapping.Wrap;
		label.VerticalAlignment = VerticalAlignment.Center;
		dot.VerticalAlignment = VerticalAlignment.Top;
		Grid.SetColumn(label, 1);
		row.Children.Add(dot);
		row.Children.Add(label);
		return row;
	}

	// ---------- 1. how to export + pick/drop ----------

	private void ShowIntro(string? error)
	{
		Stage = "intro";
		_body.Children.Clear();
		Grid how = new Grid { ColumnSpacing = 16.0 };
		how.ColumnDefinitions.Add(new ColumnDefinition());
		how.ColumnDefinitions.Add(new ColumnDefinition());
		how.ColumnDefinitions.Add(new ColumnDefinition());
		StackPanel a = new StackPanel { Spacing = 10.0 };
		a.Children.Add(ArtistPage.Label(L.T("Do Spotify: Exportify"), 16.0));
		a.Children.Add(Step("1", L.T("Abra exportify.net no navegador e entre com a sua conta do Spotify.")));
		a.Children.Add(Step("2", L.T("Clique em Export ao lado da playlist. Sai um arquivo .csv.")));
		a.Children.Add(Step("3", L.T("Traga o .csv para cá. Uma playlist por arquivo.")));
		StackPanel b = new StackPanel { Spacing = 10.0 };
		b.Children.Add(ArtistPage.Label(L.T("Do Spotify: seus dados"), 16.0));
		b.Children.Add(Step("1", L.T("No site do Spotify, vá em Conta › Privacidade › Baixar seus dados.")));
		b.Children.Add(Step("2", L.T("Peça os \"Dados da conta\". O e-mail chega em alguns dias.")));
		b.Children.Add(Step("3", L.T("Traga o .zip (ou o Playlist1.json) e escolha quais playlists vêm.")));
		StackPanel c = new StackPanel { Spacing = 10.0 };
		c.Children.Add(ArtistPage.Label(L.T("Do YouTube Music: Google Takeout"), 16.0));
		c.Children.Add(Step("1", L.T("Abra takeout.google.com, clique em Desmarcar tudo e marque só YouTube e YouTube Music.")));
		c.Children.Add(Step("2", L.T("Em Todos os dados do YouTube incluídos, deixe só playlists. O .zip chega por e-mail em minutos.")));
		c.Children.Add(Step("3", L.T("Traga o .zip para cá. Entram todas as playlists, até as privadas.")));
		Border ca = Card(a), cb = Card(b), cc = Card(c);
		Grid.SetColumn(cb, 1);
		Grid.SetColumn(cc, 2);
		how.Children.Add(ca);
		how.Children.Add(cb);
		how.Children.Add(cc);
		_body.Children.Add(how);

		StackPanel drop = new StackPanel { Spacing = 10.0, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(0.0, 12.0, 0.0, 12.0) };
		drop.Children.Add(new FontIcon { Glyph = "", FontSize = 36.0, Foreground = ArtistPage.Brush("Brush.Rose") });
		TextBlock dropText = ArtistPage.Label(L.T("Arraste o arquivo .csv, .json ou .zip para cá"), 15.0);
		dropText.HorizontalAlignment = HorizontalAlignment.Center;
		drop.Children.Add(dropText);
		Button pick = ArtistPage.Button(L.T("Escolher arquivo"), "Button.Accent");
		pick.HorizontalAlignment = HorizontalAlignment.Center;
		pick.Click += async delegate
		{
			await PickAsync();
		};
		drop.Children.Add(pick);
		TextBlock limits = ArtistPage.Label(L.T("Até 50 MB e 10 mil músicas. O arquivo não é guardado nem enviado."), 12.0, "Brush.TextMuted");
		limits.HorizontalAlignment = HorizontalAlignment.Center;
		drop.Children.Add(limits);
		Border zone = new Border
		{
			Child = drop,
			CornerRadius = new CornerRadius(24.0),
			BorderThickness = new Thickness(2.0),
			BorderBrush = ArtistPage.Brush("Brush.Border"),
			Background = ArtistPage.Brush("Brush.Glass"),
			Padding = new Thickness(24.0),
			AllowDrop = true
		};
		zone.DragOver += (object _, DragEventArgs e) =>
		{
			if (e.DataView.Contains(StandardDataFormats.StorageItems))
			{
				e.AcceptedOperation = DataPackageOperation.Copy;
				e.DragUIOverride.Caption = L.T("Importar");
				zone.BorderBrush = ArtistPage.Brush("Brush.Accent");
			}
		};
		zone.DragLeave += delegate
		{
			zone.BorderBrush = ArtistPage.Brush("Brush.Border");
		};
		zone.Drop += async (object _, DragEventArgs e) =>
		{
			zone.BorderBrush = ArtistPage.Brush("Brush.Border");
			if (!e.DataView.Contains(StandardDataFormats.StorageItems))
			{
				return;
			}
			IReadOnlyList<IStorageItem> items = await e.DataView.GetStorageItemsAsync();
			if (items.FirstOrDefault() is StorageFile file)
			{
				await LoadAsync(file.Path);
			}
		};
		_body.Children.Add(zone);
		if (error != null)
		{
			_body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Title = L.T("Não deu para ler"), Message = error });
		}
	}

	private async Task PickAsync()
	{
		FileOpenPicker picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
		picker.FileTypeFilter.Add(".csv");
		picker.FileTypeFilter.Add(".json");
		picker.FileTypeFilter.Add(".zip");
		WinRT.Interop.InitializeWithWindow.Initialize(picker, ((App)Application.Current).MainWindowHandle);
		StorageFile? file = await picker.PickSingleFileAsync();
		if (file != null)
		{
			await LoadAsync(file.Path);
		}
	}

	/// <summary>Reads the file; with several playlists asks which ones, otherwise starts right away.</summary>
	public async Task LoadAsync(string path, bool chooseAll = false)
	{
		IReadOnlyList<ImportedPlaylist> playlists;
		try
		{
			playlists = await Task.Run(() => SpotifyExportReader.ReadFile(path));
		}
		catch (ImportFileException ex)
		{
			ShowIntro(ex.Message);
			return;
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			ShowIntro(L.T("O arquivo está em uso ou sem permissão de leitura."));
			return;
		}
		if (playlists.Count == 1 || chooseAll)
		{
			await RunAsync(playlists);
		}
		else
		{
			ShowChoose(playlists);
		}
	}

	// ---------- 2. which playlists ----------

	private void ShowChoose(IReadOnlyList<ImportedPlaylist> playlists)
	{
		Stage = "choose";
		_body.Children.Clear();
		StackPanel list = new StackPanel { Spacing = 4.0 };
		list.Children.Add(ArtistPage.Label(L.F("O arquivo tem {0} playlists. Escolha quais importar.", playlists.Count), 16.0));
		List<(CheckBox Box, ImportedPlaylist Playlist)> boxes = new List<(CheckBox, ImportedPlaylist)>();
		CheckBox all = new CheckBox { Content = L.T("Todas"), IsChecked = true, Margin = new Thickness(0.0, 8.0, 0.0, 4.0) };
		list.Children.Add(all);
		Button go = ArtistPage.Button("", "Button.Accent");
		void Update()
		{
			int n = boxes.Count(((CheckBox Box, ImportedPlaylist Playlist) x) => x.Box.IsChecked == true);
			int songs = boxes.Where(((CheckBox Box, ImportedPlaylist Playlist) x) => x.Box.IsChecked == true).Sum(((CheckBox Box, ImportedPlaylist Playlist) x) => x.Playlist.Tracks.Count);
			go.Content = n == 0 ? L.T("Escolha ao menos uma") : L.F("Importar {0} playlist{1} ({2})", n, (n == 1 ? "" : "s"), UiHelpers.Songs(songs));
			go.IsEnabled = n > 0;
		}
		foreach (ImportedPlaylist p in playlists)
		{
			CheckBox box = new CheckBox { Content = $"{p.Name}  ·  {UiHelpers.Songs(p.Tracks.Count)}", IsChecked = true };
			box.Checked += delegate { Update(); };
			box.Unchecked += delegate { Update(); };
			boxes.Add((box, p));
			list.Children.Add(box);
		}
		all.Click += delegate
		{
			foreach ((CheckBox Box, ImportedPlaylist Playlist) x in boxes)
			{
				x.Box.IsChecked = all.IsChecked == true;
			}
		};
		Update();
		go.Margin = new Thickness(0.0, 12.0, 0.0, 0.0);
		go.Click += async delegate
		{
			await RunAsync(boxes.Where(((CheckBox Box, ImportedPlaylist Playlist) x) => x.Box.IsChecked == true).Select(((CheckBox Box, ImportedPlaylist Playlist) x) => x.Playlist).ToArray());
		};
		list.Children.Add(go);
		_body.Children.Add(Card(list));
	}

	// ---------- 3. searching ----------

	public async Task RunAsync(IReadOnlyList<ImportedPlaylist> playlists)
	{
		SpotifyImportJob job = SpotifyImportJob.Start(playlists);
		ShowProgress(job);
		await job.Completion;
		if (_job == job)
		{
			ShowResult(job);
		}
	}

	private void ShowProgress(SpotifyImportJob job)
	{
		Stage = "progress";
		_job = job;
		_body.Children.Clear();
		StackPanel box = new StackPanel { Spacing = 12.0 };
		TextBlock heading = ArtistPage.Label(L.T("Procurando as músicas…"), 18.0);
		heading.FontWeight = FontWeights.SemiBold;
		TextBlock which = ArtistPage.Label("", 13.0, "Brush.TextSecondary");
		ProgressBar bar = new ProgressBar { Maximum = Math.Max(1, job.Total), Value = 0, Height = 6.0 };
		TextBlock counts = ArtistPage.Label("", 13.0, "Brush.TextSecondary");
		Button cancel = ArtistPage.Button(L.T("Cancelar"), "Button.Glass");
		cancel.HorizontalAlignment = HorizontalAlignment.Left;
		cancel.Click += delegate
		{
			job.Cancel();
		};
		box.Children.Add(heading);
		box.Children.Add(new InfoBar
		{
			IsOpen = true,
			IsClosable = false,
			Severity = InfoBarSeverity.Informational,
			Title = L.T("Pode continuar usando o Audial"),
			Message = L.T("A busca continua se você sair daqui: ouça outra coisa ou abra outras telas. A barra lateral mostra o andamento, e é só voltar em Playlists > Importar playlists para revisar quando terminar. Só fechar o Audial interrompe.")
		});
		box.Children.Add(which);
		box.Children.Add(bar);
		box.Children.Add(counts);
		box.Children.Add(cancel);
		_body.Children.Add(Card(box));
		_progressUpdate = () =>
		{
			which.Text = job.Which;
			bar.Value = job.Done;
			counts.Text = L.F("{0} de {1}  ·  {2} encontradas  ·  {3} talvez  ·  {4} não encontradas", job.Done, job.Total, job.Found, job.Maybe, job.Missing);
		};
		_progressUpdate();
	}

	// ---------- 4. summary ----------

	private static string Line(Track t)
	{
		string d = t.Duration.HasValue ? "  ·  " + UiHelpers.Duration(t.Duration) : "";
		return t.Title + " — " + t.Artist + d;
	}

	private static string Line(ImportedTrack t)
	{
		if (t.VideoId != null)
		{
			return L.F("Vídeo {0} (não está mais disponível)", t.VideoId);
		}
		string d = t.Duration.HasValue ? "  ·  " + UiHelpers.Duration(t.Duration) : "";
		return t.Title + " — " + t.ArtistLine + d;
	}

	private static ListView Plain(IEnumerable<string> lines)
	{
		return new ListView { ItemsSource = lines.ToArray(), SelectionMode = ListViewSelectionMode.None, MaxHeight = 280.0, Padding = new Thickness(0.0) };
	}

	private void ShowSummary(bool cancelled, bool refused)
	{
		Stage = "summary";
		_body.Children.Clear();
		if (cancelled)
		{
			_body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Title = L.T("Busca cancelada"), Message = L.T("Só as playlists que terminaram aparecem abaixo.") });
		}
		if (refused)
		{
			_body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Title = L.T("O YouTube parou de aceitar buscas no meio"), Message = L.T("As músicas que faltavam aparecem como não encontradas. Traga a playlist de novo mais tarde para achar o resto.") });
		}
		Button save = ArtistPage.Pill(ArtistPage.Button(_results.Count == 1 ? L.T("Criar playlist") : L.F("Criar {0} playlists", _results.Count), "Button.Accent"), primary: true);
		save.HorizontalAlignment = HorizontalAlignment.Left;
		foreach (PlaylistResult r in _results)
		{
			StackPanel card = new StackPanel { Spacing = 12.0 };
			TextBlock name = ArtistPage.Label(r.Source.Name, 20.0);
			name.FontWeight = FontWeights.SemiBold;
			card.Children.Add(name);
			StackPanel chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8.0 };
			chips.Children.Add(Chip($"{r.Count(MatchStatus.Found)} encontradas", "Brush.Accent"));
			chips.Children.Add(Chip($"{r.Count(MatchStatus.Maybe)} talvez", "Brush.Warning"));
			chips.Children.Add(Chip(L.F("{0} não encontradas", r.Count(MatchStatus.Missing)), "Brush.TextMuted"));
			card.Children.Add(chips);
			int[] maybes = Enumerable.Range(0, r.Matches.Count).Where((int i) => r.Matches[i].Status == MatchStatus.Maybe).ToArray();
			if (maybes.Length > 0)
			{
				card.Children.Add(ArtistPage.Label(L.T("Confira estas: escolha a versão certa ou deixe de fora."), 14.0, "Brush.TextSecondary"));
				StackPanel rows = new StackPanel { Spacing = 8.0 };
				foreach (int i in maybes)
				{
					TrackMatch m = r.Matches[i];
					Grid row = new Grid { ColumnSpacing = 12.0 };
					row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
					row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
					TextBlock src = ArtistPage.Label(Line(m.Source), 13.0);
					src.VerticalAlignment = VerticalAlignment.Center;
					ComboBox pick = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
					foreach (MatchCandidate c in m.Candidates)
					{
						pick.Items.Add(Line(c.Track));
					}
					pick.Items.Add(L.T("Não incluir"));
					pick.SelectedIndex = 0;
					int idx = i;
					pick.SelectionChanged += delegate
					{
						r.Choice[idx] = pick.SelectedIndex >= m.Candidates.Count ? -1 : pick.SelectedIndex;
					};
					Grid.SetColumn(pick, 1);
					row.Children.Add(src);
					row.Children.Add(pick);
					rows.Children.Add(row);
				}
				card.Children.Add(rows);
			}
			string[] foundLines = r.Matches.Where((TrackMatch m) => m.Status == MatchStatus.Found).Select((TrackMatch m) => Line(m.Source)).ToArray();
			if (foundLines.Length > 0)
			{
				card.Children.Add(new Expander { Header = L.F("Encontradas ({0})", foundLines.Length), Content = Plain(foundLines), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch });
			}
			string[] missingLines = r.Matches.Where((TrackMatch m) => m.Status == MatchStatus.Missing).Select((TrackMatch m) => Line(m.Source)).ToArray();
			if (missingLines.Length > 0)
			{
				card.Children.Add(new Expander { Header = L.F("Não encontradas ({0})", missingLines.Length), Content = Plain(missingLines), IsExpanded = missingLines.Length <= 8, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch });
			}
			_body.Children.Add(Card(card));
		}
		StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12.0 };
		Button again = ArtistPage.Button(L.T("Importar outro arquivo"), "Button.Glass");
		again.VerticalAlignment = VerticalAlignment.Center;
		again.Click += delegate
		{
			SpotifyImportJob.Clear();
			ShowIntro(null);
		};
		save.Click += delegate
		{
			Save();
		};
		actions.Children.Add(save);
		actions.Children.Add(again);
		_body.Children.Insert(cancelled ? 1 : 0, actions);
	}

	private static Border Chip(string text, string brush)
	{
		return new Border
		{
			CornerRadius = new CornerRadius(12.0),
			Padding = new Thickness(12.0, 4.0, 12.0, 4.0),
			Background = ArtistPage.Brush("Brush.Glass"),
			BorderBrush = ArtistPage.Brush(brush),
			BorderThickness = new Thickness(1.0),
			Child = new TextBlock { Text = text, FontSize = 12.0, Foreground = ArtistPage.Brush(brush == "Brush.TextMuted" ? "Brush.TextSecondary" : brush) }
		};
	}

	/// <summary>Creates the local playlists (same names; the cover comes from the first song, as for any Audial playlist).</summary>
	public void Save()
	{
		ILocalPlaylists store = App.GetService<ILocalPlaylists>();
		foreach (PlaylistResult r in _results.Where((PlaylistResult r) => r.Saved == null))
		{
			Track[] tracks = r.Matches.Select((TrackMatch m, int i) => r.Choice[i] >= 0 && r.Choice[i] < m.Candidates.Count ? m.Candidates[r.Choice[i]].Track : null)
				.Where((Track? t) => t != null).Select((Track? t) => t!).GroupBy((Track t) => t.Id).Select((IGrouping<string, Track> g) => g.First()).ToArray();
			r.Saved = store.Create(r.Source.Name, tracks);
		}
		SpotifyImportJob.Clear();
		Stage = "saved";
		_body.Children.Clear();
		StackPanel done = new StackPanel { Spacing = 12.0 };
		TextBlock title = ArtistPage.Label(_results.Count == 1 ? L.T("Playlist criada") : L.F("{0} playlists criadas", _results.Count), 20.0);
		title.FontWeight = FontWeights.SemiBold;
		done.Children.Add(title);
		foreach (PlaylistResult r in _results)
		{
			int missing = r.Count(MatchStatus.Missing);
			done.Children.Add(ArtistPage.Label($"{r.Source.Name}: {UiHelpers.Songs(r.Saved!.Tracks.Count)}" + (missing > 0 ? L.F(" ({0} não encontradas ficaram de fora)", missing) : ""), 14.0, "Brush.TextSecondary"));
		}
		StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12.0 };
		if (_results.Count == 1)
		{
			Button open = ArtistPage.Button(L.T("Abrir playlist"), "Button.Accent");
			open.Click += delegate
			{
				LocalPlaylist p = _results[0].Saved!;
				Frame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Local, p.Id, p.Title));
			};
			actions.Children.Add(open);
		}
		Button list = ArtistPage.Button(L.T("Ver minhas playlists"), _results.Count == 1 ? "Button.Glass" : "Button.Accent");
		list.Click += delegate
		{
			((App)Application.Current).NavigateTo("playlists");
		};
		actions.Children.Add(list);
		done.Children.Add(actions);
		_body.Children.Add(Card(done));
	}
}
