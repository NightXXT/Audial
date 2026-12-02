using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using WinRT;
using Windows.System;
using YtMusic.App.Platform;
using YtMusic.Presentation.ViewModels;
using YtMusic.Core.Localization;

namespace YtMusic.App.Controls;
public sealed partial class PlayerBar : UserControl
{














	public PlayerViewModel ViewModel { get; }

	/// <summary>The "Som e efeitos" quick settings in the flyout.</summary>
	public SettingsViewModel Sound { get; }

	public PlayerBar()
	{
		ViewModel = App.GetService<PlayerViewModel>();
		Sound = App.GetService<SettingsViewModel>();
		InitializeComponent();
		UiHelpers.AttachSeek(SeekSlider, ViewModel);
		GoogleMusicReceiver receiver = App.GetService<GoogleMusicReceiver>();
		PropertyChangedEventHandler handler = delegate(object? _, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == "ConnectedDevice")
			{
				RemoteDeviceName.Text = receiver.ConnectedDevice;
				RemoteDevice.Visibility = (string.IsNullOrEmpty(receiver.ConnectedDevice) ? Visibility.Collapsed : Visibility.Visible);
				ToolTipService.SetToolTip(RemoteDevice, L.T("Controlado por ") + receiver.ConnectedDevice);
			}
		};
		receiver.PropertyChanged += handler;
		// the quality badge: what the playing track streams or reads from, once it is known
		YtMusic.Core.Playback.PlaybackCoordinator playback = App.GetService<YtMusic.Core.Playback.PlaybackCoordinator>();
		EventHandler trackChanged = delegate { UpdateQuality(); };
		// the format is known once the stream was looked up, which is when the track starts playing
		EventHandler<YtMusic.Core.Models.PlayerState> stateChanged = delegate(object? _, YtMusic.Core.Models.PlayerState state)
		{
			if (state == YtMusic.Core.Models.PlayerState.Playing)
			{
				UpdateQuality();
			}
		};
		playback.CurrentTrackChanged += trackChanged;
		playback.Player.StateChanged += stateChanged;
		UpdateQuality();
		base.Unloaded += delegate
		{
			receiver.PropertyChanged -= handler;
			playback.CurrentTrackChanged -= trackChanged;
			playback.Player.StateChanged -= stateChanged;
		};
	}

	private string? _quality;

	private int _qualityAsk;

	/// <summary>
	/// Reads the format off the UI thread (a file on this PC is opened for it), then shows it. The badge keeps its
	/// place and only fades, so the bar's layout never moves while the queue list next to it is being refreshed
	/// (showing and hiding it in the middle of a track change made the queue's list fail).
	/// </summary>
	private void UpdateQuality()
	{
		YtMusic.Core.Playback.PlaybackCoordinator playback = App.GetService<YtMusic.Core.Playback.PlaybackCoordinator>();
		YtMusic.Core.Models.Track? track = playback.CurrentTrack;
		if ((object?)track == null || playback.Player is not NativeAudioPlayer native)
		{
			DispatcherQueue.TryEnqueue(() => ShowQuality(null));
			return;
		}
		int ask = System.Threading.Interlocked.Increment(ref _qualityAsk);
		_ = System.Threading.Tasks.Task.Run(() =>
		{
			string? text = native.QualityOf(track);
			DispatcherQueue.TryEnqueue(() =>
			{
				if (ask == System.Threading.Volatile.Read(ref _qualityAsk))
				{
					ShowQuality(text);
				}
			});
		});
	}

	private void ShowQuality(string? text)
	{
		if (text == _quality)
		{
			return;
		}
		_quality = text;
		if (text != null)
		{
			QualityText.Text = text;
		}
		QualityBadge.Opacity = text == null ? 0 : 1;
	}


	private void OnQueue(object sender, RoutedEventArgs e)
	{
		((App)Application.Current).ToggleQueue();
	}

	private void OnSoundSettings(object sender, RoutedEventArgs e)
	{
		SoundButton.Flyout?.Hide();
		((App)Application.Current).NavigateTo("settings");
	}

	/// <summary>"Tocando da playlist …": back to where the queue came from.</summary>
	private void OnSource(object sender, RoutedEventArgs e)
	{
		if (ViewModel.Source is YtMusic.Core.Playback.PlaySource source)
		{
			((App)Application.Current).OpenSource(source);
		}
	}

	private void OnNowPlaying(object sender, RoutedEventArgs e)
	{
		((App)Application.Current).NavigateTo("playing");
	}

	private void OnMiniPlayer(object sender, RoutedEventArgs e)
	{
		((App)Application.Current).ShowMiniPlayer();
	}

	private void OnDevices(object sender, RoutedEventArgs e)
	{
		((App)Application.Current).NavigateTo("devices");
	}






}
