using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using YtMusic.App.Platform.Games;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;

/// <summary>Settings, "Jogos" card: Rádio Audial for ETS2/ATS and Modo Cabine (telemetry plugin).</summary>
public sealed partial class SettingsPage
{
	private void InitGames()
	{
		GameRadioServer radio = App.GetService<GameRadioServer>();
		CabinMode cabin = App.GetService<CabinMode>();
		EventHandler onStatus = delegate
		{
			DispatcherQueue.TryEnqueue(UpdateGames);
		};
		radio.StatusChanged += onStatus;
		cabin.StatusChanged += onStatus;
		ViewModel.PropertyChanged += OnGamesSettingChanged;
		Unloaded += delegate
		{
			radio.StatusChanged -= onStatus;
			cabin.StatusChanged -= onStatus;
			ViewModel.PropertyChanged -= OnGamesSettingChanged;
			App.GetService<GameButtons>().CancelLearn();
		};
		BuildWheelButtons();
		UpdateGames();
	}

	private void BuildWheelButtons()
	{
		GameButtons buttons = App.GetService<GameButtons>();
		var settings = App.GetService<YtMusic.Core.Abstractions.AppSettings>();
		var rows = new List<(GameButtons.Kind Kind, TextBlock Value, Button Learn)>();
		Style? glass = Application.Current.Resources.TryGetValue("Button.Glass", out object st) ? st as Style : null;
		(GameButtons.Kind, string)[] actions =
		{
			(GameButtons.Kind.Next, L.T("Próxima")),
			(GameButtons.Kind.Previous, L.T("Anterior")),
			(GameButtons.Kind.PlayPause, "Play/pausa"),
			(GameButtons.Kind.Cabin, L.T("Modo Cabine liga/desliga")),
		};
		void Refresh()
		{
			foreach (var r in rows)
			{
				r.Value.Text = GameButtons.Describe(GameButtons.Get(settings, r.Kind));
				r.Learn.Content = L.T("Aprender botão");
			}
		}
		WheelButtonsPanel.Children.Clear();
		foreach (var (kind, label) in actions)
		{
			var grid = new Grid { ColumnSpacing = 10 };
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
			var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis };
			var learn = new Button { Content = L.T("Aprender botão"), Style = glass };
			var clear = new Button { Content = L.T("Limpar"), Style = glass };
			Grid.SetColumn(value, 1);
			Grid.SetColumn(learn, 2);
			Grid.SetColumn(clear, 3);
			grid.Children.Add(name);
			grid.Children.Add(value);
			grid.Children.Add(learn);
			grid.Children.Add(clear);
			rows.Add((kind, value, learn));
			GameButtons.Kind k = kind;
			learn.Click += delegate
			{
				if ((learn.Content as string) == L.T("Cancelar"))
				{
					buttons.CancelLearn();
					Refresh();
					return;
				}
				Refresh();
				learn.Content = L.T("Cancelar");
				value.Text = L.T("Aperte o botão no volante…");
				buttons.Learn(binding =>
				{
					string key = string.Join('#', binding.Split('#', 3)[..2]) + "#";
					foreach (var r in rows) // one button, one action
					{
						if (r.Kind != k && (GameButtons.Get(settings, r.Kind)?.StartsWith(key, StringComparison.OrdinalIgnoreCase) ?? false))
						{
							GameButtons.Set(settings, r.Kind, null);
						}
					}
					GameButtons.Set(settings, k, binding);
					ViewModel.Save();
					Refresh();
				});
			};
			clear.Click += delegate
			{
				buttons.CancelLearn();
				GameButtons.Set(settings, k, null);
				ViewModel.Save();
				Refresh();
			};
			WheelButtonsPanel.Children.Add(grid);
		}
		Refresh();
	}

	private void OnGamesSettingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName is "GameRadioEnabled" or "GameRadioPort" or "CabinModeEnabled")
		{
			DispatcherQueue.TryEnqueue(UpdateGames);
		}
	}

	private void UpdateGames()
	{
		GameRadioServer radio = App.GetService<GameRadioServer>();
		GameRadioUrl.Text = radio.Url;
		GameRadioStatus.Text = !ViewModel.GameRadioEnabled ? L.T("Rádio desligada.")
			: radio.LastError ?? (radio.Listeners > 0 ? L.F("No ar, com {0} ouvinte(s).", radio.Listeners) : L.T("No ar, esperando o jogo sintonizar."));
		CabinStatus.Text = App.GetService<CabinMode>().Status;
		bool hasDll = File.Exists(TruckPlugin.Source);
		InstallTruckPluginButton.IsEnabled = hasDll;
		RemoveTruckPluginButton.IsEnabled = true;
	}

	private void OnCopyGameRadio(object sender, RoutedEventArgs e)
	{
		var data = new DataPackage();
		data.SetText(GameRadioUrl.Text);
		Clipboard.SetContent(data);
	}

	private void OnAddTruckRadio(object sender, RoutedEventArgs e)
	{
		if (TruckSimRadio.AnyGameRunning())
		{
			GameRadioStatus.Text = L.T("Feche o jogo antes: ele regrava a lista de rádios ao sair e apagaria a estação.");
			return;
		}
		string url = App.GetService<GameRadioServer>().Url;
		var done = new List<string>();
		foreach (var game in TruckSimRadio.Games)
		{
			string folder = TruckSimRadio.DocumentsFolder(game.Folder);
			if (!Directory.Exists(folder))
			{
				continue;
			}
			try
			{
				TruckSimRadio.Result r = TruckSimRadio.AddStation(Path.Combine(folder, "live_streams.sii"), url);
				done.Add(game.Name + (r == TruckSimRadio.Result.AlreadyThere ? L.T(": já estava na lista") : r == TruckSimRadio.Result.Updated ? L.T(": endereço atualizado") : ": adicionada"));
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
			{
				done.Add(game.Name + ": " + ex.Message);
			}
		}
		GameRadioStatus.Text = done.Count == 0
			? L.T("Nenhum jogo encontrado em Documentos. Abra o jogo uma vez e feche, e tente de novo.")
			: L.T("Estação Audial — ") + string.Join("; ", done) + L.T(". Uma cópia do arquivo antigo ficou ao lado dele (.bak).");
		if (!ViewModel.GameRadioEnabled)
		{
			GameRadioStatus.Text += L.T(" Ligue a Rádio Audial acima para ela tocar.");
		}
	}

	private void OnInstallTruckPlugin(object sender, RoutedEventArgs e) => RunPluginAction(install: true);

	private void OnRemoveTruckPlugin(object sender, RoutedEventArgs e) => RunPluginAction(install: false);

	private void RunPluginAction(bool install)
	{
		if (TruckSimRadio.AnyGameRunning())
		{
			CabinStatus.Text = L.T("Feche o jogo antes de instalar ou remover o plugin.");
			return;
		}
		var games = TruckPlugin.FindGames();
		if (games.Count == 0)
		{
			CabinStatus.Text = L.T("Não achei o ETS2 nem o ATS nas bibliotecas da Steam.");
			return;
		}
		var done = new List<string>();
		foreach (var (game, folder) in games)
		{
			try
			{
				if (install)
				{
					TruckPlugin.Install(folder);
					done.Add(game + L.T(": instalado"));
				}
				else
				{
					done.Add(game + (TruckPlugin.Remove(folder) ? ": removido" : L.T(": não estava instalado")));
				}
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				done.Add(game + ": " + ex.Message);
			}
		}
		CabinStatus.Text = string.Join("; ", done) + ".";
	}
}
