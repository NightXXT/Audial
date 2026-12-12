using System;
using System.Collections.Generic;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.UI;
using YtMusic.App.Platform;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;
using YtMusic.Services.Beta;
using YtMusic.Services.Together;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;

public sealed partial class ListenTogetherPage : Page
{
	private readonly PlayerViewModel _player = App.GetService<PlayerViewModel>();

	private readonly ListenRoom _room = App.GetService<ListenRoom>();

	private readonly PlaybackCoordinator _playback = App.GetService<PlaybackCoordinator>();

	private readonly IUiDispatcher _ui = App.GetService<IUiDispatcher>();

	private readonly TextBlock _roomName = ArtistPage.Label(L.T("Sala de Escuta: ainda não iniciada"), 24.0);

	private readonly TextBlock _codeText = ArtistPage.Label(L.T("Sem convite ativo"), 13.0, "Brush.TextSecondary");

	private readonly TextBlock _status = ArtistPage.Label(L.T("Crie uma sala ou entre com um código."), 13.0, "Brush.TextSecondary");

	private readonly TextBlock _people = ArtistPage.Label(L.T("Ninguém conectado"), 13.0, "Brush.TextSecondary");

	private readonly StackPanel _members = new StackPanel
	{
		Orientation = Orientation.Horizontal,
		Spacing = 10.0
	};

	private readonly TextBlock _flowState = ArtistPage.Label(L.T("Estado: sem sala"), 12.0, "Brush.TextSecondary");

	private readonly TextBox _name = new TextBox
	{
		Width = 150.0,
		Height = 48.0,
		Padding = new Thickness(14.0, 13.0, 14.0, 11.0),
		CornerRadius = new CornerRadius(12.0),
		PlaceholderText = L.T("Seu nome"),
		MaxLength = 24,
		// demo mode (prints, videos): no real name on screen. Otherwise the name typed last time, never the Windows
		// account's (often the person's full name), which would go to everyone in the room
		Text = App.GetService<YtMusic.Presentation.ViewModels.ShellViewModel>().IsDemo ? L.T("Você") : App.GetService<AppSettings>().RoomName
	};

	private readonly TextBox _inviteCode = new TextBox
	{
		Width = 200.0,
		Height = 48.0,
		Padding = new Thickness(14.0, 13.0, 14.0, 11.0),
		CornerRadius = new CornerRadius(12.0),
		FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
		PlaceholderText = "AUD-XXXXX-XXXXX"
	};

	private readonly StackPanel _joinRow = new StackPanel
	{
		Orientation = Orientation.Horizontal,
		Spacing = 8.0
	};

	private readonly StackPanel _queueRows = new StackPanel
	{
		Spacing = 4.0
	};

	private readonly Image _artwork = new Image
	{
		Width = 180.0,
		Height = 180.0,
		Stretch = Stretch.UniformToFill
	};

	private string? _artworkUrl;

	private readonly TextBlock _title = ArtistPage.Label(L.T("Nada tocando"), 23.0);

	private readonly TextBlock _artist = ArtistPage.Label(L.T("Escolha uma música para começar"), 13.0, "Brush.TextSecondary");

	private readonly TextBlock _reactionStatus = ArtistPage.Label(L.T("Nenhuma reação ainda."), 12.0, "Brush.TextSecondary");

	private readonly Button _create;

	private readonly Button _copy;

	private readonly Button _leave;

	private readonly Button _join;

	private readonly List<Button> _hostOnly = new List<Button>();

	private readonly List<Button> _reactions = new List<Button>();

