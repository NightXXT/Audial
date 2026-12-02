using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using YtMusic.App.Platform;
using YtMusic.Services.Beta;

namespace YtMusic.App.Views;

/// <summary>
/// Comunidade beta: news from the creator, polls and a board of ideas and bugs, open only to people with a valid
/// invite (the license proves who is calling; see site/api/community.js). Everyone shows up by a nickname.
/// </summary>
public sealed partial class CommunityPage : Page
{
	private static CommunityClient? _sharedClient;

	private static readonly Color Rose = Color.FromArgb(255, 0xFB, 0x71, 0x85);

	private readonly CommunityClient _client = _sharedClient ??= new CommunityClient(App.Beta);

	private readonly StackPanel _body = new StackPanel { Spacing = 16.0 };

	private readonly TextBlock _status = ArtistPage.Label("", 13.0, "Brush.TextSecondary");

	private readonly StackPanel _meChip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8.0, VerticalAlignment = VerticalAlignment.Center };

	private readonly Button _refresh = ArtistPage.Button("Atualizar", "Button.Glass");

	private CommunityFeed? _feed;

	private bool _busy;

	public CommunityPage()
	{
		InitializeComponent();
		StackPanel page = new StackPanel
		{
			Spacing = 16.0,
			Padding = new Thickness(24.0, 20.0, 24.0, 48.0),
			MaxWidth = 900.0,
			HorizontalAlignment = HorizontalAlignment.Left
		};
		Grid header = new Grid { ColumnSpacing = 16.0 };
		header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
		header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		StackPanel titles = new StackPanel { Spacing = 4.0 };
		titles.Children.Add(new TextBlock { Text = "Comunidade beta", Style = (Style)Application.Current.Resources["Text.Display"] });
		titles.Children.Add(ArtistPage.Label("Ideias, bugs, avisos e enquetes de quem está testando o Audial. Só quem tem convite vê.", 13.0, "Brush.TextSecondary"));
		header.Children.Add(titles);
		Grid.SetColumn(_meChip, 1);
		header.Children.Add(_meChip);
		_refresh.VerticalAlignment = VerticalAlignment.Center;
		_refresh.Click += async (_, _) => await LoadAsync();
		Grid.SetColumn(_refresh, 2);
		header.Children.Add(_refresh);
		page.Children.Add(header);
		page.Children.Add(_status);
		page.Children.Add(_body);
		Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
		Loaded += async (_, _) => await LoadAsync();
	}

	// ---------- loading ----------

	private async Task LoadAsync()
	{
		if (_busy)
		{
			return;
		}
		_busy = true;
		_refresh.IsEnabled = false;
		SetStatus(_feed == null ? "Carregando a comunidade…" : "Atualizando…");
		try
		{
			_feed = await _client.FeedAsync();
			SetStatus("");
			Render(_feed);
		}
		catch (CommunityException ex) when (ex.Status == "nick")
		{
			SetStatus("");
			RenderNickSetup(ex.Me);
		}
		catch (CommunityException ex) when (ex.Status == "license")
		{
			SetStatus("");
			RenderLocked(ex.Message);
		}
		catch (CommunityException ex)
		{
			SetStatus(ex.Message, error: true);
		}
		finally
		{
			_busy = false;
			_refresh.IsEnabled = true;
		}
	}

	/// <summary>Runs a change, then reloads the feed; shows the server's message when it says no.</summary>
	private async Task Act(Func<Task> action, Button? source = null)
	{
		if (_busy)
		{
			return;
		}
		if (source != null)
		{
			source.IsEnabled = false;
		}
		try
		{
			await action();
		}
		catch (CommunityException ex)
		{
			SetStatus(ex.Message, error: true);
			if (source != null)
			{
				source.IsEnabled = true;
			}
			return;
		}
		await LoadAsync();
	}

	private void SetStatus(string text, bool error = false)
	{
		_status.Text = text;
		_status.Foreground = ArtistPage.Brush(error ? "Brush.Rose" : "Brush.TextSecondary");
		_status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
	}

	// ---------- states without a feed ----------

	private void RenderLocked(string message)
	{
		_meChip.Children.Clear();
		_body.Children.Clear();
		StackPanel panel = new StackPanel { Spacing = 10.0 };
		panel.Children.Add(Heading("", "Só para convidados"));
		panel.Children.Add(ArtistPage.Label(message + " Ative seu convite em Configurações › Beta fechado.", 14.0, "Brush.TextSecondary"));
		_body.Children.Add(Card(panel));
	}

	private void RenderNickSetup(CommunityMe? me)
	{
		RenderMe(me);
		_body.Children.Clear();
		StackPanel panel = new StackPanel { Spacing = 12.0 };
		panel.Children.Add(Heading("", "Escolha seu apelido"));
		panel.Children.Add(ArtistPage.Label("É como as outras pessoas do beta vão te ver aqui. Nada de nome real ou e-mail: o apelido fica ligado só ao seu convite, e dá para trocar depois.", 14.0, "Brush.TextSecondary"));
		Grid row = new Grid { ColumnSpacing = 10.0 };
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		TextBox nick = new TextBox { PlaceholderText = "Seu apelido (3 a 20 caracteres)", MaxLength = 20 };
		Button save = ArtistPage.Button("Entrar na comunidade", "Button.Accent");
		Grid.SetColumn(save, 1);
		row.Children.Add(nick);
		row.Children.Add(save);
		panel.Children.Add(row);
		save.Click += async (_, _) => await Act(() => _client.SetNickAsync(nick.Text), save);
		nick.KeyDown += async (_, e) =>
		{
			if (e.Key == Windows.System.VirtualKey.Enter)
			{
				e.Handled = true;
				await Act(() => _client.SetNickAsync(nick.Text), save);
			}
		};
		_body.Children.Add(Card(panel));
	}

	private void RenderMe(CommunityMe? me)
	{
		_meChip.Children.Clear();
		if (me == null)
		{
			return;
		}
		ProfileCard? mine = App.Profiles.Current;
		string? shown = mine?.Name ?? me.Nick;
		if (!string.IsNullOrEmpty(shown))
		{
			_meChip.Children.Add(ProfileUi.Avatar(mine, shown, 26.0));
			TextBlock name = ArtistPage.Label(shown, 14.0);
			name.FontWeight = FontWeights.SemiBold;
			name.VerticalAlignment = VerticalAlignment.Center;
			_meChip.Children.Add(name);
		}
		if (mine != null)
		{
			_meChip.Children.Add(ProfileUi.Badges(mine));
		}
		else
		{
			_meChip.Children.Add(BadgePill(me.Badge));
		}
	}

	// ---------- feed ----------

	private void Render(CommunityFeed feed)
	{
		RenderMe(feed.Me);
		_body.Children.Clear();
		bool creator = feed.Me.Creator;

		// Avisos
		StackPanel news = Section("", "Avisos do criador");
		if (creator)
		{
			news.Children.Add(NewsComposer());
		}
		if (feed.News.Count == 0)
		{
			news.Children.Add(Empty(creator ? "Nenhum aviso ainda. Escreva o primeiro acima." : "Nenhum aviso ainda."));
		}
		foreach (CommunityNews item in feed.News)
		{
			news.Children.Add(NewsCard(item, creator));
		}
		_body.Children.Add(Card(news));

		// Enquetes
		if (creator || feed.Polls.Count > 0)
		{
			StackPanel polls = Section("", "Enquetes");
			if (creator)
			{
				polls.Children.Add(PollComposer());
			}
			foreach (CommunityPoll poll in feed.Polls)
			{
				polls.Children.Add(PollCard(poll, creator));
			}
			if (feed.Polls.Count == 0)
			{
				polls.Children.Add(Empty("Nenhuma enquete ainda."));
			}
			_body.Children.Add(Card(polls));
		}

		// Mural
		StackPanel board = Section("", "Mural de ideias e bugs");
		board.Children.Add(ArtistPage.Label("Conte uma ideia ou um problema. Vote (▲) no que você também quer: o mais votado sobe.", 13.0, "Brush.TextSecondary"));
		board.Children.Add(IdeaComposer());
		if (feed.Ideas.Count == 0)
		{
			board.Children.Add(Empty("Ninguém postou ainda. Que tal ser a primeira pessoa?"));
		}
		foreach (CommunityIdea idea in feed.Ideas)
		{
			board.Children.Add(IdeaCard(idea, creator));
		}
		_body.Children.Add(Card(board));
	}

	private UIElement NewsComposer()
	{
		StackPanel form = new StackPanel { Spacing = 8.0 };
		TextBox title = new TextBox { PlaceholderText = "Título do aviso", MaxLength = 100 };
		TextBox body = MultiLine("O que você quer contar para a galera?", 3000);
		CheckBox pin = new CheckBox { Content = "Fixar no topo (fica acima dos avisos mais novos)" };
		Button send = ArtistPage.Button("Publicar aviso", "Button.Accent");
		send.HorizontalAlignment = HorizontalAlignment.Right;
		send.Click += async (_, _) => await Act(() => _client.PostNewsAsync(title.Text, body.Text, pin.IsChecked == true), send);
		form.Children.Add(title);
		form.Children.Add(body);
		form.Children.Add(pin);
		form.Children.Add(send);
		return Expander("Escrever um aviso", form);
	}

	private UIElement NewsCard(CommunityNews item, bool creator)
	{
		StackPanel panel = new StackPanel { Spacing = 6.0 };
		if (item.Pinned)
		{
			StackPanel pinned = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6.0 };
			pinned.Children.Add(new FontIcon { Glyph = "", FontSize = 12.0, Foreground = (Brush)Application.Current.Resources["Brush.Rose"] });
			TextBlock label = ArtistPage.Label("FIXADO", 11.0, "Brush.Rose");
			label.FontWeight = FontWeights.SemiBold;
			label.CharacterSpacing = 80;
			pinned.Children.Add(label);
			panel.Children.Add(pinned);
		}
		TextBlock title = ArtistPage.Label(item.Title, 16.0);
		title.FontWeight = FontWeights.SemiBold;
		panel.Children.Add(title);
		panel.Children.Add(Selectable(item.Body, 14.0));
		StackPanel meta = Meta(item.Author, item.CreatedAt);
		if (creator)
		{
			meta.Children.Add(SmallButton(item.Pinned ? "Desafixar" : "Fixar", async b => await Act(() => _client.PinNewsAsync(item.Id, !item.Pinned), b)));
			meta.Children.Add(SmallButton("Apagar", async b =>
			{
				if (await Confirm("Apagar este aviso?"))
				{
					await Act(() => _client.DeleteNewsAsync(item.Id), b);
				}
			}));
		}
		panel.Children.Add(meta);
		return new Border
		{
			Padding = new Thickness(14.0, 12.0, 14.0, 12.0),
			CornerRadius = new CornerRadius(10.0),
			Background = new SolidColorBrush(Color.FromArgb(0x1E, 0xFB, 0x71, 0x85)),
			BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0xFB, 0x71, 0x85)),
			BorderThickness = new Thickness(3.0, 0.0, 0.0, 0.0),
			Child = panel
		};
	}

	private UIElement PollComposer()
	{
		StackPanel form = new StackPanel { Spacing = 8.0 };
		TextBox question = new TextBox { PlaceholderText = "Pergunta (ex.: qual o próximo recurso?)", MaxLength = 150 };
		TextBox options = MultiLine("Uma opção por linha (2 a 6)", 400);
		Button send = ArtistPage.Button("Criar enquete", "Button.Accent");
		send.HorizontalAlignment = HorizontalAlignment.Right;
		send.Click += async (_, _) => await Act(() => _client.CreatePollAsync(question.Text, options.Text.Split('\r', '\n').Select(o => o.Trim()).Where(o => o.Length > 0)), send);
		form.Children.Add(question);
		form.Children.Add(options);
		form.Children.Add(send);
		return Expander("Criar uma enquete", form);
	}

	private UIElement PollCard(CommunityPoll poll, bool creator)
	{
		StackPanel panel = new StackPanel { Spacing = 8.0 };
		TextBlock question = ArtistPage.Label(poll.Question, 15.0);
		question.FontWeight = FontWeights.SemiBold;
		panel.Children.Add(question);
		int max = Math.Max(1, poll.Counts.DefaultIfEmpty(0).Max());
		for (int i = 0; i < poll.Options.Length; i++)
		{
			int option = i;
			int count = i < poll.Counts.Length ? poll.Counts[i] : 0;
			bool mine = poll.MyVote == i;
			double share = poll.Total == 0 ? 0.0 : (double)count / poll.Total;
			Grid bar = new Grid { Height = 34.0, CornerRadius = new CornerRadius(8.0), Background = ArtistPage.Brush("Brush.Subtle") };
			Rectangle fill = new Rectangle
			{
				HorizontalAlignment = HorizontalAlignment.Left,
				Fill = new SolidColorBrush(mine ? Color.FromArgb(0x66, 0xFB, 0x71, 0x85) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
				RadiusX = 8.0,
				RadiusY = 8.0
			};
			bar.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * share;
			bar.Children.Add(fill);
			Grid labels = new Grid { Padding = new Thickness(12.0, 0.0, 12.0, 0.0) };
			labels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
			labels.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			TextBlock name = ArtistPage.Label((mine ? "✓ " : "") + poll.Options[i], 13.0);
			name.VerticalAlignment = VerticalAlignment.Center;
			name.TextWrapping = TextWrapping.NoWrap;
			name.TextTrimming = TextTrimming.CharacterEllipsis;
			TextBlock pct = ArtistPage.Label($"{Math.Round(share * 100)}% · {count}", 12.0, "Brush.TextSecondary");
			pct.VerticalAlignment = VerticalAlignment.Center;
			Grid.SetColumn(pct, 1);
			labels.Children.Add(name);
			labels.Children.Add(pct);
			bar.Children.Add(labels);
			if (poll.Closed)
			{
				panel.Children.Add(bar);
			}
			else
			{
				Button vote = new Button
				{
					Content = bar,
					Padding = new Thickness(0.0),
					Background = new SolidColorBrush(Colors.Transparent),
					BorderThickness = new Thickness(0.0),
					HorizontalAlignment = HorizontalAlignment.Stretch,
					HorizontalContentAlignment = HorizontalAlignment.Stretch
				};
				ToolTipService.SetToolTip(vote, mine ? "Seu voto" : "Votar nesta opção");
				AutomationProperties.SetName(vote, $"Votar em {poll.Options[i]}, {count} votos" + (mine ? ", seu voto" : ""));
				vote.Click += async (_, _) => await Act(() => _client.VotePollAsync(poll.Id, option), vote);
				panel.Children.Add(vote);
			}
		}
		StackPanel meta = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10.0 };
		meta.Children.Add(MetaText((poll.Total == 1 ? "1 voto" : $"{poll.Total} votos") + (poll.Closed ? " · encerrada" : poll.MyVote == null ? " · toque numa opção para votar" : " · dá para mudar o voto") + " · " + Ago(poll.CreatedAt)));
		if (creator)
		{
			meta.Children.Add(SmallButton(poll.Closed ? "Reabrir" : "Encerrar", b => Act(() => _client.ClosePollAsync(poll.Id, !poll.Closed), b)));
			meta.Children.Add(SmallButton("Apagar", async b =>
			{
				if (await Confirm("Apagar esta enquete e os votos?"))
				{
					await Act(() => _client.DeletePollAsync(poll.Id), b);
				}
			}));
		}
		panel.Children.Add(meta);
		return new Border
		{
			Padding = new Thickness(14.0, 12.0, 14.0, 12.0),
			CornerRadius = new CornerRadius(10.0),
			Background = ArtistPage.Brush("Brush.Subtle"),
			Child = panel
		};
	}

	private UIElement IdeaComposer()
	{
		StackPanel form = new StackPanel { Spacing = 8.0 };
		ComboBox kind = new ComboBox { ItemsSource = new[] { "Ideia", "Bug (algo deu errado)" }, SelectedIndex = 0, MinWidth = 220.0 };
		TextBox title = new TextBox { PlaceholderText = "Título curto (ex.: letras no estilo karaokê)", MaxLength = 100 };
		TextBox body = MultiLine("Conte mais: o que você quer, ou o que aconteceu e como repetir", 2000);
		Button send = ArtistPage.Button("Publicar", "Button.Accent");
		send.HorizontalAlignment = HorizontalAlignment.Right;
		send.Click += async (_, _) => await Act(() => _client.CreateIdeaAsync(kind.SelectedIndex == 1 ? "bug" : "ideia", title.Text, body.Text), send);
		form.Children.Add(kind);
		form.Children.Add(title);
		form.Children.Add(body);
		form.Children.Add(send);
		return Expander("Postar uma ideia ou bug", form);
	}

	private UIElement IdeaCard(CommunityIdea idea, bool creator)
	{
		Grid grid = new Grid { ColumnSpacing = 14.0 };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

		StackPanel voteContent = new StackPanel { Spacing = 0.0, HorizontalAlignment = HorizontalAlignment.Center };
		voteContent.Children.Add(new TextBlock { Text = "▲", FontSize = 13.0, HorizontalAlignment = HorizontalAlignment.Center, Foreground = idea.Voted ? new SolidColorBrush(Rose) : ArtistPage.Brush("Brush.TextSecondary") });
		voteContent.Children.Add(new TextBlock { Text = idea.Votes.ToString(), FontSize = 15.0, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
		Button vote = new Button
		{
			Content = voteContent,
			Width = 52.0,
			Padding = new Thickness(0.0, 6.0, 0.0, 6.0),
			VerticalAlignment = VerticalAlignment.Top,
			CornerRadius = new CornerRadius(10.0),
			Background = idea.Voted ? new SolidColorBrush(Color.FromArgb(0x2A, 0xFB, 0x71, 0x85)) : ArtistPage.Brush("Brush.Subtle"),
			BorderBrush = idea.Voted ? new SolidColorBrush(Color.FromArgb(0x80, 0xFB, 0x71, 0x85)) : ArtistPage.Brush("Brush.Border"),
			BorderThickness = new Thickness(1.0)
		};
		ToolTipService.SetToolTip(vote, idea.Voted ? "Tirar meu voto" : "Também quero isso");
		AutomationProperties.SetName(vote, (idea.Voted ? "Tirar voto de " : "Votar em ") + idea.Title + $", {idea.Votes} votos");
		vote.Click += async (_, _) => await Act(() => _client.VoteAsync(idea.Id), vote);
		grid.Children.Add(vote);

		StackPanel main = new StackPanel { Spacing = 6.0 };
		Grid.SetColumn(main, 1);
		grid.Children.Add(main);
		StackPanel tags = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6.0 };
		tags.Children.Add(idea.Kind == "bug"
			? Pill("BUG", Color.FromArgb(0x30, 0xEF, 0x44, 0x44), Color.FromArgb(255, 0xFC, 0xA5, 0xA5))
			: Pill("IDEIA", Color.FromArgb(0x26, 0x8B, 0x5C, 0xF6), Color.FromArgb(255, 0xC4, 0xB5, 0xFD)));
		tags.Children.Add(StatusPill(idea.Status));
		main.Children.Add(tags);
		TextBlock title = ArtistPage.Label(idea.Title, 15.0);
		title.FontWeight = FontWeights.SemiBold;
		main.Children.Add(title);
		if (!string.IsNullOrWhiteSpace(idea.Body))
		{
			main.Children.Add(Selectable(idea.Body, 13.0));
		}
		StackPanel meta = Meta(idea.Author, idea.CreatedAt);
		main.Children.Add(meta);

		StackPanel comments = new StackPanel { Spacing = 8.0, Visibility = Visibility.Collapsed, Margin = new Thickness(0.0, 4.0, 0.0, 0.0) };
		Button toggle = SmallButton(idea.Comments == 0 ? "Comentar" : idea.Comments == 1 ? "1 comentário" : $"{idea.Comments} comentários", async _ =>
		{
			if (comments.Visibility == Visibility.Visible)
			{
				comments.Visibility = Visibility.Collapsed;
				return;
			}
			comments.Visibility = Visibility.Visible;
			await LoadComments(idea, comments, creator);
		});
		meta.Children.Add(toggle);
		if (creator)
		{
			ComboBox status = new ComboBox
			{
				ItemsSource = CommunityClient.Statuses.Select(s => s.Label).ToList(),
				SelectedIndex = Math.Max(0, CommunityClient.Statuses.ToList().FindIndex(s => s.Id == idea.Status)),
				FontSize = 12.0,
				MinWidth = 140.0
			};
			ToolTipService.SetToolTip(status, "Status (só o criador muda)");
			status.SelectionChanged += async (_, _) =>
			{
				string chosen = CommunityClient.Statuses[status.SelectedIndex].Id;
				if (chosen != idea.Status)
				{
					await Act(() => _client.SetStatusAsync(idea.Id, chosen));
				}
			};
			meta.Children.Add(status);
		}
		if (idea.Mine || creator)
		{
			meta.Children.Add(SmallButton("Apagar", async b =>
			{
				if (await Confirm(idea.Mine ? "Apagar sua postagem e os comentários dela?" : "Apagar esta postagem de " + idea.Author.Nick + " e os comentários dela?"))
				{
					await Act(() => _client.DeleteIdeaAsync(idea.Id), b);
				}
			}));
		}
		main.Children.Add(comments);
		return new Border
		{
			Padding = new Thickness(12.0),
			CornerRadius = new CornerRadius(12.0),
			BorderBrush = ArtistPage.Brush("Brush.Border"),
			BorderThickness = new Thickness(1.0),
			Opacity = idea.Status is "feita" or "nao" ? 0.75 : 1.0,
			Child = grid
		};
	}

	private async Task LoadComments(CommunityIdea idea, StackPanel target, bool creator)
	{
		target.Children.Clear();
		target.Children.Add(MetaText("Carregando comentários…"));
		List<CommunityComment> list;
		try
		{
			list = await _client.CommentsAsync(idea.Id);
		}
		catch (CommunityException ex)
		{
			target.Children.Clear();
			target.Children.Add(ArtistPage.Label(ex.Message, 13.0, "Brush.Rose"));
			return;
		}
		target.Children.Clear();
		foreach (CommunityComment comment in list)
		{
			StackPanel item = new StackPanel { Spacing = 3.0 };
			item.Children.Add(Selectable(comment.Text, 13.0));
			StackPanel meta = Meta(comment.Author, comment.CreatedAt);
			if (comment.Mine || creator)
			{
				meta.Children.Add(SmallButton("Apagar", async b =>
				{
					b.IsEnabled = false;
					try
					{
						await _client.DeleteCommentAsync(idea.Id, comment.Id);
					}
					catch (CommunityException ex)
					{
						SetStatus(ex.Message, error: true);
					}
					await LoadComments(idea, target, creator);
				}));
			}
			item.Children.Add(meta);
			target.Children.Add(new Border
			{
				Padding = new Thickness(12.0, 8.0, 12.0, 8.0),
				CornerRadius = new CornerRadius(8.0),
				Background = ArtistPage.Brush("Brush.Subtle"),
				BorderBrush = comment.Author.Creator ? new SolidColorBrush(Color.FromArgb(0x66, 0xFB, 0x71, 0x85)) : null,
				BorderThickness = new Thickness(comment.Author.Creator ? 2.0 : 0.0, 0.0, 0.0, 0.0),
				Child = item
			});
		}
		Grid row = new Grid { ColumnSpacing = 8.0 };
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		TextBox box = new TextBox { PlaceholderText = "Escreva um comentário", MaxLength = 1000, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false };
		Button send = ArtistPage.Button("Enviar", "Button.Accent");
		send.VerticalAlignment = VerticalAlignment.Top;
		Grid.SetColumn(send, 1);
		row.Children.Add(box);
		row.Children.Add(send);
		async Task Send()
		{
			send.IsEnabled = false;
			try
			{
				await _client.CommentAsync(idea.Id, box.Text);
				idea.Comments++;
				await LoadComments(idea, target, creator);
			}
			catch (CommunityException ex)
			{
				SetStatus(ex.Message, error: true);
				send.IsEnabled = true;
			}
		}
		send.Click += async (_, _) => await Send();
		box.KeyDown += async (_, e) =>
		{
			if (e.Key == Windows.System.VirtualKey.Enter)
			{
				e.Handled = true;
				await Send();
			}
		};
		target.Children.Add(row);
	}

	// ---------- small pieces ----------

	private static Border Card(UIElement child)
	{
		return new Border { Style = (Style)Application.Current.Resources["Card.Border"], Child = child };
	}

	private static StackPanel Section(string glyph, string title)
	{
		StackPanel panel = new StackPanel { Spacing = 12.0 };
		panel.Children.Add(Heading(glyph, title));
		return panel;
	}

	private static UIElement Heading(string glyph, string title)
	{
		StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10.0 };
		row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 18.0, Foreground = ArtistPage.Brush("Brush.Rose") });
		row.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.Resources["Text.Heading"], VerticalAlignment = VerticalAlignment.Center });
		return row;
	}

	private static TextBlock Empty(string text)
	{
		return ArtistPage.Label(text, 13.0, "Brush.TextSecondary");
	}

	private static TextBlock Selectable(string text, double size)
	{
		TextBlock block = ArtistPage.Label(text, size);
		block.IsTextSelectionEnabled = true;
		return block;
	}

	private static TextBox MultiLine(string placeholder, int max)
	{
		return new TextBox { PlaceholderText = placeholder, MaxLength = max, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 80.0 };
	}

	private static UIElement Expander(string header, UIElement content)
	{
		return new Expander { Header = header, Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
	}

	private static Border Pill(string text, Color background, Color foreground)
	{
		// a fixed height and a radius of exactly half of it: a larger radius is drawn as an oval by WinUI
		return new Border
		{
			Height = 18.0,
			CornerRadius = new CornerRadius(9.0),
			Padding = new Thickness(9.0, 0.0, 9.0, 0.0),
			VerticalAlignment = VerticalAlignment.Center,
			Background = new SolidColorBrush(background),
			Child = new TextBlock { Text = text, FontSize = 10.0, FontWeight = FontWeights.SemiBold, CharacterSpacing = 80, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(foreground) }
		};
	}

	private static Border BadgePill(string badge)
	{
		return badge == "apoiador"
			? Pill("APOIADOR", Color.FromArgb(0x33, 0x8B, 0x5C, 0xF6), Color.FromArgb(255, 0xC4, 0xB5, 0xFD))
			: Pill("BETA", Color.FromArgb(0x2A, 0xFB, 0x71, 0x85), Color.FromArgb(255, 0xFD, 0xA4, 0xAF));
	}

	private static Border StatusPill(string status)
	{
		string label = CommunityClient.StatusLabel(status).ToUpperInvariant();
		return status switch
		{
			"analisando" => Pill(label, Color.FromArgb(0x2A, 0x38, 0xBD, 0xF8), Color.FromArgb(255, 0xBA, 0xE6, 0xFD)),
			"planejada" => Pill(label, Color.FromArgb(0x2A, 0xFA, 0xCC, 0x15), Color.FromArgb(255, 0xFD, 0xE6, 0x8A)),
			"feita" => Pill(label, Color.FromArgb(0x2A, 0x22, 0xC5, 0x5E), Color.FromArgb(255, 0x86, 0xEF, 0xAC)),
			"nao" => Pill(label, Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF), Color.FromArgb(255, 0x9C, 0xA3, 0xAF)),
			_ => Pill(label, Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF), Color.FromArgb(255, 0xD1, 0xD5, 0xDB))
		};
	}

	private static StackPanel Meta(CommunityAuthor author, long createdAt)
	{
		StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8.0 };
		// name, avatar and badges only from a profile whose signature checks out on this PC; otherwise the nickname alone
		ProfileCard? profile = author.Profile;
		row.Children.Add(ProfileUi.Avatar(profile, author.Nick, 22.0));
		TextBlock name = ArtistPage.Label(profile?.Name ?? author.Nick, 12.0, profile?.IsCreator == true ? "Brush.Rose" : "Brush.TextPrimary");
		ProfileUi.OfferFriend(name, profile);
		name.FontWeight = FontWeights.SemiBold;
		name.VerticalAlignment = VerticalAlignment.Center;
		row.Children.Add(name);
		row.Children.Add(ProfileUi.Badges(profile));
		row.Children.Add(MetaText(Ago(createdAt)));
		return row;
	}

	private static TextBlock MetaText(string text)
	{
		TextBlock block = ArtistPage.Label(text, 12.0, "Brush.TextSecondary");
		block.VerticalAlignment = VerticalAlignment.Center;
		return block;
	}

	private static Button SmallButton(string text, Func<Button, Task> onClick)
	{
		Button button = new Button
		{
			Content = text,
			FontSize = 12.0,
			Padding = new Thickness(8.0, 2.0, 8.0, 3.0),
			Background = new SolidColorBrush(Colors.Transparent),
			BorderThickness = new Thickness(0.0),
			Foreground = ArtistPage.Brush("Brush.TextSecondary"),
			VerticalAlignment = VerticalAlignment.Center
		};
		button.Click += async (_, _) => await onClick(button);
		return button;
	}

	private async Task<bool> Confirm(string question)
	{
		ContentDialog dialog = new ContentDialog
		{
			XamlRoot = XamlRoot,
			RequestedTheme = ElementTheme.Dark,
			Title = question,
			PrimaryButtonText = "Apagar",
			CloseButtonText = "Cancelar",
			DefaultButton = ContentDialogButton.Close
		};
		return await dialog.ShowAsync() == ContentDialogResult.Primary;
	}

	internal static string Ago(long unix)
	{
		TimeSpan age = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(unix);
		if (age.TotalMinutes < 1.0)
		{
			return "agora";
		}
		if (age.TotalHours < 1.0)
		{
			return $"há {(int)age.TotalMinutes} min";
		}
		if (age.TotalDays < 1.0)
		{
			return $"há {(int)age.TotalHours} h";
		}
		if (age.TotalDays < 30.0)
		{
			int days = (int)age.TotalDays;
			return days == 1 ? "ontem" : $"há {days} dias";
		}
		return DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime().ToString("dd/MM/yyyy");
	}
}
