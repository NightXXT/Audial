using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;
using YtMusic.App.Platform;
using YtMusic.App.Views;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Services.Beta;
using YtMusic.Services.Together;

namespace YtMusic.App.Controls;

/// <summary>
/// Friends on the right side of the window ("ouvindo agora"), foldable. Following is a friend request the other side has
/// to accept; the activity is off until the person turns it on and "ficar invisível" hides it at any time. "Ouvir junto"
/// sends an invite to a listening room; the friend only joins when they accept it here.
/// It also publishes what this PC is playing, only while sharing is on (see <see cref="Publish"/>).
/// </summary>
public sealed class FriendsPanel : UserControl
{
	private const double Expanded = 288.0;

	private const double Folded = 52.0;

	private readonly FriendsClient _client = App.Friends;

	private readonly StackPanel _body = new StackPanel { Spacing = 10.0, Padding = new Thickness(14.0, 4.0, 14.0, 16.0) };

	private readonly ScrollViewer _scroll;

	private readonly TextBlock _title = ArtistPage.Label("Amigos", 15.0);

	private readonly Button _fold = new Button();

	private readonly Border _dot = new Border { Width = 9.0, Height = 9.0, CornerRadius = new CornerRadius(4.5), Background = new SolidColorBrush(Color.FromArgb(255, 0xF4, 0x3F, 0x5E)), Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };

	private readonly DispatcherQueueTimer _timer;

	private readonly PlaybackCoordinator _playback = App.GetService<PlaybackCoordinator>();

	private readonly ListenRoom _room = App.GetService<ListenRoom>();

	private bool _collapsed = App.Profiles.FriendsCollapsed;

	private string? _message;

	private bool _messageError;

	private bool _busy;

	/// <summary>What the list on screen was drawn from; a refresh that brings the same thing keeps it (no flicker).</summary>
	private string? _shown;

	/// <summary>The "há N min" lines on screen, updated in place.</summary>
	private readonly List<(TextBlock Text, long At)> _agos = new List<(TextBlock Text, long At)>();

	private string? _lastPublished;

	private DateTime _publishedAt;

