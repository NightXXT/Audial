using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YtMusic.App.Platform;
using YtMusic.App.Platform.Audio;
using YtMusic.App.Platform.Mixer;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Localization;
using YtMusic.Core.Playback;

namespace YtMusic.App.Views;

/// <summary>
/// Settings, "Mesa de som e DJ": where the sound goes (a chosen device, WASAPI exclusive or ASIO, on a pair of outputs,
/// with or without effects), "Modo show" (the next track waits for Play, Fade e parar) and the DJ controller (MIDI,
/// learned button by button, with the Pré-escuta on separate headphones). Built in code, like the wheel buttons.
/// </summary>
public sealed partial class SettingsPage
{
	private TextBlock? _outputStatus;

	private TextBlock? _midiStatus;

	private TextBlock? _midiLast;

	private TextBlock? _cueStatus;

	private void InitMixer()
	{
		AppSettings settings = App.GetService<AppSettings>();
		NativeAudioPlayer? native = App.GetService<IPlayer>() as NativeAudioPlayer;
		DjController dj = App.GetService<DjController>();
		Style? glass = Application.Current.Resources.TryGetValue("Button.Glass", out object g) ? g as Style : null;
		Style? secondary = Application.Current.Resources.TryGetValue("Text.Secondary", out object t) ? t as Style : null;
		TextBlock Note(string text) => new TextBlock { Text = text, Style = secondary, FontSize = 13, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None };
		TextBlock Title(string text) => new TextBlock { Text = text, FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
		UIElement Line() => new Microsoft.UI.Xaml.Shapes.Rectangle { Height = 1, Fill = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Brush.Border"] };
		void Save()
		{
			ViewModel.Save();
			native?.ApplyOutputSettings();
		}

		MixerPanel.Children.Clear();

		// ---------- Saída do som ----------
		var output = new StackPanel { Spacing = 8 };
		output.Children.Add(Title(L.T("Saída do som")));
		(string Id, string Name)[] devices = AudioEngine.RenderDevices();
		var deviceBox = new ComboBox { Header = L.T("Aparelho"), MinWidth = 320 };
		deviceBox.Items.Add(L.T("Padrão do Windows (segue o que estiver escolhido lá)"));
		foreach (var d in devices)
		{
			deviceBox.Items.Add(d.Name);
		}
		int di = Array.FindIndex(devices, d => d.Id == settings.OutputDeviceId);
		deviceBox.SelectedIndex = di >= 0 ? di + 1 : 0;

		string[] modes = { "shared", "exclusive", "asio" };
		var modeBox = new ComboBox { Header = L.T("Modo"), MinWidth = 320 };
		modeBox.Items.Add(L.T("Normal (junto com o som do Windows)"));
		modeBox.Items.Add(L.T("Exclusivo (menos atraso, só o Audial no aparelho)"));
		modeBox.Items.Add(L.T("ASIO (placa de som ou mesa digital)"));
		modeBox.SelectedIndex = Math.Max(0, Array.IndexOf(modes, settings.OutputMode));

		string[] drivers = AudioEngine.AsioDrivers();
		var asioBox = new ComboBox { Header = L.T("Driver ASIO"), MinWidth = 320, PlaceholderText = drivers.Length == 0 ? L.T("Nenhum driver ASIO instalado") : L.T("Escolha o driver") };
		foreach (string d in drivers)
		{
			asioBox.Items.Add(d);
		}
		asioBox.SelectedIndex = settings.AsioDriver != null ? Array.IndexOf(drivers, settings.AsioDriver) : -1;
		var channelBox = new ComboBox { Header = L.T("Saídas"), MinWidth = 160 };
		for (int c = 0; c < 32; c += 2)
		{
			channelBox.Items.Add($"{c + 1}-{c + 2}");
		}
		channelBox.SelectedIndex = Math.Clamp(settings.AsioChannel / 2, 0, 15);
		var panelButton = new Button { Content = L.T("Painel do driver"), Style = glass, VerticalAlignment = VerticalAlignment.Bottom };
		var asioRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
		asioRow.Children.Add(asioBox);
		asioRow.Children.Add(channelBox);
		asioRow.Children.Add(panelButton);

		var clean = new ToggleSwitch { Header = L.T("Som direto para a mesa (sem efeitos)"), OnContent = L.T("Ativado"), OffContent = L.T("Desativado"), IsOn = settings.CleanOutput };
		_outputStatus = Note("");
		void ShowAsio()
		{
			bool asio = modeBox.SelectedIndex == 2;
			asioRow.Visibility = asio ? Visibility.Visible : Visibility.Collapsed;
			deviceBox.Visibility = asio ? Visibility.Collapsed : Visibility.Visible;
		}
		ShowAsio();
		deviceBox.SelectionChanged += delegate
		{
			settings.OutputDeviceId = deviceBox.SelectedIndex > 0 ? devices[deviceBox.SelectedIndex - 1].Id : null;
			Save();
		};
		modeBox.SelectionChanged += delegate
		{
			settings.OutputMode = modes[Math.Max(0, modeBox.SelectedIndex)];
			ShowAsio();
			Save();
		};
		asioBox.SelectionChanged += delegate
		{
			settings.AsioDriver = asioBox.SelectedItem as string;
			Save();
		};
		channelBox.SelectionChanged += delegate
		{
			settings.AsioChannel = Math.Max(0, channelBox.SelectedIndex) * 2;
			Save();
		};
		panelButton.Click += delegate
		{
			(App.GetService<IPlayer>() as NativeAudioPlayer)?.ShowAsioPanel();
		};
		clean.Toggled += delegate
		{
			settings.CleanOutput = clean.IsOn;
			Save();
		};
		output.Children.Add(deviceBox);
		output.Children.Add(modeBox);
		output.Children.Add(asioRow);
		output.Children.Add(clean);
		output.Children.Add(_outputStatus);
		output.Children.Add(Note(L.T("Para tocar numa mesa de som, numa placa de áudio ou num P.A.: escolha o aparelho por onde a mesa recebe o som (o cabo USB da mesa costuma aparecer com o nome dela). O modo exclusivo tira o Windows do caminho, com menos atraso. O ASIO é o jeito das placas e mesas digitais (X32, Focusrite, Behringer, Voicemeeter…): escolha o driver e o par de saídas que vai para os canais da mesa; o tamanho do buffer fica no painel do driver. Com \"Som direto para a mesa\", o Audial manda a música como ela é, sem equalizador, som espacial, correções nem limitador: o volume e o EQ ficam com o técnico, na mesa.")));
		MixerPanel.Children.Add(output);
		MixerPanel.Children.Add(Line());

		// ---------- Modo show ----------
		var show = new StackPanel { Spacing = 8 };
		show.Children.Add(Title(L.T("Modo show")));
		var showSwitch = new ToggleSwitch { Header = L.T("Uma música por vez (a próxima espera o Play)"), OnContent = L.T("Ativado"), OffContent = L.T("Desativado"), IsOn = settings.ShowMode };
		var fade = new Slider { Header = L.T("Duração do Fade e parar (segundos)"), Minimum = 1, Maximum = 10, StepFrequency = 0.5, Value = Math.Clamp(settings.ShowFadeSeconds, 1, 10), Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
		var fadeNow = new Button { Content = L.T("Fade e parar agora"), Style = glass };
		showSwitch.Toggled += delegate
		{
			settings.ShowMode = showSwitch.IsOn;
			Save();
		};
		fade.ValueChanged += delegate
		{
			settings.ShowFadeSeconds = fade.Value;
			ViewModel.Save();
		};
		fadeNow.Click += async delegate
		{
			if (App.GetService<IPlayer>() is NativeAudioPlayer p)
			{
				await p.FadeOutAndPauseAsync();
			}
		};
		show.Children.Add(showSwitch);
		show.Children.Add(fade);
		show.Children.Add(fadeNow);
		show.Children.Add(Note(L.T("Para show, culto, festa e teatro: o Automix fica desligado, e quando uma música acaba a próxima da fila já fica carregada e parada no começo. É só apertar Play (ou o botão da controladora) que ela entra na hora, sem esperar o YouTube. \"Fade e parar\" abaixa a música aos poucos e pausa; o próximo Play volta no volume normal.")));
		MixerPanel.Children.Add(show);
		MixerPanel.Children.Add(Line());

		// ---------- Controladora de DJ ----------
		var midi = new StackPanel { Spacing = 8 };
		midi.Children.Add(Title(L.T("Controladora de DJ (MIDI)")));
		var midiSwitch = new ToggleSwitch { Header = L.T("Usar a controladora"), OnContent = L.T("Ativado"), OffContent = L.T("Desativado"), IsOn = settings.MidiEnabled };
		string[] midiDevices = DjController.Devices();
		var midiBox = new ComboBox { Header = L.T("Controladora"), MinWidth = 320, PlaceholderText = midiDevices.Length == 0 ? L.T("Nenhuma ligada agora") : L.T("A primeira que achar") };
		foreach (string m in midiDevices)
		{
			midiBox.Items.Add(m);
		}
		midiBox.SelectedIndex = settings.MidiDevice != null ? Array.IndexOf(midiDevices, settings.MidiDevice) : -1;
		_midiStatus = Note(dj.Status);
		_midiLast = Note("");
		midiSwitch.Toggled += delegate
		{
			settings.MidiEnabled = midiSwitch.IsOn;
			ViewModel.Save();
			dj.ApplySettings();
		};
		midiBox.SelectionChanged += delegate
		{
			settings.MidiDevice = midiBox.SelectedItem as string;
			ViewModel.Save();
			dj.ApplySettings();
		};
		midi.Children.Add(midiSwitch);
		midi.Children.Add(midiBox);
		midi.Children.Add(_midiStatus);
		var map = new StackPanel { Spacing = 6 };
		BuildMidiRows(map, settings, dj, glass);
		midi.Children.Add(map);
		midi.Children.Add(_midiLast);

		// Pré-escuta
		var cueBox = new ComboBox { Header = L.T("Fone da pré-escuta"), MinWidth = 320, PlaceholderText = L.T("Escolha o fone (outro aparelho, não o da mesa)") };
		foreach (var d in devices)
		{
			cueBox.Items.Add(d.Name);
		}
		cueBox.SelectedIndex = Array.FindIndex(devices, d => d.Id == settings.CueDeviceId);
		var cueVolume = new Slider { Header = L.T("Volume do fone"), Minimum = 0, Maximum = 100, Value = Math.Round(settings.CueVolume * 100), Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
		var cueButton = new Button { Content = L.T("Ouvir a próxima no fone"), Style = glass };
		_cueStatus = Note("");
		cueBox.SelectionChanged += delegate
		{
			settings.CueDeviceId = cueBox.SelectedIndex >= 0 ? devices[cueBox.SelectedIndex].Id : null;
			Save();
		};
		cueVolume.ValueChanged += delegate
		{
			settings.CueVolume = cueVolume.Value / 100;
			Save();
		};
		cueButton.Click += async delegate
		{
			if (App.GetService<IPlayer>() is NativeAudioPlayer p)
			{
				_cueStatus.Text = await p.ToggleCueAsync();
			}
		};
		midi.Children.Add(cueBox);
		midi.Children.Add(cueVolume);
		midi.Children.Add(cueButton);
		midi.Children.Add(_cueStatus);
		midi.Children.Add(Note(L.T("Ligue a controladora no USB e aperte \"Aprender\" em cada ação: depois é só mexer no botão, fader ou knob que você quer usar. Os knobs de grave, médio e agudo funcionam como num mixer de DJ: no meio fica normal, todo para a esquerda corta aquela faixa, e voltam ao normal quando o Audial abre. A pré-escuta toca a próxima da fila num fone separado (do meio da música, onde costuma estar o refrão) para você conferir antes de soltar, sem o público ouvir. Se a controladora já estiver aberta em outro programa de DJ, feche ele antes: no Windows, só um programa por vez lê a controladora.")));
		MixerPanel.Children.Add(midi);

		void Refresh()
		{
			if (App.GetService<IPlayer>() is NativeAudioPlayer p)
			{
				var (device, problem) = p.OutputStatus;
				_outputStatus!.Text = (device != null ? L.F("Tocando em: {0}", device) : L.T("O som abre quando uma música tocar.")) + (problem != null ? "\n" + problem : "");
				var cue = p.CueStatus;
				if (cue.Track != null)
				{
					_cueStatus!.Text = L.F("Pré-escuta: {0}", cue.Track.Title) + (cue.Device != null ? " · " + cue.Device : "") + (cue.Problem != null ? "\n" + cue.Problem : "");
				}
			}
			_midiStatus!.Text = dj.Status;
			_midiLast!.Text = dj.LastMessage != null ? L.F("Último sinal da controladora: {0}", dj.LastMessage) : "";
		}
		EventHandler<string?> onDj = (_, message) => DispatcherQueue.TryEnqueue(delegate
		{
			Refresh();
			if (message != null)
			{
				_cueStatus!.Text = message;
			}
		});
		EventHandler onOutput = (_, _) => DispatcherQueue.TryEnqueue(Refresh);
		dj.Changed += onDj;
		if (native != null)
		{
			native.OutputChanged += onOutput;
		}
		var timer = DispatcherQueue.CreateTimer();
		timer.Interval = TimeSpan.FromSeconds(1);
		timer.Tick += delegate
		{
			Refresh();
		};
		timer.Start();
		Unloaded += delegate
		{
			dj.Changed -= onDj;
			if (native != null)
			{
				native.OutputChanged -= onOutput;
			}
			timer.Stop();
			dj.CancelLearn();
		};
		Refresh();
	}

	/// <summary>--shots: the "Mesa de som e DJ" card (its top, or its DJ part).</summary>
	internal void ShowMixerForShot(bool dj)
	{
		FrameworkElement target = dj && _midiStatus != null ? _midiStatus : MixerCard;
		target.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = dj ? 0.15 : 0.02, AnimationDesired = false });
	}

	private void BuildMidiRows(StackPanel panel, AppSettings settings, DjController dj, Style? glass)
	{
		var rows = new List<(DjController.Command Command, TextBlock Value, Button Learn)>();
		void Refresh()
		{
			foreach (var r in rows)
			{
				r.Value.Text = DjController.Describe(DjController.Get(settings, r.Command));
				r.Learn.Content = L.T("Aprender");
			}
		}
		foreach (DjController.Command command in Enum.GetValues<DjController.Command>())
		{
			var grid = new Grid { ColumnSpacing = 10 };
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			var name = new TextBlock { Text = DjController.Label(command), VerticalAlignment = VerticalAlignment.Center };
			var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis };
			var learn = new Button { Content = L.T("Aprender"), Style = glass };
			var clear = new Button { Content = L.T("Limpar"), Style = glass };
			Grid.SetColumn(value, 1);
			Grid.SetColumn(learn, 2);
			Grid.SetColumn(clear, 3);
			grid.Children.Add(name);
			grid.Children.Add(value);
			grid.Children.Add(learn);
			grid.Children.Add(clear);
			rows.Add((command, value, learn));
			DjController.Command c = command;
			learn.Click += delegate
			{
				if ((learn.Content as string) == L.T("Cancelar"))
				{
					dj.CancelLearn();
					Refresh();
					return;
				}
				Refresh();
				learn.Content = L.T("Cancelar");
				value.Text = DjController.IsContinuous(c) ? L.T("Mexa no fader ou knob…") : L.T("Aperte o botão…");
				dj.Learn(DjController.IsContinuous(c), binding =>
				{
					foreach (var r in rows) // one control, one action
					{
						if (r.Command != c && DjController.Get(settings, r.Command) == binding)
						{
							DjController.Set(settings, r.Command, null);
						}
					}
					DjController.Set(settings, c, binding);
					ViewModel.Save();
					Refresh();
				});
			};
			clear.Click += delegate
			{
				dj.CancelLearn();
				DjController.Set(settings, c, null);
				ViewModel.Save();
				Refresh();
			};
			panel.Children.Add(grid);
		}
		Refresh();
	}
}
