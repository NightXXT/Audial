using System;
using System.CodeDom.Compiler;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using WinRT;
using Windows.ApplicationModel.DataTransfer;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;
using YtMusic.App.Platform;
using YtMusic.Presentation.ViewModels;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;
public sealed partial class DevicesPage : Page
{
	private readonly GoogleMusicReceiver _receiver;

	private readonly PhoneRemote _phone;

	private bool _phoneRefreshing;













	public DevicesPage()
	{
		_receiver = App.GetService<GoogleMusicReceiver>();
		_phone = App.GetService<PhoneRemote>();
		InitializeComponent();
		base.Loaded += delegate
		{
			_receiver.PropertyChanged += OnChanged;
			_phone.PropertyChanged += OnPhoneChanged;
			RefreshPhone();
			Refresh();
			_ = RefreshOutputAsync();
			_ = RefreshFirewallAsync();
		};
		base.Unloaded += delegate
		{
			_receiver.PropertyChanged -= OnChanged;
			_phone.PropertyChanged -= OnPhoneChanged;
		};
	}

	private void OnPhoneChanged(object? sender, PropertyChangedEventArgs e)
	{
		DispatcherQueue.TryEnqueue(RefreshPhone);
	}

	/// <summary>The "Audial no celular" card: switch, pairing code, status and the paired phones (with Remover).</summary>
	private void RefreshPhone()
	{
		_phoneRefreshing = true;
		PhoneSwitch.IsOn = _phone.Enabled;
		PhoneLeaveSwitch.IsOn = _phone.PauseWhenLeaving;
		_phoneRefreshing = false;
		PhoneLeaveSwitch.Visibility = _phone.Enabled ? Visibility.Visible : Visibility.Collapsed;
		PhoneLeaveHint.Visibility = PhoneLeaveSwitch.Visibility;
		PhoneCodePanel.Visibility = _phone.Enabled ? Visibility.Visible : Visibility.Collapsed;
		PhoneCode.Text = _phone.PairingCode;
		PhoneStatus.Text = _phone.Enabled ? _phone.Status : L.T("Desligado. Ligue para o celular achar este PC na rede de casa.");
		PhoneList.Children.Clear();
		foreach (PhoneRemote.PairedPhone p in _phone.Phones)
		{
			Grid row = new Grid { ColumnSpacing = 12 };
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			row.Children.Add(new TextBlock { Text = p.Name, VerticalAlignment = VerticalAlignment.Center });
			Button forget = new Button { Content = L.T("Remover"), Style = (Style)Application.Current.Resources["Button.Glass"] };
			string id = p.Id;
			forget.Click += async (_, _) => await _phone.ForgetAsync(id);
			Grid.SetColumn(forget, 1);
			row.Children.Add(forget);
			PhoneList.Children.Add(row);
		}
	}

	private async void OnPhoneToggled(object sender, RoutedEventArgs e)
	{
		if (_phoneRefreshing)
		{
			return;
		}
		await _phone.SetEnabledAsync(PhoneSwitch.IsOn);
		RefreshPhone();
	}

	private async void OnPhoneLeaveToggled(object sender, RoutedEventArgs e)
	{
		if (_phoneRefreshing)
		{
			return;
		}
		await _phone.SetPauseWhenLeavingAsync(PhoneLeaveSwitch.IsOn);
	}

	private void OnChanged(object? sender, PropertyChangedEventArgs e)
	{
		Refresh();
	}

	private void Refresh()
	{
		PairingCode.Text = _receiver.PairingCode;
		CodePanel.Visibility = (string.IsNullOrEmpty(_receiver.PairingCode) ? Visibility.Collapsed : Visibility.Visible);
		DeviceName.Text = _receiver.ConnectedDevice;
		DevicePanel.Visibility = (string.IsNullOrEmpty(_receiver.ConnectedDevice) ? Visibility.Collapsed : Visibility.Visible);
		StatusText.Text = _receiver.Status;
		StartButton.IsEnabled = !_receiver.IsRunning;
		StopButton.IsEnabled = _receiver.IsRunning;
	}

	private async Task RefreshOutputAsync()
	{
		try
		{
			string id = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);
			if (!string.IsNullOrEmpty(id))
			{
				OutputName.Text = (await DeviceInformation.CreateFromIdAsync(id)).Name;
			}
		}
		catch (Exception ex) when (ex is COMException || ex is UnauthorizedAccessException)
		{
		}
	}

	private void OnCopyCode(object sender, RoutedEventArgs e)
	{
		DataPackage dataPackage = new DataPackage();
		dataPackage.SetText(_receiver.PairingCode);
		Clipboard.SetContent(dataPackage);
	}

	private async void OnStart(object sender, RoutedEventArgs e)
	{
		if (App.GetService<ShellViewModel>().IsDemo)
		{
			StatusText.Text = L.T("Abra o catálogo real para ativar o receptor. A demonstração não toca áudio.");
		}
		else
		{
			await _receiver.StartAsync(ReceiverName.Text);
		}
	}

	private bool _firewallChecking;

	/// <summary>Shows the "Liberar na rede" warning when the firewall would hide this PC from the phone.</summary>
	private async Task RefreshFirewallAsync()
	{
		if (_firewallChecking)
		{
			return;
		}
		_firewallChecking = true;
		try
		{
			ReceiverFirewall.State state = await Task.Run(ReceiverFirewall.Check);
			App.Diagnose("Receiver firewall: " + state);
			FirewallPanel.Visibility = state == ReceiverFirewall.State.Blocked ? Visibility.Visible : Visibility.Collapsed;
		}
		finally
		{
			_firewallChecking = false;
		}
	}

	private async void OnAllowNetwork(object sender, RoutedEventArgs e)
	{
		FirewallButton.IsEnabled = false;
		try
		{
			if (await ReceiverFirewall.AllowAsync())
			{
				FirewallPanel.Visibility = Visibility.Collapsed;
				if (_receiver.IsRunning)
				{
					// announce again on the network now that it is open: restart the receiver
					_receiver.Stop();
					await _receiver.StartAsync(ReceiverName.Text);
				}
			}
			else
			{
				FirewallText.Text = L.T("Não deu para liberar (a permissão do Windows foi negada ou o PC é gerenciado). Use o código de pareamento: ele funciona mesmo assim.");
			}
		}
		finally
		{
			FirewallButton.IsEnabled = true;
		}
	}

	private void OnStop(object sender, RoutedEventArgs e)
	{
		_receiver.Stop();
	}






}