	public FriendsPanel()
	{
		_title.FontWeight = FontWeights.SemiBold;
		_title.VerticalAlignment = VerticalAlignment.Center;
		_fold.Background = new SolidColorBrush(Colors.Transparent);
		_fold.BorderThickness = new Thickness(0.0);
		_fold.Padding = new Thickness(8.0);
		_fold.Click += delegate
		{
			_collapsed = !_collapsed;
			App.Profiles.FriendsCollapsed = _collapsed;
			ApplyFold();
			if (!_collapsed)
			{
				_ = RefreshAsync();
			}
		};
		Grid header = new Grid { Height = 56.0, Padding = new Thickness(8.0, 0.0, 8.0, 0.0), ColumnSpacing = 8.0 };
		header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
		Grid foldBox = new Grid();
		foldBox.Children.Add(_fold);
		foldBox.Children.Add(_dot);
		header.Children.Add(foldBox);
		Grid.SetColumn(_title, 1);
		header.Children.Add(_title);

		_scroll = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
		Grid root = new Grid();
		root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.0, GridUnitType.Star) });
		root.Children.Add(header);
		Grid.SetRow(_scroll, 1);
		root.Children.Add(_scroll);
		Content = new Border
		{
			Background = ArtistPage.Brush("Brush.Surface"),
			BorderBrush = ArtistPage.Brush("Brush.Border"),
			BorderThickness = new Thickness(1.0, 0.0, 0.0, 0.0),
			Child = root
		};
		ApplyFold();

		_timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
		_timer.Tick += delegate
		{
			// news comes through the push (FriendsPush): the server is only asked as a safety net, every half hour
			// in front, every hour behind other windows, never while minimized (it asks when the window comes back)
			WindowUse use = CurrentUse();
			if (use == WindowUse.Hidden)
			{
				_skipped = true;
				return;
			}
			if (_client.Last != null)
			{
				Render(_client.Last); // a friend's song that has ended leaves the list
			}
			if (DateTime.UtcNow - _lastAsked < (use == WindowUse.Background ? BackgroundEvery : FrontEvery))
			{
				return;
			}
			_skipped = false;
			_lastAsked = DateTime.UtcNow;
			_ = RefreshAsync();
		};
		// the server pinged this person's inbox (a request, an accept, an invite to listen…): ask once, a moment later
		EventHandler onPing = delegate
		{
			DispatcherQueue.TryEnqueue(delegate
			{
				if (_pingPending)
				{
					return;
				}
				_pingPending = true;
				DispatcherQueueTimer once = DispatcherQueue.CreateTimer();
				once.Interval = TimeSpan.FromSeconds(1.5);
				once.IsRepeating = false;
				once.Tick += delegate
				{
					_pingPending = false;
					_lastAsked = DateTime.UtcNow;
					_ = RefreshAsync();
				};
				once.Start();
			});
		};
		EventHandler onPresence = delegate
		{
			DispatcherQueue.TryEnqueue(delegate
			{
				if (_client.Last != null)
				{
					Render(_client.Last);
				}
			});
		};
		EventHandler onTrack = delegate
		{
			DispatcherQueue.TryEnqueue(Publish);
		};
		EventHandler<PlayerState> onState = delegate
		{
			DispatcherQueue.TryEnqueue(Publish);
		};
		// someone asking to enter this PC's room shows up here too, wherever the window is
		EventHandler onRoom = delegate
		{
			DispatcherQueue.TryEnqueue(delegate
			{
				if (_client.Last != null)
				{
					Render(_client.Last);
				}
			});
		};
		Loaded += delegate
		{
			_room.Changed += onRoom;
			_client.Pinged += onPing;
			_client.PresenceUpdated += onPresence;
			_playback.CurrentTrackChanged += onTrack;
			_playback.Player.StateChanged += onState;
			_timer.Start();
			_current = this;
			_ = RefreshAsync();
		};
		Unloaded += delegate
		{
			_room.Changed -= onRoom;
			_client.Pinged -= onPing;
			_client.PresenceUpdated -= onPresence;
			_playback.CurrentTrackChanged -= onTrack;
			_playback.Player.StateChanged -= onState;
			_timer.Stop();
			if (_current == this)
			{
				_current = null;
			}
		};
	}

	private void ApplyFold()
	{
		Width = _collapsed ? Folded : Expanded;
		_scroll.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
		_title.Visibility = _scroll.Visibility;
		_fold.Content = new FontIcon { Glyph = _collapsed ? "" : "", FontSize = 16.0 };
		ToolTipService.SetToolTip(_fold, _collapsed ? "Mostrar amigos" : "Recolher amigos");
		Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_fold, _collapsed ? "Mostrar amigos" : "Recolher amigos");
		// folded it still looks for invites, less often
		_timer?.Stop();
		if (_timer != null)
		{
			_timer.Interval = TimeSpan.FromSeconds(60.0);
			_timer.Start();
		}
	}

	private enum WindowUse
	{
		Front,
		Background,
		Hidden,
	}

	private static readonly TimeSpan FrontEvery = TimeSpan.FromMinutes(30.0);

	private static readonly TimeSpan BackgroundEvery = TimeSpan.FromMinutes(60.0);

	private bool _pingPending;

	/// <summary>A friend's song, while it is still playing as far as we know.</summary>
	private static FriendNow? NowOf(FriendEntry f) => f.Now != null && f.Now.IsLive(DateTimeOffset.UtcNow.ToUnixTimeSeconds()) ? f.Now : null;

	private DateTime _lastAsked = DateTime.MinValue;

	private bool _skipped;

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern IntPtr GetForegroundWindow();

	/// <summary>Whether this window is in front, behind other windows, or minimized / hidden.</summary>
	private WindowUse CurrentUse()
	{
		try
		{
			if (XamlRoot?.ContentIslandEnvironment is not { } env)
			{
				return WindowUse.Front;
			}
			Microsoft.UI.WindowId id = env.AppWindowId;
			Microsoft.UI.Windowing.AppWindow? window = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
			if (window == null)
			{
				return WindowUse.Front;
			}
			if (!window.IsVisible || (window.Presenter is Microsoft.UI.Windowing.OverlappedPresenter p && p.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized))
			{
				return WindowUse.Hidden;
			}
			return GetForegroundWindow() == Microsoft.UI.Win32Interop.GetWindowFromWindowId(id) ? WindowUse.Front : WindowUse.Background;
		}
		catch (Exception ex) when (ex is ArgumentException || ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException)
		{
			return WindowUse.Front;
		}
	}

	/// <summary>The window came back (from minimized, or from behind others after a while): catch up right away instead of waiting for the next tick.</summary>
	internal void CatchUp()
	{
		bool stale = DateTime.UtcNow - _lastAsked >= FrontEvery;
		if ((_skipped || stale) && CurrentUse() != WindowUse.Hidden)
		{
			_skipped = false;
			_lastAsked = DateTime.UtcNow;
			_ = RefreshAsync();
			Publish();
		}
	}

	private async Task RefreshAsync()
	{
		if (App.GetService<YtMusic.Presentation.ViewModels.ShellViewModel>().IsDemo)
		{
			// demo mode (prints and videos): made-up friends, nothing goes to the server
			Render(DemoState());
			return;
		}
		if (_busy || App.ProfileOff)
		{
			return;
		}
		if (App.Beta.Credentials == null)
		{
			RenderInfo("Os amigos são para quem tem um convite do beta.");
			return;
		}
		_busy = true;
		try
		{
			FriendsState state = await _client.StateAsync();
			Render(state);
			Publish();
		}
		catch (FriendsException ex)
		{
			if (ex.Status == "profile")
			{
				RenderInfo("Crie seu perfil em Configurações para adicionar amigos.", "Abrir Configurações", () => ((App)Application.Current).NavigateTo("settings"));
			}
			else if (_client.Last == null)
			{
				RenderInfo(ex.Message);
			}
		}
		finally
		{
			_busy = false;
		}
	}

	private void RenderInfo(string text, string? action = null, Action? onAction = null)
	{
		_shown = null;
		_agos.Clear();
		_dot.Visibility = Visibility.Collapsed;
		_body.Children.Clear();
		_body.Children.Add(Small(text));
		if (action != null && onAction != null)
		{
			Button b = ArtistPage.Button(action, "Button.Glass");
			b.Click += delegate
			{
				onAction();
			};
			_body.Children.Add(b);
		}
	}

	private void Render(FriendsState s)
	{
		IReadOnlyList<RoomKnock> knocking = _room.Knocking;
		_dot.Visibility = s.Invites.Count + s.Incoming.Count + knocking.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		// the cards are signed again on every answer (new expiry), so compare what is drawn, not the answer itself
		string shown = Fingerprint(s) + string.Concat(knocking.Select(k => "k:" + k.Id + "|" + k.Name + ";"));
		if (shown == _shown)
		{
			foreach ((TextBlock text, long at) in _agos)
			{
				text.Text = Ago(at);
			}
			return;
		}
		_shown = shown;
		_agos.Clear();
		_body.Children.Clear();

		// what the others see of me
		ToggleSwitch share = new ToggleSwitch { Header = "Mostrar o que estou ouvindo", IsOn = s.Share, OnContent = "Ligado", OffContent = "Desligado" };
		share.Toggled += async delegate
		{
			await Act(() => _client.SettingsAsync(share: share.IsOn));
			_lastPublished = null;
			Publish();
		};
		_body.Children.Add(share);
		if (s.Share)
		{
			CheckBox invisible = new CheckBox { Content = "Ficar invisível", IsChecked = s.Invisible };
			ToolTipService.SetToolTip(invisible, "Seus amigos param de ver o que você ouve até você desmarcar.");
			invisible.Click += async delegate
			{
				await Act(() => _client.SettingsAsync(invisible: invisible.IsChecked == true));
				_lastPublished = null;
				Publish();
			};
			_body.Children.Add(invisible);
		}
		if (_message != null)
		{
			TextBlock m = Small(_message);
			if (_messageError)
			{
				m.Foreground = ArtistPage.Brush("Brush.Rose");
			}
			_body.Children.Add(m);
		}

		foreach (RoomKnock knock in knocking)
		{
			StackPanel who = knock.Profile != null ? Person(knock.Profile, "quer entrar na sua sala") : new StackPanel { Spacing = 8.0, Children = { Small(knock.Name + " quer entrar na sua sala") } };
			Border card = Card(who);
			string id = knock.Id;
			((StackPanel)card.Child).Children.Add(Buttons(("Aceitar", "Button.Accent", () => { _room.Admit(id, true); return Task.CompletedTask; }), ("Recusar", "Button.Glass", () => { _room.Admit(id, false); return Task.CompletedTask; })));
			_body.Children.Add(card);
		}

		foreach (ListenInvite invite in s.Invites)
		{
			Border card = Card(Person(invite.Profile, invite.Profile.Name + " quer ouvir junto. Aceitar?"));
			StackPanel buttons = Buttons(("Aceitar", "Button.Accent", () => AcceptListenAsync(invite.Pid)), ("Recusar", "Button.Glass", () => Act(() => _client.RespondAsync(invite.Pid, false))));
			((StackPanel)card.Child).Children.Add(buttons);
			_body.Children.Add(card);
		}

		if (s.Incoming.Count > 0)
		{
			_body.Children.Add(Section("Pedidos de amizade"));
			foreach (FriendEntry f in s.Incoming)
			{
				Border card = Card(Person(f.Profile, "quer ser seu amigo"));
				((StackPanel)card.Child).Children.Add(Buttons(("Aceitar", "Button.Accent", () => Act(() => _client.AcceptAsync(f.Pid))), ("Recusar", "Button.Glass", () => Act(() => _client.DeclineAsync(f.Pid)))));
				_body.Children.Add(card);
			}
		}

		_body.Children.Add(Section(s.Friends.Count == 0 ? "Nenhum amigo ainda" : "Amigos"));
		foreach (FriendEntry f in s.Friends.OrderByDescending(f => NowOf(f)?.At ?? 0))
		{
			FriendNow? playing = NowOf(f);
			string detail = playing == null ? "Não está ouvindo agora" : playing.Title + (string.IsNullOrEmpty(playing.Artist) ? "" : " · " + playing.Artist);
			StackPanel inner = Person(f.Profile, detail, playing?.Art);
			if (playing != null)
			{
				TextBlock ago = Small(Ago(playing.At));
				_agos.Add((ago, playing.At));
				inner.Children.Add(ago);
			}
			Border card = Card(inner);
			Button listen = ArtistPage.Button("Ouvir junto", "Button.Glass");
			listen.Click += async delegate
			{
				await InviteListenAsync(f);
			};
			MenuFlyout menu = new MenuFlyout();
			MenuFlyoutItem remove = new MenuFlyoutItem { Text = f.Follow ? "Deixar de seguir" : "Desfazer amizade" };
			remove.Click += async delegate
			{
				await Act(() => f.Follow ? _client.UnfollowAsync(f.Pid) : _client.RemoveAsync(f.Pid));
			};
			menu.Items.Add(remove);
			card.ContextFlyout = menu;
			((StackPanel)card.Child).Children.Add(listen);
			if (f.Follow)
			{
				// one way: the Creator does not see what you hear; the way out stays visible
				((StackPanel)card.Child).Children.Add(Small("Você segue · ele não vê o que você ouve"));
				HyperlinkButton unfollow = new HyperlinkButton { Content = "Deixar de seguir", Padding = new Thickness(0.0), FontSize = 12.0 };
				unfollow.Click += async delegate
				{
					await Act(() => _client.UnfollowAsync(f.Pid));
				};
				((StackPanel)card.Child).Children.Add(unfollow);
			}
			_body.Children.Add(card);
		}

		foreach (FriendEntry f in s.Outgoing)
		{
			Border card = Card(Person(f.Profile, "pedido enviado"));
			((StackPanel)card.Child).Children.Add(Buttons(("Cancelar pedido", "Button.Glass", () => Act(() => _client.CancelAsync(f.Pid)))));
			_body.Children.Add(card);
		}

		// adding someone: by their friend code (also from the room or the community, with a right click)
		_body.Children.Add(Section("Adicionar amigo"));
		StackPanel mine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6.0 };
		mine.Children.Add(Small("Seu código: " + s.MyPid));
		Button copy = new Button { Content = new FontIcon { Glyph = "", FontSize = 12.0 }, Padding = new Thickness(6.0), Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0.0) };
		ToolTipService.SetToolTip(copy, "Copiar seu código de amigo");
		copy.Click += delegate
		{
			DataPackage data = new DataPackage();
			data.SetText(s.MyPid);
			Clipboard.SetContent(data);
			Say("Código copiado. Mande para quem você quer adicionar.", false);
		};
		mine.Children.Add(copy);
		_body.Children.Add(mine);
		TextBox code = new TextBox { PlaceholderText = "Código de amigo", MaxLength = 24 };
		Button add = ArtistPage.Button("Adicionar", "Button.Accent");
		add.Click += async delegate
		{
			string pid = code.Text.Trim();
			if (pid.Length > 0)
			{
				await AddAsync(pid);
			}
		};
		Grid addRow = new Grid { ColumnSpacing = 6.0 };
		addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
		addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		addRow.Children.Add(code);
		Grid.SetColumn(add, 1);
		addRow.Children.Add(add);
		_body.Children.Add(addRow);
	}

	private static FriendsPanel? _current;

	/// <summary>The window was brought back to the front.</summary>
	internal static void CatchUpCurrent() => _current?.CatchUp();

	/// <summary>Sends a friend request from anywhere (the room, the community); the panel shows how it went.</summary>
	internal static Task AddFriendAsync(string pid) => _current != null ? _current.AddAsync(pid) : App.Friends.RequestAsync(pid);

	/// <summary>Sends a friend request (from the code box, the room or the community).</summary>
	internal async Task AddAsync(string pid)
	{
		try
		{
			string result = await _client.RequestAsync(pid);
			Say(result == "friends" ? "Agora vocês são amigos." : result == "following" ? "Você voltou a seguir o Criador." : "Pedido enviado. A pessoa precisa aceitar.", false);
		}
		catch (FriendsException ex)
		{
			Say(ex.Message, true);
		}
		await RefreshAsync();
	}

	private async Task InviteListenAsync(FriendEntry friend)
	{
		ListenRoom room = App.GetService<ListenRoom>();
		if (room.Role == RoomRole.Guest)
		{
			Say("Você está numa sala de outra pessoa. Saia dela para convidar.", true);
			return;
		}
		if (room.Role == RoomRole.None)
		{
			room.Create(App.Profiles.Current?.Name ?? Environment.UserName);
		}
		string? code = room.Code;
		if (code == null)
		{
			return;
		}
		try
		{
			room.Expect(friend.Pid);
			await _client.InviteAsync(friend.Pid, code);
			Say("Convite enviado para " + friend.Profile.Name + ". A sala abre quando aceitar.", false);
		}
		catch (FriendsException ex)
		{
			Say(ex.Message, true);
		}
		((App)Application.Current).NavigateTo("together");
	}

	private async Task AcceptListenAsync(string pid)
	{
		string? code;
		try
		{
			code = await _client.RespondAsync(pid, true);
		}
		catch (FriendsException ex)
		{
			Say(ex.Message, true);
			await RefreshAsync();
			return;
		}
		await RefreshAsync();
		if (code == null)
		{
			Say("Esse convite já expirou.", true);
			return;
		}
		ListenRoom room = App.GetService<ListenRoom>();
		if (room.Role != RoomRole.None)
		{
			room.Leave();
		}
		((App)Application.Current).NavigateTo("together");
		await room.JoinAsync(code, App.Profiles.Current?.Name ?? Environment.UserName);
	}

	/// <summary>
	/// Sends the song playing now, encrypted, straight to this person's push topic (never to the Audial server): on each
	/// new song, and a "stopped" when the music stops or sharing is turned off. Friends drop a song by themselves once it
	/// should have ended, so nothing is re-sent while the same song plays.
	/// </summary>
	private void Publish()
	{
		FriendsState? s = _client.Last;
		if (s == null || App.Beta.Credentials == null || App.ProfileOff)
		{
			return;
		}
		Track? track = _playback.CurrentTrack;
		PlayerState state = _playback.Player.State;
		// a file on this PC is not shared with friends: its tags never leave the PC
		bool playing = track != null && !track.IsDemo && !track.IsLocal && (state == PlayerState.Playing || state == PlayerState.Loading);
		if (!s.Share || s.Invisible)
		{
			if (!string.IsNullOrEmpty(_lastPublished))
			{
				_client.PublishNow(null, null, null, null);
			}
			_lastPublished = null;
			return;
		}
		string key = playing ? track!.Id : "";
		if (key == _lastPublished)
		{
			return;
		}
		bool wasPlaying = !string.IsNullOrEmpty(_lastPublished);
		_lastPublished = key;
		_publishedAt = DateTime.UtcNow;
		if (playing)
		{
			_client.PublishNow(track!.Title, track.Artist, track.ArtworkUrl, track.Duration);
		}
		else if (wasPlaying)
		{
			_client.PublishNow(null, null, null, null);
		}
	}

	private static async Task SafeAsync(Func<Task> action)
	{
		try
		{
			await action();
		}
		catch (FriendsException)
		{
		}
	}

	private async Task Act(Func<Task> action)
	{
		try
		{
			await action();
			_message = null;
		}
		catch (FriendsException ex)
		{
			_message = ex.Message;
			_messageError = true;
		}
		await RefreshAsync();
	}

	private void Say(string text, bool error)
	{
		_message = text;
		_messageError = error;
		if (_client.Last != null)
		{
			Render(_client.Last);
		}
	}

	/// <summary>Made-up friends for the demo mode, listening to the demo songs. No real person or song.</summary>
	private static FriendsState DemoState()
	{
		long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		static ProfileCard Card(string pid, string name, string kind, string? icon, int color, params string[] badges) =>
			new ProfileCard(pid, name, kind, icon, color, badges, null, null, 0, 0, "", "");
		FriendEntry[] friends = new FriendEntry[4]
		{
			new FriendEntry("demo-f1", Card("demo-f1", "Marina", "icon", "fone", 8, "beta", "apoiador"), new FriendNow("Night Drive", "Midnight Avenue", "ms-appx:///Assets/Artwork/night.png", now - 60)),
			new FriendEntry("demo-f2", Card("demo-f2", "Caio", "ini", null, 5, "beta"), new FriendNow("Spectral Horizons", "Aether Collective", "ms-appx:///Assets/Artwork/prism.png", now - 240)),
			new FriendEntry("demo-f3", Card("demo-f3", "Bia", "icon", "estrela", 2, "beta"), new FriendNow("Ruby Frequencies", "Aether Collective", "ms-appx:///Assets/Artwork/ruby.png", now - 420)),
			new FriendEntry("demo-f4", Card("demo-f4", "Theo", "icon", "jogo", 6, "beta"), null)
		};
		ListenInvite[] invites = new ListenInvite[1] { new ListenInvite("demo-f2", friends[1].Profile, now - 20) };
		return new FriendsState("demo-me", true, false, friends, Array.Empty<FriendEntry>(), Array.Empty<FriendEntry>(), invites);
	}

	private string Fingerprint(FriendsState s)
	{
		static string Who(ProfileCard p) => string.Join("|", p.Pid, p.Name, p.AvatarKind, p.AvatarIcon, p.AvatarColor, p.PhotoHash, string.Join(",", p.Badges));
		static string Entry(FriendEntry f) => Who(f.Profile) + "|" + f.Follow + "|" + (NowOf(f) is not FriendNow n ? "-" : n.Title + "|" + n.Artist + "|" + n.Art + "|" + n.At);
		System.Text.StringBuilder b = new System.Text.StringBuilder();
		b.Append(s.Share).Append('|').Append(s.Invisible).Append('|').Append(_message).Append('|').Append(_messageError).AppendLine();
		foreach (ListenInvite i in s.Invites)
		{
			b.Append("i:").Append(i.Pid).Append('|').Append(Who(i.Profile)).AppendLine();
		}
		foreach (FriendEntry f in s.Incoming)
		{
			b.Append("in:").Append(Entry(f)).AppendLine();
		}
		foreach (FriendEntry f in s.Friends)
		{
			b.Append("f:").Append(Entry(f)).AppendLine();
		}
		foreach (FriendEntry f in s.Outgoing)
		{
			b.Append("out:").Append(Entry(f)).AppendLine();
		}
		return b.ToString();
	}

	private static StackPanel Person(ProfileCard profile, string detail, string? art = null)
	{
		Grid row = new Grid { ColumnSpacing = 10.0 };
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		row.Children.Add(ProfileUi.Avatar(profile, profile.Name, 36.0));
		StackPanel text = new StackPanel { Spacing = 3.0, VerticalAlignment = VerticalAlignment.Center };
		StackPanel nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6.0 };
		TextBlock name = ArtistPage.Label(profile.Name, 13.0);
		name.FontWeight = FontWeights.SemiBold;
		nameRow.Children.Add(name);
		if (profile.IsCreator)
		{
			nameRow.Children.Add(ProfileUi.CreatorPill());
		}
		text.Children.Add(nameRow);
		TextBlock d = Small(detail);
		d.MaxLines = 2;
		text.Children.Add(d);
		Grid.SetColumn(text, 1);
		row.Children.Add(text);
		if (art != null && Uri.TryCreate(art, UriKind.Absolute, out Uri? uri) && (uri.Scheme == "https" || uri.Scheme == "ms-appx"))
		{
			Border cover = new Border { Width = 36.0, Height = 36.0, CornerRadius = new CornerRadius(6.0), Background = new ImageBrush { ImageSource = new BitmapImage(uri) { DecodePixelWidth = 72 }, Stretch = Stretch.UniformToFill } };
			Grid.SetColumn(cover, 2);
			row.Children.Add(cover);
		}
		return new StackPanel { Spacing = 8.0, Children = { row } };
	}

	private static Border Card(StackPanel content) => new Border
	{
		CornerRadius = new CornerRadius(12.0),
		Padding = new Thickness(10.0),
		Background = ArtistPage.Brush("Brush.SurfaceRaised"),
		Child = content
	};

	private static StackPanel Buttons(params (string Text, string Style, Func<Task> OnClick)[] buttons)
	{
		StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6.0 };
		foreach ((string text, string style, Func<Task> onClick) in buttons)
		{
			Button b = ArtistPage.Button(text, style);
			b.Click += async delegate
			{
				b.IsEnabled = false;
				await onClick();
				b.IsEnabled = true;
			};
			row.Children.Add(b);
		}
		return row;
	}

	private static TextBlock Section(string text)
	{
		TextBlock t = ArtistPage.Label(text.ToUpperInvariant(), 11.0, "Brush.TextSecondary");
		t.CharacterSpacing = 80;
		t.FontWeight = FontWeights.SemiBold;
		t.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
		return t;
	}

	private static TextBlock Small(string text)
	{
		TextBlock t = ArtistPage.Label(text, 12.0, "Brush.TextSecondary");
		t.TextWrapping = TextWrapping.Wrap;
		t.TextTrimming = TextTrimming.CharacterEllipsis;
		return t;
	}

	private static string Ago(long unix)
	{
		long minutes = Math.Max(0, (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - unix) / 60);
		return minutes < 1 ? "agora" : "há " + minutes + " min";
	}
}
