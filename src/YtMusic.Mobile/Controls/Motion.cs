using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;

namespace YtMusic.Mobile.Controls;

/// <summary>
/// Movimento do Material 3 Expressive: entradas com desaceleração forte, molas (um pouco além e volta) nos toques
/// e trocas de forma. Tudo com Storyboard nos transforms (roda no Skia do Uno sem custo de layout).
/// </summary>
public static class Motion
{
	/// <summary>Desaceleração "enfática" (entra rápido e assenta devagar).</summary>
	public static EasingFunctionBase Emphasized => new ExponentialEase { Exponent = 6, EasingMode = EasingMode.EaseOut };

	/// <summary>Mola: passa um pouco do ponto e volta.</summary>
	public static EasingFunctionBase Spring(double amount = 0.45) => new BackEase { Amplitude = amount, EasingMode = EasingMode.EaseOut };

	public static EasingFunctionBase Accelerate => new CubicEase { EasingMode = EasingMode.EaseIn };

	public static CompositeTransform Transform(UIElement element)
	{
		if (element.RenderTransform is CompositeTransform existing)
		{
			return existing;
		}
		var transform = new CompositeTransform();
		element.RenderTransform = transform;
		element.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
		return transform;
	}

	private static DoubleAnimation Animation(DependencyObject target, string property, double? from, double to, int ms, EasingFunctionBase? ease, int delay)
	{
		var animation = new DoubleAnimation
		{
			To = to,
			Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
			EasingFunction = ease,
			BeginTime = TimeSpan.FromMilliseconds(delay),
		};
		if (from is double start)
		{
			animation.From = start;
		}
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, property);
		return animation;
	}

	/// <summary>Roda várias animações juntas: (alvo, propriedade, de, para).</summary>
	public static Storyboard Play(int ms, EasingFunctionBase? ease, Action? done, int delay, params (DependencyObject Target, string Property, double? From, double To)[] parts)
	{
		if (YtMusic.Mobile.Platform.Power.ReduceMotion)
		{
			// "remover animações" do Android: tudo vai direto para o fim
			ms = 0;
			delay = 0;
		}
		var board = new Storyboard();
		foreach ((DependencyObject target, string property, double? from, double to) in parts)
		{
			board.Children.Add(Animation(target, property, from, to, ms, ease, delay));
		}
		if (done != null)
		{
			board.Completed += (_, _) => done();
		}
		board.Begin();
		return board;
	}

	/// <summary>Tela empilhada: entra da direita com fade.</summary>
	public static void EnterFromRight(UIElement element, double distance = 64)
	{
		CompositeTransform t = Transform(element);
		Play(400, Emphasized, null, 0, (t, "TranslateX", distance, 0), (element, "Opacity", 0, 1));
	}

	public static void ExitToRight(UIElement element, Action done, double distance = 64)
	{
		CompositeTransform t = Transform(element);
		Play(200, Accelerate, done, 0, (t, "TranslateX", null, distance), (element, "Opacity", null, 0));
	}

	/// <summary>Tela cheia: sobe de baixo.</summary>
	public static void EnterFromBottom(UIElement element, double distance)
	{
		CompositeTransform t = Transform(element);
		Play(500, Emphasized, null, 0, (t, "TranslateY", distance, 0), (element, "Opacity", 0.4, 1));
	}

	public static void ExitToBottom(UIElement element, double distance, Action done)
	{
		CompositeTransform t = Transform(element);
		Play(250, Accelerate, done, 0, (t, "TranslateY", null, distance), (element, "Opacity", null, 0.4));
	}

	public static void FadeIn(UIElement element, int ms = 250, int delay = 0) => Play(ms, Emphasized, null, delay, (element, "Opacity", 0, 1));

	public static void FadeOut(UIElement element, Action done, int ms = 180) => Play(ms, Accelerate, done, 0, (element, "Opacity", null, 0));

	/// <summary>Troca de aba (fade-through): aparece crescendo de leve.</summary>
	public static void FadeThrough(UIElement element)
	{
		CompositeTransform t = Transform(element);
		Play(320, Emphasized, null, 0, (element, "Opacity", 0, 1), (t, "ScaleX", 0.96, 1), (t, "ScaleY", 0.96, 1));
	}

	/// <summary>Itens de uma lista entrando em cascata (sobem e aparecem um depois do outro).</summary>
	public static void Stagger(Panel panel, int max = 14)
	{
		int i = 0;
		foreach (UIElement child in panel.Children)
		{
			if (i >= max)
			{
				break;
			}
			CompositeTransform t = Transform(child);
			Play(420, Emphasized, null, i * 35, (child, "Opacity", 0, 1), (t, "TranslateY", 24, 0));
			child.Opacity = 0;
			i++;
		}
	}

	/// <summary>Escala com mola (capa que encolhe na pausa, coração que pulsa…).</summary>
	public static void ScaleTo(UIElement element, double to, int ms = 450, double spring = 0.45)
	{
		CompositeTransform t = Transform(element);
		Play(ms, Spring(spring), null, 0, (t, "ScaleX", null, to), (t, "ScaleY", null, to));
	}

	/// <summary>Pulso: cresce e volta com mola.</summary>
	public static void Pop(UIElement element, double peak = 1.3)
	{
		CompositeTransform t = Transform(element);
		Play(120, Accelerate, () => ScaleTo(element, 1, 380, 0.8), 0, (t, "ScaleX", 1, peak), (t, "ScaleY", 1, peak));
	}

	/// <summary>Botão que afunda ao tocar e volta com mola ao soltar.</summary>
	public static void Press(UIElement element, double depth = 0.92)
	{
		element.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) =>
		{
			CompositeTransform t = Transform(element);
			Play(100, Emphasized, null, 0, (t, "ScaleX", null, depth), (t, "ScaleY", null, depth));
		}), true);
		var release = new PointerEventHandler((_, _) => ScaleTo(element, 1, 400, 0.6));
		element.AddHandler(UIElement.PointerReleasedEvent, release, true);
		element.AddHandler(UIElement.PointerCanceledEvent, release, true);
		element.AddHandler(UIElement.PointerExitedEvent, release, true);
		element.AddHandler(UIElement.PointerCaptureLostEvent, release, true);
	}

	/// <summary>Anima um valor qualquer (ex.: raio dos cantos ao trocar de forma), quadro a quadro.</summary>
	public static void Tween(double from, double to, int ms, Action<double> apply, bool spring = true)
	{
		if (YtMusic.Mobile.Platform.Power.ReduceMotion)
		{
			apply(to);
			return;
		}
		DispatcherQueueTimer timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
		timer.Interval = TimeSpan.FromMilliseconds(16);
		var started = DateTime.UtcNow;
		EasingFunctionBase ease = spring ? Spring(0.6) : Emphasized;
		timer.Tick += (_, _) =>
		{
			double p = Math.Min(1, (DateTime.UtcNow - started).TotalMilliseconds / ms);
			apply(from + (to - from) * ease.Ease(p));
			if (p >= 1)
			{
				timer.Stop();
			}
		};
		timer.Start();
	}
}