	public ListenTogetherPage()
	{
		InitializeComponent();
		_create = ArtistPage.Pill(ArtistPage.Button(L.T("Criar sala"), "Button.Accent"), primary: true);
		_copy = ArtistPage.Pill(ArtistPage.Button(L.T("Copiar convite"), "Button.Glass"));
		_leave = ArtistPage.Pill(ArtistPage.Button(L.T("Sair da sala"), "Button.Glass"));
		_join = ArtistPage.Pill(ArtistPage.Button(L.English ? "Join" : "Entrar", "Button.Glass"));
		_join.Height = 48.0;
		_join.Padding = new Thickness(20.0, 0.0, 20.0, 0.0);
		ToolTipService.SetToolTip(_join, L.T("Entrar na sala"));
		_join.Click += OnJoin;
		_create.Click += OnCreate;
		_copy.Click += OnCopy;
		_leave.Click += OnLeave;
		StackPanel stackPanel = new StackPanel
		{
			Spacing = 32.0,
			Padding = new Thickness(32.0, 24.0, 32.0, 48.0)
		};
		// Stitch "Ouvir junto" header: kicker pill, display title and subtitle
		StackPanel header = new StackPanel { Spacing = 8.0 };
		header.Children.Add(new Border
		{
			HorizontalAlignment = HorizontalAlignment.Left,
			CornerRadius = new CornerRadius(12.0),
			Padding = new Thickness(12.0, 3.0, 12.0, 3.0),
			Background = (Brush)Application.Current.Resources["Brush.Selected"],
			Child = new TextBlock { Text = L.T("●  SALA P2P CRIPTOGRAFADA"), FontSize = 11.0, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 40, Foreground = (Brush)Application.Current.Resources["Brush.Rose"] }
		});
		header.Children.Add(new TextBlock { Text = L.T("Ouvir junto"), FontSize = 44.0, LineHeight = 52.0, FontWeight = Microsoft.UI.Text.FontWeights.Bold, CharacterSpacing = -30 });
		header.Children.Add(ArtistPage.Label(L.T("Escute música sincronizada com amigos, cada um no próprio computador, sem criar contas."), 16.0, "Brush.TextSecondary"));
		stackPanel.Children.Add(header);
		Border border = Card();
		Grid grid = new Grid
		{
			ColumnSpacing = 16.0
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		StackPanel stackPanel2 = new StackPanel
		{
			Spacing = 10.0
		};
		_roomName.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
		stackPanel2.Children.Add(new TextBlock { Text = L.T("SESSÃO"), FontSize = 11.0, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 60, Foreground = (Brush)Application.Current.Resources["Brush.Rose"] });
		stackPanel2.Children.Add(_roomName);
		StackPanel stackPanel3 = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 7.0
		};
		stackPanel3.Children.Add(new FontIcon
		{
			Glyph = "\ue701",
			Foreground = (Brush)Application.Current.Resources["Brush.Rose"],
			FontSize = 13.0
		});
		stackPanel3.Children.Add(_status);
		stackPanel2.Children.Add(stackPanel3);
		stackPanel2.Children.Add(_codeText);
		_joinRow.Children.Add(_name);
		_joinRow.Children.Add(_inviteCode);
		_joinRow.Children.Add(_join);
		stackPanel2.Children.Add(_joinRow);
		grid.Children.Add(stackPanel2);
		grid.Children.Add(_create);
		Grid.SetColumn(_create, 1);
		StackPanel stackPanel4 = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8.0
		};
		stackPanel4.Children.Add(_copy);
		stackPanel4.Children.Add(_leave);
		Grid.SetColumn(stackPanel4, 2);
		grid.Children.Add(stackPanel4);
		border.Child = grid;
		stackPanel.Children.Add(border);
		Grid grid2 = new Grid
		{
			ColumnSpacing = 24.0
		};
		grid2.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(3.0, GridUnitType.Star)
		});
		grid2.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(2.0, GridUnitType.Star)
		});
		StackPanel stackPanel5 = new StackPanel
		{
			Spacing = 14.0
		};
		Border border2 = Card();
		border2.Child = new StackPanel
		{
			Spacing = 12.0,
			Children = 
			{
				(UIElement)ArtistPage.Label(L.T("Pessoas na sala"), 20.0),
				(UIElement)_members,
				(UIElement)_people
			}
		};
		stackPanel5.Children.Add(border2);
		Border border5 = Card();
		border5.Background = new LinearGradientBrush
		{
			StartPoint = new Point(0f, 0f),
			EndPoint = new Point(1f, 1f),
			GradientStops = 
			{
				new GradientStop
				{
					Color = Color.FromArgb(byte.MaxValue, 58, 31, 50),
					Offset = 0.0
				},
				new GradientStop
				{
					Color = Color.FromArgb(byte.MaxValue, 29, 31, 38),
					Offset = 1.0
				}
			}
		};
		Grid grid4 = new Grid
		{
			ColumnSpacing = 18.0
		};
		grid4.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(190.0)
		});
		grid4.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		_artwork.Width = (_artwork.Height = 180.0);
		Border item2 = new Border
		{
			CornerRadius = new CornerRadius(10.0),
			Background = ArtistPage.Brush("Brush.SurfaceRaised"),
			Child = _artwork
		};
		grid4.Children.Add(item2);
		StackPanel stackPanel6 = new StackPanel
		{
			Spacing = 10.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		stackPanel6.Children.Add(ArtistPage.Label(L.T("●  OUVINDO NESTE COMPUTADOR"), 11.0, "Brush.Rose"));
		stackPanel6.Children.Add(_title);
		stackPanel6.Children.Add(_artist);
		stackPanel6.Children.Add(ArtistPage.Label(L.T("Na sala, só quem criou controla a música."), 12.0, "Brush.TextSecondary"));
		StackPanel stackPanel7 = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8.0
		};
		Button button = ArtistPage.Button(L.T("Anterior"), "Button.Glass");
		button.Click += async delegate
		{
			await _player.PreviousCommand.ExecuteAsync(null);
		};
		stackPanel7.Children.Add(button);
		_hostOnly.Add(button);
		Button button2 = ArtistPage.Button(L.T("Reproduzir / pausar"), "Button.Accent");
		button2.Click += async delegate
		{
			await _player.PlayPauseCommand.ExecuteAsync(null);
		};
		stackPanel7.Children.Add(button2);
		_hostOnly.Add(button2);
		Button button3 = ArtistPage.Button(L.T("Próxima"), "Button.Glass");
		button3.Click += async delegate
		{
			await _player.NextCommand.ExecuteAsync(null);
		};
		stackPanel7.Children.Add(button3);
		_hostOnly.Add(button3);
		stackPanel6.Children.Add(stackPanel7);
		Grid.SetColumn(stackPanel6, 1);
		grid4.Children.Add(stackPanel6);
		border5.Child = grid4;
		stackPanel5.Children.Add(border5);
		Border border6 = Card();
		StackPanel stackPanel8 = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8.0
		};
		foreach (string emoji in ListenRoom.Reactions)
		{
			Button button4 = ArtistPage.Button(emoji, "Button.Glass");
			button4.Click += delegate
			{
				_room.React(emoji);
			};
			stackPanel8.Children.Add(button4);
			_reactions.Add(button4);
		}
		border6.Child = new StackPanel
		{
			Spacing = 10.0,
			Children = 
			{
				(UIElement)ArtistPage.Label(L.T("Reações rápidas na sala"), 20.0),
				(UIElement)ArtistPage.Label(L.T("Todo mundo na sala vê"), 12.0, "Brush.TextSecondary"),
				(UIElement)stackPanel8,
				(UIElement)_reactionStatus
			}
		};
		stackPanel5.Children.Add(border6);
		grid2.Children.Add(stackPanel5);
		StackPanel stackPanel9 = new StackPanel
		{
			Spacing = 14.0
		};
		Border border7 = Card();
		border7.Child = new StackPanel
		{
			Spacing = 10.0,
			Children = 
			{
				(UIElement)ArtistPage.Label(L.T("FLUXO DE ÁUDIO"), 12.0, "Brush.Rose"),
				(UIElement)ArtistPage.Label(_player.PlayerName, 18.0),
				(UIElement)ArtistPage.Label(L.T("Cada pessoa toca o áudio no próprio computador. A sala só troca comandos de sincronia, nunca o áudio."), 13.0, "Brush.TextSecondary"),
				(UIElement)_flowState
			}
		};
		stackPanel9.Children.Add(border7);
		Border border8 = Card();
		Grid grid5 = new Grid
		{
			Children = { (UIElement)ArtistPage.Label(L.T("Fila compartilhada"), 18.0) }
		};
		Button button5 = ArtistPage.Button(L.T("＋ Adicionar"), "Button.Accent");
		button5.HorizontalAlignment = HorizontalAlignment.Right;
		button5.Click += delegate
		{
			((App)Application.Current).OpenSearch("");
		};
		grid5.Children.Add(button5);
		_hostOnly.Add(button5);
		_queueRows.Children.Clear();
		StackPanel child = new StackPanel
		{
			Spacing = 10.0,
			Children = 
			{
				(UIElement)grid5,
				(UIElement)ArtistPage.Label(L.T("Só quem criou a sala escolhe as músicas."), 12.0, "Brush.TextSecondary"),
				(UIElement)_queueRows
			}
		};
		border8.Child = child;
		stackPanel9.Children.Add(border8);
		Border border9 = Card();
		border9.Child = new StackPanel
		{
			Spacing = 8.0,
			Children = 
			{
				(UIElement)ArtistPage.Label(L.T("Como funciona"), 16.0),
				(UIElement)ArtistPage.Label(L.T("Os computadores se conectam direto (P2P). O convite é criptografado e passa pelo ntfy.sh só para abrir a conexão. Quem está na sala pode ver seu IP, então chame só quem você confia. Algumas redes bloqueiam a conexão direta."), 12.0, "Brush.TextSecondary")
			}
		};
		stackPanel9.Children.Add(border9);
		Grid.SetColumn(stackPanel9, 1);
		grid2.Children.Add(stackPanel9);
		stackPanel.Children.Add(grid2);
		base.Content = new ScrollViewer
		{
			VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
			Content = stackPanel
		};
		// the player and the queue live for the whole session and every visit builds a new page: subscribed only while it is
		// on screen, or each page ever opened would stay in memory and keep redrawing
		base.Loaded += delegate
		{
			_player.PropertyChanged += OnPlayerChanged;
			_playback.Queue.Changed += OnQueueChanged;
			_room.Changed += OnRoomChanged;
			_room.ReactionReceived += OnReaction;
			RefreshNowPlaying();
			RefreshQueue();
			RefreshRoom();
		};
		base.Unloaded += delegate
		{
			_player.PropertyChanged -= OnPlayerChanged;
			_playback.Queue.Changed -= OnQueueChanged;
			_room.Changed -= OnRoomChanged;
			_room.ReactionReceived -= OnReaction;
		};
		RefreshNowPlaying();
		RefreshQueue();
		RefreshRoom();
	}

	private void OnPlayerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		RefreshNowPlaying();
	}

	private void OnQueueChanged(object? sender, EventArgs e)
	{
		_ui.Post(RefreshQueue);
	}

	private void OnCreate(object? sender, RoutedEventArgs e)
	{
		RememberName();
		_room.Create(_name.Text);
	}

	/// <summary>Keeps the typed name for next time (and for rooms opened from an audial:// link or a Discord invite).</summary>
	private void RememberName()
	{
		if (App.GetService<YtMusic.Presentation.ViewModels.ShellViewModel>().IsDemo)
		{
			return;
		}
		AppSettings settings = App.GetService<AppSettings>();
		string name = _name.Text.Trim();
		if (settings.RoomName == name)
		{
			return;
		}
		settings.RoomName = name;
		try
		{
			App.GetService<ISettingsStore>().Save(settings);
		}
		catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
		{
		}
	}

	private async void OnJoin(object? sender, RoutedEventArgs e)
	{
		string? code = RoomSignal.ParseCode(_inviteCode.Text);
		if (code == null)
		{
			_status.Text = L.T("Código inválido. Ele tem o formato AUD-XXXXX-XXXXX.");
			return;
		}
		_join.IsEnabled = (_create.IsEnabled = false);
		_status.Text = L.T("Conectando à sala…");
		RememberName();
		await _room.JoinAsync(code, _name.Text);
		_inviteCode.Text = "";
		RefreshRoom();
	}

	private void OnCopy(object? sender, RoutedEventArgs e)
	{
		if (_room.Code != null)
		{
			DataPackage dataPackage = new DataPackage();
			dataPackage.SetText(L.T("Entra na minha sala do Audial: ") + _room.Code);
			Clipboard.SetContent(dataPackage);
			_status.Text = L.T("Convite copiado. Mande só para quem você confia.");
		}
	}

	private void OnLeave(object? sender, RoutedEventArgs e)
	{
		_room.Leave();
	}

	private void OnRoomChanged(object? sender, EventArgs e)
	{
		RefreshRoom();
		RefreshQueue();
	}

	private void OnReaction(string name, string emoji)
	{
		_reactionStatus.Text = name + L.T(" reagiu com ") + emoji;
	}

	private void RefreshRoom()
	{
		RoomRole role = _room.Role;
		bool inRoom = role != RoomRole.None;
		bool guest = role == RoomRole.Guest;
		bool waiting = guest && _room.Members.Count < 2;
		_roomName.Text = (role == RoomRole.Host) ? L.T("Sala de Escuta: você é o host") : (guest ? L.T("Sala de Escuta: você entrou") : L.T("Sala de Escuta: ainda não iniciada"));
		_codeText.Text = inRoom ? ("#" + _room.Code) : L.T("Sem convite ativo");
		_status.Text = _room.Notice
			?? (_room.Role == RoomRole.Guest && _room.HostOnLocalFile ? L.T("Quem criou a sala está ouvindo uma música do PC dele, que não toca aqui. A sala volta quando ele tocar outra.") : null)
			?? (_room.PlayingLocalFile ? L.T("Você está ouvindo uma música do seu PC: ela não é enviada para a sala, e quem está nela fica esperando a próxima.") : null)
			?? (waiting ? L.T("Conectando à sala…") : (guest && _room.HasControl) ? L.T("Você tem controle da sala") : ((_room.Members.Count > 1) ? L.T("Sincronizado com a sala") : ((role == RoomRole.Host) ? L.T("Aguardando pessoas. Copie o convite e mande.") : L.T("Crie uma sala ou entre com um código."))));
		_flowState.Text = inRoom ? L.T("Estado: sincronizado por P2P") : L.T("Estado: sem sala");
		_people.Text = (_room.Members.Count > 1) ? L.F("{0} pessoas ouvindo juntas", _room.Members.Count) : L.T("Ninguém conectado");
		_joinRow.Visibility = inRoom ? Visibility.Collapsed : Visibility.Visible;
		_create.Visibility = inRoom ? Visibility.Collapsed : Visibility.Visible;
		_create.IsEnabled = !inRoom;
		_join.IsEnabled = !inRoom;
		_copy.IsEnabled = inRoom;
		_leave.IsEnabled = inRoom;
		foreach (Button item in _hostOnly)
		{
			item.IsEnabled = !guest || _room.HasControl;
		}
		foreach (Button reaction in _reactions)
		{
			reaction.IsEnabled = inRoom && !waiting;
		}
		_members.Children.Clear();
		if (!inRoom)
		{
			ProfileCard? mine = App.Profiles.Current;
			_members.Children.Add(Participant(mine?.Name ?? L.T("Você"), L.T("Sem sala"), active: false, mine));
			return;
		}
		IReadOnlyList<RoomGuest> guests = _room.Guests;
		for (int i = 0; i < _room.Members.Count; i++)
		{
			bool control = i > 0 && i < _room.MemberControl.Count && _room.MemberControl[i];
			ProfileCard? profile = i < _room.MemberProfiles.Count ? _room.MemberProfiles[i] : null;
			Border row = Participant(_room.Members[i], (i == 0) ? "Host" : (control ? L.T("Controle da música") : L.T("Ouvindo")), i == 0 || control, profile);
			ProfileUi.OfferFriend(row, profile);
			// the host can hand a guest the music (play, pause, skip, seek, choose songs) and take it back
			if (role == RoomRole.Host && i > 0 && i - 1 < guests.Count)
			{
				RoomGuest g = guests[i - 1];
				Button toggle = ArtistPage.Button(g.CanControl ? L.T("Tirar controle") : L.T("Dar controle"), g.CanControl ? "Button.Glass" : "Button.Accent");
				toggle.Click += delegate
				{
					_room.SetControl(g.Id, !g.CanControl);
				};
				Grid grid = new Grid { ColumnSpacing = 8.0 };
				grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
				grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
				UIElement inner = row.Child;
				row.Child = null;
				grid.Children.Add(inner);
				toggle.VerticalAlignment = VerticalAlignment.Center;
				Grid.SetColumn(toggle, 1);
				grid.Children.Add(toggle);
				row.Child = grid;
			}
			_members.Children.Add(row);
		}
		// whoever came through the "Juntar-se" link waits here for the host's yes
		foreach (RoomKnock knock in _room.Knocking)
		{
			Border row = Participant(knock.Name, L.T("Quer entrar na sala"), active: false, knock.Profile);
			StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6.0, VerticalAlignment = VerticalAlignment.Center };
			Button accept = ArtistPage.Button(L.T("Aceitar"), "Button.Accent");
			Button decline = ArtistPage.Button(L.T("Recusar"), "Button.Glass");
			string id = knock.Id;
			accept.Click += delegate
			{
				_room.Admit(id, true);
			};
			decline.Click += delegate
			{
				_room.Admit(id, false);
			};
			buttons.Children.Add(accept);
			buttons.Children.Add(decline);
			Grid grid = new Grid { ColumnSpacing = 8.0 };
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			UIElement inner = row.Child;
			row.Child = null;
			grid.Children.Add(inner);
			Grid.SetColumn(buttons, 1);
			grid.Children.Add(buttons);
			row.Child = grid;
			_members.Children.Add(row);
		}
	}

	private bool _wasLocal;

	private void RefreshNowPlaying()
	{
		// the host moving to or from a file on this PC changes what the room status says
		if (_room.PlayingLocalFile != _wasLocal)
		{
			_wasLocal = _room.PlayingLocalFile;
			RefreshRoom();
		}
		_title.Text = _player.Title;
		_artist.Text = _player.Artist;
		// The player raises PropertyChanged on every position tick; reloading the image each time made it flicker.
		if (_artwork.Source == null || _player.ArtworkUrl != _artworkUrl)
		{
			_artworkUrl = _player.ArtworkUrl;
			_artwork.Source = UiHelpers.Image(_artworkUrl);
		}
	}

	private void RefreshQueue()
	{
		_queueRows.Children.Clear();
		// in a room everyone sees the host's queue (a guest's own queue is not what plays); alone, this PC's queue
		if (_room.Role != RoomRole.None)
		{
			IReadOnlyList<RoomQueueItem> upcoming = _room.Upcoming;
			if (upcoming.Count == 0)
			{
				_queueRows.Children.Add(ArtistPage.Label(L.T("Nada na fila da sala depois desta música. Adicione faixas pela busca."), 13.0, "Brush.TextSecondary"));
				return;
			}
			for (int i = 0; i < upcoming.Count; i++)
			{
				RoomQueueItem item = upcoming[i];
				string by = item.AddedBy == null ? "" : L.T("   ·   adicionada por ") + item.AddedBy;
				TextBlock row = ArtistPage.Label($"{i + 1}.  {item.Track.Title}   ·   {item.Track.Artist}{by}", 13.0);
				row.TextTrimming = TextTrimming.CharacterEllipsis;
				_queueRows.Children.Add(CardWith(row));
			}
			return;
		}
		IReadOnlyList<Track> items = _playback.Queue.Items;
		int first = Math.Max(0, _playback.Queue.CurrentIndex + 1);
		if (items.Count <= first)
		{
			_queueRows.Children.Add(ArtistPage.Label(L.T("A fila está vazia. Adicione faixas pela busca."), 13.0, "Brush.TextSecondary"));
			return;
		}
		for (int i = first; i < Math.Min(items.Count, first + 8); i++)
		{
			int songIndex = i;
			Track track = items[i];
			Button button = ArtistPage.Button($"{i - first + 1}.  {track.Title}   ·   {track.Artist}", "Button.Glass");
			button.HorizontalContentAlignment = HorizontalAlignment.Left;
			button.Click += async delegate
			{
				await _playback.PlayIndexAsync(songIndex);
			};
			_queueRows.Children.Add(button);
		}
	}

	/// <summary>
	/// A person in the room. With a <paramref name="profile"/> (already checked by ListenRoom: the server's signature and
	/// the member's own proof for this room) it shows their avatar and badges; otherwise only the typed name.
	/// </summary>
	private static Border Participant(string name, string detail, bool active, ProfileCard? profile = null)
	{
		Border avatar = ProfileUi.Avatar(profile, name, 38.0);
		if (profile == null && active)
		{
			avatar.Background = ArtistPage.Brush("Brush.Accent");
		}
		StackPanel title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6.0 };
		title.Children.Add(ArtistPage.Label(name, 13.0));
		if (profile != null)
		{
			title.Children.Add(ProfileUi.Badges(profile));
		}
		return CardWith(new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 9.0,
			Children =
			{
				(UIElement)avatar,
				(UIElement)new StackPanel
				{
					VerticalAlignment = VerticalAlignment.Center,
					Spacing = 3.0,
					Children =
					{
						(UIElement)title,
						(UIElement)ArtistPage.Label(detail, 10.0, "Brush.TextSecondary")
					}
				}
			}
		});
	}

	private static Border CardWith(UIElement content)
	{
		Border border = Card();
		border.Padding = new Thickness(12.0);
		border.Child = content;
		return border;
	}

	private static Border Card()
	{
		return new Border
		{
			CornerRadius = new CornerRadius(24.0),
			BorderThickness = new Thickness(1.0),
			BorderBrush = (Brush)Application.Current.Resources["Brush.Border"],
			Background = (Brush)Application.Current.Resources["Brush.Surface"],
			Padding = new Thickness(28.0)
		};
	}
}
