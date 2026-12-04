using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Shapes;
using YtMusic.Mobile.Platform;

namespace YtMusic.Mobile.Controls;

/// <summary>
/// Barra de progresso ondulada do Material 3 Expressive (a do player do Android 16/17): a parte tocada é uma onda
/// que anda enquanto a música toca e fica reta na pausa; depois de um respiro vem o trilho reto e, no meio, a marca vertical.
/// </summary>
public sealed class WaveBar : Grid
{
	private const double Stroke = 4;

	private const double Wavelength = 36;

	private const double Gap = 6;

	private readonly Polyline _wave = new()
	{
		StrokeThickness = Stroke,
		StrokeStartLineCap = PenLineCap.Round,
		StrokeEndLineCap = PenLineCap.Round,
		StrokeLineJoin = PenLineJoin.Round,
		VerticalAlignment = VerticalAlignment.Top,
		HorizontalAlignment = HorizontalAlignment.Left,
	};

	private readonly Border _rest = new() { Height = Stroke, CornerRadius = new CornerRadius(Stroke / 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };

	private readonly Border _thumb = new() { Width = 4, Height = 24, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };

	private readonly DispatcherQueueTimer _timer;

	private double _fraction;

	private double _phase;

	private double _amplitude;

	private bool _playing;

	public WaveBar()
	{
		Height = 32;
		Background = Ui.Brush("TransparentBrush");
		_wave.Stroke = Ui.Brush("AccentBrush");
		_rest.Background = Ui.Brush("SelectedBrush");
		_thumb.Background = Ui.Brush("AccentBrush");
		Children.Add(_rest);
		Children.Add(_wave);
		Children.Add(_thumb);
		SizeChanged += (_, _) => Draw();
		_timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
		_timer.Interval = TimeSpan.FromMilliseconds(33);
		_timer.Tick += (_, _) => Tick();
		// só anda com o app na tela (tela apagada ou app no fundo: nada para redesenhar)
		Loaded += (_, _) =>
		{
			Power.VisibleChanged += OnVisibleChanged;
			OnVisibleChanged(Power.Visible);
		};
		Unloaded += (_, _) =>
		{
			Power.VisibleChanged -= OnVisibleChanged;
			_timer.Stop();
		};
	}

	/// <summary>Quanto já tocou (0 a 1).</summary>
	public double Fraction
	{
		get => _fraction;
		set
		{
			_fraction = Math.Clamp(value, 0, 1);
			Draw();
		}
	}

	/// <summary>Tocando: a onda anda e cresce; pausado: ela se acalma até ficar reta.</summary>
	public bool Playing
	{
		get => _playing;
		set
		{
			_playing = value;
			if (Power.ReduceMotion)
			{
				// "remover animações": a onda aparece parada (sem andar nem crescer)
				_amplitude = value ? 3.5 : 0;
				Draw();
			}
		}
	}

	private void OnVisibleChanged(bool visible)
	{
		if (visible && !Power.ReduceMotion)
		{
			_timer.Start();
		}
		else
		{
			_timer.Stop();
		}
	}

	private void Tick()
	{
		double target = _playing ? 3.5 : 0;
		bool moving = Math.Abs(_amplitude - target) > 0.05;
		if (!moving && !_playing)
		{
			return;
		}
		_amplitude += (target - _amplitude) * 0.15;
		if (_playing)
		{
			_phase = (_phase + 2.2) % Wavelength;
		}
		Draw();
	}

	private void Draw()
	{
		double width = ActualWidth;
		double height = ActualHeight > 0 ? ActualHeight : Height;
		if (width <= 0)
		{
			return;
		}
		double x = width * _fraction;
		double mid = height / 2;
		_thumb.Margin = new Thickness(Math.Clamp(x - 2, 0, width - 4), 0, 0, 0);

		double waveEnd = Math.Max(0, x - Gap);
		var points = new PointCollection();
		if (waveEnd > Stroke / 2)
		{
			for (double px = Stroke / 2; px < waveEnd; px += 3)
			{
				points.Add(new Windows.Foundation.Point(px, mid + _amplitude * Math.Sin((px + _phase) / Wavelength * Math.PI * 2)));
			}
			points.Add(new Windows.Foundation.Point(waveEnd, mid + _amplitude * Math.Sin((waveEnd + _phase) / Wavelength * Math.PI * 2)));
		}
		_wave.Points = points;
		_wave.Width = width;
		_wave.Height = height;

		double restStart = Math.Min(width, x + Gap);
		_rest.Margin = new Thickness(restStart, 0, 0, 0);
		_rest.Width = Math.Max(0, width - restStart);
	}
}
