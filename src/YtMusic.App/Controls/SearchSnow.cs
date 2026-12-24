using System;
using System.ComponentModel;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Windows.UI.ViewManagement;
using YtMusic.Presentation.ViewModels;

namespace YtMusic.App.Controls;

/// <summary>
/// Snow inside a search box: flakes falling and a small bank at the bottom. It takes two of these in the TextBox's
/// cell: the flakes before it (behind the text) and, with <see cref="Bank"/>, the bank after it, so the accent line
/// of the focused box stays behind the snow. The compositor moves the flakes (nothing runs on the UI thread), all of them from one clock, which stops
/// while the Audial window isn't the active one: no graphics card work during a game. "Reduzir animações" leaves
/// the flakes still; "Neve na busca" turns it off.
/// </summary>
public sealed partial class SearchSnow : Grid
{
	private const int FlakeCount = 26;

	private const float LoopSeconds = 3600f;

	private static bool _windowActive = true;

	private static event Action? WindowActiveChanged;

	private static readonly Color SnowColor = Color.FromArgb(255, 243, 246, 255);

	private readonly SettingsViewModel _settings = App.GetService<SettingsViewModel>();

	private readonly Border _sky = new Border();

	private readonly Polygon _bank = new Polygon { Fill = new SolidColorBrush(Color.FromArgb(255, 220, 225, 238)) };

	private CompositionPropertySet? _clock;

	private ShapeVisual? _flakes;

	private AnimationController? _controller;

	/// <summary>The search box's corner radius, so nothing shows outside it.</summary>
	public double Radius { get; set; } = 17;

	/// <summary>True: only the bank (goes over the TextBox). False: only the flakes.</summary>
	public bool Bank { get; set; }

	public SearchSnow()
	{
		IsHitTestVisible = false;
		Children.Add(_sky);
		Children.Add(_bank);
		Loaded += delegate
		{
			_settings.PropertyChanged += OnSettingChanged;
			WindowActiveChanged += UpdateClock;
			Build();
		};
		Unloaded += delegate
		{
			_settings.PropertyChanged -= OnSettingChanged;
			WindowActiveChanged -= UpdateClock;
			Clear();
		};
		SizeChanged += delegate
		{
			if (IsLoaded)
			{
				Build();
			}
		};
	}

	/// <summary>The window became active or went to the background.</summary>
	public static void SetWindowActive(bool active)
	{
		if (_windowActive != active)
		{
			_windowActive = active;
			WindowActiveChanged?.Invoke();
		}
	}

	private void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is "SearchSnow" or "ReduceMotion")
		{
			Build();
		}
	}

	private void UpdateClock()
	{
		if (_windowActive)
		{
			_controller?.Resume();
		}
		else
		{
			_controller?.Pause();
		}
	}

	private void Clear()
	{
		ElementCompositionPreview.SetElementChildVisual(_sky, null);
		_controller = null;
		_flakes?.Dispose();
		_flakes = null;
		_clock?.Dispose();
		_clock = null;
		_bank.Points.Clear();
	}

	private void Build()
	{
		Clear();
		float width = (float)ActualWidth;
		float height = (float)ActualHeight;
		if (!_settings.SearchSnow || width < 1f || height < 1f)
		{
			return;
		}
		Visual self = ElementCompositionPreview.GetElementVisual(this);
		Compositor compositor = self.Compositor;
		Vector2 corner = new Vector2((float)Radius);
		self.Clip = compositor.CreateRectangleClip(0f, 0f, width, height, corner, corner, corner, corner);

		if (Bank)
		{
			BuildBank(width, height);
			return;
		}
		_clock = compositor.CreatePropertySet();
		_clock.InsertScalar("T", 0f);
		_flakes = compositor.CreateShapeVisual();
		_flakes.Size = new Vector2(width, height);
		Random random = new Random(24);
		for (int i = 0; i < FlakeCount; i++)
		{
			// 0 = far (small, slow, faint), 1 = near
			float near = random.NextSingle();
			float radius = 0.7f + near * 1.2f;
			CompositionEllipseGeometry dot = compositor.CreateEllipseGeometry();
			dot.Radius = new Vector2(radius);
			CompositionSpriteShape flake = compositor.CreateSpriteShape(dot);
			flake.FillBrush = compositor.CreateColorBrush(Color.FromArgb((byte)(255f * (0.30f + near * 0.50f)), SnowColor.R, SnowColor.G, SnowColor.B));
			ExpressionAnimation fall = compositor.CreateExpressionAnimation(
				"Vector2(x + sway * Sin(clock.T * swaySpeed + phase), Mod(start + clock.T * speed, travel) - radius)");
			fall.SetReferenceParameter("clock", _clock);
			fall.SetScalarParameter("x", random.NextSingle() * width);
			fall.SetScalarParameter("sway", 2f + random.NextSingle() * 4f);
			fall.SetScalarParameter("swaySpeed", 0.5f + random.NextSingle() * 0.8f);
			fall.SetScalarParameter("phase", random.NextSingle() * MathF.Tau);
			fall.SetScalarParameter("travel", height + 2f * radius);
			fall.SetScalarParameter("start", random.NextSingle() * (height + 2f * radius));
			fall.SetScalarParameter("speed", 5f + near * 8f);
			fall.SetScalarParameter("radius", radius);
			flake.StartAnimation("Offset", fall);
			_flakes.Shapes.Add(flake);
		}
		ElementCompositionPreview.SetElementChildVisual(_sky, _flakes);

		if (!_settings.ReduceMotion && new UISettings().AnimationsEnabled)
		{
			ScalarKeyFrameAnimation time = compositor.CreateScalarKeyFrameAnimation();
			time.InsertKeyFrame(0f, 0f);
			time.InsertKeyFrame(1f, LoopSeconds, compositor.CreateLinearEasingFunction());
			time.Duration = TimeSpan.FromSeconds(LoopSeconds);
			time.IterationBehavior = AnimationIterationBehavior.Forever;
			_clock.StartAnimation("T", time);
			_controller = _clock.TryGetAnimationController("T");
			UpdateClock();
		}
	}

	private void BuildBank(float width, float height)
	{
		_bank.Points.Add(new Windows.Foundation.Point(0, height));
		for (float x = 0f; x <= width + 4f; x += 4f)
		{
			double top = 4.4 + 1.2 * Math.Sin(x / 23.0) + 0.8 * Math.Sin(x / 9.5 + 1.3);
			_bank.Points.Add(new Windows.Foundation.Point(x, height - top));
		}
		_bank.Points.Add(new Windows.Foundation.Point(width + 4f, height));
	}
}
