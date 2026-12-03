using YtMusic.Mobile.Controls;

namespace YtMusic.Mobile.Views;

/// <summary>Boas-vindas do Stitch (primeira abertura): emblema com brilho no meio e, embaixo, texto e "Começar a ouvir".</summary>
public sealed class WelcomeView : UserControl
{
	public WelcomeView()
	{
		var root = new Grid { Background = Ui.Brush("CanvasBrush"), Padding = new Thickness(24, 0, 24, 24) };
		root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

		var emblem = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		emblem.Children.Add(new Border { Width = 340, Height = 340, Background = Ui.Glow(), IsHitTestVisible = false });
		var mark = new StackPanel { Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		var badge = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
		badge.GradientStops.Add(new GradientStop { Color = (Windows.UI.Color)Application.Current.Resources["Accent"], Offset = 0 });
		badge.GradientStops.Add(new GradientStop { Color = (Windows.UI.Color)Application.Current.Resources["Violet"], Offset = 1 });
		mark.Children.Add(new Border
		{
			Width = 112,
			Height = 112,
			CornerRadius = new CornerRadius(32),
			Background = badge,
			HorizontalAlignment = HorizontalAlignment.Center,
			Child = Ui.Icon(Ui.Headphones, 52, "WhiteBrush"),
		});
		TextBlock name = Ui.Text("Audial", "HeadlineMd");
		name.HorizontalAlignment = HorizontalAlignment.Center;
		mark.Children.Add(name);
		emblem.Children.Add(mark);
		root.Children.Add(emblem);

		var bottom = new StackPanel { Spacing = 24 };
		var copy = new StackPanel { Spacing = 12 };
		TextBlock title = Ui.Text("Sua música, no bolso", "Headline");
		title.FontSize = 34;
		title.TextWrapping = TextWrapping.Wrap;
		copy.Children.Add(title);
		copy.Children.Add(Ui.Text("Busque qualquer música, álbum ou artista e já sai tocando. Grátis, sem conta, sem anúncio.", "Body"));
		bottom.Children.Add(copy);
		bottom.Children.Add(Ui.WidePrimary("Começar a ouvir", () =>
		{
			MainPage.MarkWelcomeSeen();
			MainPage.Current.CloseFull();
			MainPage.Current.SelectTab(1);
		}, Ui.Forward));
		TextBlock note = Ui.Text("Não é afiliado ao YouTube nem ao Google", "LabelSm", "TextMutedBrush");
		note.HorizontalAlignment = HorizontalAlignment.Center;
		bottom.Children.Add(note);
		Grid.SetRow(bottom, 1);
		root.Children.Add(bottom);
		Content = root;
	}
}
