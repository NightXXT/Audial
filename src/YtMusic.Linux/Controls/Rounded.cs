using System.Runtime.CompilerServices;

namespace YtMusic.Linux;

/// <summary>
/// Pílula de verdade no Uno. No WinUI um CornerRadius="999" vira pílula (o raio é limitado pela metade da altura),
/// mas o Uno limita a largura e a altura separadamente e o botão largo vira uma ELIPSE (os chips ovais vistos no
/// CachyOS). Com Rounded.Pill="True", quem tem raio 999 passa a ter raio = metade do lado menor, a cada novo
/// tamanho. Quem já tem um raio próprio (ex.: cartões com 24) não muda.
/// </summary>
public static class Rounded
{
	public static readonly DependencyProperty PillProperty =
		DependencyProperty.RegisterAttached("Pill", typeof(bool), typeof(Rounded), new PropertyMetadata(false, OnPillChanged));

	public static bool GetPill(DependencyObject element) => (bool)element.GetValue(PillProperty);

	public static void SetPill(DependencyObject element, bool value) => element.SetValue(PillProperty, value);

	/// <summary>Elementos que começaram com raio 999 e agora têm o raio calculado aqui.</summary>
	private static readonly ConditionalWeakTable<FrameworkElement, object> Managed = new();

	private static void OnPillChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		if (d is FrameworkElement element)
		{
			element.SizeChanged -= OnSizeChanged;
			if ((bool)e.NewValue)
			{
				element.SizeChanged += OnSizeChanged;
			}
		}
	}

	private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
	{
		var element = (FrameworkElement)sender;
		if (!Managed.TryGetValue(element, out _))
		{
			if (Radius(element) is not CornerRadius current || current.TopLeft < 500)
			{
				return;
			}
			Managed.Add(element, new object());
		}
		double r = Math.Min(e.NewSize.Width, e.NewSize.Height) / 2;
		if (r > 0)
		{
			SetRadius(element, new CornerRadius(r));
		}
	}

	private static CornerRadius? Radius(FrameworkElement element) => element switch
	{
		Border b => b.CornerRadius,
		Control c => c.CornerRadius,
		Grid g => g.CornerRadius,
		StackPanel s => s.CornerRadius,
		_ => null,
	};

	private static void SetRadius(FrameworkElement element, CornerRadius radius)
	{
		switch (element)
		{
			case Border b:
				b.CornerRadius = radius;
				break;
			case Control c:
				c.CornerRadius = radius;
				break;
			case Grid g:
				g.CornerRadius = radius;
				break;
			case StackPanel s:
				s.CornerRadius = radius;
				break;
		}
	}

	/// <summary>Atalho para o código: borda em pílula.</summary>
	public static T Pill<T>(T element) where T : FrameworkElement
	{
		SetPill(element, true);
		return element;
	}
}
